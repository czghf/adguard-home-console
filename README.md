# AdGuard Home 控制台

一个轻量的 Windows 桌面控制面板，用来管理以 Windows 服务方式运行的 [AdGuard Home](https://github.com/AdguardTeam/AdGuardHome)：启动 / 停止 / 重启服务、查看运行状态、暂停广告过滤、检查版本与更新。

> **非官方项目**：本项目是第三方开源工具，与 AdGuard Software Ltd. 无关，未使用其官方图标或标识。名称中的 "AdGuard Home" 仅用于说明兼容的软件。

**v2.0 已从 PowerShell 脚本重写为原生 C# WinForms 程序**：单个 exe（约 290 KB，图标与 Logo 已内嵌），零运行时依赖（Windows 10/11 自带 .NET Framework 4.x 即可），窗口约 0.2 秒出现，启动完成后常驻工作集约 1–10 MB（私有提交约 38 MB）。

![界面截图](docs/screenshot.png)

## 功能

- **服务状态**：运行状态每 4 秒刷新；PID / 内存占用 / 运行时长由后台线程每分钟采样一次（不占用 UI 线程）
- **服务操作**：启动 / 停止 / 重启，按需请求管理员权限（UAC；通过自身 `-Action` 参数提权，不依赖 PowerShell）
- **停止前警告**：本机 DNS 指向 `127.0.0.1` 时，停止服务会导致无法解析域名，面板会先提示可改用「暂停保护」
- **暂停 / 恢复保护**：调用 AdGuard Home API 开关广告过滤（`/control/status`、`/control/protection`），网络不受影响；首次使用输入一次面板密码（用户名 `admin`），密码经 Windows DPAPI 加密保存在 `%LOCALAPPDATA%\AdGuardHomeControl\cred.bin`，并自动兼容迁移旧版 PowerShell 版保存的 `cred.dat`
- **版本检测**：打开面板先展示上次检测缓存，同时后台静默刷新（读取官方 `version.json`）；在线失败时回退读取 AdGuard Home 日志
- **更新（内置优先）**：点击「更新版本」后后台调用 AdGuard Home 自身的在线更新接口（`/control/version.json`、`/control/update`），更新请求最长等待 180 秒，随后最多再轮询 90 秒确认新版本上线；失败时引导去 GitHub 发布页下载 zip，再用 `Update-AdGuardHome.ps1` 做带备份与回滚的离线更新
- **安装位置**：首次运行弹出「选择安装位置」向导，记住到 `%LOCALAPPDATA%\AdGuardHomeControl\installdir.txt`；主界面可随时点「更改…」重选
- **真实配置读取**：Web 管理面板地址 / 端口（含 HTTPS）、DNS 监听端口从 `AdGuardHome.yaml` 读取；开机自启从服务注册表读取（自动 / 自动延迟 / 手动 / 禁用）
- **高分屏支持**：清单声明 DPI 感知，按比例布局，100% / 125% / 150% / 200% 缩放清晰
- **无黑窗、单文件**：`dist\AdGuardHomeConsole.exe` 可直接复制到任意位置单独运行；不写注册表、不写系统目录

## 环境要求

- Windows 10 / 11（系统自带 .NET Framework 4.x 即可，无需安装 .NET SDK 或其他依赖）
- 已安装 AdGuard Home 并注册为 Windows 服务，默认服务名 `AdGuardHome`
- 管理员账户（仅在启动/停止/重启服务、离线更新做实际替换时需要提权；日常查看与暂停保护不需要管理员）

## 快速开始

直接双击 `AdGuardHomeConsole.exe`（或复制到桌面重命名为 `AdGuard Home 控制台.exe`）即可。

### 从源码构建

Windows 10/11 自带 .NET Framework 4.x 的 C# 编译器，无需安装 Visual Studio：

```powershell
powershell -ExecutionPolicy Bypass -File .\build\build.ps1
```

构建产物输出到 `dist\AdGuardHomeConsole.exe`（图标与 Logo 已作为资源嵌入），同目录还会复制 `Update-AdGuardHome.ps1` 和 `Update-AdGuardHome.bat` 供离线更新使用。

### GitHub Actions 自动构建与发布

仓库内置 `.github/workflows/build-release.yml`：

- 推送到 `main`、提交 PR 或手动触发 `workflow_dispatch`：在 `windows-latest` 上编译 exe，并上传构建产物（Actions Artifacts）。
- 推送 `v*` 标签（例如 `git tag v2.0.0 && git push origin v2.0.0`）：自动编译并创建对应的 GitHub Release，附件包含单文件 `AdGuardHomeConsole.exe` 与打包了离线更新脚本的 `AdGuardHomeConsole-<tag>-win.zip`。

## 命令行用法

```text
AdGuardHomeConsole.exe -Action start|stop|restart|status     # 无界面操作服务（status 输出状态并返回退出码）
AdGuardHomeConsole.exe -CheckVersion                         # 检测版本（无界面）
AdGuardHomeConsole.exe -Diagnose                             # 输出程序版本、安装目录、资源等诊断信息
AdGuardHomeConsole.exe -TryBuiltinUpdate                     # 试一次 AdGuard Home 内置更新并打印结果
AdGuardHomeConsole.exe -PickDir                              # 只弹出「选择安装位置」对话框并打印结果
AdGuardHomeConsole.exe -PickZip                              # 只弹出安装包选择框并打印结果
AdGuardHomeConsole.exe -InstallDir "D:\AdGuardHome"          # 临时指定安装位置
AdGuardHomeConsole.exe -SelfTest -Shot out.png               # 自检：渲染界面、输出关键字段与截图后退出
AdGuardHomeConsole.exe -SelfTest -MockLatest v1.0.1 -Shot out.png   # 验证「有新版本」状态显示
```

## 更新流程（内置优先，失败再手动离线）

1. **调用 AdGuard Home 自己的更新**
   - 先请求 `POST /control/version.json`（`recheck_now: true`）让 AdGuard Home 重新检查可用版本
   - 再请求 `POST /control/update`，由 AdGuard Home 完成下载、校验、替换并重启服务（需要面板密码；已保存过则不再询问）
   - 更新在后台线程执行，界面不冻结；请求因服务重启断连也会继续轮询 `/control/status` 确认版本，避免误报失败
2. **内置更新不可用 / 失败时**
   - 弹窗说明原因，询问是否打开 GitHub 发布页；确认后用默认浏览器打开，用户自行下载 Windows 版 zip
   - 下载完成后回来选择 zip（会先检查压缩包内是否含 `AdGuardHome.exe`）
3. **离线更新**
   - 以管理员身份运行 `Update-AdGuardHome.ps1 -Zip <zip> -InstallDir <安装位置>`，备份、替换并在失败时自动回滚

`Update-AdGuardHome.ps1` 也可单独使用（`Update-AdGuardHome.bat` 是双击入口，默认从 `%LOCALAPPDATA%\AdGuardHomeControl\` 读取）：

```powershell
powershell -ExecutionPolicy Bypass -File .\Update-AdGuardHome.ps1              # 交互选择 zip 后升级
powershell -ExecutionPolicy Bypass -File .\Update-AdGuardHome.ps1 -Zip "D:\Download\AdGuardHome_windows_amd64.zip"
powershell -ExecutionPolicy Bypass -File .\Update-AdGuardHome.ps1 -DryRun       # 只校验，不改动
```

## 性能说明（本机实测，150% 缩放）

| 指标 | 旧版（PowerShell 脚本） | 原生 C# 版（v2.0） |
|---|---|---|
| 双击到窗口出现 | 约 2.2–3.0 秒 | **约 0.2 秒** |
| 界面信息全部就绪 | 窗口出现后再等 1–3 秒 | 窗口出现时基本就绪（版本先用缓存，后台刷新） |
| 常驻工作集（WS） | 约 176–186 MB | **约 1–10 MB**（启动后回收工作集） |
| 私有提交内存 | 约 139–145 MB | 约 38 MB（空白 C# WinForms 窗体的下限约 30 MB） |
| 空闲 CPU | 每 4 秒约 0.39 秒（单核 8–10%） | 约 0%，仅每分钟一次后台采样进程信息 |

> 内存说明：常驻工作集通过启动后回收降到十几 MB 以内；私有提交内存仍由 .NET Framework / WinForms 运行时保留约 30–38 MB，这是该技术栈的固定成本，不会随时间增长。

## 项目结构

```text
adguard-home-console/
├─ src/                       # 原生 C# 源码（.NET Framework 4.x / WinForms）
│  ├─ Program.cs              # 入口、命令行模式、DPI 与启动流程
│  ├─ MainForm.cs             # 主界面、服务控制、保护切换、版本与更新
│  ├─ Core.cs                 # 配置 / 版本 / JSON / DPAPI 凭据 / HTTP / 更新任务
│  ├─ Native.cs               # 原生服务 PID、进程信息后台采样、工作集回收
│  ├─ Dialogs.cs              # 安装位置选择、面板密码对话框
│  └─ Theme.cs                # 配色、字体、缩放与控件工厂
├─ build/
│  ├─ build.ps1               # 一键构建到 dist/（调用系统自带 .NET Framework 编译器）
│  ├─ app.manifest            # DPI 感知与 asInvoker 清单
│  └─ make-icon.ps1           # 重新生成图标
├─ icons/                     # 图标与 Logo（构建时嵌入 exe 资源）
├─ Update-AdGuardHome.ps1     # 离线更新脚本（备份、替换、失败回滚）
├─ Update-AdGuardHome.bat     # 更新脚本双击入口
├─ legacy/                    # 旧版 PowerShell 控制台与启动器（仅供回溯参考）
├─ dist/                      # 构建产物（AdGuardHomeConsole.exe）
└─ README.md / LICENSE
```

## 参考的同类项目

- [AdGuard Home Manager](https://github.com/JGeek00/adguard-home-manager)（Flutter，多平台客户端）：确认了 AdGuard Home API 的认证与保护开关流程，以及 HTTP/HTTPS 面板地址兼容思路
- [AdGuard Tray App](https://github.com/dennismenze/AdGuardTrayApp)（C#/.NET 托盘工具）：参考了 API 客户端分层、配置持久化与单实例设计思路
- [AdGuardHomeGUI](https://github.com/DaniJani2025/AdGuardHomeGUI)（C# 轻量托盘控制器）：参考了只做服务启停 / 打开面板 / 保护开关的极简功能边界
- [AdGuard-Home-Manager](https://github.com/JeromeX/AdGuard-Home-Manager)（C# WPF，.NET 8）：参考了状态面板、过滤开关等交互组织方式

本项目选择 .NET Framework 4.x WinForms 而不是 .NET 8/Flutter，是因为 Windows 10/11 自带运行时、零依赖、单文件体积极小且启动最快。

## 说明与限制

- **权限**：服务控制与离线更新需要管理员权限；界面按钮通过 UAC 提权（`-Action` 自身进程完成）。
- **Web 面板密码**：只有「暂停保护」和内置更新需要；密码仅经 DPAPI（当前用户）加密保存在本机，仓库与源码中不包含任何凭据。
- **信息读取**：Web 面板地址 / 端口（含 HTTPS）、DNS 监听端口从 `AdGuardHome.yaml` 读取；开机自启从服务注册表读取；读不到时回退默认值 `3000` / `53`。服务名默认 `AdGuardHome`。
- **离线更新**：离线替换脚本仍为 PowerShell（便于兼容旧版更新流程）；内置更新失败后才会用到。
- **杀软提示**：`dist/` 下的 exe 为本机编译且未签名的小体积程序，个别安全软件可能首次询问，放行即可。
- **兼容性**：需要 Windows 10 / 11 与 .NET Framework 4.x（系统自带）。

## 许可证

[MIT](LICENSE)
