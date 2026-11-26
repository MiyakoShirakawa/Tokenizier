$ErrorActionPreference = 'Stop'
$projectPath = Split-Path -Parent $PSScriptRoot
$frameworkPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$dependencyPath = 'E:\ISTA\TesterGUI\bin\Release'
$references = @()
foreach ($name in @('Bridge.IstaManualAuth.dll','QRCoder.dll')) {
    $filePath = Join-Path $projectPath ('dist\' + $name)
    Copy-Item -LiteralPath $filePath -Destination $PSScriptRoot -Force
    $references += '/reference:' + $filePath
}
foreach ($name in @('Newtonsoft.Json.dll','RheingoldCoreFramework.dll','RheingoldCoreContracts.dll','BMW.ISPI.TRIC.ISTA.Contracts.dll','RheingoldInfoProvider.dll','BouncyCastle.Cryptography.dll')) {
    $filePath = Join-Path $dependencyPath $name
    Copy-Item -LiteralPath $filePath -Destination $PSScriptRoot -Force
    $references += '/reference:' + $filePath
}
$references += '/reference:' + (Join-Path $frameworkPath 'System.dll')
$references += '/reference:' + (Join-Path $frameworkPath 'System.Core.dll')
$references += '/reference:' + (Join-Path $frameworkPath 'System.IO.Compression.dll')
$references += '/reference:' + (Join-Path $frameworkPath 'System.IO.Compression.FileSystem.dll')
$references += '/reference:' + (Join-Path $frameworkPath 'System.Security.dll')
$testPath = Join-Path $PSScriptRoot 'IstaManualAuth.Tests.exe'
& (Join-Path $frameworkPath 'csc.exe') /nologo /target:exe /platform:x64 /warnaserror+ ('/keyfile:' + (Join-Path $projectPath 'tools\Bridge.IstaManualAuth.snk')) ('/out:' + $testPath) @references (Join-Path $PSScriptRoot 'AdapterTests.cs') (Join-Path $PSScriptRoot 'ReviewTests.cs') (Join-Path $PSScriptRoot 'ResultTests.cs') (Join-Path $PSScriptRoot 'Sec4DiagResultTests.cs') (Join-Path $PSScriptRoot 'SfaPackageTests.cs') (Join-Path $PSScriptRoot 'ProtectionReplyTests.cs') (Join-Path $PSScriptRoot 'SfaPlanningTests.cs') (Join-Path $PSScriptRoot 'ProtectionLifecycleTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Adapter test compilation failed.' }
& $testPath
if ($LASTEXITCODE -ne 0) { throw 'Adapter tests failed.' }
