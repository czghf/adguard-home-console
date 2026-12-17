# AdGuard Home 控制台

一个轻量的 Windows 桌面控制面板，用来管理以 Windows 服务方式运行的 [AdGuard Home](https://github.com/AdguardTeam/AdGuardHome)：启动 / 停止 / 重启服务、查看运行状态、暂停广告过滤、检查版本与更新。纯 PowerShell + WinForms，无需安装任何依赖。

> **非官方项目**：本项目是第三方开源工具，与 AdGuard Software Ltd. 无关，未使用其官方图标或标识。名称中的 "AdGuard Home" 仅用于说明兼容的软件。

![界面截图](docs/screenshot.png)

## 功能

- **首次运行选择安装位置**：像安装向导一样选择 AdGuard Home 目录并记住，主界面可随时更改（详见下文）
- **服务状态**：运行状态、PID、内存占用、运行时长，每 4 秒自动刷新
- **服务操作**：启动 / 停止 / 重启，按需请求管理员权限（UAC）
- **停止前警告**：当本机 DNS 指向 `127.0.0.1` 时，停止服务会导致无法解析域名，面板会先提示可改用「暂停保护」
- **暂停 / 恢复保护**：调用 AdGuard Home API 开关广告过滤，网络不受影响；首次使用需要输入一次 Web 面板密码（用户名 `admin`），密码经 Windows DPAPI 加密后保存在本机 `%LOCALAPPDATA%\AdGuardHomeControl\cred.dat`
- **版本检测**：打开面板时自动检测最新版本（读取官方 `version.json`，不下载安装包）
- **更新（内置优先）**：检测到新版本后，版本行的「已是最新」会变成可点击的「更新版本」。点击后先调用 AdGuard Home 自己的在线更新接口；只有内置更新不可用或失败时，才提示并打开 GitHub 发布页让用户自己下载 zip，下载完回来选择 zip 进行离线更新（带校验、备份与失败自动回滚）
- **高分屏支持**：声明 DPI 感知 + 按比例布局，100% / 125% / 150% / 200% 缩放下文字与图标保持清晰
- **无黑窗启动器**：`build/` 可将主脚本编译为 GUI 子系统 exe，双击时不出现任何命令行窗口

## 环境要求

- Windows 10 / 11（自带的 Windows PowerShell 5.1 与 .NET Framework 4.x 即可）
- 已安装 AdGuard Home 并注册为 Windows 服务，默认服务名 `AdGuardHome`
- 管理员账户（仅在启动/停止/重启/更新服务时需要提权；UAC 设为「从不通知」时静默完成）

## 快速开始

### 方式一：直接运行脚本

```powershell
powershell -ExecutionPolicy Bypass -File .\AdGuardHomeConsole.ps1
```

### 方式二：构建无黑窗 exe（推荐日常使用）

```powershell
powershell -ExecutionPolicy Bypass -File .\build\build.ps1
```

构建产物输出到 `dist\`，双击 `dist\AdGuardHomeConsole.exe` 即可。该目录是自包含的，可以整体复制到任意位置使用。

## 安装位置：首次运行自己选（类似安装向导）

脚本不写死任何本机路径。**首次启动时**会弹出「选择安装位置」对话框，让你自己选择 AdGuard Home 所在的文件夹（即包含 `AdGuardHome.exe` 的目录），就像安装软件时选择安装目录一样：

- 对话框会预填一个建议路径（依次取环境变量 `ADGUARD_HOME`、Windows 服务登记的路径、常见安装目录），可以直接确认，也可以输入路径或点「浏览…」另选
- 所选目录必须包含 `AdGuardHome.exe`，否则「确定」不可点，并在下方给出提示
- 如果所选目录与 Windows 服务登记的路径不一致，会提示版本 / 日志可能读不到正在运行的服务
- 选好后保存到 `%LOCALAPPDATA%\AdGuardHomeControl\installdir.txt`，以后打开不再询问
- 已保存的位置失效（例如文件夹被移动）时，会重新弹出对话框让你选
- 主界面信息卡第一行显示当前「安装位置」，点右侧的「更改…」可随时重新选择；下次离线更新也会沿用这个位置

![选择安装位置](docs/installdir-dialog.png)

命令行 / 无界面模式的解析顺序：`-InstallDir` 参数 → 已保存的位置（有效时）→ 建议路径。`-SelfTest` 不会弹选择框。

选择安装包时的起始目录按以下优先级：上次选择过的目录 → 下载文件夹（支持被重定向到其他盘的情况）→ 桌面 → 脚本所在目录。

## 命令行用法

```text
AdGuardHomeConsole.ps1 -Action start|stop|restart|status     # 无界面操作服务
AdGuardHomeConsole.ps1 -Diagnose                             # DPI、图标等诊断信息
AdGuardHomeConsole.ps1 -CheckVersion                         # 检测版本（无界面）
AdGuardHomeConsole.ps1 -PickZip                              # 只弹出安装包选择框并打印结果
AdGuardHomeConsole.ps1 -PickDir [-Shot dlg.png]              # 只弹出安装位置选择框并打印结果（加 -Shot 截图后退出）
AdGuardHomeConsole.ps1 -TryBuiltinUpdate                     # 无界面试一次 AdGuard Home 内置更新并打印结果
AdGuardHomeConsole.ps1 -SelfTest -Shot out.png -ForceScale 1.5
AdGuardHomeConsole.ps1 -SelfTest -MockLatest v1.0.1 -Shot out.png
AdGuardHomeConsole.ps1 -Trace                                # 把排障时序写入 %TEMP%\adguard-console-trace.log
```

`-Action`、`-PickZip`、`-CheckVersion`、`-Diagnose` 等模式都不创建窗口，适合脚本化调用。

## 更新流程（内置优先，失败再手动离线）

点击版本行右侧的「更新版本」后，按以下顺序执行：

1. **调用 AdGuard Home 自己的更新**
   - 先请求 `POST /control/version.json`（`recheck_now: true`）让 AdGuard Home 自己重新检查可用版本
   - 再请求 `POST /control/update`，由 AdGuard Home 自己完成下载、校验、替换并重启服务（与 Web 面板「立即更新」是同一套接口；需要面板密码，若之前保存过 `cred.dat` 则无需再次输入）
   - 更新请求返回后最多等待 45 秒，确认新版本已上线才算成功
2. **内置更新不可用 / 失败时**
   - 弹窗说明原因（例如下载中断、服务未运行、已禁用自动更新等）
   - 询问是否打开 GitHub 发布页（优先使用 AdGuard Home 返回的对应版本 Release 链接，否则用 `releases/latest`）；确认后由程序用默认浏览器打开，用户自行下载 Windows 版 zip 安装包
   - 用户下载完成后回来点「确定」，弹出文件选择框选择刚下载的 zip
3. **离线更新**
   - 校验 zip 内是否含 `AdGuardHome.exe` → 二次确认 → 以管理员身份运行 `Update-AdGuardHome.ps1 -Zip <zip> -InstallDir <安装位置>`，备份、替换并在失败时自动回滚

## 离线更新脚本

`Update-AdGuardHome.ps1` 也可单独使用（`Update-AdGuardHome.bat` 是它的双击入口）：

```powershell
powershell -ExecutionPolicy Bypass -File .\Update-AdGuardHome.ps1              # 交互选择 zip 后升级
powershell -ExecutionPolicy Bypass -File .\Update-AdGuardHome.ps1 -Zip "D:\Download\AdGuardHome_windows_amd64.zip"
powershell -ExecutionPolicy Bypass -File .\Update-AdGuardHome.ps1 -DryRun       # 只校验，不改动
```

更新流程：检查权限 → 定位安装目录 → 选择并解包 zip → 校验 exe（MZ 头、体积、哈希）→ 备份 `AdGuardHome.exe` 与 `AdGuardHome.yaml` 到 `安装目录\backup\<时间戳>_<旧版本>\` → 停止服务 → 替换 exe → 启动服务 → 校验版本与 Web 面板；若新版本无法启动，会自动还原备份并重新启动旧版本。

> 更新期间服务会停止数秒，本机 DNS 会短暂不可用，属正常现象。

## 项目结构

```text
adguard-home-console/
├─ AdGuardHomeConsole.ps1     # 主程序（WinForms 界面 + 命令行模式）
├─ Update-AdGuardHome.ps1     # 离线更新脚本（带备份与回滚）
├─ Update-AdGuardHome.bat     # 更新脚本的双击入口
├─ icons/                     # 自绘图标（logo.png 256x256、app.ico 多尺寸）
├─ build/
│   ├─ Launcher.cs            # GUI 子系统启动器（无控制台窗口）
│   ├─ IconPatch.cs           # 给编译产物写入多尺寸图标资源
│   ├─ build.ps1              # 一键构建并打包到 dist/
│   └─ make-icon.ps1          # 重新生成自绘图标
├─ docs/screenshot.png        # 界面截图
└─ README.md / LICENSE
```

## 说明与限制

- **权限**：服务控制与更新需要管理员权限；界面按钮通过 `RunAs` 触发提权，普通查看状态不需要。
- **Web 面板密码**：只有「暂停保护」需要；密码仅经 DPAPI 加密保存在当前用户目录，仓库与源码中不包含任何凭据。
- **地址假设**：默认 Web 端口为 `3000`、DNS 端口 `53`、服务名 `AdGuardHome`，与 AdGuard Home 的默认安装一致；如改动过端口需自行调整脚本常量。
- **杀软提示**：`dist/` 下的 exe 为本机编译且未签名的小体积程序，个别安全软件可能首次询问，放行即可。
- **兼容性**：需要 Windows PowerShell 5.1（不支持 PowerShell 7 的部分行为差异未经测试）。

## 许可证

[MIT](LICENSE)
