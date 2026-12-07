[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'manage.ps1')

$script:BmaTestOriginalCopy = ${function:Copy-BmaTargetFile}
$script:BmaTestOriginalProcessProbe = ${function:Assert-BmaInstallNotInUse}
function Assert-BmaInstallNotInUse { }

function Assert-Test {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) { throw "Assertion failed: $Message" }
}

function Assert-TestThrows {
    param([scriptblock]$Operation, [string]$Message, [string]$Contains = '')
    $failure = $null
    try { $null = & $Operation } catch { $failure = $_.Exception.Message }
    Assert-Test ($null -ne $failure) $Message
    if ($Contains) { Assert-Test ($failure.Contains($Contains)) "$Message (unexpected error: $failure)" }
}

function New-TestFixture {
    $root = Join-Path $script:BmaTestRoot ([guid]::NewGuid().ToString('N'))
    $install = Join-Path $root 'install'
    $bin = Join-Path $install 'TesterGUI\bin\Release'
    $package = Join-Path $root 'package'
    [void](New-Item -ItemType Directory -Path $bin -ErrorAction Stop)
    [void](New-Item -ItemType Directory -Path $package -ErrorAction Stop)
    $files = @()
    foreach ($name in @('RheingoldVehicleCommunication.dll', 'RheingoldProgramming.dll', 'RheingoldSessionController.dll', 'RheingoldFASTA.dll', 'Bridge.IstaManualAuth.dll', 'QRCoder.dll')) {
        $replacement = $name.StartsWith('Rheingold')
        $record = [ordered]@{ name = $name; action = $(if ($replacement) { 'replace' } else { 'add' }); sha256 = $null }
        if ($replacement) {
            [IO.File]::WriteAllBytes((Join-Path $bin $name), [Text.Encoding]::UTF8.GetBytes("original $name`r`n"))
            $record.originalSha256 = Get-BmaHash (Join-Path $bin $name)
        }
        [IO.File]::WriteAllBytes((Join-Path $package $name), [Text.Encoding]::UTF8.GetBytes("package $name`n"))
        $record.sha256 = Get-BmaHash (Join-Path $package $name)
        $files += [pscustomobject]$record
    }
    [IO.File]::WriteAllText((Join-Path $bin 'Newtonsoft.Json.dll'), 'existing dependency')
    $manifest = [pscustomobject]@{
        schemaVersion = 1
        targetVersion = '4.60.30.33676'
        files = $files
        requirements = @([pscustomobject]@{ name = 'Newtonsoft.Json.dll'; sha256 = (Get-BmaHash (Join-Path $bin 'Newtonsoft.Json.dll')) })
    }
    [IO.File]::WriteAllText((Join-Path $package 'package.json'), ($manifest | ConvertTo-Json -Depth 6))
    return [pscustomobject]@{ Root = $root; Install = $install; Bin = $bin; Package = $package; Manifest = $manifest; Backup = (Join-Path $install '_manual-auth-backup') }
}

function Get-TestSnapshot {
    param([string]$Root)
    $items = @(Get-ChildItem -LiteralPath $Root -Recurse -Force | Sort-Object FullName | ForEach-Object {
        [pscustomobject]@{ Path = $_.FullName.Substring($Root.Length); Directory = $_.PSIsContainer; Hash = $(if (-not $_.PSIsContainer) { Get-BmaHash $_.FullName } else { $null }) }
    })
    return ConvertTo-Json -InputObject $items -Depth 4 -Compress
}

function Assert-FixtureOriginal {
    param($Fixture)
    Assert-BmaTargetState $Fixture.Bin $Fixture.Manifest.files @('Original')
    Assert-BmaRequirements $Fixture.Bin $Fixture.Manifest.requirements
}

function Assert-FixtureApplied {
    param($Fixture)
    Assert-BmaTargetState $Fixture.Bin $Fixture.Manifest.files @('Applied')
    Assert-BmaRequirements $Fixture.Bin $Fixture.Manifest.requirements
}

function Set-TestCopyFailure {
    param([int]$FailAt, $Fixture)
    $script:BmaTestCopyCount = 0
    $script:BmaTestFailAt = $FailAt
    $script:BmaTestActiveFixture = $Fixture
    Set-Item -Path Function:\Copy-BmaTargetFile -Value {
        param([string]$Source, [string]$Target, [string]$Expected, [string]$Bin)
        $script:BmaTestCopyCount++
        $journal = Read-BmaState $script:BmaTestActiveFixture.Install $script:BmaTestActiveFixture.Backup
        Assert-Test ($null -ne $journal) 'journal exists before target writes'
        Assert-Test ($journal.status -in @('Applying', 'Reverting')) 'transaction is journaled before target writes'
        Assert-BmaBackup $script:BmaTestActiveFixture.Backup $journal
        if ($script:BmaTestCopyCount -eq $script:BmaTestFailAt) { throw 'Injected target-write failure' }
        & $script:BmaTestOriginalCopy $Source $Target $Expected $Bin
    }
}

$tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath.TrimEnd([IO.Path]::DirectorySeparatorChar)
$script:BmaTestRoot = Join-Path $tempRoot ('IstaManualAuth-RollbackTests-' + [guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $script:BmaTestRoot -ErrorAction Stop)
$passed = $false
$checks = 0
try {
    $fixture = New-TestFixture
    $before = Get-TestSnapshot $fixture.Root
    $result = Invoke-IstaManualAuthManagement -IstaPath $fixture.Install -PackagePath $fixture.Package
    Assert-Test ($result.Status -eq 'Ready') 'DryRun is the default action'
    Assert-Test ((Get-TestSnapshot $fixture.Root) -ceq $before) 'DryRun performs zero file or directory writes'
    Assert-Test (-not (Test-Path -LiteralPath $fixture.Backup)) 'DryRun creates no backup'
    $checks++

    $result = Invoke-IstaManualAuthManagement -Action Apply -IstaPath $fixture.Install -PackagePath $fixture.Package
    Assert-Test ($result.Status -eq 'Applied') 'Apply completes'
    Assert-FixtureApplied $fixture
    $state = Read-BmaState $fixture.Install $fixture.Backup
    Assert-BmaBackup $fixture.Backup $state
    Assert-Test ($state.files.Count -eq 6) 'journal contains all files'
    Assert-Test (@($state.files | Where-Object { $_.action -eq 'add' -and -not $_.originalExists }).Count -eq 2) 'journal records added files as previously absent'
    $afterApply = Get-TestSnapshot $fixture.Root
    $result = Invoke-IstaManualAuthManagement -Action Apply -IstaPath $fixture.Install -PackagePath $fixture.Package
    Assert-Test ($result.Status -eq 'AlreadyApplied') 'repeated Apply is idempotent'
    Assert-Test ((Get-TestSnapshot $fixture.Root) -ceq $afterApply) 'repeated Apply creates no additional backup or writes'
    $result = Invoke-IstaManualAuthManagement -Action Status -IstaPath $fixture.Install -PackagePath (Join-Path $fixture.Root 'missing-package')
    Assert-Test ($result.Status -eq 'Applied') 'Status does not require a package directory'
    $checks++

    $result = Invoke-IstaManualAuthManagement -Action Revert -IstaPath $fixture.Install -PackagePath (Join-Path $fixture.Root 'missing-package')
    Assert-Test ($result.Status -eq 'Reverted') 'Revert works without the source package'
    Assert-FixtureOriginal $fixture
    Assert-Test (Test-Path -LiteralPath (Join-Path $fixture.Backup ($state.sessionId + '\manifest.json'))) 'backup is retained after Revert'
    $result = Invoke-IstaManualAuthManagement -Action Revert -IstaPath $fixture.Install
    Assert-Test ($result.Status -eq 'AlreadyReverted') 'repeated Revert is idempotent'
    $null = Invoke-IstaManualAuthManagement -Action Apply -IstaPath $fixture.Install -PackagePath $fixture.Package
    $newState = Read-BmaState $fixture.Install $fixture.Backup
    Assert-Test ($newState.sessionId -ne $state.sessionId) 'reapply creates a separate backup session'
    Assert-Test (Test-Path -LiteralPath (Join-Path $fixture.Backup $state.sessionId)) 'reapply retains the earlier session'
    $checks++

    $driftPath = Join-Path $fixture.Bin 'RheingoldProgramming.dll'
    [IO.File]::WriteAllText($driftPath, 'later unrelated modification')
    $before = Get-TestSnapshot $fixture.Root
    Assert-TestThrows { Invoke-IstaManualAuthManagement -Action Revert -IstaPath $fixture.Install } 'Revert rejects post-install drift' 'unexpected state'
    Assert-Test ((Get-TestSnapshot $fixture.Root) -ceq $before) 'drift rejection happens before any changes'
    $result = Invoke-IstaManualAuthManagement -Action Status -IstaPath $fixture.Install
    Assert-Test ($result.Status -eq 'AppliedWithDrift') 'Status reports drift'
    [IO.File]::Copy((Join-Path $fixture.Package 'RheingoldProgramming.dll'), $driftPath, $true)
    $null = Invoke-IstaManualAuthManagement -Action Revert -IstaPath $fixture.Install
    Assert-FixtureOriginal $fixture
    $checks++

    foreach ($scenario in @('PackageHash', 'OriginalHash', 'DependencyHash', 'AddedConflict', 'InvalidVersionLabel', 'Traversal')) {
        $fixture = New-TestFixture
        switch ($scenario) {
            'PackageHash' { [IO.File]::WriteAllText((Join-Path $fixture.Package 'QRCoder.dll'), 'changed package') }
            'OriginalHash' { [IO.File]::WriteAllText((Join-Path $fixture.Bin 'RheingoldVehicleCommunication.dll'), 'unknown original') }
            'DependencyHash' { [IO.File]::WriteAllText((Join-Path $fixture.Bin 'Newtonsoft.Json.dll'), 'unknown dependency') }
            'AddedConflict' { [IO.File]::Copy((Join-Path $fixture.Package 'QRCoder.dll'), (Join-Path $fixture.Bin 'QRCoder.dll')) }
            'InvalidVersionLabel' {
                $fixture.Manifest.targetVersion = ''
                [IO.File]::WriteAllText((Join-Path $fixture.Package 'package.json'), ($fixture.Manifest | ConvertTo-Json -Depth 6))
            }
            'Traversal' {
                $fixture.Manifest.files[0].name = '..\RheingoldVehicleCommunication.dll'
                [IO.File]::WriteAllText((Join-Path $fixture.Package 'package.json'), ($fixture.Manifest | ConvertTo-Json -Depth 6))
            }
        }
        $before = Get-TestSnapshot $fixture.Root
        Assert-TestThrows { Invoke-IstaManualAuthManagement -Action Apply -IstaPath $fixture.Install -PackagePath $fixture.Package } "Apply rejects $scenario"
        Assert-Test ((Get-TestSnapshot $fixture.Root) -ceq $before) "$scenario rejection happens before backup or mutation"
    }
    $checks++

    $fixture = New-TestFixture
    Set-TestCopyFailure 5 $fixture
    try {
        Assert-TestThrows { Invoke-IstaManualAuthManagement -Action Apply -IstaPath $fixture.Install -PackagePath $fixture.Package } 'failed Apply returns an error' 'all original files were restored'
    }
    finally { Set-Item -Path Function:\Copy-BmaTargetFile -Value $script:BmaTestOriginalCopy }
    Assert-FixtureOriginal $fixture
    $state = Read-BmaState $fixture.Install $fixture.Backup
    Assert-Test ($state.status -eq 'RolledBack') 'failed Apply records successful automatic rollback'
    Assert-Test (-not (Test-Path -LiteralPath (Join-Path $fixture.Bin 'Bridge.IstaManualAuth.dll'))) 'automatic rollback removes the already-added helper'
    Assert-Test (@(Get-ChildItem -LiteralPath $fixture.Bin -Filter '.manualauth-*.tmp').Count -eq 0) 'no staging files remain after failure'
    $null = Invoke-IstaManualAuthManagement -Action Apply -IstaPath $fixture.Install -PackagePath $fixture.Package
    Assert-FixtureApplied $fixture
    $checks++

    Set-TestCopyFailure 2 $fixture
    try {
        Assert-TestThrows { Invoke-IstaManualAuthManagement -Action Revert -IstaPath $fixture.Install } 'failed Revert returns an error' 'complete prior state was restored'
    }
    finally { Set-Item -Path Function:\Copy-BmaTargetFile -Value $script:BmaTestOriginalCopy }
    Assert-FixtureApplied $fixture
    $state = Read-BmaState $fixture.Install $fixture.Backup
    Assert-Test ($state.status -eq 'Applied') 'failed Revert restores the complete applied state'
    $null = Invoke-IstaManualAuthManagement -Action Revert -IstaPath $fixture.Install
    Assert-FixtureOriginal $fixture
    $checks++

    $fixture = New-TestFixture
    $null = Invoke-IstaManualAuthManagement -Action Apply -IstaPath $fixture.Install -PackagePath $fixture.Package
    $state = Read-BmaState $fixture.Install $fixture.Backup
    [IO.File]::WriteAllText((Join-Path $fixture.Backup ($state.sessionId + '\originals\RheingoldProgramming.dll')), 'damaged backup')
    $before = Get-TestSnapshot $fixture.Root
    Assert-TestThrows { Invoke-IstaManualAuthManagement -Action Revert -IstaPath $fixture.Install } 'Revert rejects a damaged original backup' 'File hash mismatch'
    Assert-Test ((Get-TestSnapshot $fixture.Root) -ceq $before) 'all backups are checked before any restoration'
    Assert-FixtureApplied $fixture
    $checks++

    $fixture = New-TestFixture
    $null = Invoke-IstaManualAuthManagement -Action Apply -IstaPath $fixture.Install -PackagePath $fixture.Package
    $state = Read-BmaState $fixture.Install $fixture.Backup
    $state.status = 'Applying'
    Save-BmaState $fixture.Backup $state
    [IO.File]::Copy((Join-Path $fixture.Backup ($state.sessionId + '\originals\RheingoldVehicleCommunication.dll')), (Join-Path $fixture.Bin 'RheingoldVehicleCommunication.dll'), $true)
    Assert-TestThrows { Invoke-IstaManualAuthManagement -Action Apply -IstaPath $fixture.Install -PackagePath $fixture.Package } 'Apply rejects an interrupted journal' 'incomplete transaction'
    $null = Invoke-IstaManualAuthManagement -Action Revert -IstaPath $fixture.Install
    Assert-FixtureOriginal $fixture
    $checks++

    function Get-Process {
        [CmdletBinding()]
        param()
        return $script:BmaTestProcesses
    }
    try {
        $script:BmaTestProcesses = @([pscustomobject]@{ ProcessName = 'IstaServicesHost'; Id = 123; Modules = @([pscustomobject]@{ ModuleName = 'host.exe' }) })
        & $script:BmaTestOriginalProcessProbe
        $script:BmaTestProcesses[0].Modules = @([pscustomobject]@{ ModuleName = 'RheingoldProgramming.dll' })
        Assert-TestThrows { & $script:BmaTestOriginalProcessProbe } 'a service host with a target module blocks changes' 'Target module is loaded'
        $script:BmaTestProcesses[0].Modules = @([pscustomobject]@{ ModuleName = 'RheingoldSessionController.dll' })
        Assert-TestThrows { & $script:BmaTestOriginalProcessProbe } 'a service host with SessionController blocks changes' 'Target module is loaded'
        $script:BmaTestProcesses[0].Modules = @([pscustomobject]@{ ModuleName = 'RheingoldFASTA.dll' })
        Assert-TestThrows { & $script:BmaTestOriginalProcessProbe } 'a service host with RheingoldFASTA blocks changes' 'Target module is loaded'
        $script:BmaTestProcesses[0].Modules = @([pscustomobject]@{ ModuleName = 'Bridge.IstaManualAuth.dll' })
        Assert-TestThrows { & $script:BmaTestOriginalProcessProbe } 'a service host with Bridge.IstaManualAuth.dll blocks changes' 'Target module is loaded'
        $script:BmaTestProcesses[0].Modules = @([pscustomobject]@{ ModuleName = 'QRCoder.dll' })
        Assert-TestThrows { & $script:BmaTestOriginalProcessProbe } 'a service host with QRCoder.dll blocks changes' 'Target module is loaded'
        $script:BmaTestProcesses[0].Modules = @()
        Assert-TestThrows { & $script:BmaTestOriginalProcessProbe } 'an unreadable module list blocks changes' 'module list is empty'
        foreach ($name in @('ISTAGUI', 'IstaOperation', 'ISTAResizeHost')) {
            $script:BmaTestProcesses = @([pscustomobject]@{ ProcessName = $name; Id = 123 })
            Assert-TestThrows { & $script:BmaTestOriginalProcessProbe } "$name blocks changes" 'ISTA is active'
        }
    }
    finally { Remove-Item -LiteralPath Function:\Get-Process }
    $checks++

    $fixture = New-TestFixture
    $sessionHistory = @()
    for ($cycle = 1; $cycle -le 4; $cycle++) {
        $null = Invoke-IstaManualAuthManagement -Action Apply -IstaPath $fixture.Install -PackagePath $fixture.Package
        $st = Read-BmaState $fixture.Install $fixture.Backup
        $sessionHistory += $st.sessionId
        Start-Sleep -Milliseconds 20
        $null = Invoke-IstaManualAuthManagement -Action Revert -IstaPath $fixture.Install
    }
    $null = Invoke-IstaManualAuthManagement -Action Apply -IstaPath $fixture.Install -PackagePath $fixture.Package
    $activeState = Read-BmaState $fixture.Install $fixture.Backup
    $remainingSessionDirs = @(Get-ChildItem -LiteralPath $fixture.Backup -Directory -Force | Where-Object { $_.Name -cmatch '^[a-f0-9]{32}$' })
    Assert-Test ($remainingSessionDirs.Count -eq 3) 'historical session pruning retains active session plus 2 most recent completed sessions'
    Assert-Test (Test-Path -LiteralPath (Join-Path $fixture.Backup $activeState.sessionId)) 'active session directory is retained'
    Assert-Test (Test-Path -LiteralPath (Join-Path $fixture.Backup $sessionHistory[3])) 'most recent reverted session is retained'
    Assert-Test (Test-Path -LiteralPath (Join-Path $fixture.Backup $sessionHistory[2])) 'second most recent reverted session is retained'
    Assert-Test (-not (Test-Path -LiteralPath (Join-Path $fixture.Backup $sessionHistory[0]))) 'oldest reverted session is pruned'
    $checks++

    $fakeDesktop = Join-Path $fixture.Root 'desktop'
    [void](New-Item -ItemType Directory -Path $fakeDesktop -ErrorAction Stop)
    $wbSuffix = ([string][char]0x79BB) + [char]0x7EBF + [char]0x5DE5 + [char]0x4F5C + [char]0x53F0
    $oldSuffix = ([string][char]0x5B89) + [char]0x5168 + [char]0x8BA4 + [char]0x8BC1 + [char]0x8865 + [char]0x4E01
    $fakeWbExe = Join-Path $fixture.Install ('ISTA' + $wbSuffix + '.exe')
    $fakeOldExe = Join-Path $fixture.Install ('SFA' + $oldSuffix + '.exe')
    $fakeLnk = Join-Path $fakeDesktop ('ISTA ' + $wbSuffix + '.lnk')
    [IO.File]::WriteAllText($fakeWbExe, 'deployed-workbench')
    [IO.File]::WriteAllText($fakeOldExe, 'stale-old-exe')
    [IO.File]::WriteAllText($fakeLnk, 'owned-shortcut')
    $deployObj = [ordered]@{
        schemaVersion = 1
        istaRoot = $fixture.Install
        deployedBinaryPath = $fakeWbExe
        deployedBinaryOwned = $true
        shortcutPath = $fakeLnk
        shortcutOwned = $true
        updatedUtc = [DateTime]::UtcNow.ToString('o')
    }
    $deployManifestPath = Join-Path $fixture.Backup 'workbench-deploy.json'
    [IO.File]::WriteAllText($deployManifestPath, ($deployObj | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding($false)))
    $null = Invoke-IstaManualAuthManagement -Action Revert -IstaPath $fixture.Install -PreserveWorkbenchDeploy
    Assert-Test ((Test-Path -LiteralPath $fakeWbExe) -and (Test-Path -LiteralPath $fakeLnk) -and (Test-Path -LiteralPath $deployManifestPath)) 'Revert with -PreserveWorkbenchDeploy retains owned workbench artifacts during upgrade'
    $null = Invoke-IstaManualAuthManagement -Action Apply -IstaPath $fixture.Install -PackagePath $fixture.Package
    $null = Invoke-IstaManualAuthManagement -Action Revert -IstaPath $fixture.Install
    Assert-Test ((-not (Test-Path -LiteralPath $fakeWbExe)) -and (-not (Test-Path -LiteralPath $fakeOldExe)) -and (-not (Test-Path -LiteralPath $fakeLnk)) -and (-not (Test-Path -LiteralPath $deployManifestPath))) 'CLI Revert cleans owned workbench binary, stale binary, shortcut, and deploy manifest'
    $retargetedLnk = Join-Path $fakeDesktop ('ISTA ' + $wbSuffix + '.lnk')
    $wshObj = New-Object -ComObject WScript.Shell
    try {
        $scObj = $wshObj.CreateShortcut($retargetedLnk)
        $scObj.TargetPath = Join-Path ([Environment]::SystemDirectory) 'cmd.exe'
        $scObj.Save()
    } finally {
        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($wshObj)
    }
    $deployObj2 = [ordered]@{
        schemaVersion = 1
        istaRoot = $fixture.Install
        deployedBinaryPath = ''
        deployedBinaryOwned = $false
        shortcutPath = $retargetedLnk
        shortcutOwned = $true
        updatedUtc = [DateTime]::UtcNow.ToString('o')
    }
    [IO.File]::WriteAllText($deployManifestPath, ($deployObj2 | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding($false)))
    $null = Invoke-IstaManualAuthManagement -Action Revert -IstaPath $fixture.Install
    Assert-Test ((Test-Path -LiteralPath $retargetedLnk) -and (-not (Test-Path -LiteralPath $deployManifestPath))) 'CLI Revert preserves user-retargeted shortcut while cleaning deploy manifest'
    $checks++

    $upgFixture = New-TestFixture
    [IO.File]::WriteAllText((Join-Path $upgFixture.Bin 'ISTAGUI.exe'), 'synthetic istagui v1')
    $upgFixture.Manifest.requirements = @([pscustomobject]@{ name = 'ISTAGUI.exe'; sha256 = (Get-BmaHash (Join-Path $upgFixture.Bin 'ISTAGUI.exe')) })
    $upgFixture.Manifest | Add-Member -NotePropertyName patchId -NotePropertyValue ('1' * 64) -Force
    [IO.File]::WriteAllText((Join-Path $upgFixture.Package 'package.json'), ($upgFixture.Manifest | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))
    $null = Invoke-IstaManualAuthManagement -Action Apply -IstaPath $upgFixture.Install -PackagePath $upgFixture.Package
    Assert-FixtureApplied $upgFixture
    $v2Workspace = Join-Path $upgFixture.Root 'workspace-v2'
    [void](New-Item -ItemType Directory -Path $v2Workspace -ErrorAction Stop)
    [IO.File]::WriteAllBytes((Join-Path $v2Workspace 'Bridge.IstaManualAuth.dll'), [Text.Encoding]::UTF8.GetBytes("v2 Bridge.IstaManualAuth.dll`n"))
    [IO.File]::WriteAllBytes((Join-Path $v2Workspace 'QRCoder.dll'), [Text.Encoding]::UTF8.GetBytes("v2 QRCoder.dll`n"))
    $mockToolSrc = Join-Path $upgFixture.Root 'MockPatchTool.cs'
    $mockToolCode = 'using System; using System.IO; using System.Text; internal static class MockPatchTool { private static int Main(string[] a) { string outDir = a[1]; string report = a[3]; string ws = Path.GetDirectoryName(a[2]); foreach (string n in new[] { "RheingoldVehicleCommunication.dll", "RheingoldProgramming.dll", "RheingoldSessionController.dll", "RheingoldFASTA.dll" }) { File.WriteAllBytes(Path.Combine(outDir, n), Encoding.UTF8.GetBytes("v2 " + n + "\n")); } File.Copy(Path.Combine(ws, "Bridge.IstaManualAuth.dll"), Path.Combine(outDir, "Bridge.IstaManualAuth.dll"), true); File.Copy(Path.Combine(ws, "QRCoder.dll"), Path.Combine(outDir, "QRCoder.dll"), true); File.WriteAllText(report, "{\"patchedAssemblies\":[\"RheingoldVehicleCommunication.dll\",\"RheingoldProgramming.dll\",\"RheingoldSessionController.dll\",\"RheingoldFASTA.dll\"],\"modules\":[]}", new UTF8Encoding(false)); return 0; } }'
    [IO.File]::WriteAllText($mockToolSrc, $mockToolCode, (New-Object Text.UTF8Encoding($false)))
    $cscPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $cscPath /nologo /target:exe ('/out:' + (Join-Path $v2Workspace 'NativePatchTool.exe')) $mockToolSrc
    Assert-Test ($LASTEXITCODE -eq 0) 'compiled synthetic NativePatchTool for upgrade rollback test'
    $v2ProgBytes = [Text.Encoding]::UTF8.GetBytes("v2 RheingoldProgramming.dll`n")
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $v2ProgHash = [BitConverter]::ToString($sha.ComputeHash($v2ProgBytes)).Replace('-', '').ToLowerInvariant() } finally { $sha.Dispose() }
    $runnerPath = Join-Path (Split-Path $PSScriptRoot -Parent) 'installer\src\Runner.ps1'
    $runnerBlock = [ScriptBlock]::Create([IO.File]::ReadAllText($runnerPath, [Text.Encoding]::UTF8))
    $prevPatchEnv = $env:SFA_PATCH_ID
    $env:SFA_PATCH_ID = ('2' * 64)
    Set-Item -Path Function:\Copy-BmaTargetFile -Value {
        param([string]$Source, [string]$Target, [string]$Expected, [string]$Bin)
        if ($Target -like '*RheingoldProgramming.dll' -and $Expected -eq $v2ProgHash) {
            throw 'Injected v2 upgrade write failure'
        }
        & $script:BmaTestOriginalCopy $Source $Target $Expected $Bin
    }
    try {
        $runnerJson = & $runnerBlock -Root $upgFixture.Install -PackagePath $v2Workspace -Action 'Apply'
        $runnerObj = $runnerJson | ConvertFrom-Json
        Assert-Test (-not $runnerObj.ok) "failed upgrade returns ok=false ($runnerJson)"
        Assert-Test ($runnerObj.status -eq 'Applied' -and $runnerObj.canRestore) "failed upgrade automatically restores previous Applied v1 patch ($runnerJson)"
        Assert-Test ($runnerObj.messageKey -eq 'ErrUpgradeRestored') "failed upgrade maps to ErrUpgradeRestored ($runnerJson)"
        Assert-FixtureApplied $upgFixture
    }
    finally {
        $env:SFA_PATCH_ID = $prevPatchEnv
        Set-Item -Path Function:\Copy-BmaTargetFile -Value $script:BmaTestOriginalCopy
    }
    $checks++

    $legacyUpgRoot = Join-Path $script:BmaTestRoot ([guid]::NewGuid().ToString('N'))
    $legacyInstall = Join-Path $legacyUpgRoot 'install'
    $legacyBin = Join-Path $legacyInstall 'TesterGUI\bin\Release'
    $legacyPkg = Join-Path $legacyUpgRoot 'package-v220'
    [void](New-Item -ItemType Directory -Path $legacyBin -ErrorAction Stop)
    [void](New-Item -ItemType Directory -Path $legacyPkg -ErrorAction Stop)
    $legacyFiles = @()
    foreach ($name in @('RheingoldVehicleCommunication.dll', 'RheingoldProgramming.dll', 'RheingoldSessionController.dll', 'Bridge.IstaManualAuth.dll', 'QRCoder.dll')) {
        $replacement = $name.StartsWith('Rheingold')
        $rec = [ordered]@{ name = $name; action = $(if ($replacement) { 'replace' } else { 'add' }); sha256 = $null }
        if ($replacement) {
            [IO.File]::WriteAllBytes((Join-Path $legacyBin $name), [Text.Encoding]::UTF8.GetBytes("original $name`r`n"))
            $rec.originalSha256 = Get-BmaHash (Join-Path $legacyBin $name)
        }
        [IO.File]::WriteAllBytes((Join-Path $legacyPkg $name), [Text.Encoding]::UTF8.GetBytes("v220 $name`n"))
        $rec.sha256 = Get-BmaHash (Join-Path $legacyPkg $name)
        $legacyFiles += [pscustomobject]$rec
    }
    $origFastaBytes = [Text.Encoding]::UTF8.GetBytes("original RheingoldFASTA.dll`r`n")
    [IO.File]::WriteAllBytes((Join-Path $legacyBin 'RheingoldFASTA.dll'), $origFastaBytes)
    $origFastaHash = Get-BmaHash (Join-Path $legacyBin 'RheingoldFASTA.dll')
    [IO.File]::WriteAllText((Join-Path $legacyBin 'ISTAGUI.exe'), 'synthetic istagui v220')
    $legacyManifest = [pscustomobject]@{
        schemaVersion = 1
        targetVersion = '4.60.30.33676'
        patchId = ('3' * 64)
        files = $legacyFiles
        requirements = @([pscustomobject]@{ name = 'ISTAGUI.exe'; sha256 = (Get-BmaHash (Join-Path $legacyBin 'ISTAGUI.exe')) })
    }
    [IO.File]::WriteAllText((Join-Path $legacyPkg 'package.json'), ($legacyManifest | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))
    $null = Invoke-IstaManualAuthManagement -Action Apply -IstaPath $legacyInstall -PackagePath $legacyPkg
    $prevPatchEnv2 = $env:SFA_PATCH_ID
    $env:SFA_PATCH_ID = ('4' * 64)
    try {
        $inspectObj = (& $runnerBlock -Root $legacyInstall -PackagePath $v2Workspace -Action 'Inspect') | ConvertFrom-Json
        Assert-Test ($inspectObj.ok -and $inspectObj.status -eq 'UpgradeReady') "5-file v2.2.0.0 backup without RheingoldFASTA.dll inspects as UpgradeReady"
        $applyObj = (& $runnerBlock -Root $legacyInstall -PackagePath $v2Workspace -Action 'Apply') | ConvertFrom-Json
        Assert-Test ($applyObj.ok -and $applyObj.status -eq 'Applied') "5-file v2.2.0.0 upgrades cleanly to 6-file v2.2.1.0 with RheingoldFASTA.dll"
        $newState = Read-BmaState $legacyInstall (Join-Path $legacyInstall '_manual-auth-backup')
        Assert-Test ($newState.files.Count -eq 6) 'upgraded journal tracks all 6 files including RheingoldFASTA.dll'
        $revertObj = (& $runnerBlock -Root $legacyInstall -PackagePath $v2Workspace -Action 'Revert') | ConvertFrom-Json
        Assert-Test ($revertObj.ok -and $revertObj.status -eq 'Reverted') 'upgraded 6-file v2.2.1.0 reverts cleanly'
        Assert-Test ((Get-BmaHash (Join-Path $legacyBin 'RheingoldFASTA.dll')) -ceq $origFastaHash) 'RheingoldFASTA.dll restored byte-for-byte to original after upgrade revert'
    }
    finally {
        $env:SFA_PATCH_ID = $prevPatchEnv2
    }
    $checks++
    $passed = $true
    Write-Output "PASS: $checks rollback test groups (all fixtures used dummy files under $script:BmaTestRoot)."
}
finally {
    Set-Item -Path Function:\Copy-BmaTargetFile -Value $script:BmaTestOriginalCopy
    Set-Item -Path Function:\Assert-BmaInstallNotInUse -Value $script:BmaTestOriginalProcessProbe
    if ($passed) {
        $resolvedTestRoot = (Resolve-Path -LiteralPath $script:BmaTestRoot).ProviderPath
        $expectedPrefix = $tempRoot + [IO.Path]::DirectorySeparatorChar + 'IstaManualAuth-RollbackTests-'
        if (-not $resolvedTestRoot.StartsWith($expectedPrefix, [StringComparison]::OrdinalIgnoreCase) -or
            (Split-Path $resolvedTestRoot -Leaf) -cnotmatch '^IstaManualAuth-RollbackTests-[a-f0-9]{32}$') {
            throw 'Refusing cleanup outside the generated test fixture directory.'
        }
        Remove-Item -LiteralPath $resolvedTestRoot -Recurse -ErrorAction Stop
    }
    else { Write-Warning "Failed fixture retained for inspection: $script:BmaTestRoot" }
}
