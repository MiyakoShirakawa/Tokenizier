param(
    [Parameter(Mandatory=$true)][string]$Root,
    [Parameter(Mandatory=$true)][string]$PackagePath,
    [ValidateSet('Inspect','Apply','Revert')][string]$Action
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest

function Get-SfaErrorMessage([string]$Message) {
    if ($Message -match 'ISTA is active:|Target module is loaded:|Cannot modify files while') { return '请关闭 ISTA 后重试。' }
    if ($Message -match 'different package is installed|Invalid or unsupported installation journal|exactly the five approved files') { return '检测到其他补丁或备份记录，请先使用原补丁恢复原版。' }
    if ($Message -match 'Installation backup permissions are not trusted') { return '备份目录权限异常，已停止操作。' }
    if ($Message -match 'Missing manifest property|Unsupported package schema|Invalid version label') { return '备份记录不完整，已停止操作。' }
    if ($Message -match 'incomplete transaction') { return '安装未完成，请先恢复原版。' }
    if ($Message -match 'Apply and recovery failed|Revert and recovery failed') { return '恢复未完成。请保留 _manual-auth-backup 文件夹，停止使用 ISTA。' }
    if ($Message -match 'Apply failed; all original files were restored') { return '安装失败，原文件已恢复。' }
    if ($Message -match 'Revert failed; the complete prior state was restored') { return '恢复失败，文件已还原至操作前状态。' }
    if ($Message -match 'hash mismatch|unexpected state|Replacement equals|Duplicate dependency') { return '文件版本或内容不匹配，已停止操作。' }
    if ($Message -match 'reparse point|Reparse points|escapes its explicit root') { return '安装路径包含不受支持的链接，请使用 ISTA 的实际目录。' }
    if ($Message -match 'UnauthorizedAccess|Access.*denied|拒绝访问|アクセス.*拒否') { return '无法写入 ISTA 目录，请检查目录权限。' }
    if ($Message -match 'Release directory is missing') { return '请将程序放入 ISTA 根目录后重新运行。' }
    if ($Message -match 'Cannot identify required SFA integration points') { return '无法识别此安装的认证接入点，文件未修改。' }
    return '操作未完成。' + $Message
}

function New-SfaPackage([string]$Workspace,[string]$InstallRoot) {
    $bin=Join-BmaPath $InstallRoot 'TesterGUI\bin\Release'
    $leases=New-Object 'Collections.Generic.List[IO.FileStream]'
    try {
        foreach($name in @('RheingoldVehicleCommunication.dll','RheingoldProgramming.dll','RheingoldSessionController.dll','ISTAGUI.exe','RheingoldCoreFramework.dll','RheingoldCoreContracts.dll','BMW.ISPI.TRIC.ISTA.Contracts.dll','RheingoldInfoProvider.dll','RheingoldPresentationFramework.dll','BouncyCastle.Cryptography.dll','Newtonsoft.Json.dll','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','WebView2Loader.dll')) {
            $leases.Add([IO.File]::Open((Join-BmaPath $bin $name),[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read))
        }
        return New-SfaPackageContent $Workspace $InstallRoot
    } finally {foreach($lease in $leases) {$lease.Dispose()}}
}

function New-SfaPackageContent([string]$Workspace,[string]$InstallRoot) {
    $bin=Join-BmaPath $InstallRoot 'TesterGUI\bin\Release'
    foreach($name in @('Bridge.IstaManualAuth.dll','QRCoder.dll')) {
        if(Test-Path -LiteralPath (Join-BmaPath $bin $name)) {throw 'A different package is installed. Revert it before applying this package.'}
    }
    Assert-BmaInstallNotInUse
    $generated=Join-BmaPath $Workspace 'generated'
    [void][IO.Directory]::CreateDirectory($generated)
    $output=@()
    try {
        $ErrorActionPreference='Continue'
        $output=@(& (Join-BmaPath $Workspace 'NativePatchTool.exe') $bin $generated (Join-BmaPath $Workspace 'Bridge.IstaManualAuth.dll') 2>&1)
        $nativeExit=$LASTEXITCODE
    } finally {$ErrorActionPreference='Stop'}
    if($nativeExit -ne 0) {throw ('Cannot identify required SFA integration points. '+($output -join [Environment]::NewLine))}
    $files=@()
    foreach($name in @('RheingoldVehicleCommunication.dll','RheingoldProgramming.dll','RheingoldSessionController.dll','Bridge.IstaManualAuth.dll','QRCoder.dll')) {
        $file=[ordered]@{name=$name;action='add';sha256=(Get-BmaHash (Join-BmaPath $generated $name))}
        if($name.StartsWith('Rheingold')) {$file.action='replace';$file.originalSha256=Get-BmaHash (Join-BmaPath $bin $name)}
        $files+=$file
    }
    $requirements=@()
    foreach($name in @('ISTAGUI.exe','RheingoldCoreFramework.dll','RheingoldCoreContracts.dll','BMW.ISPI.TRIC.ISTA.Contracts.dll','RheingoldInfoProvider.dll','RheingoldPresentationFramework.dll','BouncyCastle.Cryptography.dll','Newtonsoft.Json.dll','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','WebView2Loader.dll')) {
        $hash=Get-BmaHash (Join-BmaPath $bin $name)
        if($null -eq $hash) {throw ('Cannot identify required SFA integration points. Missing dependency: '+$name)}
        $requirements+=[ordered]@{name=$name;sha256=$hash}
    }
    $version=[Diagnostics.FileVersionInfo]::GetVersionInfo((Join-BmaPath $bin 'ISTAGUI.exe')).FileVersion
    if([string]::IsNullOrWhiteSpace($version)) {$version='未提供版本'}
    $manifest=[ordered]@{schemaVersion=1;targetVersion=$version;patchId=$env:SFA_PATCH_ID;files=$files;requirements=$requirements}
    [IO.File]::WriteAllText((Join-BmaPath $generated 'package.json'),($manifest | ConvertTo-Json -Depth 7),(New-Object Text.UTF8Encoding($false)))
    return $generated
}

$state=$null
$answer=[ordered]@{ok=$false;status='';canInstall=$false;canRestore=$false;message='';error=''}
try {
    $state=Invoke-IstaManualAuthManagement -Action Status -IstaPath $Root -PackagePath $PackagePath
    $answer.status=$state.Status
    $answer.canRestore=$state.Status -notin @('NotInstalled','Reverted','RolledBack')
    if ($Action -eq 'Inspect' -and $state.Status -notin @('NotInstalled','Reverted','RolledBack','Applied')) {
        $answer.message=if ($state.Status -like '*WithDrift') { '文件已被改动，已停止操作。' } else { '安装未完成，请恢复原版后重试。' }
    }
    else {
        if($Action -ne 'Revert') {
            if($state.Status -eq 'Applied') {
                $backupRoot=Join-BmaPath $Root '_manual-auth-backup'
                $journal=Read-BmaState $Root $backupRoot
                $PackagePath=Join-BmaPath $backupRoot ($journal.sessionId+'\payload')
                $cached=Read-BmaPackage $PackagePath
                if((Get-BmaProperty $cached.Manifest 'patchId') -cne $env:SFA_PATCH_ID) {throw 'A different package is installed. Revert it before applying this package.'}
            }
            else {$PackagePath=New-SfaPackage $PackagePath $Root}
        }
        $nativeAction=if ($Action -eq 'Inspect') {'DryRun'} else {$Action}
        $result=Invoke-IstaManualAuthManagement -Action $nativeAction -IstaPath $Root -PackagePath $PackagePath
        $answer.status=$result.Status
        $answer.ok=$true
        switch ($result.Status) {
            'Ready' {$answer.canInstall=$true;$answer.message='检查通过，可以安装。'}
            'Applied' {$answer.canRestore=$true;$answer.message='补丁安装完成。'}
            'AlreadyApplied' {$answer.canRestore=$true;$answer.message='补丁已安装。'}
            'Reverted' {$answer.canInstall=$true;$answer.canRestore=$false;$answer.message='原版已恢复。'}
            'AlreadyReverted' {$answer.canInstall=$true;$answer.canRestore=$false;$answer.message='原版已恢复。'}
            'NotInstalled' {$answer.canRestore=$false;$answer.message='未安装此补丁。'}
            default {throw ('Unexpected management result: '+$result.Status)}
        }
    }
}
catch {
    $answer.ok=$false;$answer.canInstall=$false
    $answer.error=$_.Exception.Message
    $answer.message=Get-SfaErrorMessage $answer.error
    try {
        $state=Invoke-IstaManualAuthManagement -Action Status -IstaPath $Root -PackagePath $PackagePath
        $answer.status=$state.Status
        $answer.canRestore=$state.Status -notin @('NotInstalled','Reverted','RolledBack')
    } catch {$answer.canRestore=$false}
}
$answer | ConvertTo-Json -Depth 5 -Compress
