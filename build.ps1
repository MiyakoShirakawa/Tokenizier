[CmdletBinding()]
param(
    [string]$OriginalBin = (Join-Path $PSScriptRoot 'inputs\originals'),
    [string]$DependencyBin = 'E:\ISTA\TesterGUI\bin\Release',
    [string]$SessionSource = (Join-Path $PSScriptRoot 'inputs\RheingoldSessionController.dll'),
    [switch]$HelperOnly
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$project = $PSScriptRoot
$source = Join-Path $project 'src'
$tools = Join-Path $project 'tools'
$output = Join-Path $project 'dist'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$framework = Split-Path -Parent $compiler
$wpf = Join-Path $framework 'WPF'
$OriginalBin = (Resolve-Path -LiteralPath $OriginalBin).ProviderPath
$DependencyBin = (Resolve-Path -LiteralPath $DependencyBin).ProviderPath
$SessionSource = (Resolve-Path -LiteralPath $SessionSource).ProviderPath
foreach ($protected in @($OriginalBin, $DependencyBin)) {
    foreach ($destination in @($output, $tools)) {
        $full = [IO.Path]::GetFullPath($destination).TrimEnd('\')
        $inputRoot = $protected.TrimEnd('\')
        if ($full -ieq $inputRoot -or $full.StartsWith($inputRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Build outputs must be separate from original and installed input directories.'
        }
    }
}
[void][IO.Directory]::CreateDirectory($output)

$packages = @{
    'mono.cecil.0.11.6.nupkg' = 'd2a23832aaa948ba9a01acc42b5726e34c5f995958f1b30d45c0e7c70b3a72d5'
    'qrcoder.1.4.3.nupkg' = '8ade16246255ae99986fc60b9532de52b4db196f00166dab5ec916ecdbc2b4c2'
}
foreach ($name in $packages.Keys) {
    if ((Get-FileHash -LiteralPath (Join-Path $tools $name) -Algorithm SHA256).Hash -ine $packages[$name]) {
        throw "Build dependency hash mismatch: $name"
    }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
foreach ($dependency in @(
    @{ package='mono.cecil.0.11.6.nupkg'; entry='lib/net40/Mono.Cecil.dll'; file='Mono.Cecil.dll' },
    @{ package='qrcoder.1.4.3.nupkg'; entry='lib/net40/QRCoder.dll'; file='QRCoder.dll' }
)) {
    $archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $tools $dependency.package))
    try {
        $stream = $archive.GetEntry($dependency.entry).Open()
        $hash = [Security.Cryptography.SHA256]::Create()
        try { $expected = [BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-','') }
        finally { $hash.Dispose(); $stream.Dispose() }
        if (-not (Test-Path -LiteralPath (Join-Path $tools $dependency.file))) {
            $stream = $archive.GetEntry($dependency.entry).Open()
            $file = [IO.File]::Open((Join-Path $tools $dependency.file), [IO.FileMode]::CreateNew)
            try { $stream.CopyTo($file) } finally { $file.Dispose(); $stream.Dispose() }
        }
        if ((Get-FileHash -LiteralPath (Join-Path $tools $dependency.file)).Hash -cne $expected) {
            throw "Extracted build dependency differs from pinned package: $($dependency.file)"
        }
    } finally { $archive.Dispose() }
}

$referencePaths = @(
    (Join-Path $framework 'System.dll'), (Join-Path $framework 'System.Core.dll'),
    (Join-Path $framework 'System.Security.dll'), (Join-Path $framework 'System.Drawing.dll'),
    (Join-Path $framework 'System.Xaml.dll'), (Join-Path $wpf 'WindowsBase.dll'),
    (Join-Path $wpf 'PresentationCore.dll'), (Join-Path $wpf 'PresentationFramework.dll'),
    (Join-Path $DependencyBin 'Newtonsoft.Json.dll'),
    (Join-Path $DependencyBin 'RheingoldCoreFramework.dll'),
    (Join-Path $DependencyBin 'RheingoldCoreContracts.dll'),
    (Join-Path $DependencyBin 'BMW.ISPI.TRIC.ISTA.Contracts.dll'),
    (Join-Path $DependencyBin 'RheingoldInfoProvider.dll'),
    (Join-Path $DependencyBin 'BouncyCastle.Cryptography.dll'),
    (Join-Path $DependencyBin 'Microsoft.Web.WebView2.Core.dll'),
    (Join-Path $DependencyBin 'Microsoft.Web.WebView2.Wpf.dll'), (Join-Path $tools 'QRCoder.dll')
)
$references = @($referencePaths | ForEach-Object { '/reference:' + $_ })
$keyPath = Join-Path $tools 'Bridge.IstaManualAuth.snk'
if (-not (Test-Path -LiteralPath $keyPath)) {
    $keyOptions = New-Object Security.Cryptography.CspParameters
    $keyOptions.KeyNumber = 2
    $keyOptions.Flags = [Security.Cryptography.CspProviderFlags]::CreateEphemeralKey
    $key = New-Object Security.Cryptography.RSACryptoServiceProvider(2048, $keyOptions)
    try {
        $key.PersistKeyInCsp = $false
        [IO.File]::WriteAllBytes($keyPath, $key.ExportCspBlob($true))
    } finally { $key.Dispose() }
}
$oldKeyPath = $env:SFA_BUILD_KEY_PATH
try {
    $env:SFA_BUILD_KEY_PATH = $keyPath
    $keyScript = '[BitConverter]::ToString(([Reflection.StrongNameKeyPair]::new([IO.File]::ReadAllBytes($env:SFA_BUILD_KEY_PATH))).PublicKey).Replace("-","")'
    $publicKey = & (Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe') -NoLogo -NoProfile -NonInteractive -EncodedCommand ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($keyScript)))
    if ($LASTEXITCODE -ne 0 -or $publicKey -cnotmatch '^[0-9A-F]+$') { throw 'Cannot read build public key.' }
} finally { $env:SFA_BUILD_KEY_PATH = $oldKeyPath }
$friends = Join-Path $tools 'FriendAssemblies.cs'
$friendSource = @('IstaManualAuth.Tests','IstaManualAuth.Preview') | ForEach-Object {
    '[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("' + $_ + ', PublicKey=' + $publicKey + '")]'
}
[IO.File]::WriteAllText($friends, ($friendSource -join [Environment]::NewLine), (New-Object Text.UTF8Encoding($false)))
$helper = Join-Path $output 'Bridge.IstaManualAuth.dll'
& $compiler /nologo /target:library /platform:x64 /optimize+ /warnaserror+ "/keyfile:$keyPath" "/out:$helper" @references $friends (Join-Path $source 'ManualAuth.cs') (Join-Path $source 'AuthWindow.cs') (Join-Path $source 'BrandHeader.cs') (Join-Path $source 'NativeResultPresenter.cs') (Join-Path $source 'ReplyAdapter.cs') (Join-Path $source 'TokenReplyRegistry.cs') (Join-Path $source 'Sec4DiagResultRegistry.cs') (Join-Path $source 'SfaPlanningGuard.cs')
if ($LASTEXITCODE -ne 0) { throw 'Support assembly compilation failed.' }
[IO.File]::Copy((Join-Path $tools 'QRCoder.dll'), (Join-Path $output 'QRCoder.dll'), $true)
if ($HelperOnly) { return }
$patcher = Join-Path $tools 'PatchTool.exe'
& $compiler /nologo /target:exe /platform:x64 /optimize+ /warnaserror+ "/out:$patcher" "/reference:$(Join-Path $tools 'Mono.Cecil.dll')" "/reference:$(Join-Path $framework 'System.Web.Extensions.dll')" (Join-Path $source 'PatchTool.cs')
if ($LASTEXITCODE -ne 0) { throw 'Patch tool compilation failed.' }
$validation = @(& $patcher $OriginalBin $output $helper $DependencyBin $SessionSource)
if ($LASTEXITCODE -ne 0) { throw 'Assembly staging or semantic verification failed.' }
$validation | ForEach-Object { Write-Output $_ }
$files = @()
$originalHashes = @{
    'RheingoldVehicleCommunication.dll' = 'f33951829711e09eea1b7a40f326e723fcc1bd0bebc9c0d2e8a9d7808b14cf02'
    'RheingoldProgramming.dll' = '5c47338bb5df47035db239d300f1a5754b41a370660d9bb9883b6177eec7d85e'
    'RheingoldSessionController.dll' = '2f1f386a211f2487554c54f1931856f6ede23781f1a9286ce20677399452a4e7'
}
foreach ($name in @('RheingoldVehicleCommunication.dll','RheingoldProgramming.dll','RheingoldSessionController.dll','Bridge.IstaManualAuth.dll','QRCoder.dll')) {
    $entry = [ordered]@{ name = $name; action = 'add'; sha256 = (Get-FileHash -LiteralPath (Join-Path $output $name)).Hash.ToLowerInvariant() }
    if ($originalHashes.ContainsKey($name)) { $entry.action = 'replace'; $entry.originalSha256 = $originalHashes[$name] }
    $files += $entry
}
$requirements = @()
foreach ($name in @('ISTAGUI.exe','RheingoldCoreFramework.dll','RheingoldCoreContracts.dll','BMW.ISPI.TRIC.ISTA.Contracts.dll','RheingoldInfoProvider.dll','RheingoldPresentationFramework.dll','BouncyCastle.Cryptography.dll','Newtonsoft.Json.dll','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','WebView2Loader.dll')) {
    $requirements += [ordered]@{ name = $name; sha256 = (Get-FileHash -LiteralPath (Join-Path $DependencyBin $name)).Hash.ToLowerInvariant() }
}
$encoding = New-Object Text.UTF8Encoding($false)
[IO.File]::WriteAllText((Join-Path $output 'package.json'), ([ordered]@{schemaVersion=1;targetVersion='4.60.30.33676';files=$files;requirements=$requirements} | ConvertTo-Json -Depth 8), $encoding)
[IO.File]::WriteAllText((Join-Path $project 'validation-build.txt'), ($validation -join [Environment]::NewLine), $encoding)
$notices = "QRCoder 1.4.3`r`n" + [IO.File]::ReadAllText((Join-Path $tools 'QRCoder.LICENSE.txt')) +
    "`r`nMono.Cecil 0.11.6 (build tooling)`r`n" + [IO.File]::ReadAllText((Join-Path $tools 'Mono.Cecil.LICENSE.txt'))
[IO.File]::WriteAllText((Join-Path $output 'THIRD-PARTY-NOTICES.txt'), $notices, $encoding)
Write-Output "Package created: $output"
