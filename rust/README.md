# Fossil Dock · Rust

适用于 Windows 11 x64。解压整个目录，保留 hardware 子目录。

## 运行与回退

- 双击 fossil-dock.exe 预览。首次使用时从 %LOCALAPPDATA% 复制 GrantDock 的相关设置至 FossilRustPreview。预览不接管原生任务栏、工作区或 Win 快捷键，不申请管理员权限。点击应用、托盘、音量等仍会执行实际操作。
- 需要接管时，退出预览和旧 Dock，双击 Start-Rust.cmd。其等价命令为 `fossil-dock.exe --live`。与旧版共用 GrantDock0 单实例互斥量和 GrantDock.* 设置。不会修改开机启动项。
- 在齿轮 → 通用 → 退出 Dock 中退出。确认原生任务栏恢复后，启动原来的 C# Dock.exe 即可回退。切换前可另存 %LOCALAPPDATA% 下的 GrantDock.*，需要恢复原始配置时在两个版本均退出后恢复副本。
- 勾选 CPU 或主板温度时，正式模式会尝试启动 hardware/DockSensors.exe。仅该采集器需要管理员确认和已安装的 PawnIO。可取消确认，或加 --no-elevation。没有独立读数时尝试 TrafficMonitor 托盘提供的温度，再无读数显示「—」。本包未安装驱动。
- `--live --sandbox --no-elevation` 用副本验证接管与恢复。该模式仍会修改运行期间的工作区并接管已启用的快捷键。

## 操作

- Win 或左端开始图标打开启动器。输入中文、英文、拼音或首字母，回车启动首项，Esc 关闭。右键应用可以固定、移动或新建分组。
- 拖文件到中间 Dock 固定，右键已固定项取消。Ctrl + 滚轮调整大小。
- 齿轮打开独立设置窗口。首页编辑需要保存，其他项目即时生效。左侧指标可单独选择。右侧托盘支持左右键、收起和展开，点击声音或网络进入控制中心。
- Win + A 打开控制中心。快捷键接管可在通用页关闭。

## 开发

从仓库 rust 目录运行 `./build.ps1 -Package`。需要 Rust 2024 工具链与 Windows 链接器。构建脚本优先使用本机 obj 下的便携工具链，否则使用环境里的 Cargo。首次构建由 pawn.ps1 从 LibreHardwareMonitor v0.9.6 下载两个 PawnIO 模块和许可声明，验证 SHA-256 后在编译时嵌入模块。Cargo.lock 固定 Rust 依赖。单独构建主程序可使用 `cargo build --release --locked --bin fossil-dock`。

`--snapshot` 在当前目录输出 6 个预览帧及 frames.txt。帧格式为小端 i32 宽、高和预乘 BGRA 像素，内容包含本机应用名称和图标，勿提交。计时覆盖 90 次模拟指针扫描的绘制与分层窗口更新，不代表实际屏幕刷新率。

## 架构与限制

参考 [WinRust topbar](https://github.com/HuhDept/WinRust/tree/main/plugins/topbar/src) 的分屏全屏判断、后台读取和任务栏恢复思路。窗口为 Win32 分层窗口，Direct2D 软件 DC 渲染，DirectWrite 排字。背景采用透明渐变和轮廓，无实时桌面折射。未替换 Explorer。仅在主屏显示 Dock，针对原生任务栏位于顶部、底部且未自动隐藏的布局设计。没有验证所有 DPI、休眠、桌面切换及系统更新组合。

主程序与守护进程使用同一个 Rust 可执行文件。应用目录、图标、窗口、托盘及性能计数器分别在后台读取。硬盘指标按系统卷对应的物理盘采集。GPU 温度采用 Intel Level Zero。独立 Rust 采集器直接使用 PawnIO，无需 .NET。当前支持 Ryzen 7 5800X 和 MSI MAG B550M MORTAR WIFI (MS-7C94) 的 NCT6687D System 通道。其他型号仅尝试托盘回退。模块来源 https://github.com/namazso/PawnIO.Modules ，许可见 hardware/THIRD-PARTY-NOTICES.txt。
