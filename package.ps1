param(
    [string]$Version = '0.7.19',
    [switch]$KeepOldReleases
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$publishStage = Join-Path $env:LOCALAPPDATA "BladeFlowCNC\publish_stage\BladeFlow_v$version"
$releaseRoot = Join-Path $root 'release'
$releaseDir = Join-Path $releaseRoot "BladeFlow_v$version"
$zipPath = Join-Path $releaseRoot "BladeFlow_CNC_v${version}_win-x64.zip"

Write-Host '==> Step A: Staging and building frontend on local NTFS...' -ForegroundColor Cyan
$stage = Join-Path $env:LOCALAPPDATA 'BladeFlowCNC\frontend_stage'
New-Item -ItemType Directory -Force -Path $stage | Out-Null
Copy-Item -Path (Join-Path $root 'frontend\*') -Destination $stage -Recurse -Force -Exclude 'node_modules','dist'
Push-Location $stage
if (-not (Test-Path 'node_modules')) { npm install; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE } }
npm run build
if ($LASTEXITCODE -ne 0) { Pop-Location; exit $LASTEXITCODE }
Pop-Location

$distDest = Join-Path $root 'frontend\dist'
if (Test-Path $distDest) { Remove-Item $distDest -Recurse -Force }
New-Item -ItemType Directory -Force -Path $distDest | Out-Null
Copy-Item -Path (Join-Path $stage 'dist\*') -Destination $distDest -Recurse -Force

Write-Host '==> Step B: Running BladeFlow.Core unit tests...' -ForegroundColor Cyan
& $dotnet test (Join-Path $root 'tests\BladeFlow.Core.Tests\BladeFlow.Core.Tests.csproj') --verbosity minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host '==> Step C: Publishing self-contained win-x64 release...' -ForegroundColor Cyan
if (Test-Path $publishStage) { Remove-Item $publishStage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $publishStage | Out-Null

& $dotnet publish (Join-Path $root 'src\BladeFlow.App\BladeFlow.App.csproj') `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishReadyToRun=false `
    -o $publishStage `
    --verbosity minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host '==> Step D: Copying installer scripts and validation guide...' -ForegroundColor Cyan
Copy-Item -Path (Join-Path $root 'installer\Install-BladeFlow.ps1') -Destination $publishStage -Force
Copy-Item -Path (Join-Path $root 'installer\Uninstall-BladeFlow.ps1') -Destination $publishStage -Force
Copy-Item -Path (Join-Path $root 'installer\Instalar_BladeFlow.bat') -Destination $publishStage -Force
Copy-Item -Path (Join-Path $root 'docs\GUIA_INSTALACAO_VALIDACAO.md') -Destination $publishStage -Force

Write-Host '==> Step E: Mirroring package to release\ and building ZIP...' -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null
& robocopy $publishStage $releaseDir /MIR /R:3 /W:1 /NP /NFL /NDL | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy mirror failed with exit code $LASTEXITCODE" }
$global:LASTEXITCODE = 0

if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path (Join-Path $publishStage '*') -DestinationPath $zipPath -CompressionLevel Optimal

Write-Host '==> Step F: Checking optional Inno Setup compiler...' -ForegroundColor Cyan
$iscc = Get-Command iscc.exe -ErrorAction SilentlyContinue
if (-not $iscc) {
    $progIscc = Get-ChildItem 'C:\Program Files (x86)\Inno Setup*\ISCC.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($progIscc) { $iscc = $progIscc.FullName }
} else {
    $iscc = $iscc.Source
}
if ($iscc) {
    & $iscc (Join-Path $root 'installer\BladeFlow.iss')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} else {
    Write-Host '  iscc.exe not installed; skipping .exe setup compilation (Instalar_BladeFlow.bat + ZIP ready).' -ForegroundColor DarkGray
}

Write-Host '==> Step G: Verifying packaged outputs...' -ForegroundColor Cyan
$exe = Join-Path $releaseDir 'BladeFlow.App.exe'
$bytes = [System.IO.File]::ReadAllBytes($exe)
$peOff = [BitConverter]::ToInt32($bytes, 0x3C)
$machine = [BitConverter]::ToUInt16($bytes, $peOff + 4)

$checks = @(
    @{ Name = 'BladeFlow.App.exe'; Ok = (Test-Path $exe) },
    @{ Name = 'PE x64 (0x8664)'; Ok = ($machine -eq 0x8664) },
    @{ Name = 'coreclr.dll (self-contained)'; Ok = (Test-Path (Join-Path $releaseDir 'coreclr.dll')) },
    @{ Name = 'wwwroot/index.html'; Ok = (Test-Path (Join-Path $releaseDir 'wwwroot\index.html')) },
    @{ Name = 'samples/X9/EightAxis.ini'; Ok = (Test-Path (Join-Path $releaseDir 'samples\TPSParameters_X9\EightAxis.ini')) },
    @{ Name = 'samples/S2/EightAxis.ini'; Ok = (Test-Path (Join-Path $releaseDir 'samples\TPSParameters_S2\EightAxis.ini')) },
    @{ Name = 'Parameter Library/X9/EightAxis.ini'; Ok = (Test-Path (Join-Path $releaseDir 'Parameter Library\TPSParameters_X9\EightAxis.ini')) },
    @{ Name = 'Parameter Library/S2/EightAxis.ini'; Ok = (Test-Path (Join-Path $releaseDir 'Parameter Library\TPSParameters_S2\EightAxis.ini')) },
    @{ Name = 'Parameter Library/CZ/EightAxis.ini'; Ok = (Test-Path (Join-Path $releaseDir 'Parameter Library\TPSParameters_CZ\EightAxis.ini')) },
    @{ Name = 'gts.dll (64-bit motion)'; Ok = (Test-Path (Join-Path $releaseDir 'gts.dll')) },
    @{ Name = 'Instalar_BladeFlow.bat'; Ok = (Test-Path (Join-Path $releaseDir 'Instalar_BladeFlow.bat')) },
    @{ Name = 'GUIA_INSTALACAO_VALIDACAO.md'; Ok = (Test-Path (Join-Path $releaseDir 'GUIA_INSTALACAO_VALIDACAO.md')) },
    @{ Name = 'ZIP Archive'; Ok = (Test-Path $zipPath) }
)

foreach ($c in $checks) {
    $status = if ($c.Ok) { 'PASS' } else { 'FAIL' }
    Write-Host ("  [{0}] {1}" -f $status, $c.Name)
    if (-not $c.Ok) { throw "Verification failed: $($c.Name)" }
}

if (-not $KeepOldReleases) {
    Write-Host "==> Step H: Pruning older versions from release\ and publish_stage..." -ForegroundColor Cyan
    $removedCount = 0
    $currentDirName = "BladeFlow_v$Version"
    $currentZipName = "BladeFlow_CNC_v${Version}_win-x64.zip"
    $currentExeName = "BladeFlow_Setup_v$Version.exe"

    if (Test-Path $releaseRoot) {
        Get-ChildItem -Path $releaseRoot | Where-Object {
            ($_.PSIsContainer -and $_.Name -like 'BladeFlow_v*' -and $_.Name -ne $currentDirName) -or
            (-not $_.PSIsContainer -and $_.Name -like 'BladeFlow_CNC_v*_win-x64.zip' -and $_.Name -ne $currentZipName) -or
            (-not $_.PSIsContainer -and $_.Name -like 'BladeFlow_Setup_v*.exe' -and $_.Name -ne $currentExeName)
        } | ForEach-Object {
            try {
                Remove-Item $_.FullName -Recurse -Force -ErrorAction Stop
                $removedCount++
            }
            catch {
                Write-Warning "Could not remove old release item '$($_.Name)': $($_.Exception.Message)"
            }
        }
    }

    $stageRoot = Join-Path $env:LOCALAPPDATA 'BladeFlowCNC\publish_stage'
    if (Test-Path $stageRoot) {
        Get-ChildItem -Path $stageRoot -Directory -Filter 'BladeFlow_v*' | Where-Object {
            $_.Name -ne $currentDirName
        } | ForEach-Object {
            try {
                Remove-Item $_.FullName -Recurse -Force -ErrorAction Stop
                $removedCount++
            }
            catch {
                Write-Warning "Could not remove old publish_stage item '$($_.Name)': $($_.Exception.Message)"
            }
        }
    }

    Write-Host ("  Pruned {0} old release item(s)." -f $removedCount) -ForegroundColor DarkGray
}

$zipMb = [Math]::Round((Get-Item $zipPath).Length / 1MB, 2)
Write-Host ("Package ready: {0} ({1} MB)" -f $zipPath, $zipMb) -ForegroundColor Green
