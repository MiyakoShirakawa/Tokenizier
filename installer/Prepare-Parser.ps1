[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$stage=Split-Path -Parent $PSScriptRoot
$linkerArchive=Join-Path $stage 'tools\ilrepack.2.0.44.nupkg'
$linker=Join-Path $stage 'tools\ILRepack.exe'
if((Get-FileHash -LiteralPath $linkerArchive -Algorithm SHA256).Hash -ine 'baa381c5e17130aa80851c4407327725386b0b8d4e91985484b458ef86f63b0c'){throw 'Linker archive hash mismatch.'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
if(!(Test-Path -LiteralPath $linker)){
 $linkerZip=[IO.Compression.ZipFile]::OpenRead($linkerArchive)
 try{[IO.Compression.ZipFileExtensions]::ExtractToFile($linkerZip.GetEntry('tools/ILRepack.exe'),$linker,$false)}finally{$linkerZip.Dispose()}
}
if((Get-FileHash -LiteralPath $linker -Algorithm SHA256).Hash -ine 'cbe6df8661c45d710f4168ec527923520581b9ef0113478dde3650d7ec7231ba'){throw 'Linker hash mismatch.'}
$archive=Join-Path $stage 'tools\dnlib.4.5.0.nupkg'
$parser=Join-Path $stage 'tools\dnlib.dll'
$expected='97ef5328d1d1703924c48d9cd1d45b7227fe3836e116dcded623b6a0dbd52c23'
if((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ine '63bc2f9579568204cc8b30fa9f6700a231bcf868a8032e09118887af3eafee58'){throw 'Metadata parser archive hash mismatch.'}
if(Test-Path -LiteralPath $parser){
 if((Get-FileHash -LiteralPath $parser -Algorithm SHA256).Hash -ine $expected){throw 'Metadata parser hash mismatch.'}
 return
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip=[IO.Compression.ZipFile]::OpenRead($archive)
try {
 $entry=$zip.GetEntry('lib/net45/dnlib.dll')
 if($null -eq $entry -or $entry.Length -ne 1179136){throw 'Metadata parser archive entry mismatch.'}
 $input=$entry.Open();$output=New-Object IO.MemoryStream
 try{$input.CopyTo($output);$bytes=$output.ToArray()}finally{$input.Dispose();$output.Dispose()}
 $sha=[Security.Cryptography.SHA256]::Create()
 try{$hash=[BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','').ToLowerInvariant()}finally{$sha.Dispose()}
 if($hash -ne $expected){throw 'Metadata parser archive content mismatch.'}
 $file=[IO.File]::Open($parser,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
 try{$file.Write($bytes,0,$bytes.Length);$file.Flush($true)}finally{$file.Dispose()}
}finally{$zip.Dispose()}
