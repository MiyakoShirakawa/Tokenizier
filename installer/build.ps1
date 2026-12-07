[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$installerPath=$PSScriptRoot
$stagePath=Split-Path -Parent $installerPath
if (-not (Test-Path -LiteralPath (Join-Path $stagePath 'src\ManualAuth.cs'))) {throw 'Installer build must run from the source workspace.'}
$objPath=Join-Path $installerPath 'obj'
$releasePath=Join-Path $stagePath 'release'
[void][IO.Directory]::CreateDirectory($objPath)
[void][IO.Directory]::CreateDirectory($releasePath)
$approved=Get-Content -LiteralPath (Join-Path $stagePath 'evidence\authentication-acceptance.json') -Raw | ConvertFrom-Json
$package=Get-Content -LiteralPath (Join-Path $stagePath 'dist\package.json') -Raw | ConvertFrom-Json
if ($approved.nativeModifiedMethods -lt 49 -or $approved.tests.totalIndividualChecks -lt 833 -or -not $approved.tests.uiVerified) {throw 'Unexpected authentication staging verification.'}
if (($package.files | ConvertTo-Json -Depth 5 -Compress) -cne ($approved.files | ConvertTo-Json -Depth 5 -Compress)) {throw 'Package differs from verified authentication payload.'}
foreach($source in $approved.source) {
    if((Get-FileHash -LiteralPath (Join-Path $stagePath $source.path)).Hash -ine $source.sha256) {throw ('Source changed since authentication checks: '+$source.path)}
}
$resources=@()
foreach ($file in $package.files) {
    $path=Join-Path $stagePath ('dist\'+$file.name)
    if ((Get-FileHash -LiteralPath $path).Hash -ine $file.sha256) {throw ('Payload hash mismatch: '+$file.name)}
    if($file.action -eq 'add') {$resources += [pscustomobject]@{name=$file.name;path=$path;sha256=$file.sha256}}
}
$frameworkPath=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler=Join-Path $frameworkPath 'csc.exe'
$nativeTool=Join-Path $objPath 'NativePatchTool.exe'
& $compiler /nologo /target:exe /platform:x64 /optimize+ /warnaserror+ /main:InstallerPatcher ('/out:'+$nativeTool) ('/reference:'+(Join-Path $stagePath 'tools\Mono.Cecil.dll')) ('/reference:'+(Join-Path $frameworkPath 'System.Web.Extensions.dll')) (Join-Path $stagePath 'src\PatchTool.cs') (Join-Path $installerPath 'src\InstallerPatcher.cs')
if ($LASTEXITCODE -ne 0) {throw 'Native patch generator compilation failed.'}
foreach ($item in @(
    @{name='NativePatchTool.exe';path=$nativeTool},
    @{name='Mono.Cecil.dll';path=(Join-Path $stagePath 'tools\Mono.Cecil.dll')},
    @{name='THIRD-PARTY-NOTICES.txt';path=(Join-Path $stagePath 'dist\THIRD-PARTY-NOTICES.txt')},
    @{name='manage.ps1';path=(Join-Path $stagePath 'manage.ps1')},
    @{name='Runner.ps1';path=(Join-Path $installerPath 'src\Runner.ps1')},
    @{name='PathGuard.cs';path=(Join-Path $installerPath 'src\PathGuard.cs')}
)) {
    $resources += [pscustomobject]@{name=$item.name;path=$item.path;sha256=(Get-FileHash -LiteralPath $item.path).Hash.ToLowerInvariant()}
}
$managerRecord=@($approved.source | Where-Object {$_.path -ceq 'manage.ps1'})
if ($managerRecord.Count -ne 1 -or (Get-FileHash -LiteralPath (Join-Path $stagePath 'manage.ps1')).Hash -ine $managerRecord[0].sha256) {throw 'Management engine differs from the verified source.'}
$idText=($resources | Sort-Object name | ForEach-Object {$_.name+':'+$_.sha256}) -join "`n"
$sha=[Security.Cryptography.SHA256]::Create()
try {$patchId=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($idText))).Replace('-','').ToLowerInvariant()} finally {$sha.Dispose()}
$catalog='namespace Bridge.SfaPatch { internal static class PayloadCatalog { internal const string PatchId="'+$patchId+'"; internal static readonly EmbeddedFile[] Files=new EmbeddedFile[] {'+"`r`n"
foreach ($item in $resources) {$catalog+='new EmbeddedFile("'+$item.name+'","'+$item.sha256+'"),'+"`r`n"}
$catalog+='}; } }'
$catalogPath=Join-Path $objPath 'PayloadCatalog.cs'
[IO.File]::WriteAllText($catalogPath,$catalog,(New-Object Text.UTF8Encoding($false)))
$exePath=Join-Path $releasePath 'ISTA离线工作台.exe'
$oldExePath=Join-Path $releasePath 'SFA安全认证补丁.exe'
if (Test-Path -LiteralPath $oldExePath) {Remove-Item -LiteralPath $oldExePath -Force}
$refs=@('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','System.Xml.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll' | ForEach-Object {'/reference:'+(Join-Path $frameworkPath $_)})
$embed=@($resources | ForEach-Object {'/resource:'+$_.path+',SfaPayload.'+$_.name})
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /warnaserror+ ('/out:'+$exePath) ('/win32manifest:'+(Join-Path $installerPath 'src\installer.manifest')) @refs @embed $catalogPath (Join-Path $stagePath 'src\StrictJson.cs') (Join-Path $stagePath 'src\IbacVerifier.cs') (Join-Path $stagePath 'src\VehicleOrderCodec.cs') (Join-Path $stagePath 'src\BlankGatewayRescue.cs') (Join-Path $stagePath 'src\PackageInspector.cs') (Join-Path $stagePath 'src\WorkbenchStorage.cs') (Join-Path $stagePath 'src\VehicleBagStore.cs') (Join-Path $installerPath 'src\IstaOptimizer.cs') (Join-Path $installerPath 'src\VciConfigManager.cs') (Join-Path $installerPath 'src\SdpDataManager.cs') (Join-Path $installerPath 'src\InstallerEngine.cs') (Join-Path $installerPath 'src\PathGuard.cs') (Join-Path $installerPath 'src\CapsuleWindow.cs') (Join-Path $installerPath 'src\InstallerWindow.cs')
if ($LASTEXITCODE -ne 0) {throw 'Installer compilation failed.'}
$record=[ordered]@{name='ISTA离线工作台';versionPolicy='structural-capability-matching';nativePayloadSource='generated-from-installed-files';patchId=$patchId;file='ISTA离线工作台.exe';sha256=(Get-FileHash -LiteralPath $exePath).Hash.ToLowerInvariant();size=(Get-Item -LiteralPath $exePath).Length;resources=@($resources | Select-Object name,sha256);nativeServicesExecuted=$false;installed=$false}
[IO.File]::WriteAllText((Join-Path $releasePath 'installer-package.json'),($record | ConvertTo-Json -Depth 7),(New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText((Join-Path $objPath 'resources.json'),($resources | ConvertTo-Json -Depth 4),(New-Object Text.UTF8Encoding($false)))
Write-Output ('Built: '+$exePath)
Write-Output ('SHA-256: '+$record.sha256)
