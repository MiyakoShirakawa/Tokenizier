[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
& (Join-Path $PSScriptRoot 'Prepare-Parser.ps1')
$stage=Split-Path -Parent $PSScriptRoot
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$release=Join-Path $stage 'release'
[void][IO.Directory]::CreateDirectory($release)
$parser=Join-Path $stage 'tools\dnlib.dll'
$parserLicense=Join-Path $stage 'tools\dnlib.LICENSE.txt'
if((Get-FileHash -LiteralPath $parser -Algorithm SHA256).Hash -ine '97ef5328d1d1703924c48d9cd1d45b7227fe3836e116dcded623b6a0dbd52c23') {throw 'Metadata parser hash mismatch.'}
if((Get-FileHash -LiteralPath $parserLicense -Algorithm SHA256).Hash -ine 'ca38b47f5ec8b884d20d42a82b680e100df4edb4a5b45639349fcf2780651a16') {throw 'Metadata parser license mismatch.'}
& (Join-Path $PSScriptRoot 'tests\SfaSettingsTests.ps1')
if($LASTEXITCODE -ne 0){throw 'Settings acceptance failed.'}
$exe=Join-Path $release 'SFA安全认证补丁.exe'
$intermediate=Join-Path $PSScriptRoot 'obj\linker'
[void][IO.Directory]::CreateDirectory($intermediate)
$primary=Join-Path $intermediate ([IO.Path]::GetFileName($exe))
$sources=@('InstallerEngine.cs','InstallerWindow.cs','PathGuard.cs','SfaSettings.cs','PreviousInstallationRecovery.cs','InstallationUpdate.cs' | ForEach-Object {Join-Path $PSScriptRoot ('src\'+$_)})
$sources+=@(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -File | Where-Object {$_.Name -like 'NativeSettings*.cs' -or $_.Name -like 'Protected*.cs'} | Sort-Object Name | ForEach-Object {$_.FullName})
$refs=@('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','System.Xml.dll' | ForEach-Object {'/reference:'+(Join-Path $framework $_)})
$refs+=('/reference:'+$parser)
$resources=@(('/resource:'+$parserLicense+',Bridge.SfaPatch.dnlib.LICENSE.txt'))
& (Join-Path $framework 'csc.exe') /nologo /target:winexe /platform:x64 /optimize+ /warnaserror+ ('/out:'+$primary) ('/win32manifest:'+(Join-Path $PSScriptRoot 'src\installer.manifest')) @refs @resources @sources
if($LASTEXITCODE -ne 0){throw 'Settings application compilation failed.'}
& (Join-Path $stage 'tools\ILRepack.exe') ('/out:'+$exe) /target:winexe /internalize /ndebug /skipconfig ('/targetplatform:v4,'+$framework) $primary $parser
if($LASTEXITCODE -ne 0){throw 'Settings application linking failed.'}
$record=[ordered]@{file=[IO.Path]::GetFileName($exe);sha256=(Get-FileHash -LiteralPath $exe).Hash.ToLowerInvariant();scope='native-settings-and-verified-predecessor-restoration';modifiesNativeAssemblies=$true;restoresPreviousAssemblies=$true;patchesNativeAssemblies=$false;ruleSelection='static-reader-contract';parserBinding='linked-into-application';buildLinker=[ordered]@{name='ILRepack';version='2.0.44';sha256=(Get-FileHash -LiteralPath (Join-Path $stage 'tools\ILRepack.exe')).Hash.ToLowerInvariant()};linkedParser=[ordered]@{name='dnlib';sha256=(Get-FileHash -LiteralPath $parser).Hash.ToLowerInvariant();licenseSha256=(Get-FileHash -LiteralPath $parserLicense).Hash.ToLowerInvariant()};source=@($sources|ForEach-Object {[ordered]@{path=$_.Substring($stage.Length+1);sha256=(Get-FileHash -LiteralPath $_).Hash.ToLowerInvariant()}})}
[IO.File]::WriteAllText((Join-Path $release 'installer-package.json'),($record|ConvertTo-Json -Depth 6),(New-Object Text.UTF8Encoding($false)))
Write-Output ('Built: '+$exe)
Write-Output ('SHA-256: '+$record.sha256)
