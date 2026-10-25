[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$installer=Split-Path -Parent $PSScriptRoot
$stage=Split-Path -Parent $installer
$output=Join-Path $installer 'obj\local-ci'
[void][IO.Directory]::CreateDirectory($output)
$result=[ordered]@{status='running';startedUtc=[DateTime]::UtcNow.ToString('o');finishedUtc=$null;steps=@();package=$null}
$current=$null
try {
 foreach($step in @(
  @{name='settings';path=(Join-Path $installer 'build.ps1')},
  @{name='predecessor';path=(Join-Path $PSScriptRoot 'PreviousInstallationRecoveryTests.ps1')},
  @{name='update';path=(Join-Path $PSScriptRoot 'InstallationUpdateTests.ps1')},
  @{name='cil';path=(Join-Path $PSScriptRoot 'ProtectedCilEvaluatorTests.ps1')}
 )) {
  $current=[ordered]@{name=$step.name;status='running';log=($step.name+'.txt')}
  $result.steps+=,$current
  & $step.path *> (Join-Path $output $current.log)
  if($LASTEXITCODE -ne 0){throw ('Local CI failed: '+$step.name)}
  $current.status='passed'
  Write-Output ('PASS '+$step.name)
 }
 $result.package=Get-Content -LiteralPath (Join-Path $stage 'release\installer-package.json') -Raw -Encoding UTF8|ConvertFrom-Json
 $result.status='passed'
}catch {
 if($null -ne $current){$current.status='failed'}
 $result.status='failed'
 throw
}finally {
 $result.finishedUtc=[DateTime]::UtcNow.ToString('o')
 [IO.File]::WriteAllText((Join-Path $output 'report.json'),($result|ConvertTo-Json -Depth 9),(New-Object Text.UTF8Encoding($false)))
}
Write-Output 'Local CI passed.'
