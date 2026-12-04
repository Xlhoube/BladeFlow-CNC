<p align="center">
  <img src="assets/bladeflow-logo.png" alt="BladeFlow CNC Logo" width="96" />
</p>

# BladeFlow CNC

**BladeFlow CNC** is an open-source, standalone Windows 64-bit desktop CNC studio built with C# (.NET 8 + WebView2) and React/Tailwind CSS to control **TPS X9**, **TPS S2 / S2+**, and **TPS CZ** cutting and routing systems via **Googoltech GTS-PCIe** (`gts.dll`) and **Hikvision Industrial CCD** (`MvCameraControl.dll`).

## Key Features & Safety Defaults

- **Built-In TPS Machine Library (Standard & Custom Table Sizes):** Includes presets for **TPS X9** (`1600×1200`, `2500×1600`, `2500×2500`, `3000×2000`, `3200×2500`), **TPS S2 / S2+** (`600×400`, `900×600`, `900×620`), and **TPS CZ** (`2500×1300`, `2500×1600`, `2500×2500`, `3000×2000`), plus custom table dimensions (`200–6000 mm`) and automatic startup detection of local `TPSParameters\` folders.
- **Operator Mode vs. Technician Mode:** Clean day-to-day **Modo Operador** hides commissioning checklists and hardware I/O polarity tuning, while **Modo Técnico** exposes full diagnostics and production sign-off.
- **Native Motion & Tangential Cutting:** 64-bit `gts.dll` P/Invoke bridge with Look-Ahead interpolation, continuous tangential angle unwrapping, Z-first homing, HeightMap compensation, AKI automatic tool height probing, and optional managed RS-485 Modbus RTU spindle control.
- **Vision Registration:** Live Hikvision Mono8 CCD feed, sub-pixel circular mark detection, and 2-point / N-point contour alignment solver.
- **Hardware Safety First:** Defaults to **Monitor-Only** mode on startup, **10% speed cap**, **Dry-Run (`Corte no Ar`)**, and a **20 Hz safety watchdog** with configurable active-low E-Stop/collision polarity.
- **TPS Compatibility & Offline Simulation:** Direct import of existing `TPSParameters\` configuration folders and a built-in virtual motion & camera simulator for offline job preparation.
- **Built-in Safe Updater:** Checks GitHub Releases for new versions and preserves machine-specific native DLLs (`gts.dll`, `MvCameraControl.dll`) during updates.

## Download & Installation

Pre-built Windows 64-bit (`win-x64`) self-contained packages are published on the [GitHub Releases](https://github.com/Xlhoube/BladeFlow-CNC/releases) page.

1. Download `BladeFlow_CNC_v<version>_win-x64.zip` from [Releases](https://github.com/Xlhoube/BladeFlow-CNC/releases).
2. Extract the archive and run `Instalar_BladeFlow.bat` (or `installer/Install-BladeFlow.ps1`).
3. Follow the on-machine 8-step commissioning wizard documented in [`docs/GUIA_INSTALACAO_VALIDACAO.md`](docs/GUIA_INSTALACAO_VALIDACAO.md).

## Building & Testing Locally

Requires **.NET 8 SDK (x64)** and **Node.js 20+** on Windows:

```powershell
# Build frontend, run unit tests, and compile Release desktop executable
.\build.ps1

# Run unit tests directly
dotnet test tests\BladeFlow.Core.Tests\BladeFlow.Core.Tests.csproj --verbosity minimal

# Build self-contained win-x64 release package
.\package.ps1 -Version 0.7.0
```

## Code Signing Policy

Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org).

### Team Roles

- **Authors:** `@Xlhoube` (repository owner and maintainer)
- **Reviewers:** `@Xlhoube` (all external pull requests are reviewed prior to merge)
- **Approvers:** `@Xlhoube` (release signing approver with GitHub 2FA enabled)

### Privacy Policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

- **Local Execution & Zero Telemetry:** BladeFlow CNC runs locally on the operator workstation with zero telemetry, analytics, crash reporting, or user/job data collection. Application settings, imported machine profiles, and commissioning records are stored strictly locally under `%LOCALAPPDATA%\BladeFlowCNC\`.
- **Optional Update Check:** The only optional network request performed by the application is a read-only HTTPS `GET` request to the public GitHub Releases API (`https://api.github.com/repos/Xlhoube/BladeFlow-CNC/releases/latest`) to check if a newer release is available, and downloading the release `.zip` archive only when explicitly triggered by the operator. Automatic startup update checks can be disabled at any time by setting `"autoCheckUpdates": false` in `%LOCALAPPDATA%\BladeFlowCNC\settings.json` or by running the workstation offline.
- When connecting to GitHub to check or download releases, GitHub's [General Privacy Statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) applies.

## License

BladeFlow CNC is open-source software licensed under the [MIT License](LICENSE).
