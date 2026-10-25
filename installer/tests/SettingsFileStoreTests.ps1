[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'SfaSettingsTests.ps1')
& (Join-Path $PSScriptRoot 'SfaSettingsTests.ps1') -Files
if($LASTEXITCODE -ne 0){throw 'Settings filesystem tests failed.'}
