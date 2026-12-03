$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

Write-Host '==> Staging and building frontend on local NTFS...' -ForegroundColor Cyan
$stage = Join-Path $env:LOCALAPPDATA 'BladeFlowCNC\frontend_stage'
New-Item -ItemType Directory -Force -Path $stage | Out-Null
Copy-Item -Path (Join-Path $root 'frontend\*') -Destination $stage -Recurse -Force -Exclude 'node_modules','dist'
Push-Location $stage
if (-not (Test-Path 'node_modules')) { npm install; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE } }
npm run build; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Pop-Location

$distDest = Join-Path $root 'frontend\dist'
New-Item -ItemType Directory -Force -Path $distDest | Out-Null
Copy-Item -Path (Join-Path $stage 'dist\*') -Destination $distDest -Recurse -Force

Write-Host '==> Running unit tests...' -ForegroundColor Cyan
& $dotnet test (Join-Path $root 'BladeFlow.sln') --verbosity minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host '==> Building Release desktop executable...' -ForegroundColor Cyan
& $dotnet build (Join-Path $root 'BladeFlow.sln') -c Release --verbosity minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host 'Build complete: src\BladeFlow.App\bin\Release\net8.0-windows\BladeFlow.App.exe' -ForegroundColor Green
