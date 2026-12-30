# Security Policy

## Supported Versions

TopUpGuard is a single-user desktop utility. Security fixes are applied to the latest release and the default branch.

| Version / branch | Supported for security fixes | Notes |
| --- | --- | --- |
| Latest published GitHub Release (`v*` tag) | Yes | Users on older releases should upgrade to the latest release and verify `SHA256SUMS.txt`. |
| `main` branch (latest commit) | Yes | Source builds from `main` receive current fixes; pre-release commits on `main` may still be in development. |
| Older releases / unofficial modified builds | No | Please reproduce on the latest release or `main` before reporting if possible. |

## Reporting a Vulnerability

**Please report security vulnerabilities privately — do not open a public issue for exploitable vulnerabilities or post sensitive data.**

- Preferred channel: **GitHub Security Advisories (private reporting)**:
  https://github.com/Wenjie-ddup/TopUpGuard/security/advisories/new
  (Repository → **Security** → **Advisories** → **Report a vulnerability**.)
- If for any reason private advisory submission is unavailable to your account, open a minimal public issue stating only that you found a security issue and need a private contact channel — **without exploit details, PoC code, passwords, or personal data**.

Please include (with secrets/personal data removed):
- Affected version / commit SHA and Windows version (`winver`).
- Provider / interface involved (e.g. Lenovo Vantage add-in loading, Dell/HP/ASUS WMI invocation, config file loading, UAC handover arguments, diagnostic export).
- Clear reproduction steps or proof-of-concept logic and what security boundary is crossed (privilege escalation, code execution from untrusted local files, secret disclosure, unintended hardware/firmware writes, etc.).

What to expect:
- Initial triage acknowledgment on a best-effort basis (this is a volunteer-maintained open-source project, not a staffed commercial SLA).
- Discussion of severity and mitigation inside the private Security Advisory thread, coordinated disclosure once a fix is released, and credit in release notes if you wish.

## What NOT to Post Publicly (Issues, PRs, Comments, Screenshots, Logs)

Never post any of the following in public GitHub issues, pull requests, discussions, or screenshots:

- **BIOS / UEFI passwords** (admin or power-on passwords) or firmware security handles.
- **Machine serial numbers** (`Win32_BIOS.SerialNumber`), service tags, MAC addresses, Windows product keys, or machine UUIDs.
- **Personal Windows account names and home paths** (real user folder names under `<drive>:\Users\...`), email addresses, organization internal hostnames, or full private directory trees.
- Access tokens, PATs, cookies, API keys, or any credential from environment variables.
- Real proprietary vendor DLLs (do not upload `IdeaBatteryAgent.dll`, `BatteryManagementContract.dll`, or other vendor binaries to issues/PRs — they are copyrighted vendor components and we do not redistribute them).

Safe alternatives:
- Public **model identifiers** (e.g. `21LF`) and **BIOS version strings** are fine to share — they identify hardware generation, not your individual unit.
- Use tray **`导出适配诊断 (JSON)`** / **`Export Diagnostics (JSON)`** for compatibility/debugging attachments. Its exporter (`DiagnosticExporter`) never queries serial numbers, MAC addresses, or UUIDs, excludes setting names containing `password`/`passwd`, replaces `<drive>:\Users\<name>` segments with `<drive>:\Users\<user>` (code writes literal drive `C` prefix + `:\Users\<user>`), and replaces `pass(word|wd)` text occurrences with `[redacted]`. **Still review the file yourself before attaching.**
- Logs at `%LOCALAPPDATA%\TopUpGuard\logs\topupguard-yyyyMMdd.log` and `state.json` are not pre-sanitized for publication — review and redact manually before pasting.

## Architecture Security Commitments and Boundaries

### Architectural commitments (enforced by code design and tests)

- **Zero network, zero telemetry:** `src/` contains no HTTP/socket/network client code and no telemetry SDK. The app makes no network requests at all, including during updates (there is no auto-updater — updates are manual downloads from GitHub Releases).
- **No password collection or storage:** TopUpGuard never asks for, stores, transmits, or writes BIOS passwords to firmware. Dell `SetAttribute` is only called with empty security parameters (`SecType = 0`, `SecHndCount = 0`, `SecHandle = new byte[0]`) and is blocked in advance when a BIOS admin password (`PasswordObject` `IsPasswordSet`) is detected. HP refuses `IsReadOnly` and `RequiresPhysicalPresence` settings before calling `SetBIOSSetting`. The app never calls password-changing methods.
- **Minimal packaged footprint and no third-party runtime DLLs:** official release zip contains `TopUpGuard.exe`, `TopUpGuard.exe.config`, documentation (`README.txt`, `README.zh-CN.md`, `LICENSE`), and no DLLs. Supply chain is limited to .NET Framework 4.8 built-in assemblies; build-time restore only fetches `Microsoft.NETFramework.ReferenceAssemblies` (plus xUnit test runner packages for the test project) from NuGet.
- **No third-party CI release actions:** `.github/workflows/ci.yml` uses only official `actions/checkout` and `actions/setup-dotnet`, top-level `permissions: contents: read`, and publishes releases via GitHub's built-in `gh release create` CLI with `GITHUB_TOKEN` granted `contents: write` only on the `release` job (which runs only for `v*` tags after `build-test` succeeds).
- **Vendor proprietary binaries are not redistributed:** Lenovo `IdeaBatteryAgent.dll` and `BatteryManagementContract.dll` are loaded via .NET reflection **only from your own local Lenovo Vantage `IdeaNotebookAddin` installation directory** (`%ProgramData%\Lenovo\Vantage\Addins\IdeaNotebookAddin\<version>\`, requiring both DLLs to exist). No Lenovo binaries ship in our repository or zip.

### Trust boundaries and security limits you should understand

Security boundaries where user awareness matters:

- **Local administrator privileges and UAC handover:**
  - TopUpGuard normally runs as standard user (`asInvoker`). Clicking tray `以管理员身份重启` / `Restart as administrator` launches `TopUpGuard.exe` via `runas` with `--handover-from <pid> --config "<path>"`.
  - If a local attacker already has write access to the directory containing `TopUpGuard.exe` (for example you placed it in an insecure world-writable folder), an elevated restart could execute a tampered binary with administrator rights. **Recommendation:** extract releases to a normal user-owned folder under your user profile or a protected tools folder such as `D:\Tools\TopUpGuard\` (not a shared world-writable folder), and always verify `SHA256SUMS.txt` from the official Release.
  - The `--handover-from` and `--config` parameters are documented for completeness and are honored by the executable. Anyone who can launch processes as your user can start `TopUpGuard.exe --config <path>` pointing to a different JSON file — treat writable `state.json` files as local user configuration, not as an authenticated policy boundary. Malformed/corrupted JSON is handled by `StateStore` (backs up to `.bak` and falls back to sanitized defaults).
  - Handover never steals the single-instance mutex on timeout and exits if old process does not exit within 10 seconds; cancelling UAC leaves the original non-elevated process untouched.

- **Unsigned binaries and SmartScreen:** release binaries are currently **not code-signed**. Authenticity relies on downloading from the official GitHub Releases page over HTTPS and verifying the SHA256 hash against the `SHA256SUMS.txt` published with the same release (which itself is produced by GitHub Actions from the tagged commit). Verify hashes before bypassing SmartScreen.

- **Firmware/BIOS and vendor interface boundaries:**
  - TopUpGuard sends configuration requests to firmware/vendor interfaces (Vantage add-in contract or vendor WMI BIOS/ACPI methods). Actual enforcement of charge limits happens in hardware EC/BIOS firmware. A buggy or outdated BIOS, buggy vendor add-in, or concurrent conflicting vendor tool can behave differently from unit-test simulations.
  - `DSTS` readback on ASUS may be cached (`CacheOnlyReadback`); Dell/HP writes may require reboot (`PendingReboot`). TopUpGuard labels these states honestly in UI and never claims cached readback is verified hardware state — users should still observe real charging behavior.
  - WMI BIOS namespaces (Dell `root\dcim\sysman\...`, HP `root\HP\InstrumentedBIOS`) and ATK `AsusAtkWmi_WMNB` are security-sensitive vendor interfaces exposed by the installed vendor provider/driver. Any process with sufficient local privileges on the machine can also call those interfaces directly — TopUpGuard neither weakens nor strengthens Windows WMI/DCOM security configuration on your machine.
  - Physical security: firmware-level protections (BIOS admin password, BIOS `RequiresPhysicalPresence` prompts) are respected by design and are the authoritative layer of protection against unauthorized charge-setting changes on shared machines.

- **Third-party component loading (Lenovo):**
  - Only files named `BatteryManagementContract.dll` and `IdeaBatteryAgent.dll` inside a version folder under `%ProgramData%\Lenovo\Vantage\Addins\IdeaNotebookAddin\` are loaded, resolved by `VantagePathResolver` (highest parseable version directory containing both files, or newest write time if versions unparseable).
  - Protection of that directory depends on Windows ACLs on `C:\ProgramData\Lenovo\Vantage\Addins\...` (typically writable by administrators / Vantage service only). Keep Lenovo Vantage updated via official Lenovo channels so those assemblies come from a trusted source.

## Out of Scope

The following are generally **not** treated as vulnerabilities in TopUpGuard (though bug reports are still welcome when appropriate):
- Physical attacks requiring possession of an unlocked machine or knowledge of an existing BIOS password (BIOS passwords are handled outside TopUpGuard by design).
- Attacks requiring the attacker to already have administrative / SYSTEM rights on the same machine and modify Windows ACL-protected vendor directories.
- Inherent behavior or bugs inside Lenovo Vantage, DellBIOSProvider, HP InstrumentedBIOS, or ASUS ATK ACPI drivers/firmware themselves (please report those to the respective vendor as well; we can adapt error handling if TopUpGuard triggers a clean crash we can prevent).
