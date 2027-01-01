# Windows 安装 CXT12E4 Bridge

用 Orca 的电脑可在 `%LOCALAPPDATA%\Cxt1024Bridge\session-source.txt` 中写入 `orca` 并[重启 Bridge](#登录启动与手动恢复)。L1、L2 和两组状态灯将使用 Orca，无需 WSL。详见 [Orca 映射和验证](../../README-CXT12E4.md#windows-可选的-orca-模式)。未指定时保留 Codex 和 tmux。

在 Orca 前台，L1 旋转 K1 调节当前模型支持的推理强度，旋转 K2 切普通对话。L2 手动切入后用 K1 切对话、K2 后退或前进。普通文件夹的对话需保留已打开的标签页，Bridge 可通过「跳转到…」定位。运行 `Cxt12E4Bridge.exe --orca-probe` 只读查看切换条件。参见[模型差异和排查步骤](../../README-CXT12E4.md#orca-旋钮和对话切换)。

启用 Orca 后，右键 Bridge 托盘图标，选「分层按键设置 → [Orca Bot 排序…](../../README-CXT12E4.md#orca-bot-排序)」。按名称为各位置选择 Bot，点「保存并生效」，无需重启。12E4 Pro 使用前六位，22E4 Pro 使用全部八位。顺序只保存在本机，不随设备配置导出。

这个目录是 Windows 的安装入口。键盘固件只负责发送私有触发码；自动切层、快捷键、K4 加速滚动、ChatGPT/tmux 切换和状态灯都需要 Windows Bridge 在本机运行。

## 可选输入法与主键盘

安装器保留已有设备设置。Windows 输入模块初始关闭，可从托盘「输入法与主键盘」打开，载入[推荐预设示例](input.windows.example.json)或导入 KBLAutoSwitch.ini 后保存。启动前请退出独立 KBL 与 HJKL。应用层参数、按键和恢复说明见[使用说明](../../README-CXT12E4.md#Windows-输入法与主键盘)。

## 准备

- Windows 10/11 x64。
- 使用已刷入项目自定义固件的普通版 CXT 12E4，或按下文配置原厂 12E4 Pro。Xbox 可用蓝牙或 USB 连接，Bridge 通过 XInput 读取一个手柄。
- 从 [项目仓库](https://github.com/zhangyu0806/CXT12E4-Bridge) 克隆默认 `main` 分支，或下载源码 ZIP 后解压，进入含 `build.ps1` 的目录。
- Windows 自带的 .NET Framework 64 位 C# 编译器必须存在于 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`。

## 22E4 Pro

[专用操作说明](22E4-Pro.md) · [硬件对照 JSON](22E4-Pro.reference.json) · [交互手册](https://cxt12e4.11166666.xyz/22e4.html)

USB 5754:22E4 使用原厂 v2.0.3。按说明配置后运行 `Install-22E4-Pro.ps1 -CheckOnly`，再使用同一入口安装。键盘基础层采用 21 个手柄按钮和固定 Enter。K1–K3 及 K4 按下用右 Ctrl 组合，K4 旋转用 JS_21 / JS_22。7 号静态灯效名为 `CXT 22E4 Bridge`。专用入口检查硬件和配置，不改键盘。

## 12E4 Pro

Orca 模式下，12E4 Pro 左两列为 Bot 01–06，右两列为普通对话 01–06，两组各自按行编号。默认在 L1、L2 短按打开，任意层单独长按 650 毫秒切回 Orca。12 颗灯空位和空闲均为白色，状态色优先，连续 40 分钟无键鼠输入暂时熄灯。若断电后灯光不能更新，手动打开 CXT Hub 等待识别后退出，或运行本目录 [Enable-12E4-Pro-Recovery.ps1](Enable-12E4-Pro-Recovery.ps1) 单独开启 12E4 Pro 的自动恢复。默认关闭。[详细步骤](../../README-CXT12E4.md#windows-12e4-pro-状态灯)

Windows 支持 USB 有线 12E4 Pro 原厂 v3.0.3（协议 3）。请勿使用普通版 QMK 固件、VIA 备份或刷写命令。Bridge 安装器不会替你改写 Pro 键位或启用灯效。

1. 用 [CXT Hub](https://cxtkb.com/support.html) 备份当前存档。在第 0 层从左到右、从上到下将十二键设为 F13–F24。四个旋钮各按逆时针、顺时针、按下的顺序设置右 Ctrl 组合。K1 用 F19、F21、F14，K2 用 F22、F24、F17，K3 用 F16、F18、F20，K4 用 F13、F15、F23。
2. 打开「灯效管理 → 自定义方案」。确认编号 7 的槽位可专用，若已有个人方案请先备份并移到别处。设为「静态」，选择非零亮度（例如 62/255），保存为 `CXT Bridge`，点「使用灯效」设为全局。取消当前层单独的灯效绑定，然后退出 CXT Hub。
3. 按下文启动 Bridge。`--list` 应显示 `PRO`。Codex 任务键 1、2、3、5、6、7 在 L1 短按打开，跨层长按 650 毫秒。tmux 键 9、10、11、12、8、4 对应会话 01–06，长按 650 毫秒切入，短按保留原快捷键。完成未读为绿，成功打开转白。运行蓝、等待黄、错误红，空位熄灭。
4. Pro 使用静态状态色。只有颜色变化时才保存并回读专用方案，亮度沿用你的设置。退出 Bridge 后键盘可能保留最后的颜色。打开 CXT Hub 会暂停更新，改选其他全局灯效即可停用。普通版的层呼吸、心跳断联熄灯和白灯测试命令不适用于 Pro。

## 推荐安装

在仓库根目录打开 PowerShell：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install\windows-home\Install-Cxt12E4Bridge.ps1
```

按默认选项安装时，安装器依次完成以下步骤。

1. 从当前源码构建控制台版并运行无输入、无 HID 写入的 `--self-test`。
2. 自测通过后构建窗口版。
3. 先停止旧守护进程，再停止 Bridge，覆盖旧文件前保留时间戳备份。
4. 安装到仓库内被 Git 忽略的 `outputs\home-runtime\Cxt12E4Bridge.exe`。
5. 安装同源构建的 `Cxt12E4Watchdog.exe`。升级时清理旧版 Bridge 的 Run 启动项、启动文件夹快捷方式和直接启动主程序的旧计划任务。
6. 注册计划任务 `Cxt12E4BridgeWatchdog` 并立即运行，验证守护进程和 Bridge 主程序各有一个实例。

安装不需要管理员权限，也不会刷写键盘固件。

请保留默认运行目录 `outputs\home-runtime`。也可用 `-InstallDirectory` 指定其他长期保留的目录，更新和验证时请使用相同目录。

## 登录启动与手动恢复

默认安装、更新和登录时，Windows 任务计划程序都通过同一个任务 `Cxt12E4BridgeWatchdog` 启动守护进程。任务使用当前登录用户的交互会话和普通权限（`Limited`）。守护进程启动 Bridge，每 30 秒检查一次，发现主程序意外停止就重新启动它。计划任务还会每分钟触发一次，守护进程意外停止时可恢复运行。任务仍在运行时，Windows 忽略重复触发（`IgnoreNew`）。

**托盘退出后如何恢复**　在托盘选「退出」会停止两个进程，并暂停本次登录期间的自动恢复。下次登录会自动启动。想立即恢复，直接双击安装目录中的 `Cxt12E4Bridge.exe` 即可。修改 Orca 模式等需要重启的设置后，也可先退出再双击。

也可用 PowerShell 执行 `--resume`。以下命令适用于从仓库根目录恢复默认安装的 Bridge。若安装时指定了其他目录，请替换路径。

```powershell
& ".\outputs\home-runtime\Cxt12E4Bridge.exe" --resume
```

不要在临时 Agent、Orca 或终端会话里用 `Start-Process` 直接启动守护进程或常驻主程序，以免会话结束时连带停止它们。请使用上面的恢复入口，由 Windows 启动计划任务。

**维护时停止进程**　`--exit` 只停止 Bridge，守护进程仍会重新启动它。需要停止两者时，先对已安装的程序执行 `--watchdog-exit`，等待守护进程退出，再执行 `--exit`。前一条命令和托盘退出一样会暂停自动恢复，直到下次登录或手动恢复。

| 安装选项 | 对启动的影响 |
| --- | --- |
| `-NoStart` | 安装后暂不启动。保留登录任务时，下次登录或手动恢复后开始运行。 |
| `-NoAutoStart` | 移除 Bridge 自动启动项，不安装登录任务。默认只运行主程序，无守护进程。可与 `-NoStart` 同用。 |
| `-PrepareOnly` | 只准备文件，不停止现有 Bridge，不修改启动项，也不启动新实例。 |

## 同时安装 WSL/tmux Agent 状态集成

已有 WSL 环境，并使用 OpenCode、Claude Code、Grok 和 tmux 时，可运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install\windows-home\Install-Cxt12E4Bridge.ps1 -InstallWslIntegrations
```

WSL 安装器会备份再更新用户目录中的 CXT 专用脚本、OpenCode 插件、Claude hooks 和 Grok hooks；不会安装或修改 systemd DrvFS watchdog，也不会覆盖非 CXT 的 Claude hooks。

## 打开说明

托盘「使用说明（Windows / Mac）」打开 Windows 手册，顶部可切换平台。「快捷键总表」打开 [Windows 快捷键](https://cxt12e4.11166666.xyz/shortcuts.html)，其中也有[登录启动和恢复步骤](https://cxt12e4.11166666.xyz/shortcuts.html#bridge-startup)。离线可在浏览器打开源码中的 `docs/cxt12e4-manual/index.html`。

## Codex 键 10 修复（2026-11-06）

L1 键 10 短按直接调用触发按键时所在 Codex 窗口的“显示/隐藏侧边面板”按钮，兼容简体、繁体和英文界面。Xbox 的 RT+方向右使用相同动作。旧版发送的 `Ctrl+Alt+B` 可能被其他程序的全局快捷键截获；新版不再发送它。若窗口已经切换、按钮缺失、不可用或识别不唯一，本次动作停止并记日志，不触发贴图或其他快捷键。键 10 长按仍切换 tmux session 02，L8 的截图和贴图映射不变。

升级后切到 Codex L1，短按键 10 两次，应分别展开、收起右侧面板，且不出现贴图；再测试 Xbox RT+方向右。若没有动作，先确认托盘显示 L1，以及“分层按键设置”中的键 10 没有自定义覆盖；只检查对应按键，不必重置整层。日志中的 `L1 key 10` 可区分控件调用与安全取消。此版本的构建和自动测试不代替 Windows 实机验收。

## 任务状态灯

22E4 Pro 的九个任务在运行中等待回答时亮黄。Codex 明确报告本轮成功结束后，未答的异步提问卡不再占用黄灯，完成未读亮绿。按任务键成功打开后转白。详见 [22E4 Pro 说明](22E4-Pro.md)。

12E4 系列的 Codex 六任务与 Mac 使用相同规则：运行中蓝色，完成未查看绿色，空闲、已查看或手动停止白色，等待输入黄色，明确失败红色。通过 12E4 任务键或 Xbox 选择面板成功打开已完成任务后转白；查看确认只对应当前轮次并持久保存，重启 Bridge 后仍为白色。尚未查看的完成保持绿色；下一轮运行转蓝、完成后重新亮绿。手动停止不算错误。等待你回答时亮黄，包括边工作边提问；对应问题全部回答后，若仍在运行则转蓝，最终完成转绿。本轮回复结束不等于提问已解决：只要本轮仍有未回答且未在 Bridge 忽略的提问，就保持黄色，点开也不会提前确认完成；对应问题答完后，继续运行转蓝，确实完成才转绿。手动停止仍转白，新一轮按新状态判断。发出问题的受理回执不算用户回答。

在 ChatGPT 原生提问卡片点“跳过”后，若黄灯仍保留，打开 Bridge 菜单 →“忽略此提问…”，按任务键号选择具体问题，再点“忽略此提问”。这里只调整本机 Bridge 的提示，不会替你回答、关闭原生卡片、继续或停止任务。仍有其他未回答且未忽略的问题时保持黄灯；全部处理后，正在运行恢复蓝色，已完成恢复绿色（之前已确认查看的完成仍为白色）。同一窗口可用“恢复等待提示”撤销。记录按任务、本轮和具体问题保存，重启 Bridge 后保留；新一轮和新提问不受影响。仅支持当前六任务的异步提问，权限请求和同步阻塞等待不能忽略；列表打开后状态若已改变，会要求刷新。Mac 与 Windows 规则相同，记录各自在本机保存。此入口不会自动跟随 ChatGPT 原生“跳过”，需要额外操作一次。


本地 Codex 任务若在电脑关机或重启前仍记为运行、且没有结束事件，Bridge 会根据本机启动时间将这次中断恢复为白色；已有完成记录按是否已查看保持绿色或白色。Bridge 不凭运行时长判定完成。同一次开机期间若缺少结束记录，仍无法可靠确认任务是否已结束。

tmux 会话仍使用完成确认：新完成亮绿，长按对应灯位切入确认后转白；历史完成不会在重启后重新点绿。没有任务或 session 的灯位熄灭。

## 四个设备的设置与实机检查

安装后右键托盘图标 →「分层按键设置」→ 22E4 Pro、12E4 Pro、12E4 或 Xbox。选择应用层，修改后点「保存并关闭」。Windows 配置在 `%LOCALAPPDATA%\Cxt1024Bridge\profiles.windows.json`。导入和导出包含全部设备，仅支持 Windows 格式。「本层恢复默认」会清除当前设备当前层的按键覆盖，其他设备不受影响。4K 主屏默认至少两倍显示。多键盘同接时的相同报码和灯光限制见[四个设备的分层设置](../../README-CXT12E4.md#windows-四个设备的分层设置)。

八层默认统一：X 左键 / 按住拖拽、Y 右键、A 回车确认、B Esc。A 是 Enter，具体效果由前台应用决定，在终端会执行当前输入。原 X 的专用动作移到 RT+L3，L3 单按仍打开本层设置；例如 Codex 聚焦输入框、tmux 缩放 pane、Notion 快速搜索。Codex 层（L1）按下右摇杆 R3 发送 Tab，RT+R3 保留中键；其他层 R3 仍是中键。RT+L3 可先聚焦输入框，Tab 按当前焦点处理。RT+A/B/X/Y 的原有组合保留，终端层 RT+X/Y 仍是 copy-mode 和暂存 / 恢复输入。

先在空白桌面或测试窗口验证左摇杆、X 拖拽、Y 右键、A 确认、B Esc 和右摇杆滚动，再验证 Menu 短按面板 / B 关闭、Menu 长按暂停与恢复，再在 Codex 测试 R3 的 Tab 和 RT+R3 中键，最后逐层验证 RT 组合。终端测试使用已有会话，普通操作若有多个客户端需明确 `CXT_TMUX_TTY`，不会自动建 session。说明和具体默认映射见 [Windows 在线说明](https://cxt12e4.11166666.xyz/index.html?device=xbox)。

下载包的 `build-manifest.json`（原生构建）或 `package-manifest.json`（交叉构建）记录构建来源和验证范围。标为 cross-compiled 的 EXE 未在 Windows 执行过；安装器仍会在本机重新构建并完整自测。GitHub Windows runner 的原生自测也不代表手柄和应用已实测。首次安装后按在线清单确认。

## 验证

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install\windows-home\Verify-Cxt12E4Bridge.ps1
```

默认安装且正在运行时，核对以下结果。使用自定义运行目录时，请给验证命令加上安装时使用的 `-InstallDirectory` 参数。

| 字段 | 预期值 |
| --- | --- |
| `Verified` | `True` |
| `StartupMode` | `TaskScheduler` |
| `WatchdogScheduledTask` | `Cxt12E4BridgeWatchdog` |
| `ProcessCount` | `1` |
| `WatchdogProcessCount` | `1` |

验证结果还会列出程序的 SHA-256 和进程 ID。运行日志保存在以下位置。

```text
%LOCALAPPDATA%\Cxt1024Bridge\bridge.log
```

有意使用 `-NoStart` 暂停运行时，验证可加 `-SkipProcessCheck`。使用 `-NoAutoStart` 时可加 `-SkipAutoStartCheck`。跳过的项目需另行确认。


## 只准备文件，不影响当前 Bridge

用于测试安装包或指定临时目录：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install\windows-home\Install-Cxt12E4Bridge.ps1 `
  -InstallDirectory C:\Temp\Cxt12E4Bridge-Test -PrepareOnly
```

此模式会构建、自测并复制文件，但不会停止现有 Bridge、写开机启动或启动新进程。

## 卸载

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install\windows-home\Uninstall-Cxt12E4Bridge.ps1
```

卸载会移除安装器管理的程序、说明和 `Cxt12E4BridgeWatchdog` 计划任务，同时清理本项目旧版的 Run 启动项、StartupApproved 记录、启动文件夹快捷方式和旧计划任务。带时间戳的备份及运行日志会保留。
