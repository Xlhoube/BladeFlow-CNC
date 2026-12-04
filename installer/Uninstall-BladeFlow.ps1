param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\BladeFlowCNC'),
    [switch]$PurgeSettings
)

$ErrorActionPreference = 'Stop'

Write-Host '==> A desinstalar BladeFlow CNC...' -ForegroundColor Cyan

$desktopLink = Join-Path ([Environment]::GetFolderPath('Desktop')) 'BladeFlow CNC.lnk'
if (Test-Path $desktopLink) { Remove-Item $desktopLink -Force }

$startMenuDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'BladeFlow CNC'
if (Test-Path $startMenuDir) { Remove-Item $startMenuDir -Recurse -Force }

if (Test-Path $InstallDir) {
    Remove-Item $InstallDir -Recurse -Force
    Write-Host "Pasta da aplicação removida: $InstallDir" -ForegroundColor Green
}

$settingsDir = Join-Path $env:LOCALAPPDATA 'BladeFlowCNC'
if ($PurgeSettings -and (Test-Path $settingsDir)) {
    Remove-Item $settingsDir -Recurse -Force
    Write-Host "Definições removidas: $settingsDir" -ForegroundColor Yellow
} else {
    Write-Host "As definições do utilizador foram preservadas em: $settingsDir\settings.json" -ForegroundColor Gray
}

Write-Host '[CONCLUÍDO] Desinstalação terminada.' -ForegroundColor Green
