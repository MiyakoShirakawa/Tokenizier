[CmdletBinding()]
param([string]$Installer,[switch]$Protected)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$stage=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$workspace=Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $stage))
if(!$Installer){$Installer=Join-Path $stage 'release\SFA安全认证补丁.exe'}
$fixtureRoot=Join-Path ([IO.Path]::GetTempPath()) ('SFA-packaged-'+[guid]::NewGuid().ToString('N'))
$bin=Join-Path $fixtureRoot 'TesterGUI\bin\Release'
[void][IO.Directory]::CreateDirectory($bin)
$inputs=@(
    @{env='SFA_TEST_GUI';name='ISTAGUI.exe';path='outputs\ista-installer-static-20261024\original\TesterGui\bin\Release\ISTAGUI.exe'},
    @{env='SFA_TEST_CORE';name='RheingoldCoreFramework.dll';path='outputs\ista-installer-static-20261024\original\TesterGui\bin\Release\RheingoldCoreFramework.dll'},
    @{env='SFA_TEST_PROGRAMMING';name='RheingoldProgramming.dll';path='IstaManualAuth\staging\20261021-native-json-adapter\inputs\originals\RheingoldProgramming.dll'}
)
foreach($inputFile in $inputs) {
    $source=[Environment]::GetEnvironmentVariable($inputFile.env)
    if(!$source){$source=Join-Path $workspace $inputFile.path}
    Copy-Item -LiteralPath $source -Destination (Join-Path $bin $inputFile.name)
}
[IO.File]::WriteAllText((Join-Path $bin 'ISTAGUI.exe.config'),'<configuration><appSettings/></configuration>')
$package=Join-Path $fixtureRoot 'SFA安全认证补丁.exe'
Copy-Item -LiteralPath $Installer -Destination $package
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$probe=Join-Path $fixtureRoot 'PackagedSettings.Tests.exe'
& (Join-Path $framework 'csc.exe') /nologo /target:exe /platform:x64 /warnaserror+ ('/out:'+$probe) ('/reference:'+(Join-Path $framework 'System.Core.dll')) (Join-Path $PSScriptRoot 'PackagedSettingsTests.cs')
if($LASTEXITCODE -ne 0){throw 'Packaged settings test compilation failed.'}
if(Test-Path -LiteralPath (Join-Path $fixtureRoot 'dnlib.dll')){throw 'Embedded parser test must not have a sidecar dependency.'}
if($Protected){& $probe $package protected}else{& $probe $package}
if($LASTEXITCODE -ne 0){throw 'Packaged settings test failed.'}
Copy-Item -LiteralPath (Join-Path $stage 'tools\dnlib.dll') -Destination (Join-Path $fixtureRoot 'dnlib.dll')
if($Protected){& $probe $package protected}else{& $probe $package}
if($LASTEXITCODE -ne 0){throw 'Packaged settings test with a sidecar failed.'}
$sidecar=Join-Path $fixtureRoot 'dnlib.dll'
[IO.File]::WriteAllBytes($sidecar,([IO.File]::ReadAllBytes($sidecar)+[byte[]]@(1,2,3,4)))
if($Protected){& $probe $package protected}else{& $probe $package}
if($LASTEXITCODE -ne 0){throw 'Packaged settings test with an altered sidecar failed.'}
Write-Output ('Fixture retained: '+$fixtureRoot)
