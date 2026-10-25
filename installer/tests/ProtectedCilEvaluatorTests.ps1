[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$installer=Split-Path -Parent $PSScriptRoot
& (Join-Path $installer 'Prepare-Parser.ps1')
$stage=Split-Path -Parent $installer
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$output=Join-Path $installer 'obj\protected-cil-tests'
[void][IO.Directory]::CreateDirectory($output)
$parser=Join-Path $stage 'tools\dnlib.dll'
$exe=Join-Path $output 'ProtectedCilEvaluator.Tests.exe'
$references=@('System.Core.dll','System.Web.Extensions.dll'|ForEach-Object {'/reference:'+(Join-Path $framework $_)})
& (Join-Path $framework 'csc.exe') /nologo /target:exe /platform:x64 /warnaserror+ ('/out:'+$exe) ('/reference:'+$parser) @references (Join-Path $installer 'src\ProtectedCilEvaluator.cs') (Join-Path $PSScriptRoot 'ProtectedCilEvaluatorTests.cs')
if($LASTEXITCODE -ne 0){throw 'Synthetic CIL evaluator test compilation failed.'}
Copy-Item -LiteralPath $parser -Destination (Join-Path $output 'dnlib.dll') -Force
& $exe (Join-Path $output 'vm-tests.json')
if($LASTEXITCODE -ne 0){throw 'Synthetic CIL evaluator tests failed.'}
