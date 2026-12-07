param(
    [Parameter(Mandatory=$true)][string]$Root,
    [Parameter(Mandatory=$true)][string]$PackagePath,
    [ValidateSet('Inspect','Apply','Revert')][string]$Action
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest

function Get-SfaErrorInfo([string]$Message) {
    if ($Message -match '^Upgrade failed; previous patch version was restored') { return @{ key='ErrUpgradeRestored'; text='更新失败，已恢复原补丁版本。' } }
    if ($Message -match 'ISTA is active:|Target module is loaded:|Cannot modify files while') { return @{ key='ErrIstaRunning'; text='请关闭 ISTA 后重试。' } }
    if ($Message -match 'different package is installed|Invalid or unsupported installation journal|at least one approved native assembly|five approved files') { return @{ key='ErrOtherPatch'; text='检测到其他补丁或备份记录，请先使用原补丁恢复原版。' } }
    if ($Message -match 'Installation backup permissions are not trusted') { return @{ key='ErrBackupAcl'; text='备份目录权限异常，已停止操作。' } }
    if ($Message -match 'Missing manifest property|Unsupported package schema|Invalid version label') { return @{ key='ErrBackupCorrupt'; text='备份记录不完整，已停止操作。' } }
    if ($Message -match 'incomplete transaction') { return @{ key='ErrIncompleteTx'; text='安装未完成，请先恢复原版。' } }
    if ($Message -match 'Apply and recovery failed|Revert and recovery failed') { return @{ key='ErrRecoveryFailed'; text='恢复未完成。请保留 _manual-auth-backup 文件夹，停止使用 ISTA。' } }
    if ($Message -match 'Apply failed; all original files were restored') { return @{ key='ErrApplyRestored'; text='安装失败，原文件已恢复。' } }
    if ($Message -match 'Revert failed; the complete prior state was restored') { return @{ key='ErrRevertRestored'; text='恢复失败，文件已还原至操作前状态。' } }
    if ($Message -match 'hash mismatch|unexpected state|Replacement equals|Duplicate dependency') { return @{ key='ErrFileMismatch'; text='文件版本或内容不匹配，已停止操作。' } }
    if ($Message -match 'reparse point|Reparse points|escapes its explicit root') { return @{ key='ErrReparse'; text='安装路径包含不受支持的链接，请使用 ISTA 的实际目录。' } }
    if ($Message -match 'UnauthorizedAccess|Access.*denied|拒绝访问|アクセス.*拒否') { return @{ key='ErrAccessDenied'; text='无法写入 ISTA 目录，请检查目录权限。' } }
    if ($Message -match 'Release directory is missing') { return @{ key='ErrNotIstaDir'; text='请选择包含 TesterGUI 文件夹的 ISTA 根目录。' } }
    if ($Message -match 'Cannot identify required SFA integration points') { return @{ key='ErrUnsupportedStructure'; text='无法识别此版本的认证接入点，文件未修改。' } }
    return @{ key='ErrGeneric'; text='操作未完成。' }
}

function New-SfaPackage([string]$Workspace,[string]$InstallRoot,[ref]$OutModules,[ref]$OutVersion,[string]$OriginalsOverride='') {
    $bin=Join-BmaPath $InstallRoot 'TesterGUI\bin\Release'
    $leases=New-Object 'Collections.Generic.List[IO.FileStream]'
    try {
        $leases.Add([IO.File]::Open((Join-Path $bin 'ISTAGUI.exe'),[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read))
        $origDir=if ([string]::IsNullOrWhiteSpace($OriginalsOverride)) { $bin } else { $OriginalsOverride }
        foreach($opt in @('RheingoldVehicleCommunication.dll','RheingoldProgramming.dll','RheingoldSessionController.dll','RheingoldFASTA.dll')) {
            $optPath=Join-Path $origDir $opt
            if(-not (Test-Path -LiteralPath $optPath)) { $optPath=Join-Path $bin $opt }
            if(Test-Path -LiteralPath $optPath) {
                $leases.Add([IO.File]::Open($optPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read))
            }
        }
        return New-SfaPackageContent $Workspace $InstallRoot $OutModules $OutVersion $OriginalsOverride
    } finally {foreach($lease in $leases) {$lease.Dispose()}}
}

function New-SfaPackageContent([string]$Workspace,[string]$InstallRoot,[ref]$OutModules,[ref]$OutVersion,[string]$OriginalsOverride='') {
    $bin=Join-BmaPath $InstallRoot 'TesterGUI\bin\Release'
    if ([string]::IsNullOrWhiteSpace($OriginalsOverride)) {
        foreach($name in @('Bridge.IstaManualAuth.dll','QRCoder.dll')) {
            if(Test-Path -LiteralPath (Join-Path $bin $name)) {throw 'A different package is installed. Revert it before applying this package.'}
        }
    }
    $legacyDirs=@(Get-ChildItem -LiteralPath $bin -Directory -Force -Filter '.Bridge-SfaSettings-*' -ErrorAction SilentlyContinue)
    if($legacyDirs.Count -gt 0) {throw 'A different package is installed. Revert it before applying this package.'}
    Assert-BmaInstallNotInUse
    $generated=Join-BmaPath $Workspace 'generated'
    [void][IO.Directory]::CreateDirectory($generated)
    $reportPath=Join-Path $Workspace 'patch-report.json'
    $output=@()
    try {
        $ErrorActionPreference='Continue'
        if ([string]::IsNullOrWhiteSpace($OriginalsOverride)) {
            $output=@(& (Join-BmaPath $Workspace 'NativePatchTool.exe') $bin $generated (Join-Path $Workspace 'Bridge.IstaManualAuth.dll') $reportPath 2>&1)
        } else {
            $output=@(& (Join-BmaPath $Workspace 'NativePatchTool.exe') $bin $generated (Join-Path $Workspace 'Bridge.IstaManualAuth.dll') $reportPath $OriginalsOverride 2>&1)
        }
        $nativeExit=$LASTEXITCODE
    } finally {$ErrorActionPreference='Stop'}
    if(Test-Path -LiteralPath $reportPath) {
        try {
            $rep=[IO.File]::ReadAllText($reportPath,[Text.Encoding]::UTF8) | ConvertFrom-Json
            if($null -ne $rep.modules) { $OutModules.Value=@($rep.modules) }
        } catch { }
    }
    if($nativeExit -ne 0) {throw ('Cannot identify required SFA integration points. '+($output -join [Environment]::NewLine))}
    $repObj=[IO.File]::ReadAllText($reportPath,[Text.Encoding]::UTF8) | ConvertFrom-Json
    $patched=@($repObj.patchedAssemblies)
    $origBase=if ([string]::IsNullOrWhiteSpace($OriginalsOverride)) { $bin } else { $OriginalsOverride }
    $files=@()
    foreach($name in ($patched + @('Bridge.IstaManualAuth.dll','QRCoder.dll'))) {
        $file=[ordered]@{name=$name;action='add';sha256=(Get-BmaHash (Join-Path $generated $name))}
        if($name.StartsWith('Rheingold')) {
            $origFile=Join-Path $origBase $name
            if(-not (Test-Path -LiteralPath $origFile)) { $origFile=Join-Path $bin $name }
            $file.action='replace'
            $file.originalSha256=Get-BmaHash $origFile
        }
        $files+=$file
    }
    $requirements=@([ordered]@{name='ISTAGUI.exe';sha256=(Get-BmaHash (Join-Path $bin 'ISTAGUI.exe'))})
    $version=[Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $bin 'ISTAGUI.exe')).FileVersion
    if([string]::IsNullOrWhiteSpace($version)) {$version='Unknown'}
    $OutVersion.Value=$version
    $manifest=[ordered]@{schemaVersion=1;targetVersion=$version;patchId=$env:SFA_PATCH_ID;files=$files;requirements=$requirements;modules=@($repObj.modules)}
    [IO.File]::WriteAllText((Join-Path $generated 'package.json'),($manifest | ConvertTo-Json -Depth 7),(New-Object Text.UTF8Encoding($false)))
    return $generated
}

$state=$null
$modules=@()
$answer=[ordered]@{ok=$false;status='';canInstall=$false;canRestore=$false;message='';messageKey='';error='';istaVersion='';modules=@()}
try {
    $binPath=Join-BmaPath (Resolve-BmaRoot $Root) 'TesterGUI\bin\Release'
    $guiPath=Join-BmaPath $binPath 'ISTAGUI.exe'
    if(Test-Path -LiteralPath $guiPath) {
        $ver=[Diagnostics.FileVersionInfo]::GetVersionInfo($guiPath).FileVersion
        if(-not [string]::IsNullOrWhiteSpace($ver)) { $answer.istaVersion=$ver }
    }
    $state=Invoke-IstaManualAuthManagement -Action Status -IstaPath $Root -PackagePath $PackagePath
    $answer.status=$state.Status
    $answer.canRestore=$state.Status -notin @('NotInstalled','Reverted','RolledBack')
    if ($Action -eq 'Inspect' -and $state.Status -notin @('NotInstalled','Reverted','RolledBack','Applied')) {
        $answer.messageKey=if ($state.Status -like '*WithDrift') { 'StatusDrift' } else { 'StatusIncomplete' }
        $answer.message=if ($state.Status -like '*WithDrift') { '文件已被改动，已停止操作。' } else { '安装未完成，请恢复原版后重试。' }
    }
    else {
        $verOut=$answer.istaVersion
        $upgradeDone=$false
        $priorUpgradePayloadPath=$null
        if($Action -ne 'Revert') {
            if($state.Status -eq 'Applied') {
                $backupRoot=Join-BmaPath $Root '_manual-auth-backup'
                $journal=Read-BmaState $Root $backupRoot
                $cachedPayloadPath=Join-BmaPath $backupRoot ($journal.sessionId+'\payload')
                $cached=Read-BmaPackage $cachedPayloadPath
                $cachedPatchId=if ($null -ne $cached.Manifest.PSObject.Properties['patchId']) { [string]$cached.Manifest.patchId } else { '' }
                if($cachedPatchId -ceq $env:SFA_PATCH_ID) {
                    $PackagePath=$cachedPayloadPath
                    if($null -ne $cached.Manifest.PSObject.Properties['modules']) { $modules=@($cached.Manifest.modules) }
                } else {
                    Assert-BmaBackup $backupRoot $journal
                    Assert-BmaTargetState $binPath $journal.files @('Applied')
                    $originalsDir=Join-BmaPath $backupRoot ($journal.sessionId+'\originals')
                    $generatedPkg=New-SfaPackage $PackagePath $Root ([ref]$modules) ([ref]$verOut) $originalsDir
                    if($Action -eq 'Inspect') {
                        $answer.istaVersion=$verOut
                        $answer.modules=@($modules)
                        $answer.status='UpgradeReady'
                        $answer.ok=$true
                        $answer.canInstall=$true
                        $answer.canRestore=$true
                        $answer.messageKey='StatusUpgradeReady'
                        $answer.message='检测到新版补丁，可直接更新。'
                        $upgradeDone=$true
                    } else {
                        $null=Invoke-IstaManualAuthManagement -Action Revert -IstaPath $Root -PackagePath $PackagePath -PreserveWorkbenchDeploy
                        $priorUpgradePayloadPath=$cachedPayloadPath
                        $PackagePath=$generatedPkg
                    }
                }
            }
            else {$PackagePath=New-SfaPackage $PackagePath $Root ([ref]$modules) ([ref]$verOut)}
        }
        if (-not $upgradeDone) {
            $answer.istaVersion=$verOut
            $answer.modules=@($modules)
            $nativeAction=if ($Action -eq 'Inspect') {'DryRun'} else {$Action}
            try {
                $result=Invoke-IstaManualAuthManagement -Action $nativeAction -IstaPath $Root -PackagePath $PackagePath
            } catch {
                $upgradeErr=$_.Exception.Message
                if ($null -ne $priorUpgradePayloadPath -and $nativeAction -eq 'Apply') {
                    try {
                        $restoredPrev=Invoke-IstaManualAuthManagement -Action Apply -IstaPath $Root -PackagePath $priorUpgradePayloadPath
                        if ($restoredPrev.Status -in @('Applied','AlreadyApplied')) {
                            throw ('Upgrade failed; previous patch version was restored. '+$upgradeErr)
                        }
                    } catch {
                        if ($_.Exception.Message -like 'Upgrade failed; previous patch version was restored.*') { throw }
                        throw ('Apply and recovery failed. Upgrade error: '+$upgradeErr+'; restore previous patch error: '+$_.Exception.Message)
                    }
                }
                throw
            }
            $answer.status=$result.Status
            $answer.ok=$true
            switch ($result.Status) {
                'Ready' {$answer.canInstall=$true;$answer.messageKey='StatusReady';$answer.message='检查通过，可以安装。'}
                'Applied' {$answer.canRestore=$true;$answer.messageKey='StatusApplied';$answer.message='补丁安装完成。'}
                'AlreadyApplied' {$answer.canRestore=$true;$answer.messageKey='StatusAlreadyApplied';$answer.message='补丁已安装。'}
                'Reverted' {$answer.canInstall=$true;$answer.canRestore=$false;$answer.messageKey='StatusReverted';$answer.message='原版已恢复。'}
                'AlreadyReverted' {$answer.canInstall=$true;$answer.canRestore=$false;$answer.messageKey='StatusReverted';$answer.message='原版已恢复。'}
                'NotInstalled' {$answer.canRestore=$false;$answer.messageKey='StatusNotInstalled';$answer.message='未安装此补丁。'}
                default {throw ('Unexpected management result: '+$result.Status)}
            }
        }
    }
}
catch {
    $answer.ok=$false;$answer.canInstall=$false
    $answer.error=$_.Exception.Message
    if ($modules.Count -gt 0) { $answer.modules=@($modules) }
    $info=Get-SfaErrorInfo $answer.error
    $answer.messageKey=$info.key
    $answer.message=$info.text
    try {
        $state=Invoke-IstaManualAuthManagement -Action Status -IstaPath $Root -PackagePath $PackagePath
        $answer.status=$state.Status
        $answer.canRestore=$state.Status -notin @('NotInstalled','Reverted','RolledBack')
    } catch {$answer.canRestore=$false}
}
$answer | ConvertTo-Json -Depth 7 -Compress
