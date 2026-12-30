# Compatibility & Verified Models (兼容性与已验证机型列表)

This document tracks **per-model real-hardware compatibility evidence** for TopUpGuard. It complements the provider-level compatibility matrix in [README.md](../README.md) / [README.zh-CN.md](../README.zh-CN.md) and the reporting rules in [CONTRIBUTING.md](../CONTRIBUTING.md).

This document tracks real hardware results per laptop model and BIOS version. Always distinguish **provider interface support level** (the `SupportLevel` enum returned in code) from **per-model verification status** (whether a human actually ran write → readback → charge-stop observation → reboot checks on that exact machine).

## 1. Status Definitions

| Status | Meaning | Evidence required |
| --- | --- | --- |
| `Verified（维护者真机实测）` / Verified | Maintainer personally tested on physical hardware and confirmed real charge-limit behavior, readback, and post-reboot behavior. | Maintainer hardware test notes + diagnostics; model row listed below. |
| `Verified（社区实测）` / Community-verified | Community member(s) submitted complete four-step real-hardware evidence on a specific model/BIOS, reviewed and merged via PR. | Compatibility Report issue with full four-step evidence + sanitized JSON, reviewed by maintainer. Provider enum may still say `Experimental` until maintainers promote it broadly. |
| `Experimental — 社区验证中` | Provider code is implemented against known vendor WMI interfaces and unit-tested with `FakeWmiGateway`, but **not yet verified by maintainer on real hardware of this brand/model**. Awaiting community hardware testing. | Needs community Compatibility Report submissions. |
| `ReadOnly` (`Fallback` / 品牌只读 / 无接口只读) | Charge control unavailable (`IsControlAvailable = false`). Two cases: (1) a brand-matched provider whose `TryProbe` succeeds is still selected and shown as a brand read-only card (`GetUnavailableReasonText()` + `SupportLevel` badge); (2) `VendorKey = "fallback"` (`FallbackChargeProvider`) when `TryProbe` fails or manufacturer does not match. Never writes thresholds (`IsControlAvailable` is the sole write gate). | Expected for unsupported brands, machines missing required WMI/add-in interface, or brand interfaces that probed read-only/unavailable for control. |
| `Not supported in v1.0` / 当前版本未支持 | Explicitly out of scope in v1.0 (Lenovo ThinkPad power/charge mechanism differs from `IdeaNotebookAddin`; Windows on ARM64 x64 app/add-in bitness mismatch). | None — unsupported in this release. |

### Important firmware note

Conservation / care bands are **firmware-defined** (decided by EC/BIOS, not hardcoded by TopUpGuard). A common care band on some models is around **75–80%** (e.g. ThinkBook care mode), while other models use **55–60%** or different thresholds. Always record what your actual machine does rather than assuming a fixed percentage.

## 2. Verified Models & BIOS Table (已验证与社区实测型号表)

Columns: **Brand / Model（公开型号，非序列号）** | **Interface / Add-in & BIOS Version（接口/插件与 BIOS 版本）** | **Status（验证状态）** | **Notes（实测备注）**

| Brand / Model（公开型号） | Interface / Add-in Version（接口/插件版本） | Status | Notes（BIOS 版本与实测备注） |
| --- | --- | --- | --- |
| 联想 ThinkBook 14 G6+ AHP（机型 21LF） | IdeaNotebookAddin 1.0.13.79 | Verified（维护者真机实测） | 养护区间约 75–80%（养护区间由固件决定，部分机型为 55–60%，以本机实际为准）；联想 `VendorModes`（日常养护 `Storage`、满充 `Normal`、智能快充 `Quick`）写入/回读/恢复实测通过；`--self-test-switch` 可用。 |

> `21LF` is Lenovo's public machine type model identifier (MTM prefix `21LF`), **not** a serial number. Community rows should also record the exact BIOS version (`SMBIOSBIOSVersion` from diagnostic JSON `system.biosVersion`) in the Notes column or interface/BIOS version cell.

## 3. Experimental Brands — Awaiting Community Verification (实验性品牌，社区验证中)

These brands have `SupportLevel.Experimental` in code. They are implemented and unit-tested with simulated WMI fakes, **not yet verified by the maintainer on physical Dell/HP/ASUS hardware**. Add concrete model rows below only by linking a Compatibility Report issue or PR with real test evidence; leave unverified rows clearly marked `Experimental — 社区验证中`.

| Brand / Model | Interface / Add-in & BIOS Version | Status | Notes |
| --- | --- | --- | --- |
| Dell（型号待社区补充 — 支持 `Custom`/`Standard` 等或预设档位） | `root\dcim\sysman\biosattributes`（`PrimaryBattChargeCfg` / `CustomChargeStart` / `CustomChargeStop`，通常需 Dell Command \| Monitor / DellBIOSProvider）；BIOS 版本待填 | `Experimental — 社区验证中` | 尚未经维护者 Dell 真机实测。注意 BIOS 管理员密码拒写（`IsPasswordSet`）、`Status=3` 需提权、`IsChangePending` → `PendingReboot` 重启后生效。 |
| HP（型号待社区补充 — 支持 Battery Health Manager 或阈值整数项） | `root\HP\InstrumentedBIOS`（枚举 `Battery Health Manager` 或 `Battery Health Charging`；整数白名单 `Charge Threshold` / `Maximum Battery Charge` / `Battery Charge Limit` / `Charge Limit`）；BIOS 版本待填 | `Experimental — 社区验证中` | 尚未经维护者 HP 真机实测。`IsReadOnly`/`RequiresPhysicalPresence` 拒写；`UpperBound < 99` 时无 100% 临时充满目标；回读未立即变化返回 `PendingReboot`。 |
| ASUS（型号待社区补充 — 支持 `AsusAtkWmi_WMNB` 接口） | `root\wmi` `AsusAtkWmi_WMNB` `DEVS`/`DSTS`（`0x00120057`）；BIOS 版本待填 | `Experimental — 社区验证中` | 尚未经维护者 ASUS 真机实测。预设 60/70/80/100（`IsSupportedTarget` 20–100）。`DSTS` 可能为缓存值（`CacheOnlyReadback`）——必须实测观察真实充电停充/指示灯变化。 |
| ThinkPad 各型号 | ThinkPad 电源/充电接口机制与 `IdeaNotebookAddin` 不同 | Not supported in v1.0（当前版本未支持） | v1.0 不支持 ThinkPad 充电控制，勿按联想 Idea 适配结果推断。 |
| Windows on ARM64 设备 | x64 程序 / x64 插件位数与 ARM64 不匹配 | Not supported in v1.0（当前版本未支持） | 仅支持 x64 Windows 10/11。 |

### Blank template for community PR additions

Copy this row and fill every bracketed field (replace square-bracket text with real data — do not leave template brackets in merged rows):

```text
| <Brand> <Public Model Name>（机型 <Public MTM/Model Number，非序列号>） | <接口或插件版本，如 IdeaNotebookAddin x.x.x.x / Dell Command | Monitor 版本>；BIOS <SMBIOSBIOSVersion> | <Verified（社区实测） 或 Experimental — 社区验证中> | <固件养护区间实际观测值（如约 55–60% 或 75–80%）、回读特性、是否需重启/PendingReboot、已知注意事项>，证据：<关联 Issue/PR 编号> |
```

## 4. How to Submit a Compatibility Report (如何提交兼容性报告)

### Step-by-step submission

1. **Confirm safety prerequisites before testing:**
   - TopUpGuard is licensed MIT and provided AS-IS; real firmware writes happen during verification.
   - Keep laptop on AC power and within normal temperature. Keep battery below the limit you plan to test (e.g. discharge below limit or test while percentage is 20–60%) so you can actually observe charge stopping.
   - Close or pause conflicting vendor charge utilities (or understand how `RespectExternalModeChange` interacts — for pure hardware verification, avoid running other tools that simultaneously fight for the charge mode).
   - Know how to recover manually: Lenovo Vantage / Dell BIOS setup or Dell Power Manager / HP BIOS setup / vendor app can always set mode back manually; `--self-test-switch` (Lenovo only) restores its starting mode automatically.
2. **Run TopUpGuard** on the release zip or a Release build (`src/TopUpGuard/bin/Release/net48/TopUpGuard.exe`).
3. **Perform the four verification steps** (also required for `Verified（社区实测）`):
   - **Write → readback:** switch to a care/limit target (and a second target if available), confirm panel + tray option state and `TopUpGuard.exe --probe` `mode=` / `stopPercent=` / `targetKind=` reflect it.
     - Optional command (PowerShell from exe folder):
       ```powershell
       .\TopUpGuard.exe --probe | Out-String
       ```
     - Expect output keys such as `vendor=`, `supportLevel=`, `mode=`, `supported=`, `targetKind=`, `startPercent=`, `stopPercent=`, `percent=`, `acOnline=`, `isControlAvailable=`. Remember for `stop`/`range` targets `mode` is `stop:<pct>` and `supported` may be empty (only `Kind="mode"` options appear in `supported`).
   - **Observe actual charging behavior:** watch battery percentage, charge indicator LED, and system charge status over several minutes (and past any settle delay — BIOS pending settings may need reboot before real charging obeys). Confirm charging actually stops or limits around the target — not merely that a number in WMI changed.
   - **Temporary top-up and restore (if offered):** start `临时充满 100%` (Top Up), confirm switch to full-charge target, then click `取消临时充满并恢复默认` and confirm restoration to your pre-session target (`RestoreTargetSnapshot` / `DefaultProtection`).
   - **Reboot persistence check:** restart Windows and confirm TopUpGuard auto-starts (check Lenovo PC Manager `LenovoDisabled` interference — see README for `PT0S` Task Scheduler workaround) and protection remains active and consistent with `DefaultProtection`.
4. **Export sanitized diagnostics:**
   - Right-click tray icon → **`导出适配诊断 (JSON)`** (or **`Export Diagnostics (JSON)`** in English UI).
   - Explorer opens with `TopUpGuard-diagnostics-yyyyMMdd-HHmmss.json` selected (saved in Documents, fallback Desktop or temp folder).
   - Open it in a text editor and verify there are no serial numbers, no passwords, and no personal usernames/paths in `reason` messages.
5. **Open an Issue using the Compatibility Report template:**
   - Go to https://github.com/Wenjie-ddup/TopUpGuard/issues/new/choose → **Compatibility report / 兼容性验证报告** (template file `.github/ISSUE_TEMPLATE/compatibility_report.yml`).
   - Fill the exact fields:
     - `vendor` dropdown: `lenovo`, `dell`, `hp`, `asus`, or `other`.
     - `model` input: public model identifier (e.g. `21LF` or model name). **Never serial number.**
     - `bios_version` input: BIOS version string (e.g. `SMBIOSBIOSVersion`).
     - `result` dropdown: `works-as-expected`, `partly`, `not-working`, or `read-only` (choose `read-only` if app fell back to read-only mode and describe why).
     - `steps` textarea: your four-step results, observed real charge-stop behavior and limits, any `PendingReboot` or elevation/password errors.
     - `diagnostics` textarea (`render: json`): paste the sanitized JSON content from `导出适配诊断 (JSON)`.
     - Check the required privacy checkbox confirming content has **no serial number and no passwords**.
6. **Optional PR:** after maintainer confirms your report, submit a PR updating the table in this file (and README matrix notes if a new family is verified). Link the issue number in the Notes column.

## 5. Interpreting `read-only` or `not-working` Results

Common non-bug environmental causes of `read-only` (`vendor=fallback` in `--probe`) include:

- **Lenovo:** Vantage `IdeaNotebookAddin` not installed or incomplete (missing `BatteryManagementContract.dll` or `IdeaBatteryAgent.dll` under `%ProgramData%\Lenovo\Vantage\Addins\IdeaNotebookAddin\<version>\`), or machine is a ThinkPad (different add-in family, not supported in v1.0). Run `--probe` and check `vendor` and `addinDir`.
- **Dell:** DellBIOSProvider namespaces (`root\dcim\sysman\biosattributes`) absent because Dell Command | Monitor / DellBIOSProvider is not installed; or neither `PrimaryBattChargeCfg` presets nor valid `Custom` range is exposed.
- **HP:** no whitelisted setting (`Battery Health Manager` / `Battery Health Charging` or the four integer whitelist names) with usable values/bounds in `root\HP\InstrumentedBIOS`.
- **ASUS:** `AsusAtkWmi_WMNB` instance missing or missing `DEVS`/`DSTS` methods in `root\wmi` (often due to missing/outdated ASUS system control interface driver or unsupported model BIOS).
- **Elevation needed at write time (not read-only):** probe succeeds (`vendor=dell`/`hp`/`asus`), `isControlAvailable=True`, but `ApplyTarget` returns `RequiresElevationException` → status notice asks to use tray `以管理员身份重启` / `Restart as administrator`.

## 6. Privacy Reminder for Compatibility Data

- Allowed and encouraged: public model numbers (such as `21LF`), BIOS versions, add-in versions, firmware care band ranges observed (e.g. 55–60%, 75–80%), target settings, and sanitized diagnostic JSON.
- Never include: serial numbers, BIOS passwords, Windows account usernames/real profile paths, MAC addresses, UUIDs, or proprietary vendor DLL files.
