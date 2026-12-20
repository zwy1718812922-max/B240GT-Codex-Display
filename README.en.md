# B240GT Codex Display

[简体中文](README.md) · English　[![Windows](https://github.com/zwy1718812922-max/B240GT-Codex-Display/actions/workflows/windows.yml/badge.svg)](https://github.com/zwy1718812922-max/B240GT-Codex-Display/actions/workflows/windows.yml)

Display Codex usage limits, reset times and the current task on the 480 × 480 LCD of a Valkyrie B240-GT liquid cooler. This independent Windows application sends frames over WinUSB.

**[Download for Windows x64](https://github.com/zwy1718812922-max/B240GT-Codex-Display/releases/latest/download/B240GT-Codex-Display-Setup.exe)** · [Release notes](https://github.com/zwy1718812922-max/B240GT-Codex-Display/releases/latest) · [SHA-256 checksum](https://github.com/zwy1718812922-max/B240GT-Codex-Display/releases/latest/download/SHA256.txt)

| Celestial Gold | Azure Mountains | Neon Reactor | Warm Paper | Solar Chrome |
| :---: | :---: | :---: | :---: | :---: |
| ![Celestial Gold](docs/themes/CelestialGold.gif) | ![Azure Mountains](docs/themes/AzureMountains.gif) | ![Neon Reactor](docs/themes/NeonReactor.gif) | ![Warm Paper](docs/themes/WarmPaper.gif) | ![Solar Chrome](docs/themes/SolarChrome.gif) |

The previews use sample data. The Windows interface is in Simplified Chinese.

## Install or upgrade

1. Check that the device ID is `VID_374A / PID_A005`. Exit Myth.Cool before connecting to the display.
2. Download and run `B240GT-Codex-Display-Setup.exe`. The installer includes the .NET runtime and requests administrator access to register display and recovery tasks. Installing over a previous version preserves settings, imported themes and the startup preference.
3. Click a theme to preview it and double-click to apply it. Use **系统 → 检查更新** to query the latest stable GitHub release. The app asks before opening the release page in your browser. Installation is manual.

To verify your download, compare the following output with `SHA256.txt` from the same release.

```powershell
(Get-FileHash .\B240GT-Codex-Display-Setup.exe -Algorithm SHA256).Hash
```

## Frame rate

Choose a mode in **系统 → 水冷屏帧率**. Changes take effect without restarting the background task.

| Mode | Behavior |
| --- | --- |
| 智能调节 · Adaptive (default) | Targets 3 FPS when idle, 8 while waiting or just after completion, and 15 during a task. Sustained load reduces the active target to 12. |
| 节能 · Efficient | Targets 3 FPS for animations. |
| 动画增强 · Enhanced | Targets 20 FPS when rendering and USB bandwidth allow. |
| 静态 · Static | Pauses animations and sends changed frames plus periodic keepalives. |

Static scenes automatically skip duplicate frames. A manual pet preview temporarily resumes animation. Measured FPS counts successful USB submissions over approximately two seconds. The display panel's physical refresh rate may differ.

## Data and compatibility

- The five bundled themes require a weekly limit without a five-hour limit. The app distinguishes a missing value (`--%`) from zero and keeps the most recent valid reading for the same account when updates fail.
- The app reads session logs, pet selection and sign-in data from `%USERPROFILE%\.codex` or `CODEX_HOME`. Online quota checks use local sign-in credentials to contact `chatgpt.com`. Changes to log formats or the online endpoint can affect readings.
- Task titles and token estimates come from the latest user task. Generation speed excludes tool execution and waiting time.

## Build and test

Use Windows x64, PowerShell 7 and the .NET 10 SDK. The animation preview runs without a USB display. Clear the live data checkbox to switch to demo mode.

```powershell
git clone https://github.com/zwy1718812922-max/B240GT-Codex-Display.git
cd B240GT-Codex-Display
dotnet run --project .\B240GT-Control\B240GT-Control.csproj -c Release -- --theme-test --theme CelestialGold
dotnet run --project .\tests\B240GT.Tests.csproj -c Release -- .\qa\render .\design-concepts\weekly
dotnet run --project .\tests\B240GT.Tests.csproj -c Release -- --calibration-ui .\qa\ui
dotnet run --project .\tests\B240GT.Tests.csproj -c Release -- --theme-preview-ui
.\Build-B240GT-Release.ps1
.\tests\SetupChecks.ps1
```

The installer and checksum are written to `release`. [Windows CI](.github/workflows/windows.yml) runs the tests and packages a build for each push to main and each pull request. See the [example themes](B240GT-Control/theme-kit/examples) and [JSON schema](B240GT-Control/theme-kit/b240gt-theme.schema.json).

## Feedback and license

[Report a bug](https://github.com/zwy1718812922-max/B240GT-Codex-Display/issues/new?template=bug.yml) · [Request device support](https://github.com/zwy1718812922-max/B240GT-Codex-Display/issues/new?template=device.yml)

Redact task titles, account data and private file paths. Never upload `auth.json`, access tokens or raw session logs.

Original code is available under the [MIT license](LICENSE). Third-party libraries, fonts, pet images and other third-party assets retain their own terms. See [third-party notices](THIRD-PARTY-NOTICES.md) and [font licenses](B240GT-Control/assets/fonts).
