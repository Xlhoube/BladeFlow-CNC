# MEMORY.md — BladeFlow CNC

## Project Identity
- **Name:** BladeFlow CNC
- **Goal:** Standalone offline Windows desktop CNC studio (C# .NET 8 + native WebView2 React/Tailwind) to control **TPS X9 2516** and **TPS S2** flatbed cutters via **Googoltech GTS-PCIe** (`gts.dll` + `GA1-400-ACC2-R`), replacing TPS Studio with a single-screen intuitive workflow.
- **Version:** v0.1.0
- **Start Date:** 2026-12-03
- **Last Session:** 2026-12-03
- **Deploy Environment:** Windows 10/11 standalone desktop executable (`BladeFlow.App.exe`)
- **Risk Level:** High (Industrial CNC motion hardware — simulation-first safety interlocks required)

## Hardware & SDK Stack
- **Machines:** TPS X9 2516 (2500×1600 mm, Triple Head, Router, Air Division, Tape Conveyor) & TPS S2 (900×620 mm / 400×600 mm, Auto-feed & CCD).
- **Motion Hardware:** Googoltech GTS-PCIe + GA1-400-ACC2-R terminal board (`gts.dll`).
- **Camera:** Hikvision Industrial CCD (`MVCameraControl.dll` + OpenCV + `libzbar64-0.dll`).
- **Spindle / Aux:** Modbus (`modbus.dll`).
- **Config Compatibility:** Direct import of TPS `TPSParameters\` folder (`EightAxis.ini`, `MaterialInfo.lib`, `ToolInfo.lib`, `CameraPara.ini`, `HeightMap.ini`, `TPSTechEightAxis.cfg`, `tps_extmdl.cfg`).

## Architecture & Roadmap
- **Architecture:** Option A — .NET 8 (`BladeFlow.Core` + `BladeFlow.App` WinForms/WebView2) + React/TypeScript/Tailwind (`frontend/`) served offline via `SetVirtualHostNameToFolderMapping` (`https://bladeflow.local`).
- **Build Notes (Google Drive Workspace):** `Directory.Build.props` redirects `BaseIntermediateOutputPath` to `%LOCALAPPDATA%\BladeFlowCNC\obj\$(MSBuildProjectName)\` to avoid `CreateAppHost` `MemoryMappedFile` file-locking on Google Drive (`G:\`). `build.ps1` stages `frontend/` in `%LOCALAPPDATA%\BladeFlowCNC\frontend_stage\` for `npm install && npm run build` and copies `dist/` back to `frontend/dist/`.
- **Phases:**
  1. Phase 1 (`v0.1.0`): Foundation, TPSParameters parser, DXF/PLT/SVG/PDF/AI/G-Code importers, toolpath planner, virtual simulator, single-screen PT-PT UI. **(Done — 10/10 unit tests passing + Release `.exe` built; browser subagent skipped due to missing Chrome `DevToolsActivePort`)**
  2. Phase 2: Live `gts.dll` P/Invoke hardware connection, safety interlocks, homing, jog, vacuum, conveyor.
  3. Phase 3: Real cutting execution (Look-Ahead interpolation, tangential knife, HeightMap Z compensation, Modbus spindle).
  4. Phase 4: Hikvision CCD camera live feed & automatic registration mark alignment.
  5. Phase 5: Progressive physical validation on X9 & S2 + installer packaging.

## Session Logs
- [2026-12-03] | Initial Bootstrap | Chose Option A (.NET 8 + WebView2 + React/Tailwind) for offline standalone Windows `.exe` with zero browser dependency. | Hardware `gts.dll` execution deferred to Phase 2 after offline simulator validation. | TPS Studio stores all machine calibrations in plain-text `.ini`/`.cfg`/`.lib` files under `TPSParameters\`.
- [2026-12-03] | Phase 1 Complete | Implemented `BladeFlow.Core` (TPS parser, DXF/PLT/SVG/PDF/AI/G-Code importers, tangential toolpath planner, `SimulatedMotionController`, `GtsNativeBridge`), `frontend/` React UI in PT-PT, and `BladeFlow.App` WebView2 desktop host. Added `Directory.Build.props` and `build.ps1` for Google Drive NTFS build compatibility. | Chrome DevTools MCP (`DevToolsActivePort`) was unavailable for headless browser verification; live UI to be visually verified via `BladeFlow.App.exe`. | Separating `obj/` and `node_modules/` onto local NTFS prevents Google Drive virtual FS lock/tar errors.
