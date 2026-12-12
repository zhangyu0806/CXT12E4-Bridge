# 隔离回归测试

从仓库根目录或任意目录运行：

```sh
python3 integrations/hammerspoon/tests/run.py
```

运行器优先寻找 Lua 5.4（`lua5.4` / `lua54` / `lua`），也可用 `--lua /path/to/lua` 指定。macOS 未安装独立 Lua 时，回退到 `/Applications/Hammerspoon.app` 内的 LuaSkin；自定义位置使用 `--luaskin /path/to/LuaSkin`。`--verbose` 显示逐项结果。

每个测试文件在独立子进程 / Lua VM 中运行。所有 `hs` API 都是 mock；测试不会连接正在运行的 Hammerspoon、操作实际窗口、启动应用、发送键鼠输入或修改 tmux 状态。需要拖动模块的场景也只在 mock VM 中加载本目录随附的 `window_span_drag.lua`。

| 测试文件 | 检查数 | 内容 |
| --- | ---: | --- |
| `test_presentation.lua` | 31 | 输入释放预算、原生全屏退出、按序动画、有限聚焦重试、Show Desktop / Mission Control 保护、诊断 |
| `test_preparation_rollback.lua` | 11 | 准备阶段快照、全屏回滚、撤销次序、窗口已关闭 / AX 异常 |
| `test_workspace_layouts.lua` | 90 | 应用获取、缺少窗口、Notion 唤回、Ghostty 新窗口、队列、回滚 |
| `test_workspace_retry.lua` | 15 | 跨屏尺寸重试、恢复原生全屏、精确恢复普通窗口 |
| `test_obsidian_span.lua` | 15 | 跨屏 Dock 边界（含 ChatGPT / Codex / Obsidian）、动态 Dock 高度、水平跨屏不变、轻微屏幕错位、A 恢复、固定布局与撤销、维护修复、拒绝单屏及错误宽度 |
| `test_layout_failure_diagnostics.lua` | 3 | 失败信息、恢复及真实用户取消 |
| `test_routing.lua` | 3 | 布局快捷键路由和菜单 |
| `test_placement.lua` | 2 | Claude 布局和默认配置 |
| `test_screen_navigation.lua` | 19 | 按编号循环移屏、拔插与重排、尺寸与恢复链路、上下物理方向、无效目标无副作用、可选初始化无 L 冲突 |
| `test_span_tabs.lua` | 13 | 标签点击、轻微抖动、快速连点、延迟回缩、键盘导航、真实拖窗、A 恢复与普通窗口隔离 |
| `test_span_drag.lua` | 42 | 直拉底边、组合键松开、显示器变化、回执、补试、超时、指针隐藏与归位顺序、手动接管、Esc、热重载、缺少扩展、自动补回双屏、普通分屏和重复 A |
| `test_menu_bar_mode.lua` | 19 | 主副屏混合登记、异步校验与超时、慢菜单栏过渡、取消、AX 短暂异常、窗口身份、偏好恢复和无闪烁重载 |
| **合计** | **263** | |

默认加载公开包中的源码和示例角色占位符。可设置绝对路径 `WM_TEST_SOURCE`、`LAYOUT_TEST_SOURCE`、`SCREEN_NAVIGATION_TEST_SOURCE` 对比其他源码；显示器默认值必须与公开测试夹具相同。测试夹具中的 `REPLACE_WITH_*` 和 `TEST_UNUSED_SCREEN_UUID` 是合成标识，不对应真实设备。

模拟测试使用替身记录指针的隐藏、定位和显示顺序。实际验收可在空白文本窗口中按三键 + A，确认指针在跨屏时隐藏、归位后显示，再次按 A 恢复窗口。另一次在拖动期间按 Esc，确认鼠标没有卡在按下状态，指针能显示。还应单独验证实体键盘映射、辅助功能授权、应用启动速度和 macOS 原生全屏动画。
