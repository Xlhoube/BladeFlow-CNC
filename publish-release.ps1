param(
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [string]$Notes = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

$cleanVer = $Version.Trim().TrimStart('v', 'V')
if ([string]::IsNullOrWhiteSpace($Notes)) {
    $Notes = "Lançamento BladeFlow CNC v$cleanVer para Windows 64-bit (TPS X9 2516 e TPS S2)."
}

Write-Host "==> 1. A compilar e empacotar v$cleanVer..." -ForegroundColor Cyan
& (Join-Path $root 'package.ps1') -Version $cleanVer
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$zipPath = Join-Path $root "release\BladeFlow_CNC_v${cleanVer}_win-x64.zip"
if (-not (Test-Path $zipPath)) {
    throw "Pacote ZIP não encontrado em: $zipPath"
}

Write-Host '==> 2. A enviar código para origin/main...' -ForegroundColor Cyan
git push origin main
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "==> 3. A criar GitHub Release v$cleanVer com anexo..." -ForegroundColor Cyan
gh release create "v$cleanVer" $zipPath --title "BladeFlow CNC v$cleanVer" --notes $Notes
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "[CONCLUÍDO] Release v$cleanVer publicada no GitHub!" -ForegroundColor Green
