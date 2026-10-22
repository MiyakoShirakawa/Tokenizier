$ErrorActionPreference = 'Stop'
$projectPath = Split-Path -Parent $PSScriptRoot
$compilerPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$toolPath = Join-Path $projectPath 'tools\PatchRoutesTests.exe'
& $compilerPath /nologo /target:exe /platform:x64 /warnaserror+ ('/out:' + $toolPath) ('/reference:' + (Join-Path $projectPath 'tools\Mono.Cecil.dll')) (Join-Path $PSScriptRoot 'PatchRoutesTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Static route test compilation failed.' }
& $toolPath (Join-Path $projectPath 'dist') 'E:\ISTA\TesterGUI\bin\Release' (Join-Path $projectPath 'evidence\staged-methods.txt')
if ($LASTEXITCODE -ne 0) { throw 'Static route tests failed.' }
