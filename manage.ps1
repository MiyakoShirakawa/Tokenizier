[CmdletBinding()]
param(
    [ValidateSet('DryRun', 'Apply', 'Status', 'Revert')]
    [string]$Action = 'DryRun',
    [string]$IstaPath = 'E:\ISTA',
    [string]$PackagePath = (Join-Path $PSScriptRoot 'dist'),
    [switch]$PreserveWorkbenchDeploy
)

Set-StrictMode -Version Latest

if (-not ('Bridge.SfaPatch.PathGuard' -as [type])) {
    Add-Type -Path (Join-Path $PSScriptRoot 'installer\src\PathGuard.cs')
}
$script:bmaPathGuard = $null


function Get-BmaProperty {
    param($Value, [string]$Name)
    if ($null -eq $Value -or $null -eq $Value.PSObject.Properties[$Name]) {
        throw "Missing manifest property: $Name"
    }
    return $Value.$Name
}

function Assert-BmaHash {
    param($Value, [string]$Label)
    if ($Value -isnot [string] -or $Value -cnotmatch '^[a-fA-F0-9]{64}$') {
        throw "Invalid SHA-256: $Label"
    }
}

function Assert-BmaVersionLabel {
    param($Value)
    if ($Value -isnot [string] -or [string]::IsNullOrWhiteSpace($Value) -or $Value.Length -gt 128 -or $Value -match '[\x00-\x1F]') {
        throw 'Invalid version label in installation metadata.'
    }
}

function Assert-BmaName {
    param($Name)
    if ($Name -isnot [string] -or [string]::IsNullOrWhiteSpace($Name) -or
        $Name -match '[\x00-\x1F\\/:*?"<>|]' -or $Name -in @('.', '..') -or
        $Name.TrimEnd(' ', '.') -cne $Name -or
        $Name -match '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)') {
        throw "Manifest file names must be single file names: $Name"
    }
}

function Resolve-BmaRoot {
    param([string]$Path)
    if ($null -ne $bmaPathGuard) { $bmaPathGuard.Pin($Path) }
    $resolved = (Resolve-Path -LiteralPath $Path -ErrorAction Stop).ProviderPath
    $item = Get-Item -LiteralPath $resolved -Force -ErrorAction Stop
    if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Expected a directory without a reparse point: $Path"
    }
    $fullPath = [IO.Path]::GetFullPath($resolved)
    if ($fullPath -eq [IO.Path]::GetPathRoot($fullPath)) { return $fullPath }
    return $fullPath.TrimEnd([IO.Path]::DirectorySeparatorChar)
}

function Join-BmaPath {
    param([string]$Root, [string]$Child)
    $candidate = [IO.Path]::GetFullPath((Join-Path $Root $Child))
    $prefix = $Root.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if (-not $candidate.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Path escapes its explicit root: $candidate"
    }
    if ($null -ne $bmaPathGuard) { $bmaPathGuard.Pin($candidate) }
    $relative = $candidate.Substring($prefix.Length)
    $cursor = $Root
    foreach ($segment in $relative.Split([IO.Path]::DirectorySeparatorChar)) {
        $cursor = Join-Path $cursor $segment
        if (Test-Path -LiteralPath $cursor) {
            $item = Get-Item -LiteralPath $cursor -Force -ErrorAction Stop
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Reparse points are not allowed in managed paths: $cursor"
            }
        }
    }
    return $candidate
}

function Get-BmaHash {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $null }
    if ($null -ne $bmaPathGuard) { return $bmaPathGuard.Hash($Path) }
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256 -ErrorAction Stop).Hash.ToLowerInvariant()
}

function Assert-BmaFileHash {
    param([string]$Path, [string]$Expected)
    $actual = Get-BmaHash $Path
    if ($actual -ne $Expected) { throw "File hash mismatch: $Path" }
}

function Assert-BmaFilesSchema {
    param($Files, [bool]$Journal = $false)
    $expected = @{
        'RheingoldVehicleCommunication.dll' = 'replace'
        'RheingoldProgramming.dll' = 'replace'
        'RheingoldSessionController.dll' = 'replace'
        'RheingoldFASTA.dll' = 'replace'
        'Bridge.IstaManualAuth.dll' = 'add'
        'QRCoder.dll' = 'add'
    }
    $seen = @{}
    $replacedCount = 0
    foreach ($file in @($Files)) {
        $name = Get-BmaProperty $file 'name'
        Assert-BmaName $name
        if (-not $expected.ContainsKey($name) -or $seen.ContainsKey($name)) { throw "Unexpected or duplicate package file: $name" }
        $seen[$name] = $true
        $operation = Get-BmaProperty $file 'action'
        if ($operation -cne $expected[$name]) { throw "Unexpected file action: $name" }
        Assert-BmaHash (Get-BmaProperty $file 'sha256') $name
        if ($operation -eq 'replace') {
            $replacedCount++
            Assert-BmaHash (Get-BmaProperty $file 'originalSha256') "$name original"
            if ($file.originalSha256 -eq $file.sha256) { throw "Replacement equals the original file: $name" }
        }
        if ($Journal) {
            $exists = Get-BmaProperty $file 'originalExists'
            if ($exists -isnot [bool] -or $exists -ne ($operation -eq 'replace')) { throw "Invalid original-existence record: $name" }
        }
    }
    if (-not $seen.ContainsKey('Bridge.IstaManualAuth.dll') -or -not $seen.ContainsKey('QRCoder.dll') -or $replacedCount -lt 1) {
        throw 'The package must include Bridge.IstaManualAuth.dll, QRCoder.dll, and at least one approved native assembly.'
    }
}

function Assert-BmaRequirementsSchema {
    param($Requirements, $Files)
    $seen = @{}
    foreach ($file in @($Files)) { $seen[$file.name] = $true }
    foreach ($requirement in @($Requirements)) {
        $name = Get-BmaProperty $requirement 'name'
        Assert-BmaName $name
        if ($seen.ContainsKey($name)) { throw "Duplicate dependency or payload name: $name" }
        $seen[$name] = $true
        Assert-BmaHash (Get-BmaProperty $requirement 'sha256') $name
    }
}

function Read-BmaPackage {
    param([string]$Root)
    $ownedGuard = $null
    if ($null -eq $bmaPathGuard) { $ownedGuard = New-Object Bridge.SfaPatch.PathGuard; $bmaPathGuard = $ownedGuard }
    try {
    $manifestPath = Join-BmaPath $Root 'package.json'
    $package = $bmaPathGuard.ReadText($manifestPath) | ConvertFrom-Json -ErrorAction Stop
    if ((Get-BmaProperty $package 'schemaVersion') -ne 1) { throw 'Unsupported package schema.' }
    Assert-BmaVersionLabel (Get-BmaProperty $package 'targetVersion')
    $files = @(Get-BmaProperty $package 'files')
    $requirements = @(Get-BmaProperty $package 'requirements')
    Assert-BmaFilesSchema $files
    Assert-BmaRequirementsSchema $requirements $files
    foreach ($file in $files) {
        Assert-BmaFileHash (Join-BmaPath $Root $file.name) $file.sha256
    }
    return [pscustomobject]@{ Manifest = $package; Sha256 = (Get-BmaHash $manifestPath); Root = $Root }
    } finally { if ($null -ne $ownedGuard) { $ownedGuard.Dispose() } }
}

function Read-BmaState {
    param([string]$Root, [string]$BackupRoot)
    $ownedGuard = $null
    if ($null -eq $bmaPathGuard) { $ownedGuard = New-Object Bridge.SfaPatch.PathGuard; $bmaPathGuard = $ownedGuard }
    try {
    if (Test-Path -LiteralPath $BackupRoot) { $bmaPathGuard.VerifyPrivateTree($BackupRoot) }
    $statePath = Join-BmaPath $BackupRoot 'state.json'
    if (-not (Test-Path -LiteralPath $statePath)) { return $null }
    $state = $bmaPathGuard.ReadText($statePath) | ConvertFrom-Json -ErrorAction Stop
    if ((Get-BmaProperty $state 'schemaVersion') -ne 1 -or
        (Get-BmaProperty $state 'istaRoot') -ine $Root -or
        (Get-BmaProperty $state 'sessionId') -cnotmatch '^[a-f0-9]{32}$' -or
        (Get-BmaProperty $state 'status') -cnotin @('Prepared', 'Applying', 'Applied', 'Reverting', 'Reverted', 'RolledBack', 'RecoveryFailed')) {
        throw 'Invalid or unsupported installation journal.'
    }
    Assert-BmaVersionLabel (Get-BmaProperty $state 'targetVersion')
    Assert-BmaHash (Get-BmaProperty $state 'packageSha256') 'journal package'
    Assert-BmaFilesSchema (Get-BmaProperty $state 'files') $true
    Assert-BmaRequirementsSchema (Get-BmaProperty $state 'requirements') $state.files
    [void](Join-BmaPath $BackupRoot $state.sessionId)
    return $state
    } finally { if ($null -ne $ownedGuard) { $ownedGuard.Dispose() } }
}

function Write-BmaJson {
    param([string]$Root, [string]$Path, $Value)
    $ownedGuard = $null
    if ($null -eq $bmaPathGuard) { $ownedGuard = New-Object Bridge.SfaPatch.PathGuard; $bmaPathGuard = $ownedGuard }
    try {
    [void](Join-BmaPath $Root $Path.Substring(($Root + [IO.Path]::DirectorySeparatorChar).Length))
    $temporary = Join-BmaPath $Root ((Split-Path -Leaf $Path) + '.' + [guid]::NewGuid().ToString('N') + '.tmp')
    $stream = $null
    try {
        $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes(($Value | ConvertTo-Json -Depth 12))
        $stream = $bmaPathGuard.WriteNew($temporary)
        $stream.Write($bytes, 0, $bytes.Length)
        $stream.Flush($true)
        $stream.Dispose()
        $stream = $null
        $bmaPathGuard.Replace($temporary, $Path)
    }
    finally {
        if ($null -ne $stream) { $stream.Dispose() }
        if (Test-Path -LiteralPath $temporary) { $bmaPathGuard.Delete($temporary) }
    }
    } finally { if ($null -ne $ownedGuard) { $ownedGuard.Dispose() } }
}

function Save-BmaState {
    param([string]$BackupRoot, $State)
    $State.updatedUtc = [DateTime]::UtcNow.ToString('o')
    $sessionRoot = Join-BmaPath $BackupRoot $State.sessionId
    Write-BmaJson $sessionRoot (Join-BmaPath $sessionRoot 'manifest.json') $State
    Write-BmaJson $BackupRoot (Join-BmaPath $BackupRoot 'state.json') $State
}

function Assert-BmaInstallNotInUse {
    $processes = @(Get-Process -ErrorAction Stop | Where-Object { $_.ProcessName -in @('ISTAGUI', 'IstaOperation', 'ISTAResizeHost', 'IstaServicesHost') })
    foreach ($process in $processes) {
        if ($process.ProcessName -ne 'IstaServicesHost') { throw "ISTA is active: $($process.ProcessName) (PID $($process.Id)). Close it before changing files." }
        try {
            $modules = @($process.Modules)
            if ($modules.Count -eq 0) { throw 'The module list is empty.' }
            foreach ($module in $modules) {
                if ($module.ModuleName -in @('RheingoldVehicleCommunication.dll', 'RheingoldProgramming.dll', 'RheingoldSessionController.dll', 'RheingoldFASTA.dll', 'Bridge.IstaManualAuth.dll', 'QRCoder.dll')) {
                    throw "Target module is loaded: $($module.ModuleName)"
                }
            }
        }
        catch { throw "Cannot modify files while IstaServicesHost PID $($process.Id) is active: $($_.Exception.Message)" }
    }
}

function Assert-BmaRequirements {
    param([string]$Bin, $Requirements)
    foreach ($requirement in @($Requirements)) {
        Assert-BmaFileHash (Join-BmaPath $Bin $requirement.name) $requirement.sha256
    }
}

function Get-BmaFileState {
    param([string]$Bin, $File)
    $path = Join-BmaPath $Bin $File.name
    if (Test-Path -LiteralPath $path -PathType Container) { return 'Changed' }
    $hash = Get-BmaHash $path
    if ($null -eq $hash) {
        if ($File.action -eq 'add') { return 'Original' }
        return 'Missing'
    }
    if ($hash -eq $File.sha256) { return 'Applied' }
    if ($File.action -eq 'replace' -and $hash -eq $File.originalSha256) { return 'Original' }
    return 'Changed'
}

function Assert-BmaTargetState {
    param([string]$Bin, $Files, [string[]]$Allowed)
    foreach ($file in @($Files)) {
        $current = Get-BmaFileState $Bin $file
        if ($current -notin $Allowed) { throw "Target file has an unexpected state ($current): $($file.name). No files were overwritten." }
    }
}

function Assert-BmaBackup {
    param([string]$BackupRoot, $State)
    $sessionRoot = Join-BmaPath $BackupRoot $State.sessionId
    Assert-BmaFileHash (Join-BmaPath $sessionRoot 'payload\package.json') $State.packageSha256
    foreach ($file in @($State.files)) {
        Assert-BmaFileHash (Join-BmaPath $sessionRoot ('payload\' + $file.name)) $file.sha256
        if ($file.action -eq 'replace') {
            Assert-BmaFileHash (Join-BmaPath $sessionRoot ('originals\' + $file.name)) $file.originalSha256
        }
    }
}

function Copy-BmaTargetFile {
    param([string]$Source, [string]$Target, [string]$Expected, [string]$Bin)
    [void](Join-BmaPath $Bin (Split-Path -Leaf $Target))
    Assert-BmaFileHash $Source $Expected
    $temporary = Join-BmaPath $Bin ('.manualauth-' + [guid]::NewGuid().ToString('N') + '.tmp')
    try {
        $bmaPathGuard.Copy($Source, $temporary)
        Assert-BmaFileHash $temporary $Expected
        $bmaPathGuard.Replace($temporary, $Target)
        Assert-BmaFileHash $Target $Expected
    }
    finally {
        if (Test-Path -LiteralPath $temporary) { $bmaPathGuard.Delete($temporary) }
    }
}

function Set-BmaTargetState {
    param([string]$Bin, [string]$BackupRoot, $State, [ValidateSet('Original', 'Applied')][string]$Desired)
    Assert-BmaBackup $BackupRoot $State
    Assert-BmaTargetState $Bin $State.files @('Original', 'Applied')
    $sessionRoot = Join-BmaPath $BackupRoot $State.sessionId
    foreach ($file in @($State.files)) {
        if ((Get-BmaFileState $Bin $file) -eq $Desired) { continue }
        $target = Join-BmaPath $Bin $file.name
        if ($Desired -eq 'Applied') {
            Copy-BmaTargetFile (Join-BmaPath $sessionRoot ('payload\' + $file.name)) $target $file.sha256 $Bin
        }
        elseif ($file.action -eq 'replace') {
            Copy-BmaTargetFile (Join-BmaPath $sessionRoot ('originals\' + $file.name)) $target $file.originalSha256 $Bin
        }
        else {
            Assert-BmaFileHash $target $file.sha256
            $bmaPathGuard.Delete($target)
        }
    }
    Assert-BmaTargetState $Bin $State.files @($Desired)
}

function New-BmaBackup {
    param([string]$Root, [string]$Bin, [string]$BackupRoot, $Package)
    $sessionId = [guid]::NewGuid().ToString('N')
    $sessionRoot = Join-BmaPath $BackupRoot $sessionId
    if (-not (Test-Path -LiteralPath $BackupRoot)) { $bmaPathGuard.CreatePrivateTree($BackupRoot) }
    $bmaPathGuard.VerifyPrivateTree($BackupRoot)
    if ($null -ne $bmaPathGuard) { $bmaPathGuard.Pin($BackupRoot) }
    $bmaPathGuard.CreateDirectory($sessionRoot)
    if ($null -ne $bmaPathGuard) { $bmaPathGuard.Pin($sessionRoot) }
    $originalRoot = Join-BmaPath $sessionRoot 'originals'
    $payloadRoot = Join-BmaPath $sessionRoot 'payload'
    $bmaPathGuard.CreateDirectory($originalRoot)
    if ($null -ne $bmaPathGuard) { $bmaPathGuard.Pin($originalRoot) }
    $bmaPathGuard.CreateDirectory($payloadRoot)
    if ($null -ne $bmaPathGuard) { $bmaPathGuard.Pin($payloadRoot) }
    $bmaPathGuard.Copy((Join-BmaPath $Package.Root 'package.json'),(Join-BmaPath $payloadRoot 'package.json'))
    $records = @()
    foreach ($file in @($Package.Manifest.files)) {
        $record = [pscustomobject]@{
            name = $file.name
            action = $file.action
            originalExists = ($file.action -eq 'replace')
            originalSha256 = $null
            sha256 = $file.sha256.ToLowerInvariant()
        }
        if ($file.action -eq 'replace') {
            $record.originalSha256 = $file.originalSha256.ToLowerInvariant()
            $source = Join-BmaPath $Bin $file.name
            Assert-BmaFileHash $source $record.originalSha256
            $bmaPathGuard.Copy($source, (Join-BmaPath $originalRoot $file.name))
        }
        $source = Join-BmaPath $Package.Root $file.name
        Assert-BmaFileHash $source $record.sha256
        $bmaPathGuard.Copy($source, (Join-BmaPath $payloadRoot $file.name))
        $records += $record
    }
    $state = [pscustomobject]@{
        schemaVersion = 1
        targetVersion = $Package.Manifest.targetVersion
        istaRoot = $Root
        sessionId = $sessionId
        packageSha256 = $Package.Sha256
        status = 'Prepared'
        createdUtc = [DateTime]::UtcNow.ToString('o')
        updatedUtc = [DateTime]::UtcNow.ToString('o')
        files = $records
        requirements = @($Package.Manifest.requirements)
        lastError = $null
    }
    Assert-BmaBackup $BackupRoot $state
    Assert-BmaTargetState $Bin $state.files @('Original')
    Save-BmaState $BackupRoot $state
    return $state
}

function Get-BmaResult {
    param([string]$Action, [string]$Status, [string]$Root, [string]$BackupRoot, $State, [string]$Bin)
    $rows = @()
    if ($null -ne $State) {
        $rows = @($State.files | ForEach-Object { [pscustomobject]@{ Name = $_.name; State = (Get-BmaFileState $Bin $_) } })
    }
    return [pscustomobject]@{ Action = $Action; Status = $Status; IstaRoot = $Root; BackupRoot = $BackupRoot; Files = $rows }
}

function Assert-BmaNoReparsePath {
    param([string]$Path)
    $full = [IO.Path]::GetFullPath($Path)
    $drive = [IO.Path]::GetPathRoot($full)
    $cursor = $full
    while (-not [string]::IsNullOrEmpty($cursor)) {
        if (Test-Path -LiteralPath $cursor) {
            $it = Get-Item -LiteralPath $cursor -Force -ErrorAction Stop
            if ($it.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Reparse points are not allowed in managed paths: $cursor"
            }
        }
        if ($cursor -ieq $drive) { break }
        $cursor = Split-Path -Path $cursor -Parent
    }
}

function Remove-BmaWorkbenchDeploy {
    param([string]$Root, [string]$BackupRoot)
    if (-not (Test-Path -LiteralPath $BackupRoot -PathType Container)) { return }
    $wbSuffix = ([string][char]0x79BB) + [char]0x7EBF + [char]0x5DE5 + [char]0x4F5C + [char]0x53F0
    $wbExeName = 'ISTA' + $wbSuffix + '.exe'
    $wbProcName = 'ISTA' + $wbSuffix
    $wbLnkName = 'ISTA ' + $wbSuffix + '.lnk'
    $oldPatchName = 'SFA' + [char]0x5B89 + [char]0x5168 + [char]0x8BA4 + [char]0x8BC1 + [char]0x8865 + [char]0x4E01 + '.exe'
    try {
        $oldPatchExe = Join-BmaPath $Root $oldPatchName
        if (Test-Path -LiteralPath $oldPatchExe -PathType Leaf) {
            try { $bmaPathGuard.Delete($oldPatchExe) } catch { }
        }
    } catch { }
    $deployManifest = Join-BmaPath $BackupRoot 'workbench-deploy.json'
    if (-not (Test-Path -LiteralPath $deployManifest -PathType Leaf)) { return }
    $deploy = $null
    try {
        $raw = $bmaPathGuard.ReadText($deployManifest)
        if (-not [string]::IsNullOrWhiteSpace($raw)) {
            $deploy = $raw | ConvertFrom-Json -ErrorAction Stop
        }
    } catch { }
    if ($null -ne $deploy) {
        if ($null -ne $deploy.PSObject.Properties['shortcutOwned'] -and $deploy.shortcutOwned -eq $true -and
            $null -ne $deploy.PSObject.Properties['shortcutPath'] -and -not [string]::IsNullOrWhiteSpace([string]$deploy.shortcutPath)) {
            try {
                $lnk = [IO.Path]::GetFullPath([string]$deploy.shortcutPath)
                if ([IO.Path]::GetFileName($lnk) -ieq $wbLnkName) {
                    Assert-BmaNoReparsePath $lnk
                    if (Test-Path -LiteralPath $lnk -PathType Leaf) {
                        $allowDeleteLnk = $true
                        try {
                            $wsh = New-Object -ComObject WScript.Shell
                            try {
                                $sc = $wsh.CreateShortcut($lnk)
                                $target = [string]$sc.TargetPath
                                if (-not [string]::IsNullOrWhiteSpace($target)) {
                                    $targetLeaf = [IO.Path]::GetFileName($target)
                                    $expectedWbExe = Join-BmaPath $Root $wbExeName
                                    if ($targetLeaf -ine $wbExeName -and $targetLeaf -ine $oldPatchName -and ([IO.Path]::GetFullPath($target) -ine $expectedWbExe)) {
                                        $allowDeleteLnk = $false
                                    }
                                }
                            } finally {
                                [void][Runtime.InteropServices.Marshal]::ReleaseComObject($wsh)
                            }
                        } catch { }
                        if ($allowDeleteLnk) {
                            Remove-Item -LiteralPath $lnk -Force -ErrorAction SilentlyContinue
                        }
                    }
                }
            } catch { }
        }
        if ($null -ne $deploy.PSObject.Properties['deployedBinaryOwned'] -and $deploy.deployedBinaryOwned -eq $true -and
            $null -ne $deploy.PSObject.Properties['deployedBinaryPath'] -and -not [string]::IsNullOrWhiteSpace([string]$deploy.deployedBinaryPath)) {
            try {
                $expectedExe = Join-BmaPath $Root $wbExeName
                $recordedExe = [IO.Path]::GetFullPath([string]$deploy.deployedBinaryPath)
                if ($recordedExe -ieq $expectedExe -and (Test-Path -LiteralPath $expectedExe -PathType Leaf)) {
                    try {
                        $bmaPathGuard.Delete($expectedExe)
                    } catch {
                        try {
                            $runningWb = @(Get-Process -Name $wbProcName -ErrorAction SilentlyContinue | Where-Object {
                                try { $_.MainModule.FileName -ieq $expectedExe } catch { $false }
                            })
                            if ($runningWb.Count -gt 0) {
                                $cleanupScript = "`$ErrorActionPreference='SilentlyContinue';`$p=[int]`$env:BMA_CLEANUP_PID;`$e=`$env:BMA_CLEANUP_EXE;`$m=`$env:BMA_CLEANUP_MANIFEST;if(`$p -gt 0 -and `$e){Wait-Process -Id `$p -Timeout 86400 -ErrorAction SilentlyContinue;if(`$m -and (Test-Path -LiteralPath `$m)){exit 0};for(`$i=0;`$i -lt 20;`$i++){if(`$m -and (Test-Path -LiteralPath `$m)){break};if(-not(Test-Path -LiteralPath `$e)){break};`$it=Get-Item -LiteralPath `$e -Force -ErrorAction SilentlyContinue;if(`$null -ne `$it -and -not(`$it.Attributes -band [IO.FileAttributes]::ReparsePoint)){Remove-Item -LiteralPath `$e -Force -ErrorAction SilentlyContinue};Start-Sleep -Milliseconds 150}}"
                                $psi = New-Object Diagnostics.ProcessStartInfo
                                $psi.FileName = Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
                                $psi.Arguments = '-NoLogo -NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand ' + [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($cleanupScript))
                                $psi.UseShellExecute = $false
                                $psi.CreateNoWindow = $true
                                $psi.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
                                $psi.WorkingDirectory = [Environment]::SystemDirectory
                                $psi.EnvironmentVariables['BMA_CLEANUP_PID'] = [string]$runningWb[0].Id
                                $psi.EnvironmentVariables['BMA_CLEANUP_EXE'] = $expectedExe
                                $psi.EnvironmentVariables['BMA_CLEANUP_MANIFEST'] = $deployManifest
                                $proc = [Diagnostics.Process]::Start($psi)
                                if ($null -ne $proc) { $proc.Dispose() }
                            }
                        } catch { }
                    }
                }
            } catch { }
        }
    }
    try {
        if (Test-Path -LiteralPath $deployManifest -PathType Leaf) {
            $bmaPathGuard.Delete($deployManifest)
        }
    } catch { }
}

function Remove-BmaDirectoryTree {
    param([string]$BackupRoot, [string]$DirectoryPath)
    $rel = $DirectoryPath.Substring(($BackupRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar).Length)
    [void](Join-BmaPath $BackupRoot $rel)
    $entries = @(Get-ChildItem -LiteralPath $DirectoryPath -Force -ErrorAction Stop)
    foreach ($entry in $entries) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Reparse points are not allowed in managed paths: $($entry.FullName)"
        }
        if ($entry.PSIsContainer) {
            Remove-BmaDirectoryTree $BackupRoot $entry.FullName
        } else {
            $bmaPathGuard.Delete($entry.FullName)
        }
    }
    if ($null -ne $bmaPathGuard) { $bmaPathGuard.Release($DirectoryPath) }
    [IO.Directory]::Delete($DirectoryPath, $false)
}

function Remove-BmaStaleSessions {
    param([string]$BackupRoot, [string]$ActiveSessionId, [int]$RetainCompleted = 2)
    if (-not (Test-Path -LiteralPath $BackupRoot -PathType Container)) { return }
    try {
        $dirs = @(Get-ChildItem -LiteralPath $BackupRoot -Directory -Force -ErrorAction Stop | Where-Object {
            $_.Name -cmatch '^[a-f0-9]{32}$' -and $_.Name -ine $ActiveSessionId -and -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
        })
        if ($dirs.Count -le $RetainCompleted) { return }
        $candidates = @()
        foreach ($dir in $dirs) {
            try {
                $manifestPath = Join-BmaPath $BackupRoot ($dir.Name + '\manifest.json')
                if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { continue }
                $manifest = $bmaPathGuard.ReadText($manifestPath) | ConvertFrom-Json -ErrorAction Stop
                if ($null -eq $manifest.PSObject.Properties['status'] -or $manifest.status -cnotin @('Reverted', 'RolledBack')) { continue }
                $stamp = $dir.LastWriteTimeUtc
                if ($null -ne $manifest.PSObject.Properties['updatedUtc'] -and -not [string]::IsNullOrWhiteSpace([string]$manifest.updatedUtc)) {
                    $parsed = [DateTimeOffset]::MinValue
                    if ([DateTimeOffset]::TryParse([string]$manifest.updatedUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal, [ref]$parsed)) {
                        $stamp = $parsed.UtcDateTime
                    }
                }
                $candidates += [pscustomobject]@{ FullName = $dir.FullName; UpdatedUtc = $stamp }
            } catch { }
        }
        if ($candidates.Count -le $RetainCompleted) { return }
        $toPrune = @($candidates | Sort-Object UpdatedUtc -Descending | Select-Object -Skip $RetainCompleted)
        foreach ($old in $toPrune) {
            try { Remove-BmaDirectoryTree $BackupRoot $old.FullName } catch { }
        }
    } catch { }
}

function Invoke-BmaManagementCore {
    [CmdletBinding()]
    param(
        [ValidateSet('DryRun', 'Apply', 'Status', 'Revert')][string]$Action = 'DryRun',
        [string]$IstaPath = 'E:\ISTA',
        [string]$PackagePath = (Join-Path $PSScriptRoot 'dist'),
        [switch]$PreserveWorkbenchDeploy
    )
    $ErrorActionPreference = 'Stop'
    $root = Resolve-BmaRoot $IstaPath
    $bin = Join-BmaPath $root 'TesterGUI\bin\Release'
    if (-not (Test-Path -LiteralPath $bin -PathType Container)) { throw "ISTA Release directory is missing: $bin" }
    $backupRoot = Join-BmaPath $root '_manual-auth-backup'
    $state = Read-BmaState $root $backupRoot
    if ($Action -eq 'Status') {
        if ($null -eq $state) { return Get-BmaResult $Action 'NotInstalled' $root $backupRoot $null $bin }
        $expected = if ($state.status -eq 'Applied') { 'Applied' } else { 'Original' }
        $drift = @($state.files | Where-Object { (Get-BmaFileState $bin $_) -ne $expected }).Count -gt 0
        $status = $state.status
        if ($drift) { $status += 'WithDrift' }
        return Get-BmaResult $Action $status $root $backupRoot $state $bin
    }
    if ($Action -eq 'Revert') {
        if ($null -eq $state) {
            if (-not $PreserveWorkbenchDeploy) { Remove-BmaWorkbenchDeploy $root $backupRoot }
            return Get-BmaResult $Action 'NotInstalled' $root $backupRoot $null $bin
        }
        if ($state.status -in @('Reverted', 'RolledBack')) {
            Assert-BmaTargetState $bin $state.files @('Original')
            if (-not $PreserveWorkbenchDeploy) { Remove-BmaWorkbenchDeploy $root $backupRoot }
            return Get-BmaResult $Action 'AlreadyReverted' $root $backupRoot $state $bin
        }
        Assert-BmaBackup $backupRoot $state
        $wasApplied = $state.status -eq 'Applied'
        if ($wasApplied) { Assert-BmaTargetState $bin $state.files @('Applied') }
        else { Assert-BmaTargetState $bin $state.files @('Original', 'Applied') }
        Assert-BmaInstallNotInUse
        $state.status = 'Reverting'
        Save-BmaState $backupRoot $state
        try {
            Set-BmaTargetState $bin $backupRoot $state 'Original'
            $state.status = 'Reverted'
            $state.lastError = $null
            Save-BmaState $backupRoot $state
        }
        catch {
            $failure = $_.Exception.Message
            try {
                $restore = if ($wasApplied) { 'Applied' } else { 'Original' }
                Set-BmaTargetState $bin $backupRoot $state $restore
                $state.status = if ($wasApplied) { 'Applied' } else { 'RolledBack' }
                $state.lastError = $failure
                Save-BmaState $backupRoot $state
            }
            catch {
                $state.status = 'RecoveryFailed'
                $state.lastError = "$failure; recovery: $($_.Exception.Message)"
                try { Save-BmaState $backupRoot $state } catch { }
                throw "Revert and recovery failed. Retained backup: $backupRoot. $($state.lastError)"
            }
            throw "Revert failed; the complete prior state was restored. $failure"
        }
        if (-not $PreserveWorkbenchDeploy) { Remove-BmaWorkbenchDeploy $root $backupRoot }
        return Get-BmaResult $Action 'Reverted' $root $backupRoot $state $bin
    }
    $package = Read-BmaPackage (Resolve-BmaRoot $PackagePath)
    Assert-BmaRequirements $bin $package.Manifest.requirements
    if ($null -ne $state -and $state.status -eq 'Applied') {
        if ($state.packageSha256 -ne $package.Sha256) { throw 'A different package is installed. Revert it before applying this package.' }
        Assert-BmaBackup $backupRoot $state
        Assert-BmaTargetState $bin $state.files @('Applied')
        return Get-BmaResult $Action 'AlreadyApplied' $root $backupRoot $state $bin
    }
    if ($null -ne $state -and $state.status -notin @('Reverted', 'RolledBack')) {
        throw "An incomplete transaction is recorded ($($state.status)). Run Revert before applying a package."
    }
    Assert-BmaTargetState $bin $package.Manifest.files @('Original')
    Assert-BmaInstallNotInUse
    if ($Action -eq 'DryRun') { return Get-BmaResult $Action 'Ready' $root $backupRoot $null $bin }
    $state = New-BmaBackup $root $bin $backupRoot $package
    Assert-BmaRequirements $bin $package.Manifest.requirements
    Assert-BmaInstallNotInUse
    $state.status = 'Applying'
    Save-BmaState $backupRoot $state
    try {
        Set-BmaTargetState $bin $backupRoot $state 'Applied'
        $state.status = 'Applied'
        Save-BmaState $backupRoot $state
    }
    catch {
        $failure = $_.Exception.Message
        try {
            Set-BmaTargetState $bin $backupRoot $state 'Original'
            $state.status = 'RolledBack'
            $state.lastError = $failure
            Save-BmaState $backupRoot $state
        }
        catch {
            $state.status = 'RecoveryFailed'
            $state.lastError = "$failure; recovery: $($_.Exception.Message)"
            try { Save-BmaState $backupRoot $state } catch { }
            throw "Apply and recovery failed. Retained backup: $backupRoot. $($state.lastError)"
        }
        throw "Apply failed; all original files were restored. $failure"
    }
    Remove-BmaStaleSessions $backupRoot $state.sessionId
    return Get-BmaResult $Action 'Applied' $root $backupRoot $state $bin
}

function Invoke-IstaManualAuthManagement {
    [CmdletBinding()]
    param(
        [ValidateSet('DryRun', 'Apply', 'Status', 'Revert')][string]$Action = 'DryRun',
        [string]$IstaPath = 'E:\ISTA',
        [string]$PackagePath = (Join-Path $PSScriptRoot 'dist'),
        [switch]$PreserveWorkbenchDeploy
    )
    $bmaPathGuard = New-Object Bridge.SfaPatch.PathGuard
    try {
        $bmaPathGuard.Pin($IstaPath)
        Invoke-BmaManagementCore -Action $Action -IstaPath $IstaPath -PackagePath $PackagePath -PreserveWorkbenchDeploy:$PreserveWorkbenchDeploy
    } finally { $bmaPathGuard.Dispose() }
}

if ($MyInvocation.InvocationName -ne '.') {
    Invoke-IstaManualAuthManagement -Action $Action -IstaPath $IstaPath -PackagePath $PackagePath -PreserveWorkbenchDeploy:$PreserveWorkbenchDeploy
}
