<#
.SYNOPSIS
Validates native settings discovery against offline PE/CIL inputs.
.DESCRIPTION
Inputs are parsed as bytes. Mutated vendor PE images stay in memory and are never
loaded into the CLR or executed. Original files and registry/configuration stay
unchanged. The local default inputs can be overridden with the four parameters.
.EXAMPLE
.\NativeSettingsRulesTests.ps1 -GuiPath C:\Offline\ISTAGUI.exe -CorePath C:\Offline\RheingoldCoreFramework.dll -ProgrammingPath C:\Offline\RheingoldProgramming.dll
#>
[CmdletBinding()]
param(
    [string]$GuiPath,
    [string]$CorePath,
    [string]$ProgrammingPath,
    [string]$ProtectedRoot
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
& (Join-Path (Split-Path -Parent $PSScriptRoot) 'Prepare-Parser.ps1')
$installerRoot=Split-Path -Parent $PSScriptRoot
$projectRoot=Split-Path -Parent $installerRoot
$frameworkRoot=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$outputRoot=Join-Path $installerRoot 'obj\native-rules-tests'
[void][IO.Directory]::CreateDirectory($outputRoot)
$dnlib=Join-Path $projectRoot 'tools\dnlib.dll'
$references=@('System.dll','System.Core.dll','System.Xml.dll','System.Web.Extensions.dll' | ForEach-Object { '/reference:'+(Join-Path $frameworkRoot $_) })
$sources=@(Get-ChildItem -LiteralPath (Join-Path $installerRoot 'src') -Filter 'NativeSettings*.cs' -File | ForEach-Object { $_.FullName })
$sources+=@(Get-ChildItem -LiteralPath (Join-Path $installerRoot 'src') -Filter 'Protected*.cs' -File | ForEach-Object { $_.FullName })
if($sources.Count -eq 0) { throw 'Native settings discovery sources are missing.' }
$sources+=Join-Path $PSScriptRoot 'NativeSettingsRulesTests.cs'
$exe=Join-Path $outputRoot 'NativeSettingsRules.Tests.exe'
& (Join-Path $frameworkRoot 'csc.exe') /nologo /target:exe /platform:x64 /optimize+ /warnaserror+ /main:NativeSettingsRulesTests ('/out:'+$exe) ('/reference:'+$dnlib) @references @sources
if($LASTEXITCODE -ne 0) { throw 'Native rules tests compilation failed.' }
Copy-Item -LiteralPath $dnlib -Destination (Join-Path $outputRoot 'dnlib.dll') -Force
$oldGui=$env:SFA_TEST_GUI;$oldCore=$env:SFA_TEST_CORE;$oldProgramming=$env:SFA_TEST_PROGRAMMING;$oldProtected=$env:SFA_TEST_PROTECTED_ROOT
try {
    if($GuiPath) { $env:SFA_TEST_GUI=(Resolve-Path -LiteralPath $GuiPath).ProviderPath }
    if($CorePath) { $env:SFA_TEST_CORE=(Resolve-Path -LiteralPath $CorePath).ProviderPath }
    if($ProgrammingPath) { $env:SFA_TEST_PROGRAMMING=(Resolve-Path -LiteralPath $ProgrammingPath).ProviderPath }
    if($ProtectedRoot) { $env:SFA_TEST_PROTECTED_ROOT=(Resolve-Path -LiteralPath $ProtectedRoot).ProviderPath }
    elseif(-not $env:SFA_TEST_PROTECTED_ROOT) {
        $workspaceRoot=Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $projectRoot))
        $candidate=Join-Path $workspaceRoot 'IstaManualAuth\analysis\ista-45530-spcl'
        if(Test-Path -LiteralPath $candidate -PathType Container) { $env:SFA_TEST_PROTECTED_ROOT=$candidate }
    }
    & $exe (Join-Path $outputRoot 'native-rules-tests.json')
    if($LASTEXITCODE -ne 0) { throw 'Native rules offline tests failed.' }
} finally {
    $env:SFA_TEST_GUI=$oldGui;$env:SFA_TEST_CORE=$oldCore;$env:SFA_TEST_PROGRAMMING=$oldProgramming;$env:SFA_TEST_PROTECTED_ROOT=$oldProtected
}
