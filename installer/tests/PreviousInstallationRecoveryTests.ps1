[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$installer=Split-Path -Parent $PSScriptRoot
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$output=Join-Path $installer 'obj\previous-installation-tests'
[void][IO.Directory]::CreateDirectory($output)
$exe=Join-Path $output 'PreviousInstallationRecovery.Tests.exe'
$references=@('System.dll','System.Core.dll','System.Web.Extensions.dll'|ForEach-Object {'/reference:'+(Join-Path $framework $_)})
& (Join-Path $framework 'csc.exe') /nologo /target:exe /platform:x64 /warnaserror+ ('/out:'+$exe) @references (Join-Path $installer 'src\PathGuard.cs') (Join-Path $installer 'src\PreviousInstallationRecovery.cs') (Join-Path $PSScriptRoot 'PreviousInstallationRecoveryTests.cs')
if($LASTEXITCODE -ne 0){throw 'Predecessor recovery tests failed to compile.'}
& $exe
if($LASTEXITCODE -ne 0){throw 'Predecessor recovery tests failed.'}
