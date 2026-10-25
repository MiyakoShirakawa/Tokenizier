[CmdletBinding()]
param([string]$ProtectedRoot,[switch]$ResourcesOnly,[switch]$DiscoveryOnly,[switch]$MetadataOnly)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
& (Join-Path (Split-Path -Parent $PSScriptRoot) 'Prepare-Parser.ps1')
$installerRoot=Split-Path -Parent $PSScriptRoot
$stageRoot=Split-Path -Parent $installerRoot
$outputRoot=Join-Path $installerRoot 'obj\protected-rules-tests'
[void][IO.Directory]::CreateDirectory($outputRoot)
$frameworkRoot=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$parser=Join-Path $stageRoot 'tools\dnlib.dll'
$sources=@(Get-ChildItem -LiteralPath (Join-Path $installerRoot 'src') -Filter 'NativeSettings*.cs' -File|ForEach-Object{$_.FullName})
$sources+=@(Get-ChildItem -LiteralPath (Join-Path $installerRoot 'src') -Filter 'Protected*.cs' -File|ForEach-Object{$_.FullName})
$sources+=Join-Path $PSScriptRoot 'ProtectedSettingsRulesTests.cs'
$exe=Join-Path $outputRoot 'ProtectedSettingsRules.Tests.exe'
$refs=@('System.dll','System.Core.dll','System.Web.Extensions.dll'|ForEach-Object{'/reference:'+(Join-Path $frameworkRoot $_)})
& (Join-Path $frameworkRoot 'csc.exe') /nologo /target:exe /platform:x64 /optimize+ /warnaserror+ /main:ProtectedSettingsRulesTests ('/out:'+$exe) ('/reference:'+$parser) @refs @sources
if($LASTEXITCODE -ne 0){throw 'Protected rule tests compilation failed.'}
Copy-Item -LiteralPath $parser -Destination (Join-Path $outputRoot 'dnlib.dll') -Force
$oldProtectedRoot=$env:SFA_TEST_PROTECTED_ROOT
try {
 if($ProtectedRoot){$env:SFA_TEST_PROTECTED_ROOT=(Resolve-Path -LiteralPath $ProtectedRoot).ProviderPath}
 if(@($ResourcesOnly,$DiscoveryOnly,$MetadataOnly|Where-Object{$_}).Count -gt 1){throw 'Select one test subset.'}
 $mode=if($ResourcesOnly){'resources'}elseif($DiscoveryOnly){'discovery'}elseif($MetadataOnly){'metadata'}else{'all'}
 $report=Join-Path $outputRoot ('protected-'+$mode+'-tests.json')
 if(Test-Path -LiteralPath $report){Remove-Item -LiteralPath $report}
 & $exe $report $mode
 if($LASTEXITCODE -ne 0){throw 'Protected rule offline tests failed.'}
} finally {$env:SFA_TEST_PROTECTED_ROOT=$oldProtectedRoot}
