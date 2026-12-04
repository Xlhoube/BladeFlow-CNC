# MEMORY.md — BladeFlow CNC

## Project Identity
- **Name:** BladeFlow CNC
- **Goal:** Standalone offline Windows desktop CNC studio (C# .NET 8 + native WebView2 React/Tailwind) to control **TPS X9 2516** and **TPS S2** flatbed cutters via **Googoltech GTS-PCIe** (`gts.dll` + `GA1-400-ACC2-R`), replacing TPS Studio with a single-screen intuitive workflow.
- **Version:** v0.4.0
- **Start Date:** 2026-12-03
- **Last Session:** 2026-12-04
- **Deploy Environment:** Windows 10/11 standalone 64-bit desktop executable (`BladeFlow.App.exe`)
- **Risk Level:** High (Industrial CNC motion hardware — monitor-only default, speed cap, Dry-Run `Corte no Ar` & 20 Hz safety watchdog active)

## Hardware & SDK Stack
- **Machines:** TPS X9 2516 (2500×1600 mm, Triple Head, Router, Air Division, Tape Conveyor) & TPS S2 (900×620 mm / 400×600 mm, Auto-feed & CCD).
- **Motion Hardware:** Googoltech GTS-PCIe (64-bit `gts.dll`) + GA1-400-ACC2-R terminal board.
- **Camera:** Hikvision Industrial CCD (`MVCameraControl.dll` + OpenCV + `libzbar64-0.dll`).
- **Spindle / Aux:** Managed RS-485 Modbus RTU (`System.IO.Ports`) + GTS DO relay fallback.
- **Config Compatibility:** Direct import of TPS `TPSParameters\` folder (`EightAxis.ini`, `MaterialInfo.lib`, `ToolInfo.lib`, `CameraPara.ini`, `HeightMap.ini`, `TPSTechEightAxis.cfg`, `tps_extmdl.cfg`).

## Architecture & Roadmap
- **Architecture:** Option A — .NET 8 x64 (`BladeFlow.Core` + `BladeFlow.App` WinForms/WebView2) + React/TypeScript/Tailwind (`frontend/`) served offline via `SetVirtualHostNameToFolderMapping` (`https://bladeflow.local`).
- **Build Notes (Google Drive Workspace):** `Directory.Build.props` redirects `BaseIntermediateOutputPath` to `%LOCALAPPDATA%\BladeFlowCNC\obj\$(MSBuildProjectName)\` to avoid `CreateAppHost` `MemoryMappedFile` file-locking on Google Drive (`G:\`). `build.ps1` stages `frontend/` in `%LOCALAPPDATA%\BladeFlowCNC\frontend_stage\` for `npm install && npm run build` and copies `dist/` back to `frontend/dist/`.
- **Phases:**
  1. Phase 1 (`v0.1.0`): Foundation, TPSParameters parser, DXF/PLT/SVG/PDF/AI/G-Code importers, toolpath planner, virtual simulator, single-screen PT-PT UI. **(Done)**
  2. Phase 2 (`v0.2.0`): Live 64-bit `gts.dll` P/Invoke bridge (`IGtsApi`, `NativeGtsApi`, `GtsMotionController`), 20 Hz safety watchdog, monitor-only commissioning mode, speed clamping, Z-first homing, manual jog, 16-bit DI/DO diagnostics, vacuum & conveyor control. **(Done)**
  3. Phase 3 (`v0.3.0`): GTS Look-Ahead interpolation (`GT_SetCrdPrm`/`GT_InitLookAhead`/`GT_LnXYZ`), continuous tangential angle unwrapping (`UnwrapAngleDeg`), HeightMap Z compensation, AKI automatic tool height probe, managed RS-485 Modbus RTU spindle (`ModbusSpindleController`), multi-sheet conveyor repetition, and `Corte no Ar` (Dry-Run). **(Done — 26/26 unit tests passing + x64 Release `.exe` built)**
  4. Phase 4 (`v0.4.0`): Hikvision CCD camera live feed (`MvCameraControl.dll`) & automatic registration mark alignment. **(Done — 31/31 unit tests passing + x64 Release built in `release\BladeFlow_v0.4.0\`)**
  5. Phase 5: Progressive physical validation on X9 & S2 + installer packaging.

## Session Logs
- [2026-12-03] | Initial Bootstrap | Chose Option A (.NET 8 + WebView2 + React/Tailwind) for offline standalone Windows `.exe` with zero browser dependency. | Hardware `gts.dll` execution deferred to Phase 2 after offline simulator validation. | TPS Studio stores all machine calibrations in plain-text `.ini`/`.cfg`/`.lib` files under `TPSParameters\`.
- [2026-12-03] | Phase 1 Complete | Implemented `BladeFlow.Core` (TPS parser, DXF/PLT/SVG/PDF/AI/G-Code importers, tangential toolpath planner, `SimulatedMotionController`, `GtsNativeBridge`), `frontend/` React UI in PT-PT, and `BladeFlow.App` WebView2 desktop host. Added `Directory.Build.props` and `build.ps1` for Google Drive NTFS build compatibility. | Chrome DevTools MCP (`DevToolsActivePort`) was unavailable for headless browser verification; live UI to be visually verified via `BladeFlow.App.exe`. | Separating `obj/` and `node_modules/` onto local NTFS prevents Google Drive virtual FS lock/tar errors.
- [2026-12-03] | Phase 2 Complete | Confirmed `TPSCuttingStudio.exe` is 64-bit PE32+ (`0x8664`); set `BladeFlow.App` to `x64`, implemented `IGtsApi`/`NativeGtsApi`/`GtsMotionController` with 20 Hz watchdog, monitor-only commissioning mode, speed cap, Z-first homing, configurable DI/DO polarity, and 16-bit DI/DO diagnostics UI (`v0.2.0`). | Look-Ahead cutting & AKI deferred to Phase 3; physical CNC card tests require running on the machine PC with `gts.dll`. | Default `HardwareSafetyOptions` keeps `MonitorOnly = true`, `SpeedLimitPercent = 10`, `EStopActiveLow = true`, and `OutputsActiveLow = true`.
- [2026-12-04] | Phase 3 Complete | Added `TCrdPrm` & Look-Ahead `gts.dll` bindings, continuous tangential unwrapping, real GTS `ExecutePlanAsync` with `DryRun` (`Corte no Ar`), `RepeatCount` + `ConveyorAdvanceMm`, AKI `MeasureToolHeightAsync`, and managed `ModbusSpindleController` (`System.IO.Ports`) + UI controls (`v0.3.0`). | Hikvision CCD (`MVCameraControl.dll`) live feed deferred to Phase 4; physical CNC cutting commissioning starts with `Corte no Ar` at `10%`. | Managed Modbus RTU avoids 32/64-bit `modbus.dll` mismatch while supporting optional COM port VFD control.
- [2026-12-04] | Phase 4 Complete | Implemented 64-bit `MvCameraControl.dll` P/Invoke bridge (`HikvisionNativeBridge`, `HikvisionCameraService`), offline `SimulatedCameraService`, managed sub-pixel circular `RegistrationMarkDetector`, 2-point similarity / N>=3 least-squares `ContourAlignmentSolver`, `RegistrationScanCoordinator`, RPC methods in `BridgeDispatcher`, and live Mono8 CCD canvas + alignment UI (`v0.4.0`). Built isolated x64 Release in `release\BladeFlow_v0.4.0\` (existing `BladeFlow.App.exe` PID `35940` held lock on default `bin\Release`). | Physical Hikvision camera + `gts.dll` commissioning (Phase 5) remains pending on machine PC; no OpenCV native dependency needed. | Pure managed BFS + intensity-weighted centroid avoids native DLL bloat while delivering sub-pixel mark detection and real-time alignment telemetry.
