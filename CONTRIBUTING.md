# Contributing to TopUpGuard

Thanks for your interest in improving TopUpGuard! This guide covers the development environment, branch/PR conventions, how to add a new brand's `IChargeControlProvider`, required unit tests, safety red lines, and the evidence bar for promoting a brand from **Experimental** to **Verified**.

A short Chinese summary is at the bottom: [中文贡献简要说明](#中文贡献简要说明).

## 1. Development Environment

- **OS:** Windows 10 or Windows 11 (x64). Building and unit tests require Windows because the app targets .NET Framework 4.8 (`net48`) with Windows Forms and `System.Management`.
- **.NET SDK:** **.NET 8 SDK** (CI uses `'8.0.x'`, developed/tested on 8.0.4xx). The .NET 8 SDK builds `net48` because `Directory.Build.props` references NuGet package `Microsoft.NETFramework.ReferenceAssemblies` version `1.0.3` (`PrivateAssets="All"`); reference assemblies are restored from NuGet automatically.
- **Key MSBuild properties** (`Directory.Build.props` — do not relax them casually):
  - `TargetFramework`: `net48`
  - `LangVersion`: **7.3** — **C# 7.3 only**. Do not use C# 8+ syntax (no `using` declarations without braces, no switch expressions, no nullable reference type annotations `string?`, no `??=`, no `is not` patterns).
  - `PlatformTarget`: `x64` (`Prefer32Bit=false`).
- **Runtime dependencies:** zero third-party runtime DLLs in `TopUpGuard` output. Production code only references .NET Framework BCL assemblies (`System.Management`, `System.Runtime.Serialization`, `System.Xml`, WinForms, Drawing, etc.). Test-only NuGet packages are `xunit` (2.9.2), `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk` (17.11.1).

### Build and test commands

Always run tests as x64 — VSTest defaults to an x86 test host otherwise:

```powershell
dotnet restore TopUpGuard.sln
dotnet build TopUpGuard.sln -c Release
dotnet test tests/TopUpGuard.Tests/TopUpGuard.Tests.csproj -c Release --no-build -- RunConfiguration.TargetPlatform=x64
```

Quality gates expected on every PR:
- Release build succeeds with **0 warnings and 0 errors** (xUnit analyzers warnings also count — use `async Task` test methods and `await` instead of `.Result`/`Task.WaitAll`, and omit `ConfigureAwait(false)` in test methods).
- All tests pass with `RunConfiguration.TargetPlatform=x64`, and `RepositoryAssetsTests` packaging tests clean up their temporary artifacts.
- Release output folder `src\TopUpGuard\bin\Release\net48\` contains only `TopUpGuard.exe`, `TopUpGuard.exe.config`, and `TopUpGuard.pdb` (no bundled DLLs).

## 2. Branch and Pull Request Conventions

- **Default branch:** `main`. Create a short-lived feature branch per change:
  - `feat/<short-topic>` (new feature or brand support)
  - `fix/<short-topic>` (bug fix)
  - `docs/<short-topic>` (documentation, CI, repository assets)
- **Commits:** small, focused, logically atomic commits. Use clear conventional-style prefixes (`feat:`, `fix:`, `docs:`, `test:`, `refactor:`, `chore:`) with a concise summary. Avoid mixing unrelated refactors with behavior changes.
- **TDD encouraged and expected for policy/provider logic:**
  - Write a failing unit test first (RED) using `FakeWmiGateway` or `FakeProvider`.
  - Implement minimal clean code to pass (GREEN).
  - Refactor while keeping tests green and build warning-free.
- **PR requirements:**
  - Describe what changed and why; link related issue(s) (e.g. `Closes #12` or compatibility issue number).
  - Include new or updated unit tests for every behavior change and every bug fix.
  - No machine-specific personal data (no real serial numbers, Windows usernames, `<drive>:\Users\<name>` real personal profile paths, tokens, or machine-specific private paths in committed files). Public product model identifiers (e.g. `21LF`) are fine.
  - Public `tools/` must stay limited to clean reusable ASCII scripts (`build-release.ps1` and `generate-icon.ps1`); internal one-off verification scripts do not belong in public PRs.
  - Never commit `bin/`, `obj/`, `artifacts/`, `dist-release/`, `.superpowers/`, `docs/superpowers/`, or `TestResults/`.
- **DCO / CLA:** not required for this project. By submitting a PR you agree your contribution is licensed under the repository's MIT License.
- **Code review:** PRs are reviewed for correctness, firmware safety, honest readback/availability semantics, and localization parity (new UI strings need entries in both `StringsEn` and `StringsZh` with matching placeholders).

## 3. Repository Architecture Orientation

- `src/TopUpGuard/Control/`
  - `IChargeControlProvider.cs` — provider contract.
  - `ControlModels.cs` — `ProtectionTarget`, `LimitOption`, `ApplyResult`, and enums `LimitControlStyle`, `SupportLevel`, `ReadbackReliability`, `ApplyStatus`.
  - `ChargeSnapshot.cs` — snapshot model.
  - `IWmiGateway.cs` — `IWmiGateway`, `MethodResult` (`Value`, `Outputs`), `WmiGatewayException` (`IsAccessDenied`), and production `SystemManagementWmiGateway`.
  - `ProviderRegistry.cs` — manufacturer matching and provider selection.
- `src/TopUpGuard/Providers/<Brand>/` — provider implementations:
  - `Lenovo/LenovoChargeProvider.cs` (wraps `Battery/VantageBatteryController` which reflectively loads local Vantage add-in DLLs)
  - `Dell/DellChargeProvider.cs`
  - `Hp/HpChargeProvider.cs`
  - `Asus/AsusChargeProvider.cs`
  - `Fallback/FallbackChargeProvider.cs`
- `src/TopUpGuard/Policy/` — `PolicyEngine` (pure functions `OnStartup`, `OnTick`, `OnSetProtection`, `OnStartTopUp`, `OnCancelTopUp`, etc.), `PolicyState`, `TemporaryTopUpSession`, `StateStore` (DataContract JSON persistence & sanitization).
- `src/TopUpGuard/Service/` — `BatteryCoordinator` (serializes operations via a gate, manages 2-minute `AutoFailureCooldown`, tracks `_lastExpectedTarget`, maps `ApplyResult` to notices and state commits), `StartupRegistration`.
- `src/TopUpGuard/UI/` — `DashboardViewModel` (builds `DashboardControlProfile` and `Options`), `DashboardLayout` (`GetRegions(DashboardControlProfile)`, `TryBuildRangeTarget`), `MainForm` (`ExecuteRegionAction`), `TrayApplicationContext` (dynamic tray options), `UiText` (target descriptions), `Localizer` integration.
- `src/TopUpGuard/Localization/` — `StringsEn.cs`, `StringsZh.cs`, `Localizer.cs`.
- `tests/TopUpGuard.Tests/` — xUnit tests plus fakes in `tests/TopUpGuard.Tests/Fakes/` (`FakeWmiGateway`, `FakeProvider`).

## 4. `IChargeControlProvider` Contract and Semantics (Single Source of Truth)

Read `src/TopUpGuard/Control/IChargeControlProvider.cs` for the exact 14 members:

```csharp
string VendorKey { get; }
SupportLevel SupportLevel { get; }
LimitControlStyle ControlStyle { get; }
bool IsControlAvailable { get; }
bool TryProbe(out string reasonUnavailable);
void EnsureInitialized();
IReadOnlyList<LimitOption> GetLimitOptions();
string GetCardHintText();
string GetUnavailableReasonText();
ProtectionTarget GetRecommendedDefaultTarget();
ProtectionTarget GetFullChargeTarget();
bool IsSupportedTarget(ProtectionTarget target);
ChargeSnapshot ReadSnapshot();
ApplyResult ApplyTarget(ProtectionTarget target, TimeSpan verifyTimeout);
```

### `VendorKey` and `ProviderRegistry` selection rules

`ProviderRegistry.Select(wmi, localizer, candidates = null)` works in two stages — read `src/TopUpGuard/Control/ProviderRegistry.cs` before adding a brand:

1. It queries `Win32_ComputerSystem.Manufacturer` from `root\cimv2` via the passed `IWmiGateway`, then calls **private** `MatchBrandVendorKey(manufacturer)` (case-insensitive substring matching after `ToLowerInvariant()`):
   - contains `"lenovo"` → `"lenovo"`
   - contains `"dell"` → `"dell"`
   - contains `"hp"`, `"hewlett-packard"`, or `"hp inc"` → `"hp"`
   - contains `"asus"` → `"asus"`
   - otherwise `null`
2. If `brand != null`, it finds the first non-fallback candidate in the pool whose `VendorKey` equals `brand` (case-insensitive), and selects it **whenever `candidate.TryProbe(out _)` returns `true` — regardless of `candidate.IsControlAvailable`** (probe exceptions are caught and ignored → falls through to fallback). Only when `TryProbe` returns `false`/throws or the manufacturer does not match a supported brand does it return the candidate with `VendorKey == "fallback"` (or constructs a `FallbackChargeProvider`). A selected brand candidate with `IsControlAvailable == false` renders the **brand read-only card** (showing `GetUnavailableReasonText()` and a badge per `SupportLevel`, with tray dynamic items suppressed and `PolicyEngine` returning `"read-only"` with zero writes) — it never writes hardware. `IsControlAvailable` is the sole control/read-only gate.

So adding a new brand (say vendor key `"example"`) requires **all three** wiring changes:
- Add `src/TopUpGuard/Providers/Example/ExampleChargeProvider.cs` with `VendorKey` returning `"example"` consistently (use a short lowercase vendor key — do not reuse an existing one).
- Add `new ExampleChargeProvider(wmi, localizer)` to `ProviderRegistry.CreateDefaultCandidates(IWmiGateway wmi = null, ILocalizer localizer = null)` (keep constructors compatible with positional `(wmi, localizer)` or named `wmi:`/`localizer:` parameters like existing providers — and support `localizer == null` by falling back to `new Localizer("auto")`, because `DiagnosticExporter.CollectContext` calls `ProviderRegistry.CreateDefaultCandidates(wmi, null)`).
- Update `MatchBrandVendorKey` in `ProviderRegistry.cs` to map your machine's `Manufacturer` substring to `"example"` (pick unambiguous substrings so one brand does not shadow another).

`DiagnosticExporter` also calls `CreateDefaultCandidates(wmi, null)` to populate `providerProbes`, so candidate list changes automatically appear in diagnostics.

### Folder, namespace, and localization conventions

- Folder: `src/TopUpGuard/Providers/<Brand>/` (PascalCase brand folder, e.g. `Providers/Acer/`).
- Namespace: `TopUpGuard.Providers.<Brand>`; class `public sealed class <Brand>ChargeProvider : IChargeControlProvider`.
- Put pure helpers / constants inside the provider or a small internal helper class in the same folder. Do not change WinForms UI to special-case a brand — UI and tray are already capability-driven by `ControlStyle`, `IsControlAvailable`, and `GetLimitOptions()`.
- User-facing text must go through `ILocalizer` (`_l.T("Key")` / `_l.F("KeyFormat", args)`), never hardcoded Chinese or English strings in provider logic. Add every new localization key to **both** `StringsEn.cs` and `StringsZh.cs` (tests validate key parity and format placeholders).
- Keep `VendorKey` stable and lowercase; `Fallback` uses `"fallback"`, which `ProviderRegistry` treats specially.

### `ControlStyle` vs `RegionId` matching rules (panel + tray)

`LimitControlStyle` has three values: `VendorModes`, `OptionPills`, `ChargeRange`. `DashboardViewModel.BuildControlProfile()` builds `DashboardControlProfile` with:

- `ControlStyle = provider.ControlStyle` (through view model inputs)
- `IsControlAvailable = provider.IsControlAvailable`
- `RegionIds` = ordered list of `option.RegionId` from `GetLimitOptions()` (only when `IsControlAvailable` is true).

Panel layout (`DashboardLayout.GetRegions(profile)`), panel click handling (`MainForm.ExecuteRegionAction`), and tray menu (`TrayApplicationContext`) all rely on `RegionId` contracts:

1. **Uniqueness and non-emptiness:** every `LimitOption.RegionId` must be non-null/non-empty and unique across your `GetLimitOptions()` list. `DashboardLayout` de-duplicates preserving first-seen order; `TrayApplicationContext` skips duplicate `RegionId`s (`HashSet<string>`).
2. **`VendorModes` and `OptionPills`:**
   - Layout places regions horizontally in a fixed segment track in the exact order of `RegionIds`: `segW = (track.Width - 8f) / count`, `x = 36f + i * segW`. Any unique non-empty `RegionId` strings are valid; pick stable semantic IDs (e.g. `mode-conservation`, `opt-0`/`opt-1` or descriptive IDs) and keep ordering consistent with desired left-to-right display.
   - Click matching: `MainForm` looks up `Options` by **exact ordinal `RegionId`** (`string.Equals(candidate.RegionId, id, StringComparison.Ordinal)`), then applies `option.Target.Clone()`. If `RegionId` does not match an `Options` entry or `Target` is `null`, clicking is a no-op.
3. **`ChargeRange` (special fixed slot IDs only!):**
   - `DashboardLayout` only renders regions whose `RegionId` is in the hardcoded `ChargeRangeSlotRects` dictionary. Current keys (exposed via `DashboardLayout.ChargeRangeSlotRegionIds` / `IsChargeRangeSlotRegionId`) are exactly:
     - `range-standard`
     - `stop-60`, `stop-70`, `stop-80`, `stop-90`
     - `start-40`, `start-50`, `start-60`
   - If your provider sets `ControlStyle = ChargeRange` with other `RegionId`s, **those buttons will silently not appear on the panel** unless you extend `ChargeRangeSlotRects` with non-overlapping coordinates and add layout unit tests.
   - Click behavior for `ChargeRange` has two branches:
     - IDs starting with `start-` or `stop-` (`Ordinal`) are **partial range slots**: both panel and tray call `DashboardLayout.TryBuildRangeTarget(regionId, currentTarget, options)` instead of using `LimitOption.Target` directly. It parses the integer suffix (`stop-80` → stop 80), combines with current start/stop (or default slots derived from `options`), and requires `start < stop` and both within `20..100`. If combination is invalid it returns `null` and UI reports `ErrorInvalidRangeOrder` **without writing hardware**. Still populate `LimitOption.Target` sensibly (Dell uses `Kind = "range"` with the corresponding single bound set) so descriptions/options carry meaningful data.
     - Any other `RegionId` in `ChargeRange` (such as `range-standard`) matches `Options` directly and applies `option.Target` (Dell uses `Kind = "mode"`, `OptionId = <Standard canonical>`).
4. **Tray menu (`TrayApplicationContext.SyncDynamicOptionItems`):** dynamic items are inserted from `GetLimitOptions()` when `IsControlAvailable` is true; clicking uses the exact same partial-slot rule (`stop-`/`start-` + `ControlStyle == ChargeRange` → `TryBuildRangeTarget`, otherwise `opt.Target`). When `IsControlAvailable` is false, tray shows disabled `StatusReadOnlyUnavailable` item and empty `Options`.

### `ProtectionTarget.Kind` conventions

Stick to the three existing `Kind` strings (case-insensitive comparisons in providers, ordinal/ignore-case in `ProtectionTarget.Equals` — note `Kind` in `Equals` is `StringComparison.Ordinal`, `OptionId` is `OrdinalIgnoreCase`, so emit canonical lowercase `"mode"`, `"stop"`, `"range"` consistently):

- `Kind = "mode"`: firmware/vendor preset mode, identified by `OptionId` (e.g. Lenovo `Storage`/`Normal`/`Quick`, Dell `Standard`/`Express`/`Auto` canonical from `PossibleValue`, HP matched health/standard candidate string). `IsSupportedTarget` must verify `OptionId` is in the probed allowed set.
- `Kind = "stop"`: charge-stop percentage target using `StopPercent` (HP numeric threshold, ASUS `20..100`). Validate range against probed bounds.
- `Kind = "range"`: charge range with both `StartPercent` and `StopPercent` non-null (Dell `Custom` range), validated against firmware `LowerBound`/`UpperBound` and `StartPercent < StopPercent` (`IsSupportedTarget` should reject `start >= stop`).

`UiText.DescribeTarget` and `Program.ResolveProbeModeName` understand these kinds (`Storage`/`Normal`/`Quick` map to display names, `stop:<pct>` formatting, etc.).

### `IsControlAvailable` is the single source of truth for writability

- `IsControlAvailable` must be `false` **until `TryProbe` succeeds and real usable capabilities are found** (Dell/HP track `_probed`; ASUS uses `_probed`; Lenovo uses `_probedAvailable` plus supported-mode checks).
- `GetLimitOptions()` behavior when `!IsControlAvailable` differs by provider today: HP/Dell return an empty list (`if (!IsControlAvailable) return list;`), whereas **ASUS `GetLimitOptions()` does NOT gate on `_probed` or `IsControlAvailable` and always returns its 4 preset options**. Therefore callers, UI, tray, and policy must always gate on `IsControlAvailable` (never on non-empty `GetLimitOptions()` alone). HP/Dell `IsSupportedTarget(...)` and `ApplyTarget(...)` refuse when `!IsControlAvailable`; for ASUS, UI (`ModeSelectionEnabled`/pills disabled), tray (`SyncDynamicOptionItems` suppresses dynamic items), `PolicyEngine` (`read-only` branch), and `BatteryCoordinator.ApplyDecisionLocked` all block writes when `!IsControlAvailable`.
- Background safety: `PolicyEngine.OnStartup` and `OnTick` return `"read-only"` with `Target = null` whenever `!provider.IsControlAvailable`, and `IsManualWriteBlocked` is `!provider.IsControlAvailable || snapshot.BlockWritesForUnknownState`. Never rely on UI hiding buttons alone — `ApplyTarget` itself must refuse unsupported/unavailable targets before touching WMI.

### `TryProbe` must be read-only (zero writes)

- `TryProbe(out string reasonUnavailable)` may query WMI (`Query`, `HasMethod`) and check local component files (like `VantagePathResolver` checking DLL existence), but **must never call write methods (`DEVS`, `SetAttribute`, `SetBIOSSetting`, `SetModeVerified`, etc.)**.
- On failure, set `reasonUnavailable` to a localized explanation (`GetUnavailableReasonText()` is also displayed in UI), reset internal cached probe state so `IsControlAvailable` is false, and return `false`. Do not throw for ordinary "interface not present on this machine" conditions — catch query exceptions in `TryProbe` and return `false` (existing Dell/HP/ASUS `TryProbe` wrap queries in `try/catch` and reset `_probed = false`).
- `EnsureInitialized()` is idempotent lazy initialization (`if (!_probed) TryProbe(out _);` pattern); Lenovo `EnsureInitialized` constructs `VantageBatteryController` and caches `SupportedModes` from `ReadSnapshot()`.

### `GetRecommendedDefaultTarget`, `GetFullChargeTarget`, and `IsSupportedTarget`

- `GetRecommendedDefaultTarget()` returns a sensible non-null default protection target for this machine (Lenovo `Storage`/`mode`, Dell `50–80` range if valid else first valid option, HP health preset or first step, ASUS `80` stop). Keep it consistent with `IsSupportedTarget` (unless control is unavailable where callers ignore it — `Fallback` returns a nominal `80` value for `GetRecommendedDefaultTarget` but `IsSupportedTarget` is always `false` and `IsControlAvailable` is `false`).
- `GetFullChargeTarget()` returns the target representing full/normal charging (e.g. `Normal` mode, `Standard`, `100%` stop), **or `null` when 100% charging cannot be requested on this firmware**:
  - `null` disables temporary top-up in UI/tray and causes `PolicyEngine.OnStartTopUp` to refuse creating a session.
  - Examples from existing code: HP returns `null` if enumeration mode lacks a standard candidate or numeric `UpperBound < 99`; Dell returns `null` if neither `Standard` possible value nor 100-capable range exists; ASUS returns `100`.
  - Never return a fake 100% target that firmware does not support.

### `ApplyResult` (`Applied` vs `PendingReboot`) and `IsReadbackCacheOnly`

`ApplyResult` has `Status` (`ApplyStatus.Applied` or `ApplyStatus.PendingReboot`) and `IsReadbackCacheOnly` (bool):

- **`ApplyStatus.Applied`:** the write call succeeded and your verification logic considers the target applied for now. Coordinator re-reads `ReadSnapshot()` (or uses target if read fails), updates `_lastExpectedTarget`, clears failure cooldown and `_lastError`, commits candidate state (`DefaultProtection` / `TemporarySession`) and shows `StatusAppliedWithDesc` (`StatusAppliedWithDesc` + optional `CacheReadbackSuffix`).
- **`ApplyStatus.PendingReboot`:** the vendor write method **accepted** the request (e.g. `Status == 0` / `ReturnValue == 0`) but readback did not immediately reflect the target or firmware reports pending-change flags. Cache `_pendingTarget` (and tick timestamp `_pendingTick` if your machine's tick count is used like Dell/HP) so `ReadSnapshot()` exposes `CurrentTarget = _pendingTarget.Clone()` and `IsPendingReboot = true` until readback catches up or timeout/wrap logic clears it.
  - Coordinator treats `PendingReboot` as **success without failure cooldown**: clears `_lastError`, commits candidate state (session/default are persisted), sets `effectiveSnap.IsPendingReboot = true`, and shows `StatusPendingRebootApplied` (`BIOS 已接受设置，将在下次重启后完全生效`). It does **not** re-invoke `ApplyTarget` repeatedly for the same pending target.
  - Do **not** return `PendingReboot` for write failures (`Status != 0`, `ReturnValue != 0`, timeout with rejected write). Rejected writes must throw — see exceptions below.
- **`IsReadbackCacheOnly = true` (and `ChargeSnapshot.ReadbackReliability = ReadbackReliability.CacheOnlyReadback`):** use when hardware readback is cached/heuristic rather than verified real-time (see ASUS `DSTS`). Coordinator appends `CacheReadbackSuffix` (`（回读为缓存值，请观察实际充电确认）` / ` (cached readback; verify charging behavior)`) to the applied status notice. Always pair this honest signal with `ReadbackReliability` in `ReadSnapshot()` (`VerifiedReadback` only when the readback genuinely reflects hardware setting state).

### Exception layering: `RequiresElevationException` vs `BatteryControlException`

Both live in `TopUpGuard.Battery`; **`RequiresElevationException : BatteryControlException`**.

- Throw **`RequiresElevationException`** only when failure can plausibly be resolved by running elevated:
  - WMI access denied: `catch (WmiGatewayException wex) when (wex.IsAccessDenied)` → `throw new RequiresElevationException(_l.T("ErrorRequiresElevation"), wex);`
  - Firmware/bios method explicit elevation-needed code: Dell `Status == 3` throws `RequiresElevationException`.
  - Coordinator catches `RequiresElevationException` specially: shows `ErrorRequiresElevation` (`需要管理员权限：右键托盘图标选择「以管理员身份重启」`) if not admin, or `ErrorAlreadyAdminWriteRejected` if already admin, and records a cooldown (`RecordCooldownLocked`) so background ticks do not keep retrying. It never auto-launches UAC.
- Throw ordinary **`BatteryControlException`** for everything else:
  - Unsupported target / invalid range order / control unavailable.
  - BIOS password protection refusal (Dell `IsPasswordSet` — do NOT request elevation for password-protected BIOS attributes; it would cause UAC loops without helping).
  - HP `IsReadOnly != 0` (`ErrorBiosReadOnly`) and `RequiresPhysicalPresence != 0` (`ErrorPhysicalPresenceRequired`) — refuse pre-write with zero WMI write calls.
  - Firmware rejection codes (`Status != 0`, `ReturnValue != 0`, ASUS negative/invalid `DEVS` return) and non-access-denied `WmiGatewayException` (`BatteryControlException(wex.Message, wex)`).
  - Coordinator sets `_lastError` and shows `StatusOperationFailedFormat`; automatic (non-manual) failures enter 2-minute cooldown (`AutoFailureCooldown`). Manual actions do not silently spin in background retries.
- Never leak unwrapped `TargetInvocationException` / raw WMI `ManagementException` past `ApplyTarget` — wrap in `BatteryControlException` or `RequiresElevationException` with localized or clean message text.

### `BlockWritesForUnknownState` vs nullable `CurrentTarget`

`ChargeSnapshot` has `CurrentTarget` (`ProtectionTarget`, nullable), `ReadbackReliability`, `BlockWritesForUnknownState` (bool), `IsPendingReboot`, `Percent` (`int?`), `IsAcOnline` (`bool?`), etc.

- `PolicyEngine.IsManualWriteBlocked(provider, snapshot)` is `!provider.IsControlAvailable || snapshot.BlockWritesForUnknownState`. Setting `BlockWritesForUnknownState = true` blocks **both manual and background target writes** (`OnStartup` returns `mode-unknown` before writing; `OnTick` checks it before session/default logic). Only set it when writing while current state is unknown is genuinely unsafe on that platform.
- When `CurrentTarget` is `null` but `BlockWritesForUnknownState == false` (ASUS pattern when `DSTS` unparseable and nothing written yet):
  - Manual target selection is allowed (user explicitly picks a target).
  - Automatic non-session default guard (`steady-reconcile` / `protect-default-restore`) checks `snapshot.CurrentTarget == null` and skips writing (`target-read-unknown`), because it cannot tell whether hardware already matches default.
  - Active `TemporarySession` checks run **before** the `CurrentTarget == null` non-session branch in `OnTick`: timeout (`topup-timeout`), unplug (`topup-unplug`), or full threshold (`topup-full`) still trigger restore writes even when `CurrentTarget == null`. Preserve this property in tests if your provider uses nullable `CurrentTarget`.
- Always populate `Percent` and `IsAcOnline` in `ChargeSnapshot` from `Win32_Battery` / `SystemInformation.PowerStatus` (guarded by try/catch so battery telemetry failures never break mode readback).

## 5. Registering Your New Provider Step-by-Step

1. Create `src/TopUpGuard/Providers/<Brand>/<Brand>ChargeProvider.cs` (SDK-style `.csproj` auto-globs `.cs` files — no `.csproj` edit needed for new `.cs` files).
2. Implement `IChargeControlProvider`:
   - Constructor pattern matching existing providers so DI tests and registry work:

     ```csharp
     public <Brand>ChargeProvider(
         IWmiGateway wmi = null,
         ILocalizer localizer = null)
     {
         _wmi = wmi ?? new SystemManagementWmiGateway();
         _l = localizer ?? new Localizer("auto");
     }
     ```
   - Inject `IWmiGateway` for all WMI queries and method calls — **never** instantiate `ManagementObjectSearcher` or `ManagementScope` directly inside provider methods (that would bypass `FakeWmiGateway` unit testing).
   - If a vendor helper uses reflection on user-installed DLLs (like Lenovo), isolate behind an internal/controller abstraction with injectable factory/delegate so unit tests never load proprietary DLLs (see `LenovoChargeProvider` constructor `inner` / `addinDirResolver` injection and `IBatteryModeController`).
3. Implement capability detection in `TryProbe` (manufacturer check first via `root\cimv2` `Win32_ComputerSystem` if provider checks manufacturer — note `ProviderRegistry` already filters by manufacturer, and `TryProbe` checking again makes direct tests explicit; query available setting names/values/bounds/methods; cache canonical values from `PossibleValue`/`PossibleValues` exactly as firmware spells them, like Dell `FindCanonicalPossible`).
4. Implement `GetLimitOptions()` with stable unique `RegionId`s compatible with `ControlStyle` rules in §4, localized `Title`/`Subtitle` (`IconKey` `"leaf"` for care/limit options, `"plug"` for full-charge/plug options, matching existing renderers — check `VectorIcons`/`ModeCardRenderer` before inventing new icon keys).
5. Implement `IsSupportedTarget` and `GetRecommendedDefaultTarget` and `GetFullChargeTarget` consistent with bounds and options.
6. Implement `ReadSnapshot()`:
   - Pure read-only, catches non-essential telemetry errors (`Win32_Battery` query) so battery percent still returns when available.
   - Set honest `ReadbackReliability` (`VerifiedReadback` only when verified from live setting value, `CacheOnlyReadback` for cache/in-memory fallbacks, `None` when unknown).
   - Handle pending reboot target overlay if your platform returns `PendingReboot`.
7. Implement `ApplyTarget(ProtectionTarget target, TimeSpan verifyTimeout)`:
   - Validate `IsSupportedTarget` first; throw `BatteryControlException` on invalid target (`ErrorInvalidRangeOrder` for inverted range, `ErrorUnsupportedTarget` or `UnavailableHint` otherwise).
   - Pre-flight refusal checks (`IsBiosPasswordSet`, `IsReadOnly`, `RequiresPhysicalPresence`) **before** any write.
   - Invoke via `_wmi.InvokeByName(...)` or `_wmi.InvokePositional(...)`, mapping `WmiGatewayException.IsAccessDenied` and firmware elevation codes to `RequiresElevationException`, other failures to `BatteryControlException`.
   - Verify readback (and pending-change flags where applicable) → return `Applied` or `PendingReboot`.
8. Wire into `ProviderRegistry`:
   - Add `using TopUpGuard.Providers.<Brand>;` and `new <Brand>ChargeProvider(wmi, localizer)` in `CreateDefaultCandidates` (insert before fallback; keep deterministic order).
   - Add manufacturer mapping in `MatchBrandVendorKey`.
   - Also check `DiagnosticExporter` if your provider exposes unique battery settings namespaces that would help community troubleshooting (optional, follow `CollectDellRows`/`CollectHpRows` patterns and keep `ContainsSensitiveName`/`IsBatteryRelated`/`Clean` sanitization).
9. Update docs in the same PR (once ready to be listed as Experimental):
   - Add row to `docs/compatibility.md` with `Experimental — 社区验证中` status and empty community evidence rows.
   - Add brand row to compatibility matrices in `README.md` and `README.zh-CN.md` marked **Experimental** (never claim Verified before meeting the evidence bar in §7).

## 6. Mandatory Unit Tests and Test Fakes

Every new `IChargeControlProvider` and every change to selection/policy/layout behavior **must** include unit tests. PRs without unit tests for provider logic will not be merged.

### Available test infrastructure (`tests/TopUpGuard.Tests/Fakes/`)

- `FakeWmiGateway` (namespace `TopUpGuard.Tests.Fakes`, implements `IWmiGateway`):
  - `SetManufacturer(string manufacturer)` — seeds `root\cimv2` `Win32_ComputerSystem` `Manufacturer`.
  - `SetRows(string ns, string cls, params Dictionary<string, object>[] rows)` and `AddRow(string ns, string cls, Dictionary<string, object> row)` — configure WMI query results.
  - `SetMethods(string ns, string cls, params string[] methods)` — configures `HasMethod` return values.
  - `DefaultInvokeResults` dictionary (keyed by method name, see `FakeWmiGateway.cs`) and `OnInvoke` delegate (`Func<RecordedWmiCall, MethodResult>`) — control `InvokeByName` / `InvokePositional` return values and simulate state transitions (e.g. update table `CurrentValue` on write to simulate immediate apply, or leave unchanged to simulate `PendingReboot`).
  - `OnQuery` delegate (`Func<string, string, IReadOnlyList<IReadOnlyDictionary<string, object>>>`) — override query results dynamically (e.g. throw for missing namespace, change `IsChangePending` across reads).
  - `Calls` (`List<RecordedWmiCall>` with fields `Ns`, `Cls`, `Method`, `FilterProp`, `FilterValue`, `NamedArgs`, `PositionalArgs`) and helper `InvokesByMethod(string methodName)` — assert exact call counts, namespaces, class names, method names, and exact argument values/ordering.
  - Check `tests/TopUpGuard.Tests/DellChargeProviderTests.cs`, `HpChargeProviderTests.cs`, `AsusAndFallbackProviderTests.cs`, and `WmiGatewayAndValuesTests.cs` for real patterns of `SetRows`/`OnInvoke`/`OnQuery` usage.
- `FakeProvider` (`IChargeControlProvider` stub for policy/coordinator tests):
  - Properties: `VendorKey`, `SupportLevel`, `ControlStyle`, `IsControlAvailable`, `Options`, `HintText`, `UnavailableReason`, `RecommendedTarget`, `FullTarget`, `SupportedPredicate`, `Snapshot`, `ReadException`, `ApplyException`, `FailException`, `FailAppliesRemaining`, `NextApplyResult`, `ApplyUpdatesSnapshotOnSuccess`, `AppliedTargets`, `ReadCount`, `ProbeResult`, `ProbeCallCount`.
  - Use for `PolicyEngine` and `BatteryCoordinator` tests without touching hardware (session restore snapshots, cooldowns, `PendingReboot` commit, `RespectExternalModeChange`, `BlockWritesForUnknownState` vs null `CurrentTarget`).

### Minimum test matrix for a new provider

Write tests covering at least these cases (follow existing `*ChargeProviderTests.cs` naming and `[Fact]` style):

1. **Probe / capability:**
   - Non-matching manufacturer (or missing WMI namespace/class/method) → `TryProbe` returns `false`, `IsControlAvailable == false`, `reasonUnavailable` non-empty.
   - Matching manufacturer with valid rows/methods → `TryProbe` returns `true`, `IsControlAvailable == true`, `GetLimitOptions()` returns expected count/IDs/targets.
   - `TryProbe` performs **zero write calls** (`Assert.DoesNotContain` invokes in `wmi.Calls` for write method names).
   - Missing required method (e.g. `HasMethod` false for `DEVS`/`DSTS` or absent BIOS setting class) → control unavailable.
2. **Guardrails (pre-write refusal with 0 write invocations):**
   - Out-of-range or unsupported target (`IsSupportedTarget == false`) → `ApplyTarget` throws `BatteryControlException` and write method call count is `0`.
   - Inverted range (`start >= stop`) rejected for range providers.
   - Vendor-specific refusals: BIOS admin password set (Dell `PasswordObject` `IsPasswordSet`), `IsReadOnly` / `RequiresPhysicalPresence` (HP), etc. — verify exception is `BatteryControlException` and **not** `RequiresElevationException`, and `0` write calls (test `ex.GetType()` or `Assert.IsNotType<RequiresElevationException>` so subclass does not satisfy plain `Assert.Throws<BatteryControlException>` — remember `Assert.Throws<T>` in xUnit checks exact type `T`!).
   - Control unavailable (`IsControlAvailable == false`) → `OnStartup`/`OnTick` via `FakeProvider` or direct provider test performs zero writes.
3. **Exception mapping:**
   - `WmiGatewayException(..., isAccessDenied: true)` from write method → `RequiresElevationException` (`Assert.Throws<RequiresElevationException>`).
   - Non-access-denied `WmiGatewayException` or firmware error return (`Status != 0`, `ReturnValue != 0`, negative return) → exact `BatteryControlException` (not `RequiresElevationException`).
4. **Apply, readback, and `PendingReboot`:**
   - Immediate verified readback → `ApplyResult.Status == Applied`, `IsReadbackCacheOnly == false` (unless provider is cache-readback by design like ASUS where `IsReadbackCacheOnly == true` must be asserted).
   - Write accepted (`Status=0`/`ReturnValue=0`) but readback unchanged / pending flag set → `ApplyResult.Status == PendingReboot`; subsequent `ReadSnapshot()` reports `IsPendingReboot == true` and candidate target; coordinator test verifies state committed and no failure cooldown (`IsInCooldown == false`, `LastError` empty) and next tick does not call `SetAttribute`/`ApplyTarget` repeatedly.
   - Exact argument verification: assert `NamedArgs` keys/values (`AttributeName`, `AttributeValue`, `Name`, `Value`) or `PositionalArgs` array (e.g. `[0x00120057L, 80L]`) via `RecordedWmiCall`.
5. **Bounds, discrete values, and nullable readback:**
   - `PossibleValue` canonical casing respected.
   - `LowerBound`/`UpperBound` filtering of pills and `GetFullChargeTarget()` null cases (`UpperBound < 99` etc.).
   - Unparseable/negative/out-of-range readback → does not throw, preserves `Percent`/`IsAcOnline`, expected `CurrentTarget` (null vs last-written cache) and `ReadbackReliability` values, and expected `BlockWritesForUnknownState` flag.
   - Policy-level tests (`FakeProvider` with `Snapshot.CurrentTarget = null`, `BlockWritesForUnknownState = false`): manual write allowed, non-session auto guard does not write, active session timeout still restores.
6. **`ProviderRegistry` selection tests:**
   - With `FakeWmiGateway` `Manufacturer` set to your brand, `Select` returns your provider when `TryProbe` succeeds (even if `IsControlAvailable` is `false` — brand read-only card); returns `Fallback` when `TryProbe` fails/throws or brand does not match; unknown manufacturer returns `Fallback` (pass `candidates` parameter of `ProviderRegistry.Select` to test with your fake-backed candidate plus `FallbackChargeProvider` without touching real hardware).

### Test isolation red lines in unit tests

- Unit tests **never** write to real hardware charge modes, never invoke `powercfg` to change settings, never load real proprietary vendor DLLs from `%ProgramData%`.
- Unit tests **never** write or delete real registry `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` values or real user `state.json` (`%APPDATA%\TopUpGuard\state.json`). Use `FakeWmiGateway`, injectable delegates (`Func` / constructor hooks), and temporary directories/files (`Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))`) cleaned in `finally`/`Dispose` (see `StateStoreTests.cs` and `StartupRegistrationTests.cs` for temp-path patterns).
- `RepositoryAssetsTests` only reads tracked public files and runs `tools/build-release.ps1 -Version v0.0-test` after Release build exists, cleaning up zip/`SHA256SUMS.txt`/staging folder in `finally`. Never write unit tests that depend on `.superpowers/`, `artifacts/`, or untracked local files — those do not exist on GitHub Actions runners.

## 7. Safety Red Lines (Non-Negotiable)

Any PR violating these red lines will be rejected:

1. **No raw Embedded Controller (EC) port access** (`\\.\ACPIEC`, `RWEverything` style port I/O, `inpoutx64`, direct EC memory/register pokes) and **no custom kernel drivers** (`.sys`), WDM/KMDF filter drivers, or driver installation. Only documented/known vendor WMI namespaces, vendor firmware add-in public contracts via reflection on local user-installed Vantage components, and standard Windows battery APIs (`Win32_Battery`, `PowerStatus`, `powercfg /batteryreport` read-only report generation).
2. **No collecting, storing, transmitting, guessing, or brute-forcing BIOS passwords.**
   - Never call `SetNewPassword`, password change/setup methods, or construct non-empty BIOS security password handles (`SecHandle` is only empty bytes `new byte[0]` with `SecType = 0`, `SecHndCount = 0` on Dell `SetAttribute`).
   - If a BIOS admin password is set (or firmware returns password-required error), refuse cleanly and tell the user to use BIOS setup / official vendor tool.
   - Never include password-related setting rows in diagnostic exports (`ContainsSensitiveName` must remain enforced).
3. **No bundling, copying, or redistributing proprietary vendor binaries** (Lenovo `IdeaBatteryAgent.dll`, `BatteryManagementContract.dll`, Dell/HP/ASUS DLLs or executables). On Lenovo, vendor DLLs are loaded by reflection **only from the user's own installed Vantage add-in directory** resolved at runtime by `VantagePathResolver` (`%ProgramData%\Lenovo\Vantage\Addins\IdeaNotebookAddin\...`). Do not `Copy-Item` vendor DLLs next to `TopUpGuard.exe` or commit them to git.
4. **No invoking or bundling vendor command-line utilities** such as Dell `cctk` / `dellcommandconfigure` CLI executables (avoids license/redistribution issues, password argument leakage on process command lines, and fragile shell parsing). Talk to WMI/firmware contracts directly through `IWmiGateway` or verified local component contracts.
5. **No telemetry, network uploads, cloud APIs, or silent background downloads.** Do not add `HttpClient`, `WebClient`, sockets, analytics packages, or automatic update downloaders to `src/`. The app must remain 100% offline.
6. **Zero silent writes when control is unknown or unavailable.** Respect `IsControlAvailable`, `IsSupportedTarget`, `BlockWritesForUnknownState`, and `GetFullChargeTarget()` null semantics. Never write a fallback guessed threshold to hardware just to "make something happen".
7. **No UAC prompt loops.** Background ticks must never trigger `runas` elevation. Elevation happens only on explicit user click of `Restart as administrator` / `以管理员身份重启`.

## 8. Evidence Bar: `Experimental → Verified` Promotion

We distinguish code-level implementation from real-hardware trust. Currently Lenovo Idea/`IdeaNotebookAddin` is Verified (maintainer's ThinkBook 14 G6+ AHP `21LF` with `IdeaNotebookAddin 1.0.13.79` — note specific `SupportLevel.Verified` enum is reported by `LenovoChargeProvider`, while `docs/compatibility.md` tracks which specific models were actually tested by a human). Dell, HP, and ASUS providers report `SupportLevel.Experimental` and stay **Experimental** until real-hardware evidence is reviewed.

To propose promoting a model (or a brand-level change if maintainers decide after multiple models) from **Experimental** to **Verified**, open a **Compatibility report** issue using the built-in Issue Form and submit a PR with the evidence:

1. **Hardware & environment details:**
   - Brand and public model identifier (e.g. `21LF` or machine model name — **never serial number**).
   - Exact BIOS version (`Win32_BIOS.SMBIOSBIOSVersion`) and interface version (`IdeaNotebookAddin` version on Lenovo, Dell Command | Monitor version on Dell, BIOS vendor utility version if relevant).
   - TopUpGuard commit SHA or release tag (`v1.x.y`), Windows 10/11 version and build.
2. **Required four-step real-hardware verification:**
   - **(a) Write → readback:** apply at least two distinct supported targets (e.g. care/limit preset and full charge) and confirm readback via app / `--probe` (and WMI readback) reflects them — or explicitly document `PendingReboot` behavior and verify after reboot.
   - **(b) Observe actual charging stop/limit behavior:** plug in AC with battery below the target limit (or above limit to verify it does not charge further) and **observe real charging stop/threshold behavior** (battery percentage plateaus near limit, charge power drops to ~0 W / charging status indicates not charging / charge LED behavior). Screenshots of real readings help; cached WMI numbers alone are **not** sufficient evidence — especially for ASUS `CacheOnlyReadback`.
   - **(c) Temporary top-up and restore check (where supported):** start a temporary top-up session, verify it switches to full-charge target, then cancel (or test unplug/timeout restore) and verify hardware returns to `RestoreTargetSnapshot` / default target and session clears from `state.json`.
   - **(d) Reboot persistence / resume check:** reboot Windows with TopUpGuard running (and verify startup mechanism — Run key or `PT0S` scheduled task — starts cleanly), then confirm protection target persists or is reconciled as designed without unexpected mode flips.
3. **Sanitized diagnostic JSON:**
   - Export via tray **`导出适配诊断 (JSON)`** / **`Export Diagnostics (JSON)`** and paste content into the Issue Form `diagnostics` field (`render: json`).
   - Review the JSON yourself: confirm no serial numbers, no passwords, and no personal paths/usernames appear in `reason` strings before posting.
   - Include relevant log excerpts only after removing personal paths — do not attach entire `%LOCALAPPDATA%` folders.
4. **What the PR updates after review:**
   - Add/update row in `docs/compatibility.md` with model | interface/add-in version + BIOS version | status | notes (care band observed, firmware-specific caveats).
   - Update compatibility matrices and text in both `README.md` and `README.zh-CN.md`.
   - If promotion changes code-level `SupportLevel` for a provider/model family (e.g. changing `SupportLevel.Experimental` to `SupportLevel.Verified`), update unit tests asserting `SupportLevel` and add layout/badge checks as needed (`BadgeExperimental` vs `ModeCardRightVerified` strings in `StringsEn`/`StringsZh`). Maintainer approval is required for changing a whole provider's default `SupportLevel`; individual model rows in `docs/compatibility.md` can be marked community-verified even when provider-level default stays `Experimental` until maintainers are confident across models.

---

## 中文贡献简要说明

- **开发环境与命令**：Windows 10/11 x64 + .NET 8 SDK（自动通过 NuGet `Microsoft.NETFramework.ReferenceAssemblies` 编译 `net48`）。语言版本固定 **C# 7.3**，禁止使用 C# 8+ 语法；生产代码零第三方运行时 DLL。构建与测试命令：

  ```powershell
  dotnet restore TopUpGuard.sln
  dotnet build TopUpGuard.sln -c Release
  dotnet test tests/TopUpGuard.Tests/TopUpGuard.Tests.csproj -c Release --no-build -- RunConfiguration.TargetPlatform=x64
  ```

  要求 Release 构建 **0 警告 0 错误**，所有测试在 `x64` 测试宿主下通过。PR 分支用 `feat/xxx`、`fix/xxx`、`docs/xxx`，提交小而专注（`feat:`/`fix:`/`docs:` 前缀），不需要 DCO/CLA，贡献即按 MIT 许可。

- **新增品牌 Provider 步骤**：在 `src/TopUpGuard/Providers/<品牌>/` 新建 `<Brand>ChargeProvider`（命名空间 `TopUpGuard.Providers.<品牌>`），通过构造函数注入 `IWmiGateway`（默认 `new SystemManagementWmiGateway()`）和 `ILocalizer`（默认 `new Localizer("auto")`）。在 `ProviderRegistry.CreateDefaultCandidates` 注册实例，并在 `ProviderRegistry.MatchBrandVendorKey`（当前为 `private`）中把 `Win32_ComputerSystem.Manufacturer` 关键字映射到你的 `VendorKey`（小写短名，且不能为 `fallback`）。`ProviderRegistry.Select` 在品牌匹配且 `TryProbe` 返回 true 时即选用该品牌 Provider（**不要求** `IsControlAvailable == true`；`IsControlAvailable == false` 时展示该品牌只读状态卡，显示 `GetUnavailableReasonText()` 与按 `SupportLevel` 决定的徽标，绝不写硬件），仅当 `TryProbe` 失败/抛异常或品牌不匹配时才回退只读 `Fallback`；`IsControlAvailable` 是唯一控制/只读门控。

- **Provider 契约要点**：
  - `TryProbe` **只读零写入**，探测失败返回 `false` 并给出本地化原因，清掉 `_probed`。
  - `IsControlAvailable` 是控制/可写能力唯一事实来源；`false` 时 UI 展示只读状态、托盘抑制动态档位项、`PolicyEngine`/`BatteryCoordinator` 拦截一切写入。注意 HP/Dell 的 `GetLimitOptions()` 在不可用时返回空、`IsSupportedTarget`/`ApplyTarget` 拒绝执行，而 ASUS `GetLimitOptions()` 当前不做 `_probed` 门控（始终返回 4 个预设项），因此严禁只靠 `GetLimitOptions()` 是否为空判断可写性。
  - `RegionId` 必须非空且不重复。`VendorModes`/`OptionPills` 可用任意稳定唯一 ID（点击按 `RegionId` 精确匹配 `Options`）；**`ChargeRange` 只能使用 `DashboardLayout.ChargeRangeSlotRects` 内预定义的槽位 ID**（`range-standard`、`stop-60..90`、`start-40..60`），其中 `start-`/`stop-` 前缀走 `TryBuildRangeTarget` 合并区间并校验 `start < stop`。
  - `Kind` 只用 `mode`（带 `OptionId`）、`stop`（带 `StopPercent`）、`range`（带 `StartPercent` + `StopPercent`）。`GetFullChargeTarget()` 不支持满充时返回 `null`（禁止临时充满会话）。
  - 写入被接受但需重启生效返回 `ApplyStatus.PendingReboot`（协调器提交状态、不进失败冷却、提示 `BIOS 已接受设置，将在下次重启后完全生效`）；缓存回读置 `IsReadbackCacheOnly = true` 且 `ReadbackReliability = CacheOnlyReadback`（追加 `（回读为缓存值，请观察实际充电确认）` 后缀）。
  - 权限问题（WMI 访问拒绝、`Status=3`）抛 `RequiresElevationException`；BIOS 密码保护、只读、需物理确认、固件返回非 0 错误、目标不支持等抛普通 `BatteryControlException`（`RequiresElevationException` 继承自它，单测注意用精确类型断言）。只有明确设置 `BlockWritesForUnknownState = true` 才会同时禁掉手动写；`CurrentTarget = null` 且 `BlockWritesForUnknownState = false` 时手动写放行、非会话自动守护不写、活动会话超时仍恢复。

- **单测强制要求**：所有新 Provider 和逻辑改动必须用 `FakeWmiGateway`（`SetManufacturer`/`SetRows`/`SetMethods`/`OnInvoke`/`OnQuery`/`Calls`）与 `FakeProvider` 覆盖：探测成功/失败与只读、护栏拒写（0 次写调用）、`RequiresElevationException` 与普通 `BatteryControlException` 分流、`Applied` vs `PendingReboot`、参数精确断言、上下界/离散值/空回读边界、会话恢复。单测**严禁**触碰真实硬件档位、真实厂商 DLL、真实注册表 `HKCU\Run` 或真实用户 `state.json`（用临时目录并在结束后清理），也不得依赖 `.superpowers/` 或 `artifacts/` 本地目录（CI 上不存在）。

- **安全红线（违反直接拒绝合并）**：
  1. 禁止裸写 EC 端口、禁止任何内核驱动（`.sys`）。
  2. 禁止收集/保存/猜测/传输 BIOS 密码，禁止调用 `SetNewPassword` 或构造非空密码句柄；密码设置项诊断导出必须过滤。
  3. 禁止打包或分发任何厂商专有 DLL/程序（联想 DLL 只能从用户本机 Vantage `IdeaNotebookAddin` 目录运行时反射加载）。
  4. 禁止调用或捆绑厂商命令行工具（如 Dell `cctk`）。
  5. 禁止任何网络请求、遥测与自动联网下载（保持 100% 离线）。
  6. 后台 tick 禁止自动弹 UAC（提权只能由用户点托盘 `以管理员身份重启`）。

- **Experimental → Verified 证据标准**：必须在对应真机上完成并贴出：① 写入→回读一致（或如实说明并验证重启生效）；② **实际观察电池停充/限充现象**（电量停止上涨/电流降到零/指示灯变化，不能只看缓存回读）；③ 临时充满→恢复（如适用）验证 `RestoreTargetSnapshot` 恢复；④ 重启后自启与保护持久性复验。通过兼容性报告 Issue Form 提交公开型号（如 `21LF`）、BIOS/插件版本、软件版本与脱敏后的「导出适配诊断 (JSON)」（不含序列号与密码），PR 同步更新 `docs/compatibility.md` 与中英文 README 矩阵。
