[English](README.md) | [简体中文](README.zh-CN.md)

<p align="center">
  <img src="docs/images/icon.png" alt="TopUpGuard icon" width="96" />
</p>

# TopUpGuard

[![CI](https://github.com/Wenjie-ddup/TopUpGuard/actions/workflows/ci.yml/badge.svg)](https://github.com/Wenjie-ddup/TopUpGuard/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/Wenjie-ddup/TopUpGuard)](https://github.com/Wenjie-ddup/TopUpGuard/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)

TopUpGuard is a portable, offline-first Windows tray app that keeps your laptop battery in a healthy charge-protection mode while letting you temporarily top up to 100% with automatic restoration.

- Repository: https://github.com/Wenjie-ddup/TopUpGuard
- License: MIT ([LICENSE](LICENSE))
- Full Chinese guide: [README.zh-CN.md](README.zh-CN.md)
- Compatibility list: [docs/compatibility.md](docs/compatibility.md)

## Screenshots

| English dark — firmware modes | Chinese dark — daily care | Chinese dark — temporary top-up |
| --- | --- | --- |
| ![English dark firmware modes](docs/images/hero-en.png) | ![Chinese dark care](docs/images/zh-dark-care.png) | ![Chinese dark top-up](docs/images/zh-dark-topup.png) |

| Chinese light — daily care | Preset pills layout preview | Charge range layout preview |
| --- | --- | --- |
| ![Chinese light care](docs/images/zh-light-care.png) | ![Preset pills preview](docs/images/presets-preview.png) | ![Charge range preview](docs/images/range-preview.png) |

| Ring indicator at 76% | Read-only fallback and diagnostics export |
| --- | --- |
| ![Ring progress 76%](docs/images/ring-76.png) | ![Read-only card](docs/images/readonly-card.png) |

> Note: the preset-pills, charge-range and read-only screenshots render simulated capability providers to preview adaptive layouts; the firmware-mode screenshots use the real Lenovo provider flow.

## Features

- **Firmware-backed charge control, not software charge interception.** TopUpGuard talks to vendor firmware interfaces (Lenovo Vantage add-in DLLs loaded at runtime from your own installation, or vendor WMI BIOS namespaces) rather than polling and killing power in software.
- **Everyday protection target (`DefaultProtection`).** Choose the daily care/limit option supported by your machine. The policy engine guards this default target against drift on ticks and startup (unless external override is explicitly allowed).
- **Temporary Top Up to 100% with triple auto-restore.** Start a bounded top-up session from the panel or tray (`Top Up 100% (auto-restore in {0} h)` / Chinese `临时充满 100%（{0} 小时自动恢复）`). Sessions restore to a saved target snapshot (`RestoreTargetSnapshot`, falling back to `DefaultProtection`) when any of three conditions triggers:
  1. **Time limit reached** — `DeadlineUtc` expires (UI presets 1 h / 2 h / 3 h, default 2 h; policy range up to 24 h).
  2. **Charge reaches full threshold** — optional `RestoreOnFull` restores when battery reaches **≥ 99%** (`FullThresholdPercent = 99`).
  3. **AC power unplugged** — optional `RestoreOnUnplug` restores when AC goes offline.
  You can also cancel early via `Cancel Top Up and Restore Default` / `取消临时充满并恢复默认`.
- **Session parameter lock.** While a top-up session is active, top-up duration and restore toggles are locked (`settings-ignored-active-session`), so changing settings cannot corrupt an in-flight session. Manual target switches remain available and take effect through the policy state machine.
- **Capability-adaptive UI.** The mode card renders vendor firmware modes (`VendorModes`), discrete option pills (`OptionPills`), or a charge-range selector (`ChargeRange`), or a read-only status view when charge control is unavailable. Both the panel and tray menu are generated from the active provider's `GetLimitOptions()` / `IsControlAvailable`.
- **External modification switch (`RespectExternalModeChange`).** Tray item `Allow external changes to override default protection` / `允许外部修改覆盖默认保护`:
  - **Off (default):** TopUpGuard guards `DefaultProtection`. If another tool (for example Lenovo Vantage) changes the firmware mode, TopUpGuard restores the default target on its next tick (`protect-default-restore`).
  - **On:** If an external tool changes the mode (`CurrentTarget != lastExpectedTarget`), TopUpGuard accepts it, clears any active top-up session, and saves the new target as `DefaultProtection` (`external-change`).
- **Bilingual UI (`Language` / `语言`).** Tray submenu `Language` / `语言` offers `Auto` (`跟随系统`), `Simplified Chinese` (`简体中文`), and `English` (`English`), saved in `LanguagePreference`. Menus, panel text, and tray tooltips refresh immediately.
- **Safe UAC elevation handover.** `Restart as administrator` / `以管理员身份重启` starts an elevated copy with `runas`, hands over single-instance ownership cleanly, and reuses the exact same `state.json` configuration file.
- **Per-monitor DPI awareness and work-area centering.** `app.manifest` declares `PerMonitorV2, PerMonitor` awareness; `WindowPlacement.CenterInWorkArea` centers the panel inside the current monitor's working area (excluding taskbar), and startup validates the window stays within the monitor work area.
- **Single-file portable footprint.** Release zip contains `TopUpGuard.exe` and `TopUpGuard.exe.config` (plus documentation, no bundled DLLs, no third-party runtime DLLs). Uses only .NET Framework 4.8 BCL (`System.Management`, `DataContractJsonSerializer`, WinForms, GDI+) and built-in `powercfg.exe` for battery reports.

## Compatibility Matrix

Support levels:
- **Verified:** Maintainer tested on real hardware (write → readback → observe actual charge-limit behavior → reboot persistence). In code, `SupportLevel.Verified` marks the Lenovo provider family; see per-model evidence in [docs/compatibility.md](docs/compatibility.md).
- **Experimental:** Implemented against documented/known vendor WMI interfaces and covered by unit tests with simulated WMI fakes, **but not yet verified by the maintainer on real Dell/HP/ASUS hardware**. Community real-hardware reports are needed before promotion.
- **ReadOnly:** Charge control unavailable (`IsControlAvailable = false`) — either a matching brand provider whose `TryProbe` succeeded (renders that brand's read-only card with `GetUnavailableReasonText()` and a badge per `SupportLevel`, never falls back to generic `Fallback`) or `FallbackChargeProvider` when no brand `TryProbe` succeeds (`VendorKey = "fallback"`). App shows battery percentage/status only and never writes charge settings whenever `IsControlAvailable` is false.

| Brand / model family | Interface & exact mechanism | Support level | Known limitations & notes |
| --- | --- | --- | --- |
| **Lenovo Idea / ThinkBook** (non-ThinkPad) | Lenovo Vantage `IdeaNotebookAddin` (`%ProgramData%\Lenovo\Vantage\Addins\IdeaNotebookAddin\<version>\` `BatteryManagementContract.dll` + `IdeaBatteryAgent.dll`) loaded by reflection at runtime; provider `lenovo`, `VendorModes` | **Verified** on maintainer's ThinkBook 14 G6+ AHP (`21LF`) with `IdeaNotebookAddin` `1.0.13.79`; requires real-machine care on other models/versions | Requires Lenovo Vantage `IdeaNotebookAddin` component. Exposes firmware modes `Storage` (Daily Care / 日常养护), `Normal` (Full Charge / 满充模式), `Quick` (Quick Charge / 智能快充), filtered by `SupportedModes` reported by the firmware. Conservation care band is **firmware-defined**. If add-in files are missing, falls back to read-only. |
| **Dell** | DellBIOSProvider WMI namespaces `root\dcim\sysman\biosattributes` (`EnumerationAttribute`, `IntegerAttribute`, `BIOSAttributeInterface.SetAttribute`) and `root\dcim\sysman\wmisecurity` (`PasswordObject`). Usually requires **Dell Command \| Monitor** (DellBIOSProvider). Provider `dell`, `Experimental` | **Experimental** — implemented + unit-tested with `FakeWmiGateway`, **not yet verified by maintainer on Dell hardware** | Uses `PrimaryBattChargeCfg` (values from `PossibleValue`: `Standard`, `Express`, `Auto`, `Custom`), `CustomChargeStart`, `CustomChargeStop`. `ChargeRange` style when `Custom` and integer bounds allow; otherwise `OptionPills` for `Standard`/`Express`/`Auto`. **BIOS admin password refuses writes** (`IsPasswordSet` on `Admin` → plain `BatteryControlException`, never passes handles, no UAC loop). `IsChangePending` or mismatched readback returns `PendingReboot`. |
| **HP** | WMI namespace `root\HP\InstrumentedBIOS`: `HP_BIOSEnumeration`, `HP_BIOSInteger`, `HP_BIOSSetting`, write via `HP_BIOSSettingInterface.SetBIOSSetting(Name, Value)`. Provider `hp`, `Experimental` | **Experimental** — implemented + unit-tested with `FakeWmiGateway`, **not yet verified by maintainer on HP hardware** | Matches `Name` equal to `Battery Health Manager` or `Battery Health Charging` (enumeration presets) or integer whitelist `Charge Threshold`, `Maximum Battery Charge`, `Battery Charge Limit`, `Charge Limit`. Honors `IsReadOnly` and `RequiresPhysicalPresence` by refusing pre-write. `ReturnValue != 0` fails; readback mismatch after success returns `PendingReboot`. |
| **ASUS** | ACPI WMI `root\wmi` class `AsusAtkWmi_WMNB` methods `DEVS` and `DSTS` with device ID `0x00120057`. Provider `asus`, `Experimental` | **Experimental** — implemented + unit-tested with `FakeWmiGateway`, **not yet verified by maintainer on ASUS hardware** | Presets `60%`, `70%`, `80%`, `100%` (`stop` targets `20`–`100` supported by `IsSupportedTarget`). `DSTS` readback is often cached/unparseable: `1`–`100` or last-written value is reported with `CacheOnlyReadback` suffix (`（回读为缓存值，请观察实际充电确认）`); otherwise `CurrentTarget` is `null` while manual writes remain allowed. Confirm actual charge LED/behavior. |
| **Other brands / missing interface** | `FallbackChargeProvider` (`VendorKey = "fallback"`), reads `root\cimv2` `Win32_Battery` | **ReadOnly** | `IsControlAvailable = false`, no limit options, `GetFullChargeTarget() = null`, never writes charge thresholds. Shows battery percentage and status (`当前机型暂未适配充电控制，仅提供只读状态` / `Charge control is not available on this model; read-only status only`). |
| **Lenovo ThinkPad** | ThinkPad uses a different Lenovo power/charge interface (ThinkPad add-in mechanism, not `IdeaNotebookAddin`) | **Not supported in v1.0** (`当前版本未支持`) | Out of scope for v1.0. Do not assume ThinkPad compatibility; unsupported models run in read-only mode. |
| **Windows on ARM64** | App targets `x64` (`PlatformTarget=x64`, manifest `processorArchitecture="amd64"`); Lenovo add-in reflection loads x64 assemblies | **Not supported in v1.0** (`当前版本未支持`) | x64 process / x64 Lenovo add-in bitness mismatch on ARM64. Use an x64 Windows PC. |

### Firmware care band is model-specific

Conservation/care charging limits are decided by your **laptop firmware (EC/BIOS)**, not by TopUpGuard. A common care band on some Lenovo machines is roughly **75–80%**, while other models use **55–60%** or a different band. TopUpGuard never hardcodes a fixed 75–80% threshold for Lenovo `Storage`/conservation mode — check your own machine's firmware behavior. Percentage numbers you explicitly set on Dell range limits, HP integer thresholds, or ASUS presets are written to the corresponding firmware setting, subject to the bounds and discrete values the firmware exposes.

## System Requirements

- **OS:** Windows 10 or Windows 11, **x64** only (Windows 10 supportedOS manifest `8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a`, covering Windows 10/11). ARM64 and 32-bit are not supported in v1.0.
- **Runtime:** **.NET Framework 4.8** or newer (built into Windows 10 1903+ and Windows 11; enable/install .NET Framework 4.8 via Windows Features or Microsoft installer if needed).
- **Privileges:** Runs with standard user token (`asInvoker` in `app.manifest`). Some firmware/WMI writes return access denied (`Status = 3` on Dell, WMI access denied on Dell/HP/ASUS). Use tray `Restart as administrator` / `以管理员身份重启` only when needed. Lenovo Vantage add-in may work without elevation or require elevation depending on machine policy.
- **Lenovo models:** Lenovo Vantage with the `IdeaNotebookAddin` component installed (specifically `BatteryManagementContract.dll` and `IdeaBatteryAgent.dll` under `%ProgramData%\Lenovo\Vantage\Addins\IdeaNotebookAddin\<version>\`). TopUpGuard loads the newest complete version folder; it **never** copies or bundles these proprietary DLLs.
- **Dell models (Experimental):** DellBIOSProvider namespaces (`root\dcim\sysman\...`) normally installed with **Dell Command | Monitor** / Dell Client Command Suite.
- **HP / ASUS models (Experimental):** Factory WMI BIOS / ATK ACPI interface exposed by the machine's BIOS and vendor system control driver.

## Download, Install, and Verify SHA256

1. Open [GitHub Releases](https://github.com/Wenjie-ddup/TopUpGuard/releases) and download two assets from the same release tag, for example `v1.0.0`:
   - `TopUpGuard-v1.0.0-win-x64.zip`
   - `SHA256SUMS.txt`
2. Extract the zip into a **fixed local folder**, for example:

   `D:\Tools\TopUpGuard\`

   Do not run `TopUpGuard.exe` directly from inside the zip viewer — extracted folder path is used for startup registration and elevation handover. If you move the exe later, toggle `Start with Windows` off and on again to refresh the Run entry.
3. Open PowerShell in the download directory and compare hashes (`SHA256`):

   ```powershell
   $zip = "TopUpGuard-v1.0.0-win-x64.zip"
   Get-FileHash -Path $zip -Algorithm SHA256
   Get-Content SHA256SUMS.txt

   # Automatic comparison (SHA256SUMS.txt format: "<lowercase hex>  <zip filename>", two spaces)
   $expected = (Get-Content SHA256SUMS.txt).Split(' ')[0].Trim().ToLowerInvariant()
   $actual = (Get-FileHash -Path $zip -Algorithm SHA256).Hash.ToLowerInvariant()
   if ($expected -eq $actual) { Write-Host "SHA256 verified OK" } else { throw "SHA256 mismatch: do not run" }
   ```

   Alternative built-in command: `certutil -hashfile TopUpGuard-v1.0.0-win-x64.zip SHA256`.
4. Run `TopUpGuard.exe`. On first launch the main window opens; afterwards it lives in the system tray.

### Windows SmartScreen and public build provenance

Release builds are **not Authenticode code-signed** (no paid EV/OV signing certificate is bundled into this open-source project). Windows SmartScreen may show **"Windows protected your PC"** on first run.

- To continue after verifying SHA256: click **More info** → **Run anyway**.
- Build provenance: official release zips are built in public by **GitHub Actions** on `windows-latest` from the pushed `v*` tag via `.github/workflows/ci.yml`. The workflow runs the unit tests and then executes the exact same `tools/build-release.ps1` script that is in this repository, and attaches the zip plus `SHA256SUMS.txt` using GitHub's official `gh release create` CLI (zero third-party release actions).
- You can also build from source yourself (see below) so you know exactly what produced `TopUpGuard.exe`. Because release zip hashes include zip entry timestamps, local zips and CI zips can have different SHA256 values even from identical source; always compare against the `SHA256SUMS.txt` attached to the **same** download.

## Usage Guide

### Everyday protection and mode options

- Open the panel by left-clicking the tray icon or choosing `Open Panel` / `打开面板`.
- Supported target buttons/pills come from the active provider:
  - **Lenovo Idea:** `日常养护` / `Daily Care` (`Storage`), `满充模式` / `Full Charge` (`Normal`, 100%), `智能快充` / `Quick Charge` (`Quick`, charges faster to 100%), filtered by `SupportedModes`.
  - **Dell (`ChargeRange` or `OptionPills`):** `Standard` (`标准`, 100%) if offered, stop-at presets (`60%`/`70%`/`80%`/`90%` within bounds), start-at presets (`40%`/`50%`/`60%` within bounds; `StartAtLabel` / `起充`), or preset pills `Standard` / `Express` / `Auto`. Partial range clicks combine with the other current bound (`DashboardLayout.TryBuildRangeTarget`) and reject `start >= stop` (`ErrorInvalidRangeOrder`).
  - **HP:** enum presets (`Battery Care` / `健康上限` for health-maximizing value, `Full Charge` / `标准充电` for standard/HP default), or integer step pills `60%`/`70%`/`80%`/`90%` filtered by firmware `LowerBound`/`UpperBound`.
  - **ASUS:** `60% limit`, `70% limit`, `80% limit`, `100% limit` (`{0}% 上限` / `{0}% limit`).
- Tray menu also lists all available target options dynamically and a status line (`Status` / `当前状态` + current target description + battery percentage).

### Default protection guard vs external override

By default (`RespectExternalModeChange = false`) TopUpGuard treats your chosen target as the protected default. On periodic ticks (and startup reconciliation `startup-reconcile`), if the hardware target differs from `DefaultProtection`, TopUpGuard re-applies `DefaultProtection` and reports `StatusProtectDefaultRestored` (`Restored daily protection (corrected external change)`).

If you use another vendor tool (such as Lenovo Vantage or Dell Power Manager) alongside TopUpGuard and want that tool's changes to win instead of being reverted, enable tray **`允许外部修改覆盖默认保护` / `Allow external changes to override default protection`**. When enabled, external changes are adopted as the new `DefaultProtection` (and any active top-up session is cleared) rather than reverted. The status notice confirms: `已允许外部修改覆盖默认保护`.

### Temporary top-up to 100% and triple restore

- Click `临时充满 100%（2 小时自动恢复）` / `Top Up 100% (auto-restore in 2 h)` in tray or `topup-action` on the panel.
- Requirements: `IsControlAvailable == true`, `GetFullChargeTarget() != null`, and no existing active session. If `GetFullChargeTarget()` is `null` (for example HP integer `UpperBound < 99`, HP enumeration without a standard value, or Dell without `Standard`/100% range support), the top-up button is disabled with hint `当前机型不支持临时充满到 100%` / `Top up to 100% is not supported on this model`.
- Before starting, the policy stores `RestoreTargetSnapshot` (a clone of your pre-session target). Restoration always prefers `RestoreTargetSnapshot` if supported by the provider, else `DefaultProtection`, else `GetRecommendedDefaultTarget()`.
- Duration settings (1 h / 2 h / 3 h on panel) and `RestoreOnFull` / `RestoreOnUnplug` toggles are locked during an active session (`settings-ignored-active-session`).
- Auto-restore triggers a tray balloon (`BalloonAutoRestoredTitle`) and saves state.

### Startup with Windows, and Lenovo PC Manager (`联想电脑管家`) `LenovoDisabled` blocking

#### How startup registration works

Tray `Start with Windows` / `开机自动启动` writes or deletes a per-user `REG_SZ` value in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`:

- Value name: `TopUpGuard` (`StartupRegistration.ValueName`)
- Value data: `"<full path to TopUpGuard.exe>"` — quoted absolute path (`BuildRunCommand`), no extra arguments.

Manual equivalent (adjust path):

```powershell
New-Item -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Force | Out-Null
Set-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'TopUpGuard' -Value '"D:\Tools\TopUpGuard\TopUpGuard.exe"' -Type String
# Check current value:
(Get-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'TopUpGuard' -ErrorAction SilentlyContinue).TopUpGuard
```

#### Observed issue: Lenovo PC Manager intercepts startup (`LenovoDisabled`)

On Lenovo machines with **联想电脑管家 (Lenovo PC Manager)** installed, its startup optimization / startup item management (`启动项优化` / `启动项管理`) can intercept, disable, or move third-party Run entries into its blocked/disabled list (observed in `LenovoDisabled` state entries rather than an active `Run` entry).

Symptoms seen in real use:
- At next logon TopUpGuard does not start even though you enabled `开机自动启动` earlier.
- Checking `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` shows the `TopUpGuard` value missing, moved, or reverted after PC Manager "optimizes" startup.
- The tray checkbox `开机自动启动` reflects what `StartupRegistration.IsEnabled()` sees in `HKCU\...\Run` **at refresh time** (`IsEnabled()` checks non-empty `TopUpGuard` string value presence; it cannot detect PC Manager background reversion that happens later until the next UI refresh). So a checkbox that looked on earlier does not guarantee the entry survived vendor startup optimization.

Remedies (pick either):
1. **Whitelist in 联想电脑管家:** Open 联想电脑管家 → startup optimization / `启动项` (or `启动项管理` / `优化记录` / disabled items list), find `TopUpGuard` (or restore from `LenovoDisabled`/disabled items), and set it to **允许启动 / 不优化** (allow / do not optimize). Then toggle `开机自动启动` in TopUpGuard off and on once so `HKCU\...\Run\TopUpGuard` is freshly written, and verify Task Manager → Startup apps shows `TopUpGuard` Enabled.
2. **Use a Task Scheduler logon task (bypasses Run-key interception).** Scheduled tasks triggered by `HKCU\...\Run` interception in PC Manager are not affected because logon tasks are launched by Windows Task Scheduler (`svchost` Schedule service) from task definitions, not from the `Run` registry value. Use a logon task with **`ExecutionTimeLimit = PT0S`**.

Why `ExecutionTimeLimit = PT0S` matters: Windows Task Scheduler's default execution time limit is **3 days (`PT72H`)**. TopUpGuard is a resident tray process that is meant to run for weeks without exiting. Without overriding `ExecutionTimeLimit` to `'PT0S'` (infinite / no time limit), Task Scheduler will forcibly kill `TopUpGuard.exe` after 3 days.

PowerShell example (run in Windows PowerShell; adjust `$exe` if installed elsewhere):

```powershell
$exe = "D:\Tools\TopUpGuard\TopUpGuard.exe"
$action = New-ScheduledTaskAction -Execute $exe -WorkingDirectory (Split-Path $exe -Parent)
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 2 -RestartInterval (New-TimeSpan -Minutes 1)
$settings.ExecutionTimeLimit = 'PT0S'
Register-ScheduledTask -TaskName 'TopUpGuard-Logon' -Action $action -Trigger $trigger -Settings $settings -Description 'Start TopUpGuard tray protection at user logon' -RunLevel Limited -Force

# Verify ExecutionTimeLimit is PT0S:
(Get-ScheduledTask -TaskName 'TopUpGuard-Logon').Settings.ExecutionTimeLimit
```

Notes on this task:
- `-RunLevel Limited` uses a standard (non-elevated) token (`Interactive` user logon — no stored password and no UAC prompt at logon). This starts the resident tray app cleanly at every sign-in and auto-restarts it up to 2 times (1-minute interval) if it crashes.
- Because it runs as standard user by default, if your firmware rejects a write for elevation you can either right-click tray → `以管理员身份重启` (`Restart as administrator`) for the current session, or change the task principal to `-RunLevel Highest` if you explicitly want an elevated logon task (only recommended on a single-user admin machine, understanding UAC/least-privilege tradeoffs).
- If you do not enable the Run key and use Task Scheduler instead, leave `开机自动启动` unchecked in TopUpGuard to avoid launching twice (the single-instance mutex prevents two copies anyway — a second normal launch just signals the existing one to show the panel and exits).
- If 联想电脑管家 also offers "scheduled task startup optimization" (`计划任务` optimization), add `TopUpGuard-Logon` to its allowed list as well.
- To remove the task later: `Unregister-ScheduledTask -TaskName 'TopUpGuard-Logon' -Confirm:$false`.

### Dell BIOS admin password refusal

On Dell machines with a BIOS admin password configured (`root\dcim\sysman\wmisecurity` `PasswordObject` row where `NameId = "Admin"` and `IsPasswordSet` is true), `DellChargeProvider.ApplyTarget` **refuses before calling `SetAttribute`** and throws a normal `BatteryControlException`:

`BIOS 已设置管理员密码，为保护安全本工具不代写也不保存密码，请在 BIOS 或 Dell Power Manager 中修改`

Consequences:
- Zero `SetAttribute` calls happen for that write attempt (no password handles are guessed, stored, or passed).
- It is **not** treated as an elevation request (`RequiresElevationException` is not thrown), so the app does **not** prompt UAC or loop asking to restart as administrator. Changing BIOS settings requires Dell BIOS setup, Dell Power Manager, or Dell Command | Configure with proper password authentication.

### Dell / HP `PendingReboot` (reboot required to fully take effect)

Some Dell and HP BIOS implementations accept `SetAttribute` / `SetBIOSSetting` (return status `0` / `ReturnValue = 0`) but stage the change until the next reboot rather than applying it immediately.

- **Dell:** provider checks `CurrentValue` readback plus `IsChangePending` flags (attribute rows or `BIOSAttributeInterface`). If values match and `IsChangePending` is false → `ApplyStatus.Applied`. Otherwise it caches `_pendingTarget` in memory and returns `ApplyStatus.PendingReboot`.
- **HP:** if immediate readback `Value` matches → `Applied`; otherwise caches `_pendingTarget` and returns `PendingReboot`.
- **Coordinator behavior on `PendingReboot`:** treats the write as accepted (`isAutomatic` or manual path succeeds, `ClearCooldownLocked()` runs, `_lastError` is cleared — **no failure cooldown** is recorded and `PendingReboot` is not re-sent on every tick), commits session/default state (`TemporarySession` / `DefaultProtection` saved via `CommitCandidateLocked`), marks `IsPendingReboot = true` on the effective snapshot, and sets status notice:

  `BIOS 已接受设置，将在下次重启后完全生效` / `BIOS accepted the setting; it takes full effect after restart`

- **What you should do:** restart Windows when convenient. Until reboot, hardware charging behavior may still follow the previous mode even though the UI shows your requested target and the non-error status notice. (The status tone stays non-error/green when not in cooldown and `LastError` is empty; accent color also reflects comparison of current/default target.) Provider `_pendingTarget` overlay is in-memory and clears once real readback catches up or app restarts.

### HP read-only and physical-presence protection

Before calling `SetBIOSSetting`, HP checks `IsReadOnly` and `RequiresPhysicalPresence` from `HP_BIOSSetting` (falling back to setting row):

- `IsReadOnly != 0` → throws `BatteryControlException` (`该 BIOS 充电设置为只读，无法修改`); zero write calls.
- `RequiresPhysicalPresence != 0` → throws `BatteryControlException` (`该 BIOS 设置需要开机物理按键确认，工具不代写`); zero write calls. TopUpGuard will not fake physical-presence confirmation.
- If WMI access is denied → `RequiresElevationException`, status notice tells you to restart as administrator via tray (`需要管理员权限：右键托盘图标选择「以管理员身份重启」`, or `已处于管理员权限但固件/BIOS 仍拒绝写入（可能受密码或策略限制）` if already elevated), and records a cooldown so it does not repeatedly retry failed elevation-blocked writes.

### ASUS discrete values and cached readback limitations

- `AsusChargeProvider` writes via positional WMI method `DEVS` on `root\wmi` `AsusAtkWmi_WMNB` with arguments `[0x00120057, percent]`.
- UI shows four preset pills: `60`, `70`, `80`, `100` (recommended default `80`, full-charge target `100`). `IsSupportedTarget` accepts `Kind = "stop"` targets from **20 to 100**.
- `DEVS` is considered successful when `ReturnValue` is a numeric value between `0` and `0x7FFFFFFF`. Negative or missing/non-numeric return values throw `BatteryControlException`. Access denied throws `RequiresElevationException`.
- Readback uses `DSTS` (`[0x00120057]`). On many ASUS models `DSTS` for this device ID returns cached ACPI data or a value outside `1`–`100` (or throws/returns non-numeric):
  - If `DSTS` is in `1`–`100`: shown as `CurrentTarget` with `ReadbackReliability.CacheOnlyReadback`.
  - Else if this process already wrote a target: shown from `_lastWrittenTarget` with `CacheOnlyReadback`.
  - Else: `CurrentTarget = null` with `ReadbackReliability.None` (manual target selection remains allowed because `BlockWritesForUnknownState = false`; automatic default-guard restore skips unknown current targets).
- Every applied ASUS write returns `IsReadbackCacheOnly = true`, so TopUpGuard appends `CacheReadbackSuffix` (`（回读为缓存值，请观察实际充电确认）` / ` (cached readback; verify charging behavior)`) to the status notice. **Please confirm real charge behavior** (e.g. battery stops increasing around the limit, charge LED behavior) rather than trusting readback text alone.

### Elevation: `Restart as administrator` and UAC handover security

When a firmware write needs elevation (`RequiresElevationException`), TopUpGuard surfaces a plain notice telling you to use tray **`以管理员身份重启` / `Restart as administrator`** (`ErrorRequiresElevation`); it **never silently launches UAC prompts in a loop** on background ticks.

What happens when you click `Restart as administrator`:
1. If already elevated, it shows balloon `当前已处于管理员运行状态` / `Already running as administrator` and does nothing else.
2. Otherwise it calls `Process.Start` with `UseShellExecute = true` and `Verb = "runas"`, arguments `--handover-from <currentPid> --config "<state.json path>"`. Windows displays its UAC consent dialog.
3. **You cancel UAC:** `Process.Start` fails; `StartupHandover.TryOldSideHandover` returns `false`; the old non-elevated process keeps running and protecting your battery in the current mode, showing balloon `已取消管理员提权，继续按当前模式后台保护` / `Administrator elevation cancelled; continuing protection with current privileges`.
4. **You accept UAC:**
   - The elevated process is started **first** (by `runas`), then the old process calls `ExitApplication()` for a graceful exit (stops timers, closes main window, disposes tray icon and menu, exits message loop with code `0`). Hardware mode is not toggled during handover.
   - The elevated process does **not** steal the `Local\TopUpGuard.SingleInstance` mutex. `StartupHandover.WaitAndAcquireMutex` polls until the old PID exits (`maxWaitAttempts = 100` × `sleepStepMs = 100 ms` → **10-second** budget), and only after the old PID is gone does it try to create/acquire `Local\TopUpGuard.SingleInstance`. If the 10s budget expires (e.g. old process stuck), the elevated instance logs `"Handover mutex wait timed out; elevated instance exiting without signaling"` and exits `0` cleanly without stealing the mutex or signaling windows.
   - `--config` passes the original `state.json` path (`StoreFilePath`) explicitly. Even if you entered **different administrator credentials** at the UAC prompt, the elevated instance loads and saves the same `state.json` — your theme, language, `DefaultProtection`, and any active `TemporarySession` are preserved (note that `%LOCALAPPDATA%` logs follow the process user context).
   - No special handover balloon is shown merely for becoming admin; balloons appear on action results, auto-restores, export completion, or errors (e.g. `AlreadyAdminNotice` if you click restart-as-admin again while already elevated).

### Multi-monitor centering and DPI

- `app.manifest` declares PerMonitorV2 / PerMonitor DPI awareness and `dpiAware = true/pm`, so text and vector icons stay sharp across monitors with different scaling (100%/125%/150%/200%).
- On show / startup / DPI change, the window position is computed by `WindowPlacement.CenterInWorkArea` against `Screen` working area (work area excludes the taskbar, so a bottom or side taskbar does not cover the panel), and clamped inside the monitor bounds.

### Closing window vs exiting tray (what happens to hardware and sessions)

- **Close window button or `Esc` key:** hides the main window to the notification area. Background protection **continues running** (first time shows balloon `电池保护仍在后台运行` / `Protection Still Running in Background`). Poll interval adapts: 5 s while a top-up session is active, 10 s while window is visible and idle, 60 s while hidden in tray and idle. A 15-second startup timer trims working set (`TrimWorkingSet`).
- **Tray `退出` / `Exit`:** calls `ExitApplication()` — stops polling timers, closes main window (`AllowClose = true`), exits message loop, disposes `NotifyIcon` and disposables, exits with code `0` and logs `Tray app exited normally` to `%LOCALAPPDATA%\TopUpGuard\logs\topupguard-yyyyMMdd.log`.
- **Hardware stays as-is on exit (`退出托盘时硬件保持现状`):** exiting the process does **not** reset or change the current firmware charge mode/limit. Whatever protection mode or limit firmware currently has remains active.
- **Session restoration is deferred to next launch (`会话恢复挂起到下次启动`):** if a `TemporarySession` was active when you exited, it remains persisted in `state.json` with its original `DeadlineUtc` and `RestoreTargetSnapshot`. On next startup `PolicyEngine.OnStartup` evaluates it:
  - **Deadline already passed while app was closed** → clears session and immediately applies `ResolveRestoreTarget` (`RestoreTargetSnapshot` → `DefaultProtection` → recommended default) with reason `startup-topup-expired`.
  - **Deadline still in future and full target available** → resumes session (`topup-active` if already at full target, or `topup-resume` which re-applies full target).
  - **Full-charge target no longer supported by current provider** → clears session and restores previous target (`topup-restore-unsupported`).
  - No active session → reconciles hardware to `DefaultProtection` if different (`startup-reconcile`, or adopts current hardware state on first run `adopt-current`).

## Privacy and Offline Operation

- **Zero telemetry and zero network requests.** TopUpGuard contains no HTTP client, analytics, crash-upload SDK, update checker, or cloud sync. It does not connect to the internet. (Only `powercfg.exe /batteryreport` is invoked locally to generate the optional HTML battery report, which is then opened in your default browser locally via shell open (`Process.Start` with `UseShellExecute = true`); diagnostic JSON export is instead revealed in Explorer via `explorer.exe /select,` and is not opened automatically.)
- **Local storage only:**
  - Config/state: `%APPDATA%\TopUpGuard\state.json` (`StateStore`, atomic write via `.tmp` + replace/move, corrupt files backed up to `.bak` and defaults used; legacy `%APPDATA%\BatteryCare\state.json` is copied once on first run if new state does not exist).
  - Logs: `%LOCALAPPDATA%\TopUpGuard\logs\topupguard-yyyyMMdd.log` (kept for 14 days; contains operational messages and exception types/messages — review before sharing logs publicly).
  - Battery HTML report: `%TEMP%\topupguard-battery-report-*.html` via built-in `powercfg.exe /batteryreport` (`导出电池报告` / `Export Battery Report`), opened locally in browser.
- **Diagnostic export (`导出适配诊断 (JSON)` / `Export Diagnostics (JSON)`):** saved as `TopUpGuard-diagnostics-yyyyMMdd-HHmmss.json` in Documents (fallback Desktop, then `%TEMP%`) and selected in Explorer. Generated by `DiagnosticExporter`.

### Diagnostic JSON exact fields

Top-level JSON properties (`DataContractJsonSerializer`):

- `app`:
  - `version` — assembly version
  - `supportLevelOfActiveProvider` — e.g. `Verified`, `Experimental`, `ReadOnly`
  - `activeProviderVendorKey` — `lenovo`, `dell`, `hp`, `asus`, `fallback`
  - `isAdminProcess` — `true`/`false`
  - `language` — current UI culture name (e.g. `zh-CN`, `en-US`)
- `system`:
  - `osVersion` — `Win32_OperatingSystem.Version` (fallback `Environment.OSVersion.VersionString`)
  - `manufacturer` — `Win32_ComputerSystem.Manufacturer`
  - `model` — `Win32_ComputerSystem.Model` (public model identifier)
  - `biosVersion` — `Win32_BIOS.SMBIOSBIOSVersion` (fallback `Version`)
- `battery`:
  - `percent`, `isAcOnline`, `cycleCount`, `temperatureC`, `voltageMv`, `designCapacityMWh`, `fullChargeCapacityMWh` (from active provider snapshot; falls back to `Win32_Battery` percentage/design capacity if snapshot read fails)
- `providerProbes` — array of `{ vendorKey, probed, available, reason }` for all default candidates (`lenovo`, `dell`, `hp`, `asus`), plus aggregated WMI query error reasons (`system`, etc., sanitized)
- `chargeSettings` — array of `{ name, currentValue, possibleValuesText, lowerBound, upperBound, isReadOnly, requiresPhysicalPresence }` collected only for battery-related rows (name contains `Batt` or `Charge`, case-insensitive) from Dell `EnumerationAttribute`/`IntegerAttribute` and HP `HP_BIOSEnumeration`/`HP_BIOSInteger`
- `privacyNote` — exact string: `"Contains model and BIOS version only; safe to attach to a public issue."`

### Diagnostic sanitization and exclusions

- **Never collected / excluded by design:** no serial numbers (`Win32_BIOS.SerialNumber` is not queried/read), no MAC addresses, no machine UUID (`Win32_ComputerSystemProduct.UUID` not read), no BIOS passwords, no user account names, no hostnames.
- **Setting name filter (`ContainsSensitiveName`):** any charge setting row whose `name` contains `password` or `passwd` (case-insensitive) is **excluded entirely** from `chargeSettings`. Also non-battery settings (names lacking `Batt`/`Charge`) are excluded.
- **Text sanitization (`SanitizeText` + `Clean`) applied to strings in JSON:**
  - Windows profile paths matching `[A-Za-z]:\Users\<anything>` (regex `[A-Za-z]:\\Users\\[^\\/\\r\\n""']+`, case-insensitive) are replaced with `<drive>:\Users\<user>` (code normalizes the prefix to literal drive C followed by `:\Users\<user>`).
  - Unix-style `/Users/<name>` paths are replaced with `/Users/<user>`.
  - Any remaining substring matching `pass(word|wd)` (case-insensitive) inside text values/reasons is replaced with `[redacted]`.
- **Still recommended:** even with built-in sanitization, glance at `reason` text from third-party vendor WMI messages before posting publicly.

## Command-Line Parameters

Executable: `TopUpGuard.exe` (WinForms `WinExe`; `--probe` and `--self-test-switch` attach to the parent console when run interactively, or write directly to redirected stdout when piped, e.g. `.\TopUpGuard.exe --probe | Out-String`).

All flags are case-insensitive (`StartupHandover.ParseArgs`).

| Flag | Parameters | Behavior | Exit code(s) |
| --- | --- | --- | --- |
| *(none)* | — | Starts resident tray app (`Local\TopUpGuard.SingleInstance` mutex). Opens main panel on first run (`firstRun` = new config and no legacy state copied). If another non-handover instance already holds the mutex, signals `Local\TopUpGuard.SingleInstance.ShowPanel` (up to 20 × 150 ms) so the existing window appears, then this second process exits. | `0` on normal tray exit; `0` for second instance that signals existing instance; `1` if second instance cannot signal existing instance or on fatal startup/runtime exception |
| `--show` | — | Starts tray app and opens main panel on startup (`ShowOnStartup = true`), even on non-first run. If already running, behaves like a second instance: signals existing instance to show panel and exits. | Same as no-args (`0` signaled/normal exit, `1` failure) |
| `--probe` | — | Read-only probe via `ProviderRegistry.Select` (no mode writes). Calls `EnsureInitialized()` (exceptions ignored) and `ReadSnapshot()`, prints plain `key=value` lines, exits. | `0` success; `1` on exception (prints `ERROR: <message>`) |
| `--self-test-switch` | — | **Lenovo manufacturer only** (`Win32_ComputerSystem.Manufacturer` contains `lenovo`). Reads current charge mode and Vantage registry mirror (`HKCU\Software\Lenovo\VantageService\AddinData\IdeaNotebookAddin` `BatteryChargeMode`), switches to the opposite of `Conservation`/`Normal` (`Conservation` ↔ `Normal`) with `SetModeVerified` (3 s timeout), verifies readback, then **in `finally` restores original mode** (and repairs registry mirror if needed). Performs a real hardware switch — use for diagnostics only. | Non-Lenovo: prints `SELFTEST_UNSUPPORTED`, returns `2`. Success: prints `SWITCH_OK ...`, `RESTORE_OK ...`, returns `0`. Setup/switch/restore failure: prints `SELFTEST_SETUP_ERROR: ...` / `SWITCH_ERROR: ...` / `RESTORE_ERROR: ...` (and `SELFTEST_FAILED ...` when applicable), returns `1` |
| `--handover-from` | `<pid>` (positive integer, required) | **Internal UAC handover parameter** (used automatically by tray `Restart as administrator`). Waits for `<pid>` to exit and acquires single-instance mutex within 10 s (`100 × 100 ms`) budget; never steals mutex on timeout. | `0` normal exit **or** mutex-wait timeout (logs timeout and exits quietly); `1` fatal error |
| `--config` | `<path>` (non-empty path, required) | **Internal handover parameter** (also usable standalone for advanced testing). Loads/saves state at `<path>` instead of default `%APPDATA%\TopUpGuard\state.json`. Sets `firstRun = false` (window not auto-shown unless `--show` also passed). | Follows tray exit code (`0` normal, `1` fatal) |

Unknown flags, empty arguments, missing values, or non-positive/invalid `--handover-from` values print:

`Usage: TopUpGuard.exe [--show | --probe | --self-test-switch]`

and exit with code **`2`**. (If both `--probe` and `--self-test-switch` are passed, `Main` handles `--probe` first; pass only one primary action flag.)

### `--probe` exact output keys

Each line is `key=value`:

```
vendor=lenovo
supportLevel=Verified
mode=Conservation
supported=Conservation,Normal,RapidCharge
targetKind=mode
startPercent=
stopPercent=
percent=76
acOnline=True
cycleCount=...
temperatureC=...
isControlAvailable=True
addinDir=...
```

Key meanings:
- `vendor`: `VendorKey` (`lenovo`, `dell`, `hp`, `asus`, `fallback`).
- `supportLevel`: provider `SupportLevel` (`Verified` / `Experimental` / `ReadOnly`).
- `mode`: mapped from `CurrentTarget`: `OptionId` `Storage`→`Conservation`, `Normal`→`Normal`, `Quick`→`RapidCharge`, other non-empty `OptionId` returned verbatim; otherwise if `StopPercent` present → `stop:<percent>`; otherwise `Unknown`.
- `supported`: comma-joined mode names for `GetLimitOptions()` entries with `Kind = "mode"` (mapped `Storage`/`Normal`/`Quick` → `Conservation`/`Normal`/`RapidCharge`); empty string if none. For Dell range options or HP/ASUS `stop` options, `Kind` is `range`/`stop` so `supported` can be empty — read `mode`, `targetKind`, `stopPercent` instead.
- `targetKind`: `CurrentTarget.Kind` (`mode`, `stop`, `range`, or empty).
- `startPercent`, `stopPercent`, `cycleCount`, `temperatureC`, `percent`: integer values or empty string when null/unavailable.
- `acOnline`: `True` / `False` (capitalized `Boolean.ToString`) or empty when unknown.
- `isControlAvailable`: `True` / `False`.
- `addinDir`: resolved Vantage `IdeaNotebookAddin` directory (only when `vendor=lenovo`; empty string otherwise).

Note: scripts that restore mode from `--probe` output should use `mode=` only when `mode` is one of `Conservation`, `Normal`, `RapidCharge` (the three `ChargeMode` enum values used by `VantageBatteryController`).

## Build from Source and Run Tests

### Prerequisites

- Windows 10/11 x64.
- **.NET 8 SDK** (tested with SDK 8.0.x; `dotnet --version` 8.0.428 locally and CI `8.0.x`). `Microsoft.NETFramework.ReferenceAssemblies` `1.0.3` (NuGet PackageReference in `Directory.Build.props` with `PrivateAssets="All"`) supplies the .NET Framework 4.8 reference assemblies during NuGet restore, so building `net48` works with `dotnet build` on GitHub `windows-latest` runners without extra targeting-pack installers.
- No Visual Studio workload strictly required to compile `net48`, though Visual Studio 2022 can also open `TopUpGuard.sln`.

### Commands

```powershell
dotnet restore TopUpGuard.sln
dotnet build TopUpGuard.sln -c Release
dotnet test tests/TopUpGuard.Tests/TopUpGuard.Tests.csproj -c Release --no-build -- RunConfiguration.TargetPlatform=x64
```

Important notes:
- Always pass `-- RunConfiguration.TargetPlatform=x64` to `dotnet test`. Projects set `<PlatformTarget>x64</PlatformTarget>`; VSTest defaults to x86 test host unless told otherwise.
- Build output (`src\TopUpGuard\bin\Release\net48\`): `TopUpGuard.exe`, `TopUpGuard.exe.config`, `TopUpGuard.pdb` — **zero runtime DLLs** in output folder.
- Language version is **C# 7.3** (`Directory.Build.props`) — no C# 8+ syntax.
- Package locally (produces `dist-release\TopUpGuard-v1.0.0-win-x64.zip` and `dist-release\SHA256SUMS.txt`):

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\build-release.ps1 -Version "v1.0.0"
  ```

  `dist-release/` is git-ignored. Pass `-Version v1.0.0` (with `v` prefix) to get the exact same filename as GitHub Releases.

## Project Layout and Contributing

- `src/TopUpGuard/Program.cs` — entry point, CLI (`--probe`, `--self-test-switch`, `--show`), single-instance and handover mutex logic.
- `src/TopUpGuard/Control/` — `IChargeControlProvider`, `IWmiGateway`, `ControlModels` (`ProtectionTarget`, `LimitOption`, `ApplyResult`, enums), `ProviderRegistry`.
- `src/TopUpGuard/Providers/<Brand>/` — `Lenovo`, `Dell`, `Hp`, `Asus`, `Fallback` providers.
- `src/TopUpGuard/Policy/` — pure `PolicyEngine` state machine, `PolicyState`/`TemporaryTopUpSession` models, `StateStore` persistence and sanitization.
- `src/TopUpGuard/Service/` — `BatteryCoordinator` (async single-flight orchestration, cooldowns, notices), `StartupRegistration`, `BatteryReportExporter`.
- `src/TopUpGuard/UI/` — `MainForm`, `DashboardLayout`, `DashboardControlProfile`, `DashboardViewModel`, `TrayApplicationContext`, rendering and window placement.
- `src/TopUpGuard/Diagnostics/` — `DiagnosticExporter`, `AppLogger`.
- `src/TopUpGuard/Localization/` — `StringsZh`, `StringsEn`, `Localizer`.
- `tests/TopUpGuard.Tests/` — xUnit test suite (`RepositoryAssetsTests`, provider tests with `FakeWmiGateway`, policy/coordinator tests with `FakeProvider`).

We welcome pull requests, especially real-hardware compatibility reports via the [Compatibility report Issue Form](.github/ISSUE_TEMPLATE/compatibility_report.yml). Read [CONTRIBUTING.md](CONTRIBUTING.md) for provider architecture, test requirements, and safety red lines.

### Experimental → Verified promotion criteria

A brand/model moves from **Experimental** to **Verified** only when someone with that physical hardware demonstrates and posts evidence for:
1. Write target → WMI/firmware readback reflects target (or documented `PendingReboot` behavior).
2. **Observe actual charging behavior** (battery percentage stops rising around the limit, or charge current/LED confirms limit — not just registry or cached readback values).
3. Reboot Windows → protection setting persists or is restored as designed.
4. Include app version, public model identifier (e.g. `21LF` — never serial number), BIOS version, interface/component version, and sanitized 「导出适配诊断 (JSON)」 output in a Compatibility Report issue or PR updating [docs/compatibility.md](docs/compatibility.md) and the matrix in both READMEs.

## Non-Affiliation, Trademarks, and Disclaimer

- **Unofficial community project.** TopUpGuard is **not affiliated with, endorsed by, sponsored by, or maintained by Lenovo, Dell, Hewlett-Packard (HP), or ASUS**. Brand names are used only to describe hardware compatibility. Lenovo, ThinkBook, Vantage, Dell, Dell Command, Power Manager, HP, ASUS, Windows, and .NET are trademarks or registered trademarks of their respective owners.
- **Vendor files are not redistributed.** TopUpGuard does not bundle, copy, or redistribute any Lenovo Vantage DLLs or vendor proprietary tools. On Lenovo, `BatteryManagementContract.dll` and `IdeaBatteryAgent.dll` are loaded via .NET reflection **from your own locally installed Vantage add-in directory** at runtime only. Vendor executables such as `cctk` are never invoked or shipped.
- **Firmware and BIOS risks.** Charge limits are enforced by hardware EC/BIOS firmware. Behavior depends on your specific BIOS/firmware version, add-in version, power policy, and vendor utilities. Readback values (especially on ASUS `DSTS` or BIOS pending-reboot attributes) can be cached or delayed. Compatibility labels (`Experimental`) are honest markers of verification status, not guarantees of suitability on every model.
- Use at your own risk. The software is provided "AS IS", without warranty of any kind (see [LICENSE](LICENSE)). To the maximum extent permitted by law, authors and contributors are not liable for battery wear, firmware state changes, lost data, or other damages arising from use or inability to use this software. Always verify charge-limit behavior by observing actual charging after changing targets.

## Roadmap

- **ThinkPad support:** evaluate and implement a dedicated provider for Lenovo ThinkPad power/charge interface (separate from `IdeaNotebookAddin`), with real ThinkPad hardware verification before marking supported.
- **More community hardware verification:** move Dell, HP, and ASUS models (and specific BIOS versions) from **Experimental** to **Verified** using community evidence reports; expand verified model table in [docs/compatibility.md](docs/compatibility.md).
- **Installer and winget package:** per-user installer option, `winget` manifest submissions, and optional code signing to reduce SmartScreen friction.
- **Meeting / calendar integration:** optional local calendar (ICS / local Outlook COM read, permission-gated and offline) awareness to suggest temporary top-up before meetings or travel — designed to remain zero-network and strictly opt-in.
