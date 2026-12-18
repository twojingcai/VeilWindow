# Veil Window

一个独立的 Windows 窗口隐私隐藏工具。只用**一个快捷键**：按下即隐藏软件与指定窗口，再按一次即恢复并唤出设置窗口。

本项目是从零实现的，仅借鉴同类软件的功能设计思路，未复制任何现有软件的代码或资源。

## 编译

需要 .NET 8 SDK 与 Windows。项目本地已附带 SDK，可直接使用：

```powershell
cd VeilWindow
C:\Users\Administrator\WorkBuddy\2026-11-27-10-48-45\.dotnet\dotnet.exe build -c Release
```

产物位于 `bin\Release\net8.0-windows\`，这是**框架依赖版**：体积很小，但目标电脑必须安装 **.NET 8 Desktop Runtime**（`Microsoft.NETCore.App 8.0` + `Microsoft.WindowsDesktop.App 8.0`）。只装 .NET Framework 4.x 无法运行。

**版本号只在一个地方配置**：项目根目录的 `version.txt`（一行 `x.y.z`）。csproj 在编译期读取它生成程序集/exe 版本，应用「关于」页读取同一个文件的内容显示版本，发布脚本也用它决定输出目录、压缩包名和 Git 标签。升级版本时**只改 `version.txt` 一处**，其余全部自动同步。

发布为**自包含版**（目标机无需安装任何 .NET 运行时），执行统一发布脚本：

```powershell
.\publish.ps1
```

脚本会读取 `version.txt`，把产物放到 `bin\Publish\<版本号>\`，生成 `VeilWindow-v<版本号>-win-x64.zip`，并打印 SHA256 和供 Release 说明使用的 `release-notes.txt`。加 `-WithRelease` 可在已登录 `gh` 的情况下顺带创建 Release。

默认 `PublishSingleFile=true` 只把托管 DLL 打进 exe，WinForms/WPF 的 5 个原生 DLL 仍会放在 exe 旁边；加 `IncludeNativeLibrariesForSelfExtract=true` 才会把它们也打进 exe，得到真正的单文件。自包含版约 150 MB，目标机要求 Windows 10 1607 / Server 2016 或更高版本。程序清单要求管理员权限，启动时会弹 UAC，这是隐藏 DiskGenius 等提权程序所必需的。

> 本项目仅引用 .NET 自带框架，无第三方 NuGet 依赖。`app.ico` 已嵌入 exe，运行时配置由程序在 `%APPDATA%\VeilWindow\config.json` 自动生成，无需随包分发。

## 使用方法

1. 首次运行后，右键托盘图标 → **设置** → **运行中的进程**（默认第一页）。列表只显示当前有窗口的应用（每个进程一行，含 PID 与标题），可用搜索框按名称或标题过滤，点「刷新」更新。
2. 勾选要隐藏的进程，点击「**加入列表**」（即时生效，无需保存）。这类未单独绑定快捷键的进程，由托盘右键「隐藏窗口 / 显示窗口」批量控制。
3. 在 **设置** 页顶部是「软件快捷键（隐藏 / 唤出设置窗口）」输入框（默认 `Alt+1`）：它**只控制软件本身**——设置窗口打开时按下即关闭（隐藏软件），关闭时按下即重新打开（唤出软件，出现在 Alt+Tab 中）。它不会影响任何第三方应用。设置页下方还有「启动与行为」（含开机自启、隐身模式等）、「伪装托盘名称与图标」、「密码保护」、「语言」分组。
4. 单独控制某进程：在下方统一列表中**选中一行** → 在「进程快捷键」框录制组合键 → 点「给选中行设置快捷键」；也可勾选进程后点「测试隐藏/显示」立即验证。该键只切换这一个进程的窗口。
5. **彻底隐身**：在 **设置** 页「启动与行为」分组勾选「隐身模式」并保存后，通过右键「隐藏窗口」隐藏目标时托盘图标才会一起消失，平时启动后仍可见。需要改设置或退出时，按软件快捷键（默认 `Alt+1`）即可唤出设置窗口（Alt+Tab 中能找到），点左下角「退出」即可；也可用任务管理器结束进程 —— 下次启动会自动恢复被隐藏的窗口。不勾选隐身模式时，隐藏后托盘图标始终保留，可直接右键恢复或退出。
6. **密码保护**：在「设置」页「密码保护」分组点「设置密码」，输入两次后**立即生效，不需再点底部的「保存」**。此后每次启动程序后，第一次点托盘「设置」、按软件快捷键唤出设置窗口、或从托盘退出，都会要求输入密码；验证一次后本次运行内不再询问。忘记密码时，退出程序（或任务管理器结束进程）并删除 `%APPDATA%\VeilWindow\config.json` 即可重置；下次启动会自动恢复被隐藏的窗口。正常退出程序时会自动恢复所有被本工具隐藏的窗口。

## 配置说明

| 配置项                                            | 说明                                                                                                                       |
| ---------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------ |
| `HideHotkey`                                   | 软件快捷键（格式如 `Alt+1`）：只隐藏/唤出 Veil Window 设置窗口本身，不影响第三方应用；旧配置中的 `ShowHotkey` / `PanelHotkey` 保存时会自动同步为同一个值                   |
| `StealthMode`                                  | 隐身模式：隐藏目标时不显示托盘图标                                                                                                        |
| `HideTargets`                                  | 纳入批量管理的进程名列表（按 PID 匹配），由「加入列表」生成，受托盘右键「隐藏窗口」控制                                                                           |
| `ProcessHotkeys`                               | 进程专属快捷键列表，每项含 `ProcessName` / `Hotkey` / `Enabled`                                                                       |
| `StartWithWindows`                             | 写入当前用户注册表 Run 项实现自启                                                                                                      |
| `MuteWhenHidden`                               | 通过 WASAPI 静音对应进程的音频会话                                                                                                    |
| `HighPriorityWhenHidden`                       | 隐藏时提升进程优先级，恢复时还原                                                                                                         |
| `CloakEnabled` / `CloakName` / `CloakIconPath` | 伪装托盘显示的名称与 `.ico` 图标                                                                                                     |
| `PinHash`                                      | PIN 的 SHA-256 加盐哈希，不保存明文                                                                                                 |
| `Language`                                     | 界面语言：`zh`（中文）、`en`（English）、`ja`（日本語）、`ko`（한국어）、`de`（Deutsch）、`fr`（Français）、`es`（Español）、`ru`（Русский）、`pt`（Português） |

## 实现要点

- **窗口枚举**：`Win32.EnumWindows`，排除子窗口、系统 Shell 窗口与自身进程；保留 UWP 容器窗口类
- **按进程匹配**：`Process.GetProcessesByName` 解析进程名 → PID，`ListByPid` 枚举该 PID 的窗口（含不可见），避免名称解析差异导致「找不到窗口」
- **隐藏/恢复**：`ShowWindow(SW_HIDE)` + `SetWindowPos(SWP_HIDEWINDOW)` 双 API 组合（同时移除任务栏按钮并抵御只监听单一 API 的应用），恢复用 `SW_RESTORE` + `SWP_SHOWWINDOW`
- **看门狗**：`System.Windows.Forms.Timer` 每 0.7 秒重新枚举目标窗口，重新隐藏被应用自行恢复的窗口并捕捉新建窗口
- **崩溃恢复**：隐藏的窗口句柄写入 `%APPDATA%\VeilWindow\hidden-windows.json`，下次启动先恢复，避免被强制结束后窗口永久不可见
- **全局热键**：`RegisterHotKey` + 消息专用窗口（`HWND_MESSAGE`）接收 `WM_HOTKEY`；热键按名称动态分配 Id，支持任意数量的进程绑定，并用 `MOD_NOREPEAT` 防止长按连续切换；注册失败时收集并提示，启动时先清理旧实例避免热键被占用

## 故障排查

- **快捷键按了没反应**：
  1. 确认托盘图标存在且程序在运行（任务管理器中进程名为 `VeilWindow`，无空格）；
  2. 再双击一次 exe —— 新版会自动结束旧实例并接管，热键重新注册；
  3. 若启动时弹出"快捷键注册失败"提示，说明组合键被系统/输入法/其他软件占用，到设置里换成别的组合；
  4. 需要排障时可用 `VeilWindow.exe --trace` 启动，日志写在 `%APPDATA%\VeilWindow\trace.log`，记录每个热键的注册结果和每次按键的响应；
  5. `VeilWindow.exe --diag-hotkeys` 会自检热键注册与消息接收，结果写入 `%APPDATA%\VeilWindow\hotkey-diag.log`。
- **DiskGenius 等提权应用隐藏无效**：这类程序以管理员权限运行，普通权限进程对它的窗口调用 `ShowWindow` / `SetWindowPos` 会返回 `ERROR_ACCESS_DENIED (5)`。请使用新版 `VeilWindow.exe`（清单已声明 `requireAdministrator`），启动/UAC 提示时点「是」；开机自启时也会弹出 UAC，这是正常现象。若仍无效，用 `--trace` 启动，日志会出现 `Hide access denied` 记录。
- **统一隐藏引擎**：`WindowVisibilityService` 一次枚举全部顶层窗口，按 PID / 进程名 / 窗口标题匹配目标；同时调用 `ShowWindow` 与 `SetWindowPos` 并忽略 `ShowWindow` 对已隐藏窗口的 false 返回值，所有隐藏窗口都记录 scope（全局或进程名），退出时统一恢复
- **进程列表**：只收录拥有可见、非 DWM-cloak 且带标题窗口的进程（用 `DwmGetWindowAttribute(DWMWA_CLOAKED)` 过滤虚拟桌面/后台窗口），按进程名去重，排除系统服务
- **进程名模糊匹配**：一个应用可能由多个进程组成、窗口与托盘图标分属不同进程名（如百度网盘窗口为 `BaiduNetdisk`、托盘为 `BaiduNetdiskUnite`，WPS 窗口为 `wps`、托盘为 `wpscloudsvr`）。配置一个名字即可匹配同族的其它进程（前缀匹配，最短 3 字符），窗口与托盘图标都能被正确隐藏/恢复
- **音频静音**：Core Audio `IAudioSessionManager2` 枚举会话，按进程 ID 匹配并 `SetMute`
- **密码**：固定盐 + SHA-256，比较使用常数时间比较

## 限制

- 仅支持 Windows，且隐藏/恢复依赖 Win32 API，需要在交互式桌面会话中运行
- 音频静音依赖系统默认渲染设备与 WASAPI 会话，若无音频设备会静默跳过
- 「伪装」仅改变托盘名称与图标，不修改进程在任务管理器中的真实名称
- 隐藏依赖 Win32 窗口可见性 API，极少数完全自绘的无窗口应用（如部分全屏 UWP 游戏）可能无法隐藏；看门狗会持续重试，但不能保证 100% 生效
- 隐身模式下从任务管理器强制结束进程时，正常退出清理逻辑不会运行，依赖下次启动时的崩溃恢复来还原窗口
- 进程优先级修改在权限不足时可能失败，但不影响隐藏功能

## 开源授权

本项目采用 [MIT License](LICENSE)。你可以自由使用、修改、分发本软件（包括用于商业用途），只需在副本或重要部分保留版权声明和许可声明。软件按「原样」提供，不附带任何担保。

版权所有 © 2026 ChuanChao Shen。

## 支持项目

如果 Veil Window 对你有帮助，欢迎通过微信赞赏支持开发。赞赏完全自愿，不影响软件的任何功能。

<img src="docs/wechat-donate.png" alt="微信赞赏码" width="240" />
