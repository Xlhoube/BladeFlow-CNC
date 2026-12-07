param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\BladeFlowCNC')
)

$ErrorActionPreference = 'Stop'
$SourceDir = Split-Path -Parent $MyInvocation.MyCommand.Path

Write-Host '============================================================' -ForegroundColor Cyan
Write-Host '  Instalador BladeFlow CNC v0.7.33 (Windows 64-bit)' -ForegroundColor Cyan
Write-Host '============================================================' -ForegroundColor Cyan
Write-Host ''

if (-not (Test-Path (Join-Path $SourceDir 'BladeFlow.App.exe'))) {
    Write-Host '[ERRO] BladeFlow.App.exe não encontrado na pasta do instalador.' -ForegroundColor Red
    exit 1
}

Write-Host "A instalar ficheiros para: $InstallDir" -ForegroundColor Yellow
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null

Get-ChildItem -Path $SourceDir -Force | Where-Object {
    $_.Name -notin @('Install-BladeFlow.ps1', 'Instalar_BladeFlow.bat')
} | ForEach-Object {
    $dest = Join-Path $InstallDir $_.Name
    Copy-Item -Path $_.FullName -Destination $dest -Recurse -Force
}
Copy-Item -Path (Join-Path $SourceDir 'Uninstall-BladeFlow.ps1') -Destination (Join-Path $InstallDir 'Uninstall-BladeFlow.ps1') -Force -ErrorAction SilentlyContinue
Get-ChildItem -Path $InstallDir -Recurse -File -ErrorAction SilentlyContinue | Unblock-File -ErrorAction SilentlyContinue

Write-Host ''
Write-Host '==> A verificar WebView2 Runtime...' -ForegroundColor Cyan
$wv2Keys = @(
    'HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}',
    'HKLM:\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}',
    'HKCU:\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}'
)
$wv2Installed = $false
foreach ($k in $wv2Keys) {
    if (Test-Path $k) {
        $ver = (Get-ItemProperty -Path $k -ErrorAction SilentlyContinue).pv
        if ($ver) {
            Write-Host "  [OK] WebView2 Runtime detectado (versão $ver)." -ForegroundColor Green
            $wv2Installed = $true
            break
        }
    }
}
if (-not $wv2Installed) {
    Write-Host '  [AVISO] WebView2 Runtime não detectado no registo.' -ForegroundColor Yellow
    Write-Host '          Caso a interface não abra, instale o Evergreen Standalone Installer da Microsoft:' -ForegroundColor Yellow
    Write-Host '          https://developer.microsoft.com/en-us/microsoft-edge/webview2/' -ForegroundColor Gray
}

Write-Host ''
Write-Host '==> A procurar bibliotecas nativas 64-bit da máquina CNC...' -ForegroundColor Cyan

$gtsCandidates = @(
    (Join-Path $InstallDir 'gts.dll'),
    'C:\TPS\gts.dll',
    'C:\TPSStudio\gts.dll',
    'C:\TPSCuttingStudio\gts.dll',
    'C:\Windows\System32\gts.dll'
)
$gtsFound = $gtsCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($gtsFound) {
    Write-Host "  [OK] Googoltech gts.dll encontrada: $gtsFound" -ForegroundColor Green
} else {
    Write-Host '  [AVISO] gts.dll não encontrada nos locais habituais (normal fora do PC da máquina).' -ForegroundColor Yellow
    Write-Host '          No PC da máquina, seleccione a pasta TPSParameters no botão TPS da aplicação.' -ForegroundColor Gray
}

$mvCandidates = @(
    (Join-Path $InstallDir 'MvCameraControl.dll'),
    'C:\Program Files (x86)\Common Files\MVS\Runtime\Win64_x64\MvCameraControl.dll',
    'C:\Program Files\MVS\Runtime\Win64_x64\MvCameraControl.dll',
    'C:\Windows\System32\MvCameraControl.dll'
)
$mvFound = $mvCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($mvFound) {
    Write-Host "  [OK] Hikvision MvCameraControl.dll encontrada: $mvFound" -ForegroundColor Green
} else {
    Write-Host '  [AVISO] MvCameraControl.dll não encontrada nos locais habituais (instale o Hikvision MVS x64 no PC da máquina).' -ForegroundColor Yellow
}

Write-Host ''
Write-Host '==> A criar atalhos no Ambiente de Trabalho e Menu Iniciar...' -ForegroundColor Cyan
$exePath = Join-Path $InstallDir 'BladeFlow.App.exe'
$wsh = New-Object -ComObject WScript.Shell

$desktopLink = Join-Path ([Environment]::GetFolderPath('Desktop')) 'BladeFlow CNC.lnk'
$sc1 = $wsh.CreateShortcut($desktopLink)
$sc1.TargetPath = $exePath
$sc1.WorkingDirectory = $InstallDir
$sc1.Description = 'BladeFlow CNC — Controlo TPS X9 / S2'
$sc1.Save()

$startMenuDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'BladeFlow CNC'
New-Item -ItemType Directory -Force -Path $startMenuDir | Out-Null
$startLink = Join-Path $startMenuDir 'BladeFlow CNC.lnk'
$sc2 = $wsh.CreateShortcut($startLink)
$sc2.TargetPath = $exePath
$sc2.WorkingDirectory = $InstallDir
$sc2.Description = 'BladeFlow CNC — Controlo TPS X9 / S2'
$sc2.Save()

Write-Host ''
Write-Host '[CONCLUÍDO] BladeFlow CNC instalado com sucesso!' -ForegroundColor Green
Write-Host "Executável: $exePath" -ForegroundColor Gray
Write-Host "Atalho criado: $desktopLink" -ForegroundColor Gray
