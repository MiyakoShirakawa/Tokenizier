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
    foreach ($name in @('RheingoldVehicleCommunication.dll', 'RheingoldProgramming.dll', 'RheingoldSessionController.dll', 'Bridge.IstaManualAuth.dll', 'QRCoder.dll')) {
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
    Assert-Test ($state.files.Count -eq 5) 'journal contains all files'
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
        $script:BmaTestProcesses[0].Modules = @()
        Assert-TestThrows { & $script:BmaTestOriginalProcessProbe } 'an unreadable module list blocks changes' 'module list is empty'
        foreach ($name in @('ISTAGUI', 'IstaOperation', 'ISTAResizeHost')) {
            $script:BmaTestProcesses = @([pscustomobject]@{ ProcessName = $name; Id = 123 })
            Assert-TestThrows { & $script:BmaTestOriginalProcessProbe } "$name blocks changes" 'ISTA is active'
        }
    }
    finally { Remove-Item -LiteralPath Function:\Get-Process }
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
