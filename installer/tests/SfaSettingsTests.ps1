[CmdletBinding()]
param([switch]$Files)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
& (Join-Path (Split-Path -Parent $PSScriptRoot) 'Prepare-Parser.ps1')
$installerPath=Split-Path -Parent $PSScriptRoot
$frameworkPath=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$obj=Join-Path $installerPath 'obj'
[void][IO.Directory]::CreateDirectory($obj)
$refs=@('System.dll','System.Core.dll','System.Xml.dll','System.Web.Extensions.dll','System.Configuration.dll' | ForEach-Object {'/reference:'+(Join-Path $frameworkPath $_)})
$stage=Split-Path -Parent $installerPath
$parser=Join-Path $stage 'tools\dnlib.dll'
Copy-Item -LiteralPath $parser -Destination (Join-Path $obj 'dnlib.dll') -Force
$refs+=('/reference:'+$parser)
$cases=if($Files){@('files')}else{@('logic')}
foreach($case in $cases) {
    $name=if($case -eq 'logic'){'SfaSettings.Tests.exe'}else{'SfaSettings.Files.Tests.exe'}
    $testPath=Join-Path $obj $name
    $discovery=@(Get-ChildItem -LiteralPath (Join-Path $installerPath 'src') -File | Where-Object {$_.Name -like 'NativeSettings*.cs' -or $_.Name -like 'Protected*.cs'} | Sort-Object Name | ForEach-Object {$_.FullName})
    & (Join-Path $frameworkPath 'csc.exe') /nologo /target:exe /platform:x64 /warnaserror+ /main:SfaSettingsTests ('/out:'+$testPath) @refs @discovery (Join-Path $installerPath 'src\SfaSettings.cs') (Join-Path $installerPath 'src\PathGuard.cs') (Join-Path $installerPath 'src\InstallerEngine.cs') (Join-Path $installerPath 'src\PreviousInstallationRecovery.cs') (Join-Path $installerPath 'src\InstallationUpdate.cs') (Join-Path $PSScriptRoot 'NativeSettingsRulesTests.cs') (Join-Path $PSScriptRoot 'SfaSettingsTests.cs')
    if ($LASTEXITCODE -ne 0) {throw 'Settings tests compilation failed.'}
    if($Files){& $testPath files}else{& $testPath}
    if ($LASTEXITCODE -ne 0) {throw 'Settings tests failed.'}
}
