[CmdletBinding()]
param(
    [string]$OriginalBin = '',
    [string]$SessionSource = ''
)
$ErrorActionPreference = 'Stop'
$projectPath = Split-Path -Parent $PSScriptRoot
$compilerPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$toolPath = Join-Path $projectPath 'tools\PatchRoutesTests.exe'
& $compilerPath /nologo /target:exe /platform:x64 /warnaserror+ ('/out:' + $toolPath) ('/reference:' + (Join-Path $projectPath 'tools\Mono.Cecil.dll')) (Join-Path $PSScriptRoot 'PatchRoutesTests.cs') (Join-Path $PSScriptRoot 'ProtectionRouteTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Static route test compilation failed.' }
$resolvedOrigBin = if ($OriginalBin) { $OriginalBin } else { Join-Path $projectPath 'inputs\originals' }
$originalVehicle = Join-Path $resolvedOrigBin 'RheingoldVehicleCommunication.dll'
$originalSession = if ($SessionSource) { $SessionSource } else { Join-Path $projectPath 'inputs\RheingoldSessionController.dll' }
$originalProgramming = Join-Path $resolvedOrigBin 'RheingoldProgramming.dll'
$originalFasta = Join-Path $resolvedOrigBin 'RheingoldFASTA.dll'
$manifest = Get-Content (Join-Path $projectPath 'dist\package.json') -Raw | ConvertFrom-Json
foreach ($original in @($originalVehicle, $originalSession, $originalProgramming, $originalFasta)) {
    $name = Split-Path -Leaf $original
    $entry = @($manifest.files | Where-Object { $_.name -eq $name })
    if ($entry.Count -ne 1 -or (Get-FileHash -LiteralPath $original -Algorithm SHA256).Hash -ine $entry[0].originalSha256) {
        throw "Static verification original hash mismatch: $name"
    }
}
& $toolPath (Join-Path $projectPath 'dist') 'E:\ISTA\TesterGUI\bin\Release' (Join-Path $projectPath 'evidence\staged-methods.txt') $originalVehicle $originalSession $originalProgramming $originalFasta
if ($LASTEXITCODE -ne 0) { throw 'Static route tests failed.' }
& python (Join-Path $PSScriptRoot 'ui_code_gate.py') --check-comments $projectPath --check-cs-ui (Join-Path $projectPath 'src\Localization.cs') (Join-Path $projectPath 'src\AuthWindow.cs') (Join-Path $projectPath 'src\NativeResultPresenter.cs') (Join-Path $projectPath 'installer\src\InstallerWindow.cs') (Join-Path $projectPath 'installer\src\CapsuleWindow.cs') (Join-Path $projectPath 'installer\src\InstallerEngine.cs')
if ($LASTEXITCODE -ne 0) { throw 'UI/code gate failed.' }
Write-Output 'PASS ui_code_gate zero comments and customer UI copy'
