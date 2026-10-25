[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
& (Join-Path (Split-Path -Parent $PSScriptRoot) 'Prepare-Parser.ps1')
$installer=Split-Path -Parent $PSScriptRoot
$stage=Split-Path -Parent $installer
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$output=Join-Path $installer 'obj\installation-combination-tests'
[void][IO.Directory]::CreateDirectory($output)
$exe=Join-Path $output 'InstallationUpdate.Combination.Tests.exe'
$parser=Join-Path $stage 'tools\dnlib.dll'
Copy-Item -LiteralPath $parser -Destination (Join-Path $output 'dnlib.dll') -Force
$references=@('System.dll','System.Core.dll','System.Xml.dll','System.Web.Extensions.dll'|ForEach-Object {'/reference:'+(Join-Path $framework $_)})
$sources=@(Get-ChildItem -LiteralPath (Join-Path $installer 'src') -Filter '*.cs' -File | Where-Object {$_.Name -notin @('InstallerPatcher.cs','InstallerWindow.cs')} | ForEach-Object {$_.FullName})
& (Join-Path $framework 'csc.exe') /nologo /target:exe /platform:x64 /warnaserror+ /main:InstallationUpdateCombinationTests ('/out:'+$exe) ('/reference:'+$parser) @references @sources (Join-Path $PSScriptRoot 'NativeSettingsRulesTests.cs') (Join-Path $PSScriptRoot 'InstallationUpdateCombinationTests.cs')
if($LASTEXITCODE -ne 0){throw 'Combined installation update tests failed to compile.'}
& $exe
if($LASTEXITCODE -ne 0){throw 'Combined installation update tests failed.'}
