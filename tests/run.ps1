[CmdletBinding()]
param(
    [switch]$Ui,
    [string]$OriginalBin = '',
    [string]$SessionSource = ''
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$bin = 'E:\ISTA\TesterGUI\bin\Release'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
$manifestPath = Join-Path $project 'evidence\patch-verification.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$expectedMethodCount = @($manifest.modifiedMethods).Count
$probe = @(& (Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe') -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-ClrLoad.ps1') -Bin (Join-Path $project 'dist') -MethodManifest $manifestPath 2>&1)
if ($LASTEXITCODE -ne 0) { throw ('CLR/JIT regression failed: ' + ($probe -join [Environment]::NewLine)) }
$clrResult = ($probe -join [Environment]::NewLine) | ConvertFrom-Json
if (-not $clrResult.helperSignatureVerified -or @($clrResult.integrationMethodsResolved | Where-Object jitPrepared).Count -ne $expectedMethodCount -or $expectedMethodCount -lt 31) { throw 'CLR/JIT regression coverage mismatch.' }
$probe | Set-Content -LiteralPath (Join-Path $project 'evidence\clr-jit-verification.json') -Encoding utf8
Write-Output ("PASS helper strong-name signature and JIT preparation for all {0} native integration methods." -f $expectedMethodCount)
$dependencyPaths = @(
    (Join-Path $project 'dist\Bridge.IstaManualAuth.dll'),
    (Join-Path $project 'dist\QRCoder.dll'),
    (Join-Path $bin 'Newtonsoft.Json.dll'),
    (Join-Path $bin 'RheingoldCoreFramework.dll'),
    (Join-Path $bin 'RheingoldCoreContracts.dll'),
    (Join-Path $bin 'BMW.ISPI.TRIC.ISTA.Contracts.dll'),
    (Join-Path $bin 'RheingoldInfoProvider.dll'),
    (Join-Path $bin 'BouncyCastle.Cryptography.dll'),
    (Join-Path $bin 'Microsoft.Web.WebView2.Core.dll'),
    (Join-Path $bin 'Microsoft.Web.WebView2.Wpf.dll'),
    (Join-Path $bin 'WebView2Loader.dll')
)
foreach ($path in $dependencyPaths) {
    [IO.File]::Copy($path,(Join-Path $PSScriptRoot (Split-Path -Leaf $path)),$true)
}
$references = @($dependencyPaths | Where-Object { $_ -notlike '*WebView2Loader.dll' } | ForEach-Object { '/reference:' + $_ })
$frameworkReferences = @('System.dll','System.Core.dll','System.Security.dll','System.Drawing.dll','System.Xaml.dll','System.Windows.Forms.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll','System.Xml.dll')
$references += @($frameworkReferences | ForEach-Object { '/reference:' + (Join-Path $framework $_) })
$references += @('WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll' | ForEach-Object { '/reference:' + (Join-Path $wpf $_) })
$test = Join-Path $PSScriptRoot 'IstaManualAuth.Tests.exe'
& $compiler /nologo /target:exe /platform:x64 /warnaserror+ ('/keyfile:' + (Join-Path $project 'tools\Bridge.IstaManualAuth.snk')) ('/out:' + $test) @references (Join-Path $PSScriptRoot 'CoreTests.cs') (Join-Path $PSScriptRoot 'NativeRequestTest.cs')
if ($LASTEXITCODE -ne 0) { throw 'Core test compile failed.' }
$coreOutput=@(& $test)
$coreOutput | Write-Output
if ($LASTEXITCODE -ne 0) { throw 'Core tests failed.' }
$inspectorExe = Join-Path $PSScriptRoot 'PackageInspectorTests.exe'
& $compiler /nologo /target:exe /platform:x64 /warnaserror+ ('/out:' + $inspectorExe) ('/reference:' + (Join-Path $project 'dist\Bridge.IstaManualAuth.dll')) ('/reference:' + (Join-Path $framework 'System.Core.dll')) ('/reference:' + (Join-Path $framework 'System.Xml.dll')) ('/reference:' + (Join-Path $framework 'System.IO.Compression.dll')) ('/reference:' + (Join-Path $framework 'System.IO.Compression.FileSystem.dll')) (Join-Path $PSScriptRoot 'PackageInspectorTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'PackageInspector test compile failed.' }
$inspectorOutput = @(& $inspectorExe)
$inspectorOutput | Write-Output
if ($LASTEXITCODE -ne 0) { throw 'PackageInspector tests failed.' }
$voExe = Join-Path $PSScriptRoot 'VehicleOrderCodecTests.exe'
& $compiler /nologo /target:exe /platform:x64 /warnaserror+ ('/out:' + $voExe) ('/reference:' + (Join-Path $project 'dist\Bridge.IstaManualAuth.dll')) ('/reference:' + (Join-Path $framework 'System.dll')) ('/reference:' + (Join-Path $framework 'System.Core.dll')) ('/reference:' + (Join-Path $framework 'System.Xml.dll')) (Join-Path $PSScriptRoot 'VehicleOrderCodecTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'VehicleOrderCodec test compile failed.' }
$voOutput = @(& $voExe)
$voOutput | Write-Output
if ($LASTEXITCODE -ne 0) { throw 'VehicleOrderCodec tests failed.' }
$adapterOutput=@(& (Join-Path $PSScriptRoot 'adapter.ps1'))
$adapterOutput | Write-Output
$staticArgs = @{}
if ($OriginalBin) { $staticArgs['OriginalBin'] = $OriginalBin }
if ($SessionSource) { $staticArgs['SessionSource'] = $SessionSource }
$staticOutput=@(& (Join-Path $PSScriptRoot 'static.ps1') @staticArgs)
$staticOutput | Write-Output
& (Join-Path $PSScriptRoot 'Test-InstallRollback.ps1')
$offlineExe = Join-Path $PSScriptRoot 'OfflineNativeExecutionTests.exe'
$offlineRefs = $references + @(
    ('/reference:' + (Join-Path $framework 'netstandard.dll')),
    ('/reference:' + (Join-Path $bin 'RheingoldPsdzWebApi.Adapter.Contracts.dll'))
)
& $compiler /nologo /target:exe /platform:x64 /warnaserror+ ('/keyfile:' + (Join-Path $project 'tools\Bridge.IstaManualAuth.snk')) ('/out:' + $offlineExe) @offlineRefs (Join-Path $PSScriptRoot 'OfflineNativeExecutionTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Offline native test compile failed.' }
$offlineOutput = @(& $offlineExe $bin (Join-Path $project 'dist'))
$offlineOutput | Write-Output
if ($LASTEXITCODE -ne 0) { throw 'Offline native execution tests failed.' }
$uiOutput=@()
if ($Ui) {
    $preview = Join-Path $PSScriptRoot 'IstaManualAuth.Preview.exe'
    & $compiler /nologo /target:exe /platform:x64 /warnaserror+ ('/keyfile:' + (Join-Path $project 'tools\Bridge.IstaManualAuth.snk')) ('/out:' + $preview) @references (Join-Path $PSScriptRoot 'UiSmoke.cs') (Join-Path $PSScriptRoot 'SfaPackageTests.cs') (Join-Path $PSScriptRoot 'ProtectionReplyTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'UI smoke compile failed.' }
    $uiOutput=@(& $preview)
    $uiOutput | Write-Output
    if ($LASTEXITCODE -ne 0) { throw 'UI smoke failed.' }
}
$sourceFiles = @(Get-ChildItem -LiteralPath (Join-Path $project 'src') -File -Filter '*.cs') +
    @(Get-ChildItem -LiteralPath $PSScriptRoot -File | Where-Object {$_.Extension -in @('.cs','.ps1')}) +
    @(Get-Item -LiteralPath (Join-Path $project 'build.ps1'),(Join-Path $project 'manage.ps1'),(Join-Path $project 'installer\src\PathGuard.cs'))
$sourceHashes = @($sourceFiles | ForEach-Object {
    [ordered]@{path=$_.FullName.Substring($project.Length+1).Replace('\','/');sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}
})
$acceptance = [ordered]@{
    completedUtc=[DateTime]::UtcNow.ToString('o')
    nativeModifiedMethods=$expectedMethodCount
    tests=[ordered]@{totalIndividualChecks=@(@($coreOutput)+@($inspectorOutput)+@($voOutput)+@($adapterOutput)+@($staticOutput)+@($offlineOutput)+@($uiOutput) | Where-Object {$_ -cmatch "^PASS "}).Count;clrJitMethods=$expectedMethodCount;helperSignatureVerified=$true;uiVerified=[bool]$Ui}
    files=(Get-Content -LiteralPath (Join-Path $project 'dist\package.json') -Raw | ConvertFrom-Json).files
    source=$sourceHashes
}
$acceptance | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $project 'evidence\authentication-acceptance.json') -Encoding utf8
