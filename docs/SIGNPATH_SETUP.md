# SignPath Foundation Setup Guide (BladeFlow CNC)

This guide explains how to enable free open-source Windows Authenticode code signing for **BladeFlow CNC** using the [SignPath Foundation](https://signpath.org) and `.github/workflows/release.yml`.

## 1. Prerequisites

1. Repository `Xlhoube/BladeFlow-CNC` is **public** on GitHub.
2. [`LICENSE`](../LICENSE) (MIT) and [`README.md`](../README.md) (including the **Code Signing Policy**, Team Roles, and Privacy Policy) are committed on `main`.
3. Enable **Two-Factor Authentication (2FA)** on the `@Xlhoube` GitHub account (required for Approvers).

## 2. Apply to SignPath Foundation (OSS)

1. Open [https://signpath.org/oss-application](https://signpath.org/oss-application).
2. Submit the application with:
   - **Repository URL:** `https://github.com/Xlhoube/BladeFlow-CNC`
   - **License:** MIT (`https://github.com/Xlhoube/BladeFlow-CNC/blob/main/LICENSE`)
   - **Code Signing Policy URL:** `https://github.com/Xlhoube/BladeFlow-CNC#code-signing-policy`
   - **Description:** Open-source Windows 64-bit desktop CNC studio for TPS X9 2516 and TPS S2 flatbed cutters.

## 3. Configure SignPath Organization & Project (After Approval)

1. Accept the SignPath invitation and install the **SignPath GitHub App** on the `Xlhoube/BladeFlow-CNC` repository.
2. Create (or open) the SignPath project with slug `bladeflow-cnc` (or set a custom slug via the `SIGNPATH_PROJECT_SLUG` GitHub repository variable).
3. Configure an **Artifact Configuration** matching the `unsigned-binaries` ZIP artifact uploaded by `.github/workflows/release.yml`, signing **only**:
   - `BladeFlow.App.exe`
   - `BladeFlow.Core.dll`
4. Create a **Signing Policy** with slug `release-signing` (or set `SIGNPATH_SIGNING_POLICY_SLUG`) linked to the GitHub Actions trusted build configuration for `.github/workflows/release.yml`.
5. Generate an API token for the CI build user in SignPath.

## 4. Add GitHub Repository Secrets & Variables

In **GitHub → `Xlhoube/BladeFlow-CNC` → Settings → Secrets and variables → Actions**:

- **Secrets (required to enable signing):**
  - `SIGNPATH_API_TOKEN` — SignPath API token
  - `SIGNPATH_ORGANIZATION_ID` — SignPath Organization ID (UUID)
- **Variables (optional overrides):**
  - `SIGNPATH_PROJECT_SLUG` — defaults to `bladeflow-cnc`
  - `SIGNPATH_SIGNING_POLICY_SLUG` — defaults to `release-signing`

## 5. Test and Publish the First Signed Release

1. Go to **GitHub → Actions → Release (Build & SignPath) → Run workflow**:
   - Set `version` to `0.6.1-rc1` and leave `publish_release` unchecked (`false`).
   - Approve the signing request in SignPath if manual approval is configured, and verify the job succeeds with `Authenticode status for BladeFlow.App.exe: Valid`.
2. When ready to publish `v0.6.1` publicly:
   ```powershell
   git tag v0.6.1
   git push origin v0.6.1
   ```
   The workflow will build, sign `BladeFlow.App.exe` and `BladeFlow.Core.dll`, package `BladeFlow_CNC_v0.6.1_win-x64.zip` + `SHA256SUMS.txt`, and publish the GitHub Release automatically.
