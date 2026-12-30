[English](README.md) | [简体中文](README.zh-CN.md)

<p align="center">
  <img src="docs/images/icon.png" alt="TopUpGuard 图标" width="96" />
</p>

# TopUpGuard（充电守护）

[![CI](https://github.com/Wenjie-ddup/TopUpGuard/actions/workflows/ci.yml/badge.svg)](https://github.com/Wenjie-ddup/TopUpGuard/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/Wenjie-ddup/TopUpGuard)](https://github.com/Wenjie-ddup/TopUpGuard/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)

TopUpGuard 是一款便携、完全离线运行的 Windows 托盘充电保护工具：让电池日常保持在固件养护/限充状态，同时支持临时充满到 100% 并自动恢复默认保护。

- 仓库地址：https://github.com/Wenjie-ddup/TopUpGuard
- 开源许可：MIT（[LICENSE](LICENSE)）
- English README：[README.md](README.md)
- 兼容性列表：[docs/compatibility.md](docs/compatibility.md)

## 界面截图

| 英文深色 — 固件档位 | 中文深色 — 日常养护 | 中文深色 — 临时充满 |
| --- | --- | --- |
| ![英文深色固件档位](docs/images/hero-en.png) | ![中文深色日常养护](docs/images/zh-dark-care.png) | ![中文深色临时充满](docs/images/zh-dark-topup.png) |

| 中文浅色 — 日常养护 | 百分比胶囊布局预览 | 起停区间布局预览 |
| --- | --- | --- |
| ![中文浅色日常养护](docs/images/zh-light-care.png) | ![百分比胶囊预览](docs/images/presets-preview.png) | ![起停区间预览](docs/images/range-preview.png) |

| 76% 电量圆环细节 | 只读兜底卡与诊断导出 |
| --- | --- |
| ![76% 电量圆环](docs/images/ring-76.png) | ![只读兜底卡](docs/images/readonly-card.png) |

> 说明：百分比胶囊、起停区间与只读卡截图由模拟能力 Provider 渲染用于预览自适应布局；固件档位截图为真实联想 Provider 流程界面。

## 核心特性

- **调用固件能力控制充电，而非软件层拦截电流。** 联想走用户本机已安装的 Vantage `IdeaNotebookAddin` 组件（运行时反射加载），Dell/HP/ASUS 走厂商 WMI BIOS/ACPI 接口，不向系统写入内核驱动、不裸写 EC 端口。
- **默认保护目标（`DefaultProtection`）守护。** 选定日常保护目标后，策略引擎在周期 tick 和启动时检查固件实际目标；若被外部工具改动（默认未勾选「允许外部修改覆盖默认保护」），会自动恢复默认保护目标。
- **临时充满 100% 与三重自动恢复。** 从面板或托盘 `临时充满 100%（{0} 小时自动恢复）` 启动限时充满会话，开始时保存 `RestoreTargetSnapshot`（会话前目标快照），满足以下任一条件即恢复到恢复快照（快照不可用时回退到 `DefaultProtection`，再回退到推荐默认目标）：
  1. **到时恢复（超时）** — 超过会话截止时间 `DeadlineUtc`（面板预设 1 / 2 / 3 小时，默认 2 小时；策略上限 24 小时）。
  2. **充满恢复（达到满充阈值）** — 勾选「电量充满恢复」（`RestoreOnFull`）时，电量达到 **≥ 99%**（`FullThresholdPercent = 99`）即恢复。
  3. **拔电恢复（断开交流电）** — 勾选「拔掉电源恢复」（`RestoreOnUnplug`）时，检测到 AC 离线即恢复。
  也可随时点击 `取消临时充满并恢复默认` / `Cancel Top Up and Restore Default` 手动恢复。
- **会话参数锁定。** 临时充满会话进行中，时长选择与两个恢复开关被锁定（`settings-ignored-active-session`），避免中途改参数破坏会话恢复逻辑；面板仍可手动切换目标，由策略状态机统一处理。
- **能力自适应界面。** 根据当前 Provider 的 `ControlStyle` 与 `IsControlAvailable` 自动渲染厂商档位（`VendorModes`）、离散胶囊选项（`OptionPills`）、区间选择器（`ChargeRange`）或只读状态视图；托盘菜单同样根据 `GetLimitOptions()` 动态生成。
- **托盘「允许外部修改覆盖默认保护」开关（`RespectExternalModeChange`）：**
  - **默认关闭（不勾选）**：开启默认保护守护（`StatusRespectExternalDisabled`：「已开启默认保护守护（外部修改将自动恢复）」）。如果联想 Vantage 等外部工具改了固件档位，下一轮 tick 会自动写回 `DefaultProtection`（原因码 `protect-default-restore`）。
  - **勾选开启**：允许外部工具覆盖默认保护（`StatusRespectExternalEnabled`：「已允许外部修改覆盖默认保护」）。检测到外部修改（`CurrentTarget` 与上次预期不一致）时，取消当前临时会话，把外部新目标采纳并保存为新的 `DefaultProtection`（`external-change`），不再自动改回。
- **中英文界面切换。** 托盘 `语言`（英文界面为 `Language`）子菜单提供 `跟随系统`（`Auto`）、`简体中文`（`Simplified Chinese`）、`English`，保存到配置 `LanguagePreference`；托盘菜单、提示文案和面板立即刷新，无需重启进程。
- **安全的 UAC 提权交接。** 托盘 `以管理员身份重启`（英文 `Restart as administrator`）通过 `runas` 启动管理员实例并安全移交单实例 Mutex、沿用同一个 `state.json` 配置文件。
- **多显示器居中与 Per-Monitor DPI 适配。** `app.manifest` 声明 `PerMonitorV2, PerMonitor` 高 DPI 感知，`WindowPlacement.CenterInWorkArea` 基于显示器工作区（不含任务栏）计算居中坐标并限制在屏幕边界内，高分屏/多显示器缩放切换保持清晰、不遮挡。
- **绿色单文件零运行时 DLL。** 发布 zip 内只有 `TopUpGuard.exe`、`TopUpGuard.exe.config` 与说明文档，不包含任何第三方 DLL 或厂商专有文件；只依赖 .NET Framework 4.8 自带程序集与系统 `powercfg.exe`。

## 兼容矩阵（品牌 × 接口 × 支持级别 × 已知限制）

支持级别定义：
- **Verified**：维护者已在真机上完成「写入 → 回读 → 观察真实充电停充行为 → 重启后复验」闭环验证。代码中联想 Provider 家族标记为 `SupportLevel.Verified`，具体已实测机型见 [docs/compatibility.md](docs/compatibility.md)。
- **Experimental（实验性）**：按已知/公开厂商 WMI 接口实现，并用模拟 WMI（`FakeWmiGateway`）完成单元测试，但**维护者尚未在自购 Dell/HP/ASUS 真机上实测**。需社区真机报告补充证据后才能升级为 Verified。
- **ReadOnly（只读）**：控制不可用（`IsControlAvailable = false`）——既包括品牌匹配且 `TryProbe` 成功但 `IsControlAvailable = false` 的品牌 Provider（展示该品牌只读卡片、`GetUnavailableReasonText()` 原因与按 `SupportLevel` 决定的徽标，不回退通用 `Fallback`），也包括无匹配品牌接口时的 `FallbackChargeProvider`（`VendorKey = "fallback"`）。只要 `IsControlAvailable` 为 `false`，就只显示电量与状态，绝不写充电设置。

| 品牌 / 机型系列 | 接口与实现机制 | 支持级别 | 已知限制与说明 |
| --- | --- | --- | --- |
| **联想 Idea / ThinkBook**（非 ThinkPad） | 联想 Vantage `IdeaNotebookAddin`（`%ProgramData%\Lenovo\Vantage\Addins\IdeaNotebookAddin\<版本>\` 下的 `BatteryManagementContract.dll` 与 `IdeaBatteryAgent.dll`）运行时反射调用；`VendorKey=lenovo`，`VendorModes` | **Verified**（维护者真机：ThinkBook 14 G6+ AHP，机型 `21LF`，`IdeaNotebookAddin` `1.0.13.79`；其他型号/组件版本建议真机自测） | 需安装联想 Vantage `IdeaNotebookAddin` 组件。提供 `Storage`（日常养护，固件区间）、`Normal`（满充模式 100%）、`Quick`（智能快充，充到 100% 更快）并按固件 `SupportedModes` 过滤。养护区间**由固件决定**；缺组件文件时自动回退为只读模式。 |
| **Dell（戴尔）** | DellBIOSProvider WMI：`root\dcim\sysman\biosattributes`（`EnumerationAttribute`、`IntegerAttribute`、`BIOSAttributeInterface.SetAttribute`）与 `root\dcim\sysman\wmisecurity`（`PasswordObject`）。通常需安装 **Dell Command \| Monitor**。`ControlStyle` 为 `ChargeRange` 或 `OptionPills` | **Experimental（实验性）** — 已实现并单测覆盖，**维护者尚未在 Dell 真机实测**，社区验证中 | 属性名使用真实代码常量：`PrimaryBattChargeCfg`（取值来自 `PossibleValue`：`Standard`/`Express`/`Auto`/`Custom`）、`CustomChargeStart`、`CustomChargeStop`。`Custom` 与整数上下界可用时用区间选择器，否则用预设胶囊。**BIOS 管理员密码拒写**（`IsPasswordSet` 为真直接报普通错误，不调 `SetAttribute`，不弹 UAC 循环）。`IsChangePending` 或回读未生效返回 `PendingReboot`。 |
| **HP（惠普）** | WMI `root\HP\InstrumentedBIOS`：`HP_BIOSEnumeration`、`HP_BIOSInteger`、`HP_BIOSSetting`，写入 `HP_BIOSSettingInterface.SetBIOSSetting(Name, Value)`。`OptionPills` | **Experimental（实验性）** — 已实现并单测覆盖，**维护者尚未在 HP 真机实测**，社区验证中 | 匹配枚举项 `Name` 为 `Battery Health Manager` 或 `Battery Health Charging`；整数阈值白名单精确为 `Charge Threshold`、`Maximum Battery Charge`、`Battery Charge Limit`、`Charge Limit`。`IsReadOnly` 或 `RequiresPhysicalPresence` 非 0 时**拒写**。`ReturnValue != 0` 报错；成功后回读未变返回 `PendingReboot`。 |
| **ASUS（华硕）** | ACPI WMI `root\wmi` 类 `AsusAtkWmi_WMNB` 的 `DEVS`/`DSTS` 方法，设备 ID `0x00120057`。`OptionPills` | **Experimental（实验性）** — 已实现并单测覆盖，**维护者尚未在 ASUS 真机实测**，社区验证中 | 预设档位 `60%`/`70%`/`80%`/`100%`；`IsSupportedTarget` 支持 `stop` 目标 20–100。`DSTS` 常为缓存值或解析不出有效值：显示带缓存回读后缀提示（`（回读为缓存值，请观察实际充电确认）`），无法回读且无已写缓存时 `CurrentTarget=null` 但允许手动写入。**请务必观察真实充电指示灯/电量变化确认限充生效**。 |
| **其他品牌 / 无可用接口** | `FallbackChargeProvider`（`VendorKey = "fallback"`），读取 `root\cimv2` `Win32_Battery` | **ReadOnly（只读）** | `IsControlAvailable = false`、无保护选项、`GetFullChargeTarget() = null`，绝不写充电阈值。仅显示电量和只读提示：`当前机型暂未适配充电控制，仅提供只读状态`。 |
| **联想 ThinkPad** | ThinkPad 使用不同的联想电源/充电接口机制（ThinkPad 插件体系，不是 `IdeaNotebookAddin`） | **当前版本未支持（Not supported in v1.0）** | v1.0 不支持 ThinkPad 充电控制。请勿因同属联想品牌而期待写保护生效；无 `IdeaNotebookAddin` 时自动进入只读状态。 |
| **ARM64 设备（Windows on ARM）** | 程序为 x64（`PlatformTarget=x64`，manifest `processorArchitecture="amd64"`）；联想插件反射加载 x64 程序集 | **当前版本未支持（Not supported in v1.0）** | ARM64 下 x64 进程与 ARM64/x64 联想插件位数/架构不匹配。请使用 x64 Windows 电脑。 |

### 固件保护区间由机型决定，不写死 75–80%

养护与日常保护的上下限百分比由**机器固件（BIOS/EC）**决定，不是 TopUpGuard 写死的常数。部分联想机型的养护区间常见约 **75–80%**，另一些机型可能是 **55–60%** 或其他固件区间。TopUpGuard 对联想 `Storage`（日常养护）模式只下发模式指令，从不硬编码固定的 75–80% 阈值——请以本机实际起充/停充电量为准。在 Dell 自定义区间、HP 数值阈值、ASUS 停充上限中设置的百分比，则会写入对应的固件设置项（受固件上下界和离散取值约束）。

## 系统要求

- **操作系统**：Windows 10 或 Windows 11，仅 **x64（64 位）**。v1.0 不支持 ARM64 与 32 位系统。
- **运行库**：**.NET Framework 4.8** 或更高版本（Windows 10 1903+ 与 Windows 11 已内置；老版本 Windows 10 可在「启用或关闭 Windows 功能」中启用 .NET Framework 4.8）。
- **权限**：程序清单为 `asInvoker`，默认以普通用户标准令牌运行。部分固件/WMI 写入在标准权限下会被拒绝（Dell `Status=3` 或访问拒绝；HP/ASUS 访问拒绝），此时用托盘 `以管理员身份重启` 按需提权即可，程序不会在后台自动反复弹 UAC。
- **联想机型**：需已安装联想 Vantage 及其 `IdeaNotebookAddin` 组件（目录内存在 `BatteryManagementContract.dll` 和 `IdeaBatteryAgent.dll`）。程序按最高版本号（次按修改时间）选择完整版本目录，只从本机目录运行时加载，**绝不打包分发联想专有 DLL**。
- **Dell 机型（Experimental）**：机器需暴露 `root\dcim\sysman\biosattributes` 等 DellBIOSProvider 命名空间（一般随 Dell Command | Monitor / Dell Client Command Suite 提供）。若命名空间不存在或探测失败，自动回退为只读模式。
- **HP / ASUS 机型（Experimental）**：依赖机器 BIOS 暴露的 `root\HP\InstrumentedBIOS` 或 `AsusAtkWmi_WMNB` ACPI WMI 接口（受厂商系统控制驱动/BIOS 版本影响）。

## 下载、安装与 SHA256 校验

1. 打开 [GitHub Releases](https://github.com/Wenjie-ddup/TopUpGuard/releases)，从同一个版本标签（例如 `v1.0.0`）下载两个附件：
   - `TopUpGuard-v1.0.0-win-x64.zip`
   - `SHA256SUMS.txt`
2. 把 zip **解压到固定目录**，推荐例如：

   `D:\Tools\TopUpGuard\`

   请勿直接在压缩包预览窗口里双击运行 `TopUpGuard.exe`——自启注册和提权交接都依赖 exe 的真实固定路径。以后如果移动了目录，请在托盘把 `开机自动启动` 关一次再开一次以刷新注册表路径。
3. 在下载目录打开 PowerShell，核对 **SHA256** 哈希（`SHA256SUMS.txt` 格式为标准 `<小写十六进制哈希><两个空格><文件名>`）：

   ```powershell
   $zip = "TopUpGuard-v1.0.0-win-x64.zip"
   Get-FileHash -Path $zip -Algorithm SHA256
   Get-Content SHA256SUMS.txt

   # 自动比对（取 SHA256SUMS.txt 第一个空格前的小写哈希比较）
   $expected = (Get-Content SHA256SUMS.txt).Split(' ')[0].Trim().ToLowerInvariant()
   $actual = (Get-FileHash -Path $zip -Algorithm SHA256).Hash.ToLowerInvariant()
   if ($expected -eq $actual) { Write-Host "SHA256 校验一致，可以运行" } else { throw "SHA256 不一致，请勿运行！" }
   ```

   也可以使用系统自带命令：`certutil -hashfile TopUpGuard-v1.0.0-win-x64.zip SHA256` 对照第一行哈希。
4. 校验通过后双击运行 `TopUpGuard.exe`。首次运行会自动打开主面板，之后常驻系统托盘。

### SmartScreen 未签名说明与 CI 公开构建来源

- 本项目是开源社区工具，**发布包没有购买代码签名证书（未做 Authenticode 签名）**。首次运行 Windows SmartScreen 可能提示「Windows 已保护你的电脑」。
- 确认 SHA256 与 Release 页 `SHA256SUMS.txt` 一致后，可点击 **「更多信息」→「仍要运行」**。
- **公开构建来源可审计**：官方 Release zip 由 **GitHub Actions**（`windows-latest`）从推送到 GitHub 的 `v*` 标签公开构建。工作流 `.github/workflows/ci.yml` 先跑全部单元测试，再调用仓库里同一份 `tools/build-release.ps1` 生成 zip 与 `SHA256SUMS.txt`，最后用 GitHub 官方 `gh release create` CLI 发布（无任何第三方 Release Action）。
- 你也可以完全从源码自行编译（见下文）。由于 zip 内文件时间戳会影响压缩包整体哈希，同一源码本地打包与 CI 打包的 zip 哈希可能不同，请用**同一次下载来源**附带的 `SHA256SUMS.txt` 比对。

## 使用指南

### 日常保护与档位选择

- 左键单击托盘图标（或托盘菜单 `打开面板` / `Open Panel`）打开主面板。
- 面板与托盘菜单的可选保护目标由当前机型 Provider 动态给出：
  - **联想 Idea/ThinkBook**：`日常养护`（`Storage`，副标题 `固件区间`）、`满充模式`（`Normal`，100%）、`智能快充`（`Quick`，充到 100%，速度更快），按固件支持情况过滤。
  - **Dell（Experimental）**：区间模式下显示 `标准`（`Standard`，100%，固件提供时）、停充上限档（`60%`/`70%`/`80%`/`90%` 范围内有效值）、起充档（`40%`/`50%`/`60%` 范围内有效值，标签 `起充` / `StartAtLabel`）；非区间模式显示 `Standard` / `Express` / `Auto` 胶囊。区间模式下点击单个起充/停充槽位会与当前另一端数值组合，若组合后 `起充 >= 停充` 会拒绝并报无效区间错误，不会写入非法区间。
  - **HP（Experimental）**：枚举模式显示 `健康上限`（`HpHealthTitle`）与 `标准充电`（`HpFullTitle`，100%）；整数阈值模式显示 `60%`/`70%`/`80%`/`90%` 停充上限档（按固件 `LowerBound`/`UpperBound` 过滤）。无白名单项时显示 `HpUnavailableHint` 且控制不可用，后台绝不写入。
  - **ASUS（Experimental）**：显示 `60% 上限`、`70% 上限`、`80% 上限`、`100% 上限` 四个预设胶囊（默认推荐 `80%`）。
- 托盘菜单顶部实时显示当前状态（`当前状态` 前缀 + 当前保护目标说明 + 电量百分比，会话中附临时充满标记），并在上方列出所有可用保护选项供快速切换。

### 默认保护守护与「允许外部修改覆盖默认保护」

- **默认状态（开关未勾选，`RespectExternalModeChange = false`）**：TopUpGuard 守护你选定的默认保护目标 `DefaultProtection`。后台 tick 发现固件当前目标与 `DefaultProtection` 不一致时（例如被联想 Vantage、其他电源工具或手动改 BIOS 改动），会自动重新应用 `DefaultProtection` 并提示 `StatusProtectDefaultRestored`（`已恢复日常保护（已纠正外部修改）`）。
- **勾选开启后（`RespectExternalModeChange = true`）**：托盘项文字仍为 `允许外部修改覆盖默认保护`，含义变为「允许外部工具覆盖默认保护」。一旦检测到非 TopUpGuard 预期内的外部修改，程序**不会**把设置改回去，而是把外部目标保存为新的 `DefaultProtection`，并清掉正在进行的临时充满会话（`external-change`），状态栏提示 `已允许外部修改覆盖默认保护`。适合你同时使用厂商官方工具并希望以官方工具修改为准的场景。

### 临时充满 100% 与三重恢复细节

- 触发条件：`IsControlAvailable == true`、`GetFullChargeTarget() != null`、当前没有进行中的临时会话。满足条件时托盘显示 `临时充满 100%（1 小时自动恢复）` / `临时充满 100%（2 小时自动恢复）` / `临时充满 100%（3 小时自动恢复）`（时长取你保存的 `TopUpDurationMinutes`，仅 60/120/180 分钟有效，否则用默认 120 分钟）。
- 不支持临时充满到 100% 的情况（例如 HP 整数阈值 `UpperBound < 99`、HP 枚举缺标准满充选项、Dell 无 `Standard` 且上限不支持 100%）时，`GetFullChargeTarget()` 返回 `null`，托盘项禁用并附提示 `当前机型不支持临时充满到 100%`，不会强行开启会话。
- 会话恢复优先级：`TemporarySession.RestoreTargetSnapshot`（会话开始前硬件目标的快照，且当前 Provider 支持）→ `DefaultProtection` → `GetRecommendedDefaultTarget()`。因此如果你会话前临时切到了非默认档位，恢复时会精确回到会话前那一档。
- 自动恢复（到时 `topup-timeout`、拔电 `topup-unplug`、满充 `topup-full`）成功后会弹出托盘气泡提示恢复原因，并持久化保存状态。

### 开机自启与「联想电脑管家」`LenovoDisabled` 拦截说明（实测提醒）

#### 自启注册表的真实写法

托盘 `开机自动启动`（英文 `Start with Windows`）写入或删除用户级注册表项 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`：

- 值名：`TopUpGuard`（`StartupRegistration.ValueName`）
- 值类型：`REG_SZ`
- 值内容：`"<TopUpGuard.exe 完整路径>"` —— 用英文双引号包起来的绝对路径（`BuildRunCommand` 调用 `Path.GetFullPath` 后加引号），不带额外命令行参数。

手动命令示例（PowerShell）：

```powershell
New-Item -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Force | Out-Null
Set-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'TopUpGuard' -Value '"D:\Tools\TopUpGuard\TopUpGuard.exe"' -Type String
# 查看当前 Run 值：
(Get-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'TopUpGuard' -ErrorAction SilentlyContinue).TopUpGuard
```

#### 实测问题：联想电脑管家（Lenovo PC Manager）拦截/搬移自启项（`LenovoDisabled`）

在装有 **联想电脑管家** 的联想机器上实测发现：电脑管家的「启动项优化 / 启动项管理」会把第三方软件在 `Run` 键下的自启项识别为可优化对象，拦截或禁用并归入其禁用/优化记录（实测可见被搬入/标记为 `LenovoDisabled` 的禁用项，而 `Run` 下原自启值消失或被禁用）。

典型现象：
- 昨晚在托盘勾选了 `开机自动启动`，今天开机后 TopUpGuard 并没有自动启动。
- 打开注册表 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 查看，`TopUpGuard` 值不见了，或者被电脑管家「优化」后恢复原状。
- 托盘菜单里 `开机自动启动` 的勾选状态来自 `StartupRegistration.IsEnabled()` —— 它**只检查当前时刻 `HKCU\...\Run` 下 `TopUpGuard` 字符串值是否存在且非空**，无法感知电脑管家后台稍后又把启动项搬走或禁用的行为。所以「之前看到复选框是勾上的」并不代表重启后电脑管家没有拦截它。

两种解决办法（任选其一）：

**方法一：在联想电脑管家里允许/加白名单**
1. 打开 **联想电脑管家** → `启动项`（或「启动优化 / 启动项管理 / 优化记录」里的已禁用项目列表，即被归入 `LenovoDisabled` 的项目）。
2. 找到 `TopUpGuard`（或已禁用的对应项），选择 **允许启动 / 恢复启用 / 不再优化**（加入白名单）。
3. 回到 TopUpGuard 托盘，把 `开机自动启动` **取消勾选一次、再勾选一次**（确保 `HKCU\...\Run` 写入最新路径），并在 Windows「任务管理器 → 启动应用」中确认 `TopUpGuard` 状态为「已启用」。重启一次电脑验证。

**方法二（推荐，彻底绕开 Run 键拦截）：用任务计划程序登录任务启动，并设置 `ExecutionTimeLimit = PT0S`**
- 任务计划程序（Task Scheduler）的登录触发器由 Windows 计划任务服务（Schedule）读取任务定义启动，不依赖 `HKCU\...\Run` 注册表值，因此联想电脑管家针对 Run 键自启项的禁用/搬移不会把它关掉。
- **为什么必须把 `ExecutionTimeLimit` 设为 `PT0S`（无限执行时间）**：Windows 任务计划默认的执行时间限制是 **3 天（`PT72H`）**。TopUpGuard 是需要连续运行数周的常驻托盘进程，如果不把 `ExecutionTimeLimit` 改为 `PT0S`（`TimeSpan.Zero` 对应的无限期 ISO 8601 时长），计划任务会在启动满 **3 天后强制结束** `TopUpGuard.exe`，导致保护后台悄悄退出。
- 下面示例直接显式给 `$settings.ExecutionTimeLimit = 'PT0S'` 赋值，确保序列化结果一定是 `PT0S`：

```powershell
# 以普通用户登录触发（Interactive）+ 标准权限令牌（RunLevel Limited）创建开机登录任务
$exe = "D:\Tools\TopUpGuard\TopUpGuard.exe"
$action = New-ScheduledTaskAction -Execute $exe -WorkingDirectory (Split-Path $exe -Parent)
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 2 -RestartInterval (New-TimeSpan -Minutes 1)
$settings.ExecutionTimeLimit = 'PT0S'
Register-ScheduledTask -TaskName 'TopUpGuard-Logon' -Action $action -Trigger $trigger -Settings $settings -Description 'Start TopUpGuard tray protection at user logon' -RunLevel Limited -Force

# 验证 ExecutionTimeLimit 输出应为 PT0S：
(Get-ScheduledTask -TaskName 'TopUpGuard-Logon').Settings.ExecutionTimeLimit
```

任务计划补充说明：
- 上面参数里 `-AllowStartIfOnBatteries -DontStopIfGoingOnBatteries` 确保用电池供电时也会启动且不会因拔电源被停止；`-RestartCount 2 -RestartInterval (New-TimeSpan -Minutes 1)` 让异常退出时最多自动重启 2 次（间隔 1 分钟）。
- `-RunLevel Limited` 使用当前用户标准令牌（默认 `Interactive` 交互式登录，不保存密码，登录时不弹 UAC），保证每次用户登录都能干净启动驻留托盘。如果某次固件写入提示需要管理员权限，可在当次会话用托盘 `以管理员身份重启` 手动提权；若你明确希望每次开机都以管理员运行且能接受免 UAC 最高权限令牌的安全取舍，可改为 `-RunLevel Highest`（仅限个人专用管理员账户机器考虑）。
- 如果改用任务计划自启，请保持 TopUpGuard 托盘里的 `开机自动启动` **不勾选**，避免 Run 键和任务计划双路启动（即便同时触发，单实例 Mutex 也只会保留一个实例，第二个实例只会发消息让已有窗口弹出后退出）。
- 若联想电脑管家还开启了「计划任务启动项优化」，请把任务名 `TopUpGuard-Logon` 也加入允许列表。
- 以后想删除该任务：运行 `Unregister-ScheduledTask -TaskName 'TopUpGuard-Logon' -Confirm:$false`。

### Dell BIOS 管理员密码保护（拒写不弹 UAC）

当 Dell 机器在 BIOS 里设置了管理员密码（`root\dcim\sysman\wmisecurity` 下 `PasswordObject` 中 `NameId` 为 `Admin` 且 `IsPasswordSet` 为真）时，`DellChargeProvider` 在**写入前预检直接拒绝**，抛出普通 `BatteryControlException`：

`BIOS 已设置管理员密码，为保护安全本工具不代写也不保存密码，请在 BIOS 或 Dell Power Manager 中修改`

具体行为：
- **0 次 `SetAttribute` 调用**（不会传密码、不猜密码、不调用任何改密码接口，也不保存密码）。
- 抛出的是普通业务异常而**不是** `RequiresElevationException`，所以**不会触发 UAC、也不会陷入「重启为管理员再失败」的循环**。面板显示上述普通错误提示。此时请进 BIOS 设置界面、Dell Power Manager 或 Dell Command | Configure 用正规密码途径修改。

### Dell / HP `PendingReboot`（BIOS 接受但需重启后完全生效）

部分 Dell / HP 机型的 BIOS 会接受写入（`SetAttribute` 返回 `Status = 0` / `SetBIOSSetting` 返回 `ReturnValue = 0`），但把改动暂存到下次重启才生效，或 `IsChangePending` 保持为真。

- **Dell 判断**：写完重查 `CurrentValue` 与 `IsChangePending`（属性行或 `BIOSAttributeInterface` 上的标志）。数值匹配且无挂起变更 → `ApplyStatus.Applied`；否则在内存记录 `_pendingTarget` 并返回 `ApplyStatus.PendingReboot`。
- **HP 判断**：`SetBIOSSetting` 后重查 `Value` 与目标一致 → `Applied`；不一致 → 记录 `_pendingTarget` 并返回 `PendingReboot`。
- **协调器（`BatteryCoordinator`）收到 `PendingReboot` 的处理**：
  - 视为已接受写入，**清除失败错误与冷却计时**（`_lastError` 置空、`ClearCooldownLocked()`），**不进入失败冷却**，后续 tick 也不会因缓存 `_pendingTarget` 重复刷写硬件。
  - **会话与默认保护状态照常提交保存**（`CommitCandidateLocked` 持久化 `TemporarySession` 与 `DefaultProtection`），`effectiveSnap.CurrentTarget` 显示目标值并置 `IsPendingReboot = true`。
  - 状态栏显示明确通知文案：`BIOS 已接受设置，将在下次重启后完全生效`（英文 `BIOS accepted the setting; it takes full effect after restart`）。此时没有错误和冷却，状态行色调保持非错误的绿色正常样式，强调色按当前/默认目标关系着色（如实说明：代码并非把它当作错误红或冷却琥珀处理，而是给出明确「重启后完全生效」通知）。
- **你需要做的**：方便时重启一次 Windows。重启前机器实际充电行为可能仍是旧档位（即使界面当前目标显示新目标），重启后固件完全应用并重新回读。Provider 内存中的 `_pendingTarget` 覆盖在回读一致（Dell 还要求无 `IsChangePending`）或进程重启后清除。

### HP 只读与物理存在（`RequiresPhysicalPresence`）保护

`HpChargeProvider` 在调用 `SetBIOSSetting` 前检查 `HP_BIOSSetting`（找不到时退回对应枚举/整数设置行）上的标志：

- `IsReadOnly != 0` → 抛 `BatteryControlException`：`该 BIOS 充电设置为只读，无法修改`（英文键 `ErrorBiosReadOnly`），**不写 WMI**。
- `RequiresPhysicalPresence != 0` → 抛 `BatteryControlException`：`该 BIOS 设置需要开机物理按键确认，工具不代写`（`ErrorPhysicalPresenceRequired`），**不写 WMI**。程序不会模拟物理按键确认。
- WMI 访问被拒绝 → 抛 `RequiresElevationException`，状态栏提示 `需要管理员权限：右键托盘图标选择「以管理员身份重启」`（若已是管理员则提示 `已处于管理员权限但固件/BIOS 仍拒绝写入（可能受密码或策略限制）`），并记录冷却避免频繁重试。
- `SetBIOSSetting` 返回 `ReturnValue != 0` → 普通 `BatteryControlException`（`ErrorBiosWriteFailedFormat`），自动写入失败进入冷却保护。

### ASUS 离散值与缓存回读局限说明

- 写入使用 `root\wmi` 下 `AsusAtkWmi_WMNB` 的位置参数方法 `DEVS`，参数精确为 `[0x00120057, percent]`。
- UI 提供 4 个离散预设胶囊：`60`、`70`、`80`、`100`（推荐默认 `80`，临时充满目标 `100`）。`IsSupportedTarget` 接受 `Kind="stop"` 且 `StopPercent` 在 **20–100** 之间的目标；越界直接拒绝不调 WMI。
- `DEVS` 返回值在 `0` 到 `0x7FFFFFFF` 之间视为写入接受；负数、空值或非数值抛普通 `BatteryControlException`；WMI 访问拒绝抛 `RequiresElevationException`。
- 回读调用 `DSTS`（参数 `[0x00120057]`）。很多华硕机型的 `DSTS` 对该设备返回的是 ACPI 缓存值、0、负数、超过 100 或异常，因此回读处理为：
  - `DSTS` 在 `1`–`100`：作为 `CurrentTarget` 展示，但可靠性标记为 `CacheOnlyReadback`（非完全可信的实时回读）。
  - `DSTS` 无效但本进程本次运行已经写过目标：回退显示上次写入的目标 `_lastWrittenTarget`，同样标记 `CacheOnlyReadback`。
  - `DSTS` 无效且尚未写过：`CurrentTarget = null`、`ReadbackReliability = None`，`BlockWritesForUnknownState = false` —— 手动点击档位仍然放行；自动默认守护在 `CurrentTarget` 未知时不盲目写硬件。
- 每次成功的 ASUS 写入 `ApplyResult.IsReadbackCacheOnly = true`，协调器会在状态提示末尾追加后缀 **`（回读为缓存值，请观察实际充电确认）`**（英文 ` (cached readback; verify charging behavior)`）。**请务必通过电量是否停止上涨、充电指示灯变化等实际充电现象确认限充生效**，不要只看界面回读数字。

### 需要管理员权限与 UAC 提权交接安全机制

当写入因权限不足抛出 `RequiresElevationException` 时，TopUpGuard 只在状态栏给出明确文字提示 `需要管理员权限：右键托盘图标选择「以管理员身份重启」`（`ErrorRequiresElevation`），后台 tick **绝不会自动弹 UAC 窗口**。程序清单默认为 `asInvoker`（标准权限启动）。

点击托盘 **`以管理员身份重启`**（英文 `Restart as administrator`）后的真实流程：

1. **如果已经是管理员运行**：弹出气泡 `当前已处于管理员运行状态`（`AlreadyAdminNotice`），不重新启动进程。
2. **当前非管理员**：调用 `StartupHandover.StartElevatedProcess` 启动新进程：
   - `UseShellExecute = true`，`Verb = "runas"`（触发 Windows UAC 弹窗）。
   - 参数为 `--handover-from <当前进程PID> --config "<当前 state.json 路径>"`。
3. **你在 UAC 弹窗点「否 / 取消」**：`Process.Start` 抛异常被 `TryOldSideHandover` 捕获返回 `false`，**旧进程不退出**，继续按当前权限在后台保护电池，同时弹出气泡 `已取消管理员提权，继续按当前模式后台保护`（`AdminRestartCancelled`），状态栏同步提示。
4. **你在 UAC 弹窗点「是」**：
   - **先启动新管理员进程，再优雅退出旧进程**：`TryOldSideHandover` 先 `StartElevatedProcess` 成功返回后，才调用旧进程的 `ExitApplication()`（停止轮询定时器、正常关闭窗口并释放 `NotifyIcon`、退出消息循环并返回退出码 `0`）。切换过程不改写硬件档位，硬件保护保持连续。
   - **新进程等待旧进程退出后再拿 Mutex，超时绝不抢锁**：带 `--handover-from` 的新进程调用 `StartupHandover.WaitAndAcquireMutex` 轮询旧 PID 是否还在运行（`100` 次 × `100` 毫秒 = **10 秒默认预算**）；确认旧进程退出后才尝试创建/获取 `Local\TopUpGuard.SingleInstance` 全局会话内互斥锁。如果 10 秒内旧进程仍未退出，新进程**绝不抢占 Mutex、也不弹旧窗口**，写日志后静默返回退出码 `0`。
   - **跨管理员账户也不丢配置**：命令行显式带上 `--config "<原 state.json 路径>"`，新进程直接使用该配置文件路径（默认在 `%APPDATA%\TopUpGuard\state.json`），而不是用新管理员账户下的默认路径重新建空配置。因此即使用户在 UAC 弹窗里输入了**另一个管理员账户的凭据**，语言、主题、默认保护目标、临时会话配置也全部原样继承。（日志目录 `%LOCALAPPDATA%\TopUpGuard\logs` 则按新进程用户上下文解析。）
   - **如实说明气泡行为**：代码在新进程因提权交接启动时**不会**额外弹一条「正在以管理员运行」的气球通知；只有你在已是管理员时再次点击 `以管理员身份重启` 才会看到 `当前已处于管理员运行状态`，或在操作结果、自动恢复、诊断导出完成、出错时弹出对应气泡。

### 多显示器居中与 DPI

- `app.manifest` 同时声明 `PerMonitorV2, PerMonitor` 与 `dpiAware = true/pm`，配合界面矢量绘制在不同缩放比例（100% / 125% / 150% / 200%）和跨屏拖动时保持文字与图标清晰。
- 显示窗口时通过 `Screen` 获取当前显示器 **WorkingArea（工作区）**，用 `WindowPlacement.CenterInWorkArea` 计算居中位置（自动避开底部/侧边任务栏区域）并保证窗口完整落在工作区内；多显示器混接不同分辨率/缩放比例时窗口在所在屏幕内居中，不超出可视区域。

### 关闭窗口、退出托盘与下次启动恢复（如实说明）

- **点右上角关闭图标（`close` 区域）或按键盘 `Esc`**：**只是隐藏主窗口到托盘，后台保护仍在运行**。第一次通过关闭按钮隐藏时会弹气泡 `电池保护仍在后台运行`（内容：「点击关闭只是隐藏到系统托盘，右键托盘图标可快速切换保护。」）。轮询间隔自适应（`ComputePollIntervalMs`）：临时会话进行中 5 秒一次、面板可见且无会话 10 秒一次、隐藏无会话 60 秒一次；启动 15 秒后自动执行一次工作集修剪（`TrimWorkingSet`）降低内存占用。
- **托盘菜单 `退出`（英文 `Exit`）**：调用 `ExitApplication()` 优雅结束进程——停止定时器、正常关闭主窗口、退出消息循环、释放并隐藏托盘图标，进程退出码为 **`0`**，并在当天日志写入 `Tray app exited normally`。
- **退出托盘时硬件保持现状**：退出进程时程序**不会**向固件写入「恢复默认」或「切回某档」指令，**当前硬件充电保护档位/阈值保持现状继续生效**。
- **会话恢复挂起到下次启动**：如果退出时还有一个未结束的临时充满 `TemporarySession`，它会连同 `DeadlineUtc` 与 `RestoreTargetSnapshot` 一起保留在 `state.json` 中。下次启动 TopUpGuard 时，`PolicyEngine.OnStartup` 按当前 UTC 时间判断：
  - **关机期间已经过了截止时间** → 清除会话并立即执行恢复写入（目标取 `RestoreTargetSnapshot` → `DefaultProtection` → 推荐默认目标），原因码 `startup-topup-expired`。
  - **截止时间尚未到且当前 Provider 支持临时充满目标** → 继续会话（已在满充目标则 `topup-active` 不写；不在满充目标则 `topup-resume` 补写满充目标）。
  - **当前 Provider 不再支持满充目标**（例如当前固件不提供满充目标，GetFullChargeTarget() 返回 null）→ 清除会话并恢复到之前的目标（`topup-restore-unsupported`）。
  - **没有临时会话** → 若 `HasUserPreference` 为真且当前硬件目标与 `DefaultProtection` 不一致，执行 `startup-reconcile` 恢复默认保护；首次运行（`HasUserPreference` 为假）则采纳当前固件状态作为默认（`adopt-current`），不乱改用户当前档位。

## 隐私与离线声明

- **零遥测、零网络请求**：程序内没有任何网络请求代码、统计 SDK、崩溃上报或自动更新联网模块，运行时完全离线工作，不连接任何服务器。（导出电池报告仅调用系统本地命令 `powercfg.exe /batteryreport` 生成 HTML 文件，并在本地默认浏览器中通过 Shell 打开（`Process.Start` + `UseShellExecute = true`）；只有诊断 JSON 导出才会调用本机资源管理器 `explorer.exe /select,` 选中文件，不会自动打开 JSON 文件本身。）
- **数据只保存在本机**：
  - 配置文件：`%APPDATA%\TopUpGuard\state.json`（`StateStore` 用 `DataContractJsonSerializer` 序列化，先写 `.tmp` 再原子替换/移动；文件损坏时自动备份 `.bak` 并用默认配置启动。首次运行若新配置不存在而旧目录 `%APPDATA%\BatteryCare\state.json` 存在，会尝试一次性复制迁移旧配置，迁移失败不阻断启动）。
  - 运行日志：`%LOCALAPPDATA%\TopUpGuard\logs\topupguard-yyyyMMdd.log`（保留最近 14 天；记录运行事件与异常消息，公开分享前请自行扫一眼有无个人路径）。
  - 电池报告：`导出电池报告`（`Export Battery Report`）生成 `%TEMP%\topupguard-battery-report-时间戳.html` 并在本地浏览器打开。
- **适配诊断导出**：托盘菜单 **`导出适配诊断 (JSON)`**（英文 **`Export Diagnostics (JSON)`**，代码键 `DiagExportMenu`，中文值为 `导出适配诊断 (JSON)`）由 `DiagnosticExporter` 生成 `TopUpGuard-diagnostics-yyyyMMdd-HHmmss.json`（依次尝试「文档」→「桌面」→ `%TEMP%` 目录），写完后打开资源管理器并选中该文件。导出完成后状态提示 `适配诊断已导出：<路径>`。

### 诊断 JSON 包含哪些字段

顶层 6 个字段：

- `app`：`version`（程序集版本）、`supportLevelOfActiveProvider`（`Verified` / `Experimental` / `ReadOnly`）、`activeProviderVendorKey`（`lenovo`/`dell`/`hp`/`asus`/`fallback`）、`isAdminProcess`（是否管理员进程）、`language`（当前界面文化名，如 `zh-CN`）。
- `system`：`osVersion`（`Win32_OperatingSystem.Version`）、`manufacturer`（`Win32_ComputerSystem.Manufacturer`）、`model`（`Win32_ComputerSystem.Model`，公开机型型号）、`biosVersion`（`Win32_BIOS.SMBIOSBIOSVersion`，或 `Version`）。
- `battery`：`percent`、`isAcOnline`、`cycleCount`、`temperatureC`、`voltageMv`、`designCapacityMWh`、`fullChargeCapacityMWh`（来自当前 Provider 快照；快照读取失败时回退 `Win32_Battery` 的电量与设计容量）。
- `providerProbes`：数组，每项 `{ vendorKey, probed, available, reason }`，覆盖 `lenovo`、`dell`、`hp`、`asus` 四个默认候选的探测可用性与原因，并附加汇总的 WMI 查询错误原因（已脱敏）。
- `chargeSettings`：数组，每项 `{ name, currentValue, possibleValuesText, lowerBound, upperBound, isReadOnly, requiresPhysicalPresence }`。只收集名称含 `Batt` 或 `Charge`（不区分大小写）的电池相关项，来源为 Dell `EnumerationAttribute`/`IntegerAttribute` 与 HP `HP_BIOSEnumeration`/`HP_BIOSInteger`（HP 还合并 `HP_BIOSSetting` 上的只读/物理存在标志）。
- `privacyNote`：固定文本 **`"Contains model and BIOS version only; safe to attach to a public issue."`**。

### 脱敏与排除规则（与代码一致）

- **设计上不读取/不包含的敏感信息**：**不查询、不导出机器序列号**（不读取 `Win32_BIOS.SerialNumber`）、**不包含 MAC 地址**、**不包含机器 UUID**（不读 `Win32_ComputerSystemProduct.UUID`）、**不包含 BIOS 密码**、**不包含 Windows 用户名或计算机名**。
- **密码相关设置项整行剔除**：`FilterSettingRows` 调用 `ContainsSensitiveName`，凡 `name` 中包含 `password` 或 `passwd`（不区分大小写）的行**直接从 `chargeSettings` 中移除**；非电池相关名称的行也不收集。
- **字符串脱敏规则（`SanitizeText` + `Clean`）**：对所有写入 JSON 的文本字段与原因说明执行：
  1. 正则 `[A-Za-z]:\\Users\\[^\\/\\r\\n""']+`（忽略大小写）匹配到的任意盘符 `:\Users\<用户名>` 路径段，统一替换为 `<盘符>:\Users\<user>` 形式（代码实际固定写成盘符字母 `C` 加 `:\Users\<user>`，不含真实用户名）。
  2. `/Users/<名称>` 形式路径替换为 `/Users/<user>`。
  3. 文本中残留的 `pass(word|wd)`（忽略大小写）片段替换为 `[redacted]`。
- 即便有以上自动脱敏，厂商 WMI 报错文本格式千奇百怪，公开贴出 `providerProbes.reason` 前仍建议你快速扫一眼。手动贴日志或截图时请勿包含序列号与 BIOS 密码。

## 命令行参数表

可执行文件：`TopUpGuard.exe`（`WinExe` 子系统。`--probe` 与 `--self-test-switch` 在交互式终端运行时通过 `AttachConsole` 附加父控制台输出；被管道或重定向捕获时直接写标准输出，因此 `.\TopUpGuard.exe --probe | Out-String` 总能稳定拿到文本）。

参数名不区分大小写（`StartupHandover.ParseArgs`）。

| 参数 | 参数值 | 行为说明 | 退出码 |
| --- | --- | --- | --- |
| 无参数 | — | 启动常驻托盘应用（互斥锁 `Local\TopUpGuard.SingleInstance`）。首次运行（新配置且未复制旧配置）自动显示主面板。若已有普通实例占用互斥锁，作为第二实例向 `Local\TopUpGuard.SingleInstance.ShowPanel` 事件发信号（最多重试 20 次，每次间隔 150 ms）让已有面板弹出，随后本进程退出。 | 正常托盘退出 `0`；第二实例成功通知已有实例显示窗口为 `0`；第二实例未能通知到已有实例、或托盘致命异常为 `1` |
| `--show` | 无 | 启动托盘并强制在启动时显示主面板（`ShowOnStartup = true`，非首次也弹窗）。若已有实例在运行，与第二实例一样只通知已有窗口弹出并退出。 | 同无参数：成功/正常退出 `0`，失败 `1` |
| `--probe` | 无 | 只读探测模式（不写任何硬件档位）：通过 `ProviderRegistry.Select` 选 Provider，调用 `EnsureInitialized()`（忽略异常）与 `ReadSnapshot()`，按行输出 `key=value`，不启动界面。 | 成功 `0`；发生异常输出 `ERROR: <异常消息>` 并返回 `1` |
| `--self-test-switch` | 无 | **仅限联想厂商机器**（检查 `Win32_ComputerSystem.Manufacturer` 含 `lenovo`）。读取当前档位与注册表镜像 `HKCU\Software\Lenovo\VantageService\AddinData\IdeaNotebookAddin` 的 `BatteryChargeMode`，切换 `Conservation` ↔ `Normal` 到相反模式并用 `SetModeVerified`（3 秒超时）回读验证，随后在 `finally` 中**恢复原档位**并校验/手动修复注册表镜像（`regRestoredManually` 记录是否手动改回镜像）。注意：会在真机上真实切换一次充电模式再切回，仅供诊断使用。 | 非联想机器：输出 **`SELFTEST_UNSUPPORTED`**，返回 **`2`**。切换与恢复都成功：输出 `SWITCH_OK ...` 与 `RESTORE_OK ...`，返回 `0`。初始读取失败输出 `SELFTEST_SETUP_ERROR: ...` 返回 `1`；切换或恢复失败输出 `SWITCH_ERROR`/`RESTORE_ERROR`/`SELFTEST_FAILED` 并返回 `1` |
| `--handover-from` | `<pid>`（必填正整数） | **UAC 提权交接内部参数**（由托盘 `以管理员身份重启` 自动传入，列出以便完整查阅）：等待 `<pid>` 对应旧进程退出后获取单实例 Mutex（预算 `100 × 100ms` 共 10 秒，超时不抢锁）。手动传参也可生效。 | 正常退出或等待旧进程超时静默退出均为 `0`（超时时写日志 `Handover mutex wait timed out...` 不抢锁）；致命异常 `1` |
| `--config` | `<路径>`（必填非空路径） | **内部交接参数**（也可单独用于高级调试）：指定 `state.json` 配置文件路径替代默认 `%APPDATA%\TopUpGuard\state.json`，并令 `firstRun = false`（除非同时传 `--show`，否则启动时不强制弹主窗口）。 | 按托盘正常生命周期返回 `0`（正常退出）或 `1`（异常） |

**未知参数行为**：传入未识别的参数、空参数、`--handover-from` 非整数/缺失/≤0、`--config` 缺失或空白时，程序输出一行 Usage 文本：

`Usage: TopUpGuard.exe [--show | --probe | --self-test-switch]`

并返回退出码 **`2`**。注意 `--probe` 与 `--self-test-switch` 如同时传入，`Main` 会优先执行 `--probe`；正常使用请一次只传一个主功能参数。

### `--probe` 输出键名说明

输出为逐行 `键=值` 文本，键名精确如下（共 13 行）：

| 键名 | 取值含义 |
| --- | --- |
| `vendor` | Provider 的 `VendorKey`：`lenovo`、`dell`、`hp`、`asus`、`fallback` |
| `supportLevel` | `Verified` / `Experimental` / `ReadOnly` |
| `mode` | `CurrentTarget.OptionId` 为 `Storage`→`Conservation`、`Normal`→`Normal`、`Quick`→`RapidCharge`，其他非空 `OptionId` 原样输出；无 `OptionId` 但有 `StopPercent`→`stop:<百分比>`；否则 `Unknown` |
| `supported` | 逗号分隔的 `Kind="mode"` 模式名（`Storage`/`Normal`/`Quick` 映射为 `Conservation`/`Normal`/`RapidCharge`），如 `Conservation,Normal,RapidCharge`；离散 `stop` 或 `range` 选项不计入，故 Dell 区间/HP 数值/ASUS 下可能为空字符串 |
| `targetKind` | `CurrentTarget.Kind`（`mode`/`stop`/`range`），无目标为空字符串 |
| `startPercent` | `CurrentTarget.StartPercent` 整数或空字符串（区间起充电量） |
| `stopPercent` | `CurrentTarget.StopPercent` 整数或空字符串（停充/上限电量） |
| `percent` | 当前电池百分比整数或空字符串 |
| `acOnline` | `True` / `False`（首字母大写布尔文本）或空字符串（未知） |
| `cycleCount` | 电池循环次数整数或空字符串（取决于接口能否提供） |
| `temperatureC` | 电池温度摄氏度整数或空字符串（取决于接口能否提供） |
| `isControlAvailable` | `True` / `False`（是否具备充电控制能力） |
| `addinDir` | 联想 `IdeaNotebookAddin` 解析到的目录路径（仅 `vendor=lenovo` 时有值，其他为空字符串） |

## 从源码构建与测试

### 开发环境

- Windows 10 / 11 x64。
- **.NET 8 SDK**（例如 8.0.4xx，`dotnet --version` 验证；CI 使用 `'8.0.x'`）。`Directory.Build.props` 中配置了 `<PackageReference Include="Microsoft.NETFramework.ReferenceAssemblies" Version="1.0.3" PrivateAssets="All" />`，NuGet restore 会自动拉取 .NET Framework 4.8 参考程序集，所以直接用 `dotnet build` 即可编译 `net48`（GitHub `windows-latest` runner 同样开箱即用）。也可以用 Visual Studio 2022 打开 `TopUpGuard.sln`。
- `Directory.Build.props` 固定：`TargetFramework = net48`、`LangVersion = 7.3`（**禁止使用 C# 8+ 语法**）、`PlatformTarget = x64`。

### 构建与测试命令

```powershell
dotnet restore TopUpGuard.sln
dotnet build TopUpGuard.sln -c Release
dotnet test tests/TopUpGuard.Tests/TopUpGuard.Tests.csproj -c Release --no-build -- RunConfiguration.TargetPlatform=x64
```

务必在 `dotnet test` 末尾带上 `-- RunConfiguration.TargetPlatform=x64`：项目编译目标为 x64，不带该参数时 VSTest 默认起 x86 测试宿主，可能导致位数相关加载异常。

Release 输出目录 `src\TopUpGuard\bin\Release\net48\` 只有 `TopUpGuard.exe`、`TopUpGuard.exe.config`、`TopUpGuard.pdb`（**0 个第三方运行时 DLL**）。

### 本地一键打包 zip

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\build-release.ps1 -Version "v1.0.0"
```

- 产物：`dist-release\TopUpGuard-v1.0.0-win-x64.zip`（注意文件名含 `v` 前缀，与 GitHub Release 完全一致）和 `dist-release\SHA256SUMS.txt`。
- zip 根目录直接包含 `TopUpGuard.exe`、`TopUpGuard.exe.config`、`README.txt`（英文快速说明，纯 ASCII）、`README.zh-CN.md`（中文完整说明）与 `LICENSE`，**没有外层文件夹包裹**，也不含 `.pdb` 或 `.dll`。
- `dist-release/` 已写入 `.gitignore`，不会污染仓库。

## 贡献指南与升级标准

欢迎提交代码改进和真机兼容性报告！在动手改代码前请阅读 **[CONTRIBUTING.md](CONTRIBUTING.md)**，其中包含：

- 分支与 PR 规范（小而专注的提交、必须带测试、构建 0 警告 0 错误、C# 7.3）。
- 如何新增一个品牌的 `IChargeControlProvider`（目录/命名空间约定、`VendorKey` 与 `ProviderRegistry.MatchBrandVendorKey` 匹配、`ControlStyle` 与 `RegionId` 关系、`IsControlAvailable` 单一事实来源、`TryProbe` 只读零写入、`GetFullChargeTarget` 可空语义、`ApplyResult` 的 `Applied`/`PendingReboot` 与 `IsReadbackCacheOnly`、异常分层 `RequiresElevationException` vs `BatteryControlException`）。
- 强制单测要求（`FakeWmiGateway` / `FakeProvider` 覆盖探测、护栏、异常、边界；测试中绝不写真实硬件或真实 `HKCU\Run`）。
- **安全红线**：禁止裸写 EC 端口、禁止内核驱动、禁止打包或调用厂商命令行工具（如 `cctk`）、禁止收集/保存/猜测 BIOS 密码或调用改密码接口、禁止分发厂商专有 DLL（联想 DLL 只能从用户本机已装 Vantage 目录运行时反射加载）。

兼容问题与适配报告请直接提交 Issue，使用仓库内置模板：
- 普通问题：[Bug 报告模板](.github/ISSUE_TEMPLATE/bug_report.yml)（页面选择 `Bug report`）
- 真机兼容性验证：[兼容性验证报告模板](.github/ISSUE_TEMPLATE/compatibility_report.yml)（页面选择 `Compatibility report`），或参考 [docs/compatibility.md](docs/compatibility.md)。

### Experimental → Verified 升级标准

某个品牌/型号想从 **Experimental** 升级为 **Verified**，必须在对应真实硬件上完成并贴出完整证据：
1. **写入 → 回读**：写入保护目标后通过 WMI/固件接口回读到对应值（或确认记录为已说明的 `PendingReboot`）。
2. **真实停充观察**：观察电池电量是否在限值附近真正停止上涨（或通过充电电流/指示灯确认停止充电），**不能只凭缓存回读数字**。
3. **重启后复验**：重启 Windows 后检查保护设置仍持久生效，且 TopUpGuard 重启后的守护/恢复行为符合预期。
4. 提交时附带软件版本、公开机型型号（如 `21LF`，**不要贴序列号**）、BIOS 版本、接口/插件版本（如 `IdeaNotebookAddin` 版本）以及脱敏后的「导出适配诊断 (JSON)」内容，并在 PR 中同步更新 [docs/compatibility.md](docs/compatibility.md) 与两份 README 的兼容矩阵。

## 非官方声明、商标与免责声明

- **非官方项目**：TopUpGuard 与 **联想（Lenovo）、戴尔（Dell）、惠普（HP）、华硕（ASUS）** 均无任何官方隶属、合作、赞助或背书关系，也不是上述厂商维护的工具。文中出现的品牌名仅用于说明硬件兼容性。Lenovo、ThinkBook、ThinkPad、Vantage、Dell、Dell Command、Power Manager、HP、ASUS、Windows、.NET 等商标与注册商标均归各自所有者所有。
- **不分发厂商专有文件**：本仓库与发布包不捆绑、不分发任何联想 Vantage DLL 或厂商专有程序，也绝不调用 `cctk` 等外部厂商命令行工具。联想模式下 `BatteryManagementContract.dll` 与 `IdeaBatteryAgent.dll` 仅在你本机已安装 Vantage `IdeaNotebookAddin` 的目录中由程序运行时通过反射加载。
- **固件相关性与风险自负**：充电阈值最终由机器 EC/BIOS 固件执行，实际效果与固件版本、Vantage 插件版本、系统电源策略及第三方电源工具密切相关。即便程序做了回读，回读值也可能是缓存值（如 ASUS `DSTS`）或需重启才完全生效（Dell/HP `PendingReboot`）。`Experimental` 标签明确代表尚未在维护者真机上验证。使用本软件即表示你理解并自行承担相应风险，修改保护目标后请自行观察真实充电行为确认。
- 本软件按 **MIT 许可证** 提供，软件按「现状」（"AS IS"）提供，不附带任何明示或默示担保。在法律允许的最大范围内，作者与贡献者不对因使用或无法使用本软件造成的电池损耗、固件状态变化、数据丢失或其他损失承担责任。详见 [LICENSE](LICENSE)。

## 路线图（Roadmap）

- **ThinkPad 支持**：调研联想 ThinkPad 专用电源/充电接口（区别于 `IdeaNotebookAddin` 的机制），新增独立 Provider 并在真实 ThinkPad 真机完成验证后开放支持。
- **更多品牌社区真机验证**：收集 Dell、HP、ASUS 各机型与 BIOS 版本的社区验证报告，将符合证据标准的型号从 **Experimental** 提升为 **Verified**，持续扩充 [docs/compatibility.md](docs/compatibility.md) 已验证列表。
- **安装器与 winget 分发**：提供可选的安装包（如 per-user 安装器）与 `winget` 清单支持；视项目发展评估代码签名以减少 SmartScreen 提示。
- **会议 / 日历联动**：探索**完全离线、严格 opt-in（需用户显式授权）**的本地日历联动（如读取本地日历忙闲/会议时间），在会议或外出前智能建议开启临时充满到 100%，保持零网络请求与零隐私上传原则。
