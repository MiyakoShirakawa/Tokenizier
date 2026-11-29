[CmdletBinding()]
param([string]$EvidencePath)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$installerPath=Split-Path -Parent $PSScriptRoot
$stagePath=Split-Path -Parent $installerPath
if ([string]::IsNullOrWhiteSpace($EvidencePath)) { $EvidencePath=Join-Path $stagePath 'evidence\installer-20261022' }
[void][IO.Directory]::CreateDirectory($evidencePath)
$fixturePath=Join-Path ([IO.Path]::GetTempPath()) ('SFA-Installer-Tests-'+[guid]::NewGuid().ToString('N'))
$frameworkPath=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$resources=Get-Content -LiteralPath (Join-Path $installerPath 'obj\resources.json') -Raw | ConvertFrom-Json
$embed=@($resources | ForEach-Object {'/resource:'+$_.path+',SfaPayload.'+$_.name})
$refs=@('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','System.Xml.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll' | ForEach-Object {'/reference:'+(Join-Path $frameworkPath $_)})
$cecilPath=Join-Path $stagePath 'tools\Mono.Cecil.dll'
$refs+='/reference:'+$cecilPath
Copy-Item -LiteralPath $cecilPath -Destination (Join-Path $installerPath 'obj\Mono.Cecil.dll') -Force
$testPath=Join-Path $installerPath 'obj\SfaPatch.Tests.exe'
& (Join-Path $frameworkPath 'csc.exe') /nologo /target:exe /platform:x64 /warnaserror+ /main:InstallerTests ('/out:'+$testPath) @refs @embed (Join-Path $installerPath 'obj\PayloadCatalog.cs') (Join-Path $stagePath 'src\StrictJson.cs') (Join-Path $stagePath 'src\IbacVerifier.cs') (Join-Path $stagePath 'src\VehicleOrderCodec.cs') (Join-Path $stagePath 'src\BlankGatewayRescue.cs') (Join-Path $stagePath 'src\PackageInspector.cs') (Join-Path $stagePath 'src\WorkbenchStorage.cs') (Join-Path $stagePath 'src\VehicleBagStore.cs') (Join-Path $installerPath 'src\IstaOptimizer.cs') (Join-Path $installerPath 'src\VciConfigManager.cs') (Join-Path $installerPath 'src\SdpDataManager.cs') (Join-Path $installerPath 'src\InstallerEngine.cs') (Join-Path $installerPath 'src\PathGuard.cs') (Join-Path $installerPath 'src\CapsuleWindow.cs') (Join-Path $installerPath 'src\InstallerWindow.cs') (Join-Path $PSScriptRoot 'InstallerTests.cs') (Join-Path $PSScriptRoot 'InstallerSecurityTests.cs') (Join-Path $PSScriptRoot 'OptimizerTests.cs') (Join-Path $PSScriptRoot 'EnvToolsTests.cs') (Join-Path $stagePath 'tests\MultiVersionPatchTests.cs')
if ($LASTEXITCODE -ne 0) {throw 'Installer tests compilation failed.'}
& $testPath $stagePath $fixturePath | Tee-Object -FilePath (Join-Path $evidencePath 'tests-final.txt')
if ($LASTEXITCODE -ne 0) {throw 'Installer tests failed.'}
foreach($name in @('installer-ready.png','installer-applied.png','installer-reverted.png','installer-tab-workbench.png','installer-tab-verify.png','installer-tab-verify-ibac.png','installer-tab-deploy-patch.png','installer-tab-deploy-optimize.png','installer-tab-tools-vci.png','installer-tab-tools-sdp.png','installer-tab-tools-vo.png','installer-tab-tools-rescue.png','installer-capsule.png')) {Copy-Item -LiteralPath (Join-Path $fixturePath $name) -Destination (Join-Path $evidencePath $name) -Force}
Write-Output ('Fixtures retained for review: '+$fixturePath)
