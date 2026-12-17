<#
    AdGuard Home 轻量控制台

    启动方式：直接运行本脚本（或 build 生成的 GUI 启动器，无黑窗）

    命令行:
      powershell -ExecutionPolicy Bypass -File AdGuardHomeConsole.ps1 -Action start|stop|restart|status
      powershell -ExecutionPolicy Bypass -File AdGuardHomeConsole.ps1 -Diagnose
      powershell -ExecutionPolicy Bypass -File AdGuardHomeConsole.ps1 -CheckVersion
      powershell -ExecutionPolicy Bypass -File AdGuardHomeConsole.ps1 -PickZip
      powershell -ExecutionPolicy Bypass -File AdGuardHomeConsole.ps1 -PickDir [-Shot dlg.png]
      powershell -ExecutionPolicy Bypass -File AdGuardHomeConsole.ps1 -TryBuiltinUpdate  （试一次 AdGuard Home 内置更新并打印结果）
      powershell -ExecutionPolicy Bypass -File AdGuardHomeConsole.ps1 -Trace      （写排障追踪到 %TEMP%）
      powershell -ExecutionPolicy Bypass -File AdGuardHomeConsole.ps1 -SelfTest -Shot x.png -ForceScale 1.5
      powershell -ExecutionPolicy Bypass -File AdGuardHomeConsole.ps1 -SelfTest -MockLatest v1.0.1 -Shot x.png

    安装位置（类似安装软件时选择安装目录）：
      首次启动、或保存的位置已失效时，会弹出「选择安装位置」对话框让用户选择包含
      AdGuardHome.exe 的文件夹，并保存到 %LOCALAPPDATA%\AdGuardHomeControl\installdir.txt。
      之后可在主界面「安装位置」一行点击「更改…」重新选择。
      命令行仍可用 -InstallDir "C:\Program Files\AdGuardHome" 临时指定（不保存），
      或设置环境变量 ADGUARD_HOME 作为对话框的建议路径。
#>
param(
    [string]$Action = 'gui',
    [string]$InstallDir = '',
    [switch]$SelfTest,
    [switch]$Diagnose,
    [switch]$CheckVersion,
    [switch]$PickZip,
    [switch]$PickDir,
    [switch]$TryBuiltinUpdate,
    [switch]$Trace,
    [string]$Shot = '',
    [double]$ForceScale = 0,
    [string]$MockLatest = '',
    [switch]$SkipDpi
)

$ErrorActionPreference = 'Continue'

$ServiceName = 'AdGuardHome'
$WebPort     = 3000
$WebUrl      = "http://127.0.0.1:$WebPort"
$ScriptDir   = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$AppDir      = Join-Path $env:LOCALAPPDATA 'AdGuardHomeControl'   # 运行时数据：密码凭据、上次目录
$CredFile    = Join-Path $AppDir 'cred.dat'
$LastZipFile = Join-Path $AppDir 'lastzip.txt'   # 记住上次选安装包的目录
$InstallDirFile = Join-Path $AppDir 'installdir.txt'   # 用户选定的 AdGuard Home 安装位置
$IconDir     = Join-Path $ScriptDir 'icons'
$LogoPng     = Join-Path $IconDir 'logo.png'
$IcoPath     = Join-Path $IconDir 'app.ico'

# ---------- 安装位置：由用户选择并记住，不写死路径 ----------
$script:InstallDirFromArg = [bool]$InstallDir

function Get-SavedInstallDir {
    try {
        if (Test-Path -LiteralPath $InstallDirFile) {
            $d = (Get-Content -LiteralPath $InstallDirFile -TotalCount 1 -Encoding UTF8).Trim()
            if ($d) { return $d }
        }
    } catch { }
    return ''
}

function Save-InstallDir([string]$dir) {
    try {
        if (-not (Test-Path -LiteralPath $AppDir)) { New-Item -ItemType Directory -Path $AppDir -Force | Out-Null }
        Set-Content -LiteralPath $InstallDirFile -Value $dir -Encoding UTF8
    } catch { }
}

function Test-AdgInstallDir([string]$dir) {
    if (-not $dir) { return $false }
    try { return (Test-Path -LiteralPath ([System.IO.Path]::Combine($dir, 'AdGuardHome.exe')) -PathType Leaf) } catch { return $false }
}

# 读取 Windows 服务登记的 exe 路径：只用于给出建议路径和一致性提示，不会自动采用
function Get-ServiceInstallDir {
    try {
        $svc = Get-CimInstance Win32_Service -Filter "Name='$ServiceName'" -ErrorAction Stop
        if ($svc -and $svc.PathName) {
            $p = $svc.PathName.Trim()
            if ($p -match '^"([^"]+)"') { $p = $Matches[1] }
            elseif ($p -match '^(.*?\.exe)(\s|$)') { $p = $Matches[1] }
            if ($p) { return (Split-Path -Parent $p) }
        }
    } catch { }
    return ''
}

# 对话框预填的建议路径：环境变量 > 服务登记目录 > 常见目录（仅作参考）
function Get-InstallDirHint {
    $cands = New-Object System.Collections.ArrayList
    if ($env:ADGUARD_HOME) { [void]$cands.Add($env:ADGUARD_HOME) }
    $svcDir = Get-ServiceInstallDir
    if ($svcDir) { [void]$cands.Add($svcDir) }
    if ($env:ProgramFiles) { [void]$cands.Add((Join-Path $env:ProgramFiles 'AdGuardHome')) }
    if (${env:ProgramFiles(x86)}) { [void]$cands.Add((Join-Path ${env:ProgramFiles(x86)} 'AdGuardHome')) }
    if ($env:LOCALAPPDATA) { [void]$cands.Add((Join-Path $env:LOCALAPPDATA 'AdGuardHome')) }
    foreach ($c in $cands) {
        if (Test-AdgInstallDir $c) {
            try { return (Resolve-Path -LiteralPath $c).Path } catch { return $c }
        }
    }
    if ($svcDir) { return $svcDir }
    return ''
}

# 无界面模式 / 自检时的解析顺序：-InstallDir 参数 > 已保存位置（须有效）> 建议路径
function Resolve-InstallDir([string]$Preferred) {
    if ($Preferred) { return $Preferred }
    $saved = Get-SavedInstallDir
    if (Test-AdgInstallDir $saved) { return $saved }
    return (Get-InstallDirHint)
}
$InstallDir = Resolve-InstallDir $InstallDir
$LogFile    = if ($InstallDir) { Join-Path $InstallDir 'AdGuardHome.log' } else { '' }
$ExePath    = if ($InstallDir) { Join-Path $InstallDir 'AdGuardHome.exe' } else { '' }

# 版本检测：与 AdGuard Home 官方 release 渠道同一个清单文件
$VersionUrl  = 'https://static.adtidy.org/adguardhome/release/version.json'
$UpdaterPath = Join-Path $ScriptDir 'Update-AdGuardHome.ps1'
if (-not (Test-Path -LiteralPath $UpdaterPath)) {
    $alt = Join-Path $AppDir 'Update-AdGuardHome.ps1'
    if (Test-Path -LiteralPath $alt) { $UpdaterPath = $alt }
}

# 安装包搜索目录：下载文件夹（含被重定向的位置）、桌面、脚本目录
function Get-DefaultZipDirs {
    $list = New-Object System.Collections.ArrayList
    $dl = ''
    try {
        $uf = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders' -ErrorAction Stop
        $dl = [Environment]::ExpandEnvironmentVariables([string]$uf.'{374DE290-123F-4565-9164-39C4925E467B}')
    } catch { }
    if (-not $dl -and $env:USERPROFILE) { $dl = Join-Path $env:USERPROFILE 'Downloads' }
    $desk = if ($env:USERPROFILE) { Join-Path $env:USERPROFILE 'Desktop' } else { '' }
    foreach ($c in @($dl, $desk, $ScriptDir, $AppDir)) {
        if ($c -and (Test-Path -LiteralPath $c) -and -not $list.Contains($c)) { [void]$list.Add($c) }
    }
    return @($list)
}
$ZipSearchDirs = Get-DefaultZipDirs

# 排障追踪（默认关闭，加 -Trace 才写文件）
$script:TraceFile = Join-Path $env:TEMP 'adguard-console-trace.log'
function Trace-Line([string]$m) {
    if (-not $Trace) { return }
    try {
        Add-Content -LiteralPath $script:TraceFile -Value ((Get-Date -Format 'HH:mm:ss.fff') + '  ' + $m) -Encoding UTF8
    } catch { }
}

foreach ($d in @($AppDir, $IconDir)) {
    if (-not (Test-Path $d)) { New-Item -ItemType Directory -Path $d -Force | Out-Null }
}

# ============================================================
#  基础函数（无界面依赖）
# ============================================================
function Test-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    $pr = New-Object Security.Principal.WindowsPrincipal($id)
    return $pr.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-SvcState {
    $s = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    if ($null -eq $s) { return 'Missing' }
    return $s.Status.ToString()
}

function Wait-State([string]$want, [int]$timeoutSec = 25) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        if ((Get-SvcState) -eq $want) { return $true }
        Start-Sleep -Milliseconds 400
    }
    return ((Get-SvcState) -eq $want)
}

function Invoke-ServiceAction([string]$act) {
    if ((Get-SvcState) -eq 'Missing') { throw "没有找到名为 $ServiceName 的服务" }
    switch ($act) {
        'start' {
            if ((Get-SvcState) -eq 'Running') { return $true }
            Start-Service -Name $ServiceName -ErrorAction Stop
            return (Wait-State 'Running' 25)
        }
        'stop' {
            if ((Get-SvcState) -ne 'Running') { return $true }
            Stop-Service -Name $ServiceName -Force -ErrorAction Stop
            return (Wait-State 'Stopped' 20)
        }
        'restart' {
            if ((Get-SvcState) -eq 'Running') {
                Stop-Service -Name $ServiceName -Force -ErrorAction Stop
                $null = Wait-State 'Stopped' 20
            }
            Start-Service -Name $ServiceName -ErrorAction Stop
            return (Wait-State 'Running' 25)
        }
        default { throw "未知操作: $act" }
    }
}

function Invoke-ElevatedAction([string]$act) {
    $argLine = '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "{0}" -Action {1}' -f $PSCommandPath, $act
    $p = Start-Process -FilePath 'powershell.exe' -ArgumentList $argLine -Verb RunAs -Wait -PassThru -ErrorAction Stop
    return $p.ExitCode
}

function Format-Uptime($ts) {
    $d = (Get-Date) - $ts
    if ($d.TotalDays -ge 1) { return ('{0} 天 {1} 小时' -f [int]$d.TotalDays, $d.Hours) }
    if ($d.TotalHours -ge 1) { return ('{0} 小时 {1} 分' -f [int]$d.TotalHours, $d.Minutes) }
    return ('{0} 分钟' -f [int][Math]::Max(1, $d.TotalMinutes))
}

function Get-AgVersion {
    try {
        if (Test-Path $LogFile) {
            # 两种来源：启动横幅 "AdGuard Home, version vX.Y.Z" 与 updater 的 "current_version=vX.Y.Z"
            $hits = Select-String -Path $LogFile `
                        -Pattern 'AdGuard Home, version (v[0-9]+\.[0-9]+\.[0-9]+)|current_version=(v?[0-9]+\.[0-9]+\.[0-9]+)' `
                        -ErrorAction SilentlyContinue
            if ($hits) {
                $m = $hits[-1].Matches[0]
                if ($m.Groups[1].Value) { return $m.Groups[1].Value }
                if ($m.Groups[2].Value) { return 'v' + $m.Groups[2].Value.TrimStart('v') }
            }
        }
    } catch { }
    return '—'
}

# ---------- 版本比较与在线检测 ----------
# 与 AdGuard Home 自己的 updater 同源：读 release 渠道的 version.json。
# 该地址不走 CDN 大文件下载，只是一个小 JSON，实测 0.5 秒内返回。
function ConvertTo-VerArray([string]$v) {
    $s = ("$v").Trim()
    $s = $s -replace '^[vV]', ''
    $s = ($s -split '[-+]')[0]
    $parts = $s -split '\.'
    $out = @(0, 0, 0)
    for ($i = 0; $i -lt 3; $i++) {
        $n = 0
        if ($i -lt $parts.Length) { [void][int]::TryParse($parts[$i], [ref]$n) }
        $out[$i] = $n
    }
    return $out
}

function Compare-Version([string]$a, [string]$b) {
    $pa = ConvertTo-VerArray $a
    $pb = ConvertTo-VerArray $b
    for ($i = 0; $i -lt 3; $i++) {
        if ($pa[$i] -gt $pb[$i]) { return 1 }
        if ($pa[$i] -lt $pb[$i]) { return -1 }
    }
    return 0
}

function Get-LatestVersionSync([int]$timeoutMs = 8000) {
    try {
        $req = [System.Net.HttpWebRequest]::Create($VersionUrl)
        $req.Method = 'GET'
        $req.Timeout = $timeoutMs
        $req.ReadWriteTimeout = $timeoutMs
        $req.UserAgent = 'AdGuardHomeConsole/1.3'
        $req.Proxy = $null
        $resp = $req.GetResponse()
        $sr = New-Object System.IO.StreamReader($resp.GetResponseStream())
        $txt = $sr.ReadToEnd()
        $sr.Close(); $resp.Close()
        $j = $txt | ConvertFrom-Json
        if ($j -and $j.version) { return [string]$j.version }
        return $null
    } catch {
        return $null
    }
}

function Get-LogLatestVersion {
    try {
        if (Test-Path $LogFile) {
            $h = Select-String -Path $LogFile -Pattern 'new_version=v?([0-9]+\.[0-9]+\.[0-9]+)' -ErrorAction SilentlyContinue | Select-Object -Last 1
            if ($h) { return 'v' + $h.Matches[0].Groups[1].Value }
        }
    } catch { }
    return $null
}

# 异步发起检测，避免卡住界面；结果由定时器轮询取回
function Start-VersionCheck {
    $script:verState  = 'checking'
    $script:verLatest = ''
    $script:verNote   = ''
    $script:verAsync  = $null
    $script:verReq    = $null
    $script:verStart  = Get-Date
    Trace-Line 'Start-VersionCheck begin'
    Update-VersionUI
    try {
        $req = [System.Net.HttpWebRequest]::Create($VersionUrl)
        $req.Method = 'GET'
        $req.Timeout = 8000
        $req.ReadWriteTimeout = 8000
        $req.UserAgent = 'AdGuardHomeConsole/1.3'
        $req.Proxy = $null
        $script:verReq   = $req
        $script:verAsync = $req.BeginGetResponse($null, $null)
        Trace-Line ('BeginGetResponse ok, type=' + $script:verAsync.GetType().Name)
        # 主定时器 4 秒才走一格，检测期间另用一个 300ms 的小定时器，点开就能很快看到结果
        if ($null -ne $script:verTimer) { $script:verTimer.Start() }
    } catch {
        $script:verState = 'fail'
        $script:verNote  = $_.Exception.Message
        Trace-Line ('BeginGetResponse failed: ' + $_.Exception.Message)
        Update-VersionUI
    }
}

function Complete-VersionCheck {
    if ($script:verState -ne 'checking') { return }
    if ($null -eq $script:verAsync) {
        $script:verState = 'fail'
        Update-VersionUI
        return
    }
    if (-not $script:verAsync.IsCompleted) {
        if (((Get-Date) - $script:verStart).TotalSeconds -gt 15) {
            try { $script:verReq.Abort() } catch { }
            $script:verState = 'fail'
            $script:verNote  = '请求超时'
            $script:verAsync = $null
            Trace-Line 'check timeout'
            Update-VersionUI
        }
        return
    }
    Trace-Line 'async completed, reading body'
    try {
        $resp = $script:verReq.EndGetResponse($script:verAsync)
        $sr = New-Object System.IO.StreamReader($resp.GetResponseStream())
        $txt = $sr.ReadToEnd()
        $sr.Close(); $resp.Close()
        $j = $txt | ConvertFrom-Json
        if ($j -and $j.version) {
            $script:verLatest = [string]$j.version
            $script:verState  = 'done'
        } else {
            $script:verState = 'fail'
            $script:verNote  = '清单格式无法识别'
        }
    } catch {
        $script:verState = 'fail'
        $script:verNote  = $_.Exception.Message
    }
    $script:verAsync = $null
    # 网络取不到时退回日志：AdGuard 自己会周期性检测并写入 new_version
    if ($script:verState -eq 'fail') {
        $lv = Get-LogLatestVersion
        if ($lv) {
            $script:verLatest = $lv
            $script:verState  = 'done'
            $script:verNote   = '来自日志'
        }
    }
    Trace-Line ('check result state=' + $script:verState + ' latest=' + $script:verLatest + ' note=' + $script:verNote)
    Update-VersionUI
}

function Find-UpdatePackage {
    foreach ($d in $ZipSearchDirs) {
        try {
            if (-not (Test-Path -LiteralPath $d)) { continue }
            $f = Get-ChildItem -LiteralPath $d -Filter '*AdGuardHome*.zip' -File -ErrorAction SilentlyContinue |
                 Sort-Object LastWriteTime -Descending | Select-Object -First 1
            if ($f) { return [string]$f.FullName }
        } catch { }
    }
    return $null
}

# ---------- 手动挑选安装包 ----------
function Get-LastZipDir {
    try {
        if (Test-Path -LiteralPath $LastZipFile) {
            $d = (Get-Content -LiteralPath $LastZipFile -TotalCount 1).Trim()
            if ($d -and (Test-Path -LiteralPath $d)) { return $d }
        }
    } catch { }
    return ''
}

function Save-LastZipDir([string]$dir) {
    try { Set-Content -LiteralPath $LastZipFile -Value $dir -Encoding UTF8 } catch { }
}

# 让用户自己挑 zip；返回完整路径，取消则返回 $null
function Select-UpdatePackage {
    $dlg = New-Object System.Windows.Forms.OpenFileDialog
    $dlg.Title            = '选择 AdGuard Home 安装包'
    $dlg.Filter           = '安装包 (*.zip)|*.zip|所有文件 (*.*)|*.*'
    $dlg.FilterIndex      = 1
    $dlg.CheckFileExists  = $true
    $dlg.CheckPathExists  = $true
    $dlg.Multiselect      = $false
    $dlg.RestoreDirectory = $true
    $dlg.FileName         = ''

    # 起始目录：上次选过的 → 自动扫到的安装包所在目录 → 常见下载目录
    $init = Get-LastZipDir
    if (-not $init) {
        $auto = Find-UpdatePackage
        if ($auto) { $init = Split-Path -Parent $auto }
    }
    if (-not $init) {
        foreach ($d in $ZipSearchDirs) { if (Test-Path -LiteralPath $d) { $init = $d; break } }
    }
    if ($init) { $dlg.InitialDirectory = $init }

    $picked = ''
    try {
        $res = if ($null -ne $script:form) { $dlg.ShowDialog($script:form) } else { $dlg.ShowDialog() }
        if ($res -eq [System.Windows.Forms.DialogResult]::OK) { $picked = [string]$dlg.FileName }
    } catch {
        # 选择框弹不出来时别静默失败，明确告诉用户还能怎么走
        [System.Windows.Forms.MessageBox]::Show(
            "无法打开文件选择框：`n$($_.Exception.Message)`n`n可以双击「更新 AdGuard Home.bat」，那个也会让你选安装包。",
            '选择失败', 'OK', 'Error') | Out-Null
        $picked = ''
    } finally {
        $dlg.Dispose()
    }
    return $picked
}

# 选完先粗筛一下：压缩包里得有 AdGuardHome.exe，避免拿错文件去升级
function Test-UpdatePackage([string]$path) {
    try { Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction Stop } catch { return '' }
    try {
        $z = [System.IO.Compression.ZipFile]::OpenRead($path)
        try {
            $hit = $z.Entries | Where-Object { $_.FullName -match '(^|/)AdGuardHome\.exe$' } | Select-Object -First 1
        } finally { $z.Dispose() }
        if (-not $hit) { return '这个压缩包里没有找到 AdGuardHome.exe，可能选错了文件。' }
        return ''
    } catch {
        return ('无法打开这个压缩包：' + $_.Exception.Message)
    }
}

function Get-SavedCred {
    if (Test-Path $CredFile) {
        try { return (Import-Clixml -Path $CredFile) } catch { return $null }
    }
    return $null
}

function Invoke-Api([string]$method, [string]$path, $body, $cred, [int]$timeoutSec = 5) {
    $pair = '{0}:{1}' -f $cred.UserName, $cred.GetNetworkCredential().Password
    $auth = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($pair))
    $p = @{
        Uri             = $WebUrl + $path
        Method          = $method
        Headers         = @{ Authorization = $auth }
        TimeoutSec      = $timeoutSec
        UseBasicParsing = $true
        ErrorAction     = 'Stop'
    }
    if ($null -ne $body) {
        $p.Body = ($body | ConvertTo-Json -Compress)
        $p.ContentType = 'application/json'
    }
    return (Invoke-RestMethod @p)
}

function Get-ProtectionState {
    if ($script:apiFail) { return $null }
    $cred = Get-SavedCred
    if (-not $cred) { return $null }
    try {
        $s = Invoke-Api 'GET' '/control/status' $null $cred
        return [bool]$s.protection_enabled
    } catch {
        if ("$($_.Exception.Message)" -match '401|403') { $script:apiFail = $true }
        return $null
    }
}

# ============================================================
#  DPI 感知：必须在创建任何窗口之前调用。
#  不声明感知时，150% 缩放由系统位图拉伸，文字与图标全部发虚。
# ============================================================
function Initialize-DpiAwareness {
    try {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class AdgDpi
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetProcessDPIAware();
}
'@ -ErrorAction Stop
        return [AdgDpi]::SetProcessDPIAware()
    } catch {
        return $false
    }
}

# ============================================================
#  无界面模式
# ============================================================
if ($Action -ne 'gui') {
    if ($Action -eq 'status') {
        Write-Output (Get-SvcState)
        exit 0
    }
    $ok = $false
    try { $ok = Invoke-ServiceAction $Action }
    catch {
        Write-Output ('错误: ' + $_.Exception.Message)
        exit 1
    }
    if ($ok) { exit 0 } else { exit 1 }
}

# ============================================================
#  依赖与缩放基准
# ============================================================
$script:dpiAware = $true
if ($SkipDpi) { $script:dpiAware = $false }
else { $script:dpiAware = Initialize-DpiAwareness }

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()
[System.Windows.Forms.Application]::SetCompatibleTextRenderingDefault($false)

$gScreen = [System.Drawing.Graphics]::FromHwnd([IntPtr]::Zero)
$script:dpi = $gScreen.DpiX
$gScreen.Dispose()

$dpiFactor    = $script:dpi / 96.0
$script:scale = $dpiFactor
if ($ForceScale -gt 0) { $script:scale = $ForceScale }

$script:fontMul = 1.0
if ($dpiFactor -gt 0) { $script:fontMul = $script:scale / $dpiFactor }

function S([double]$v) { return [int][Math]::Round($v * $script:scale) }

function New-Font([string]$name, [double]$pt, $style) {
    $sz = [single]($pt * $script:fontMul)
    if ($sz -lt 1) { $sz = 1 }
    if ($null -eq $style) { return (New-Object System.Drawing.Font($name, $sz)) }
    return (New-Object System.Drawing.Font($name, $sz, $style))
}

# ============================================================
#  图标：源图 -> 多尺寸 .ico（高精度降采样，边缘锐利）
# ============================================================
function Get-HighQualityBitmap($srcImage, [int]$w, [int]$h) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CompositingMode    = [System.Drawing.Drawing2D.CompositingMode]::SourceOver
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.InterpolationMode  = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode    = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.SmoothingMode      = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($srcImage, (New-Object System.Drawing.Rectangle(0, 0, $w, $h)))
    $g.Dispose()
    return $bmp
}

function Get-DibForIcon($bmp) {
    $w = $bmp.Width
    $h = $bmp.Height
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    $bw.Write([int]40); $bw.Write([int]$w); $bw.Write([int]($h * 2))
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
    for ($y = $h - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $w; $x++) {
            $c = $bmp.GetPixel($x, $y)
            $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A)
        }
    }
    $maskStride = [int]([Math]::Ceiling($w / 32.0) * 4)
    $zero = New-Object byte[] ($maskStride * $h)
    $bw.Write($zero)
    $bw.Flush()
    $bytes = $ms.ToArray()
    $bw.Dispose(); $ms.Dispose()
    return ,$bytes
}

# 逐级折半降采样：先缩到目标的 2 倍以内，最后一次高质量插值，避免小尺寸锯齿
function Get-DownscaledBitmap($srcImage, [int]$target) {
    $work = $srcImage
    $temp = $null
    while ($work.Width -ge ($target * 2)) {
        $nw = [int][Math]::Floor($work.Width / 2)
        if ($nw -lt 1) { break }
        $tmp = Get-HighQualityBitmap $work $nw $nw
        if ($null -ne $temp) { $temp.Dispose() }
        $temp = $tmp
        $work = $tmp
    }
    $final = Get-HighQualityBitmap $work $target $target
    if ($null -ne $temp) { $temp.Dispose() }
    return $final
}

# 白底转透明：只把「从边缘连通」的白色区域变透明，
# 盾牌内部的白色对勾被绿色包围，不会被误伤
function Remove-WhiteBackground([string]$srcPath, [string]$dstPath) {
    $src = [System.Drawing.Bitmap]::FromFile($srcPath)
    $w = $src.Width
    $h = $src.Height
    # 8 位索引图没有 alpha 通道，必须先在 32 位图上处理，否则改动会被丢弃
    $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g0 = [System.Drawing.Graphics]::FromImage($bmp)
    $g0.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g0.DrawImage($src, 0, 0, $w, $h)
    $g0.Dispose()
    $src.Dispose()
    $rect = New-Object System.Drawing.Rectangle(0, 0, $w, $h)
    $bd = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadWrite, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $bd.Stride
    $buf = New-Object byte[] ($stride * $h)
    [System.Runtime.InteropServices.Marshal]::Copy($bd.Scan0, $buf, 0, $buf.Length)

    $thr = 236
    $visited = New-Object bool[] ($w * $h)
    $stack = New-Object 'System.Collections.Generic.Stack[int]'

    # 从四条边界的白色像素开始蔓延
    $seeds = New-Object System.Collections.ArrayList
    for ($x = 0; $x -lt $w; $x++) { [void]$seeds.Add($x); [void]$seeds.Add(($h - 1) * $w + $x) }
    for ($y = 0; $y -lt $h; $y++) { [void]$seeds.Add($y * $w); [void]$seeds.Add($y * $w + $w - 1) }

    foreach ($k in $seeds) {
        if ($visited[$k]) { continue }
        $sx = $k % $w
        $sy = [int](($k - $sx) / $w)
        $i = $sy * $stride + $sx * 4
        if ($buf[$i] -ge $thr -and $buf[$i + 1] -ge $thr -and $buf[$i + 2] -ge $thr) {
            $visited[$k] = $true
            $stack.Push($k)
        }
    }

    while ($stack.Count -gt 0) {
        $k = $stack.Pop()
        $cx = $k % $w
        $cy = [int](($k - $cx) / $w)
        $rowBase = $cy * $stride

        if ($cx -gt 0) {
            $nk = $k - 1
            if (-not $visited[$nk]) {
                $ni = $rowBase + ($cx - 1) * 4
                if ($buf[$ni] -ge $thr -and $buf[$ni + 1] -ge $thr -and $buf[$ni + 2] -ge $thr) { $visited[$nk] = $true; $stack.Push($nk) }
            }
        }
        if ($cx -lt ($w - 1)) {
            $nk = $k + 1
            if (-not $visited[$nk]) {
                $ni = $rowBase + ($cx + 1) * 4
                if ($buf[$ni] -ge $thr -and $buf[$ni + 1] -ge $thr -and $buf[$ni + 2] -ge $thr) { $visited[$nk] = $true; $stack.Push($nk) }
            }
        }
        if ($cy -gt 0) {
            $nk = $k - $w
            if (-not $visited[$nk]) {
                $ni = ($cy - 1) * $stride + $cx * 4
                if ($buf[$ni] -ge $thr -and $buf[$ni + 1] -ge $thr -and $buf[$ni + 2] -ge $thr) { $visited[$nk] = $true; $stack.Push($nk) }
            }
        }
        if ($cy -lt ($h - 1)) {
            $nk = $k + $w
            if (-not $visited[$nk]) {
                $ni = ($cy + 1) * $stride + $cx * 4
                if ($buf[$ni] -ge $thr -and $buf[$ni + 1] -ge $thr -and $buf[$ni + 2] -ge $thr) { $visited[$nk] = $true; $stack.Push($nk) }
            }
        }
    }

    for ($k = 0; $k -lt ($w * $h); $k++) {
        if ($visited[$k]) {
            $x = $k % $w
            $y = [int](($k - $x) / $w)
            $buf[$y * $stride + $x * 4 + 3] = 0
        }
    }

    [System.Runtime.InteropServices.Marshal]::Copy($buf, 0, $bd.Scan0, $buf.Length)
    $bmp.UnlockBits($bd)

    $bmp.Save($dstPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return $dstPath
}

function New-AppIcon([string]$srcPng, [string]$dstIco) {
    $sizes = @(16, 20, 24, 32, 48, 64, 128)
    $src = [System.Drawing.Image]::FromFile($srcPng)
    $entries = @()
    foreach ($s in $sizes) {
        $bmp = Get-DownscaledBitmap $src $s
        $data = Get-DibForIcon $bmp
        $bmp.Dispose()
        $entries += ,@{ Size = $s; Data = $data }
    }
    $src.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$entries.Count)
    $offset = 6 + 16 * $entries.Count
    foreach ($e in $entries) {
        $bw.Write([byte]($e.Size % 256)); $bw.Write([byte]($e.Size % 256))
        $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]$e.Data.Length); $bw.Write([uint32]$offset)
        $offset += $e.Data.Length
    }
    foreach ($e in $entries) { $bw.Write($e.Data) }
    $bw.Flush()
    [System.IO.File]::WriteAllBytes($dstIco, $ms.ToArray())
    $bw.Dispose(); $ms.Dispose()
    return $dstIco
}

# 项目自带透明背景的 logo.png；窗口图标缺失时用多尺寸算法现场生成 app.ico
$script:logoImg = $null
if (Test-Path $LogoPng) {
    try { $script:logoImg = [System.Drawing.Image]::FromFile($LogoPng) } catch { }
}

$needIco = $true
if (Test-Path $IcoPath) {
    if ((Get-Item $IcoPath).Length -gt 2000) { $needIco = $false }
}
if ($needIco -and $null -ne $script:logoImg) {
    try { $null = New-AppIcon $LogoPng $IcoPath } catch { }
}

if ($Diagnose) {
    Write-Output ("DPI 感知启用   : " + $script:dpiAware)
    Write-Output ("系统 DPI       : " + $script:dpi + "  (" + [int]($dpiFactor * 100) + "%)")
    Write-Output ("布局缩放比     : " + $script:scale)
    Write-Output ("字号倍率       : " + [Math]::Round($script:fontMul, 3))
    if ($null -ne $script:logoImg) {
        Write-Output ("图标源         : " + $script:logoImg.Width + "x" + $script:logoImg.Height + "  " + $script:logoImg.PixelFormat)
        $c = $script:logoImg.GetPixel(0, 0)
        Write-Output ("左上角像素     : A=" + $c.A + " R=" + $c.R + " G=" + $c.G + " B=" + $c.B)
    } else { Write-Output "图标源         : 缺失" }
    Write-Output ("ICO 存在       : " + (Test-Path $IcoPath))
    if (Test-Path $IcoPath) { Write-Output ("ICO 大小       : " + (Get-Item $IcoPath).Length + " 字节") }
    exit 0
}

# ============================================================
#  配色与字体
# ============================================================
$cText   = [System.Drawing.Color]::FromArgb(17, 24, 39)
$cSub    = [System.Drawing.Color]::FromArgb(107, 114, 128)
$cGreen  = [System.Drawing.Color]::FromArgb(22, 163, 74)
$cRed    = [System.Drawing.Color]::FromArgb(220, 38, 38)
$cAmber  = [System.Drawing.Color]::FromArgb(217, 119, 6)
$cCard   = [System.Drawing.Color]::FromArgb(247, 248, 250)
$cBorder = [System.Drawing.Color]::FromArgb(226, 229, 234)

$fTitle = New-Font 'Microsoft YaHei UI' 15 ([System.Drawing.FontStyle]::Bold)
$fState = New-Font 'Microsoft YaHei UI' 14 ([System.Drawing.FontStyle]::Bold)
$fBold  = New-Font 'Microsoft YaHei UI' 9.5 ([System.Drawing.FontStyle]::Bold)
$fBody  = New-Font 'Microsoft YaHei UI' 9 $null
$fLink  = New-Font 'Microsoft YaHei UI' 9 ([System.Drawing.FontStyle]::Underline)
$fSmall = New-Font 'Microsoft YaHei UI' 8.5 $null
$fNote  = New-Font 'Microsoft YaHei UI' 8 $null

$script:apiFail   = $false
$script:Version   = Get-AgVersion

# 版本检测的运行时状态
$script:verState  = 'checking'   # checking | done | fail
$script:verLatest = ''
$script:verNote   = ''
$script:verAsync  = $null
$script:verReq    = $null
$script:verStart  = Get-Date
$script:updProc   = $null        # 离线更新子进程
$script:verBusy   = $false       # 更新进行中：版本行右侧显示「更新中…」且不可点
$script:verBusyText = '更新中…'  # 进行中的提示文字：内置更新 / 离线更新
$script:verCanUpdate = $false    # 版本行右侧当前是否为可点的「更新版本」
$script:tickCount = 0

# 命令行：只做版本检测并退出（便于排障与外部调用）
if ($CheckVersion) {
    Write-Output ("当前版本 : " + $script:Version)
    $lat = Get-LatestVersionSync 10000
    if ($lat) {
        Write-Output ("最新版本 : " + $lat)
        $c = Compare-Version $lat $script:Version
        $verdict = '已是最新'
        if ($c -gt 0) { $verdict = '有新版本可用' }
        elseif ($c -lt 0) { $verdict = '本机版本比线上更新（测试版？）' }
        Write-Output ("判定     : " + $verdict)
        $pkg = Find-UpdatePackage
        if ($pkg) { Write-Output ("离线安装包: " + $pkg) } else { Write-Output '离线安装包: 未找到' }
    } else {
        $lg = Get-LogLatestVersion
        Write-Output ("最新版本 : 在线检测失败" + $(if ($lg) { "（日志记录 $lg）" } else { '' }))
    }
    exit 0
}

# 命令行：只弹「选择安装包」对话框并打印结果（验证 / 单纯想取个路径时用）
if ($PickZip) {
    try { Add-Type -AssemblyName System.Windows.Forms -ErrorAction Stop }
    catch {
        Write-Output '无法加载 WinForms，打不开选择框'
        exit 1
    }
    $z = Select-UpdatePackage
    if ($z) { Write-Output ('已选择: ' + $z) } else { Write-Output '未选择（取消或关闭了对话框）' }
    exit 0
}
if ($SelfTest) {
    if ($MockLatest -ne '') {
        # 仅用于渲染「有新版本」状态做视觉验证
        $script:verState = 'done'
        $script:verLatest = $MockLatest
    } else {
        $v0 = Get-LatestVersionSync 5000
        if ($v0) { $script:verState = 'done'; $script:verLatest = $v0 }
        else { $script:verState = 'fail' }
    }
}

# ============================================================
#  窗体
# ============================================================
$script:form = New-Object System.Windows.Forms.Form
$script:form.Text            = 'AdGuard Home 控制台'
$script:form.AutoScaleMode   = [System.Windows.Forms.AutoScaleMode]::None
$script:form.ClientSize      = New-Object System.Drawing.Size((S 500), (S 624))
$script:form.StartPosition   = 'CenterScreen'
$script:form.FormBorderStyle = 'FixedSingle'
$script:form.MaximizeBox     = $false
$script:form.BackColor       = [System.Drawing.Color]::White
$script:form.Font            = $fBody

if (Test-Path $IcoPath) {
    try { $script:form.Icon = New-Object System.Drawing.Icon($IcoPath) } catch { }
}
if ($null -eq $script:form.Icon -and (Test-Path $ExePath)) {
    try { $script:form.Icon = [System.Drawing.Icon]::ExtractAssociatedIcon($ExePath) } catch { }
}

function New-Label([string]$text, [double]$x, [double]$y, [double]$w, [double]$h, $font, $color, $parent) {
    $l = New-Object System.Windows.Forms.Label
    $l.Text      = $text
    $l.Location  = New-Object System.Drawing.Point((S $x), (S $y))
    $l.Size      = New-Object System.Drawing.Size((S $w), (S $h))
    $l.Font      = $font
    $l.ForeColor = $color
    $l.BackColor = [System.Drawing.Color]::Transparent
    $l.AutoSize  = $false
    $l.TextAlign = 'MiddleLeft'
    $l.UseCompatibleTextRendering = $false
    if ($null -ne $parent) { $parent.Controls.Add($l) } else { $script:form.Controls.Add($l) }
    return $l
}

function New-Card([double]$x, [double]$y, [double]$w, [double]$h) {
    $p = New-Object System.Windows.Forms.Panel
    $p.Location  = New-Object System.Drawing.Point((S $x), (S $y))
    $p.Size      = New-Object System.Drawing.Size((S $w), (S $h))
    $p.BackColor = $cCard
    $script:form.Controls.Add($p)
    return $p
}

function New-Button([string]$text, [double]$x, [double]$y, [double]$w, [double]$h, $fore, $border, $parent) {
    $b = New-Object System.Windows.Forms.Button
    $b.Text      = $text
    $b.Location  = New-Object System.Drawing.Point((S $x), (S $y))
    $b.Size      = New-Object System.Drawing.Size((S $w), (S $h))
    $b.FlatStyle = 'Flat'
    $b.Font      = $fBody
    $b.Cursor    = [System.Windows.Forms.Cursors]::Hand
    $b.BackColor = [System.Drawing.Color]::White
    $b.ForeColor = $fore
    $b.UseVisualStyleBackColor = $false
    $b.FlatAppearance.BorderSize = 1
    $b.FlatAppearance.BorderColor = $border
    $b.FlatAppearance.MouseOverBackColor = [System.Drawing.Color]::FromArgb(243, 244, 246)
    if ($null -ne $parent) { $parent.Controls.Add($b) } else { $script:form.Controls.Add($b) }
    return $b
}

# ============================================================
#  「选择安装位置」对话框（类似安装向导里的选择安装目录）
# ============================================================
function Update-InstallDirDialogState {
    if ($null -eq $script:dirDlgTb) { return }
    $t = ([string]$script:dirDlgTb.Text).Trim().Trim('"')
    $ok = $false
    $msg = '请选择或输入包含 AdGuardHome.exe 的文件夹'
    $col = $cSub
    if ($t) {
        if (-not (Test-Path -LiteralPath $t -PathType Container)) {
            $msg = '文件夹不存在，请检查路径是否写错'
            $col = $cRed
        } elseif (-not (Test-Path -LiteralPath ([System.IO.Path]::Combine($t, 'AdGuardHome.exe')) -PathType Leaf)) {
            $msg = '这个文件夹里没有 AdGuardHome.exe，请重新选择'
            $col = $cRed
        } else {
            $ok = $true
            $col = $cGreen
            if (Test-Path -LiteralPath ([System.IO.Path]::Combine($t, 'AdGuardHome.yaml')) -PathType Leaf) {
                $msg = '已找到 AdGuardHome.exe 和 AdGuardHome.yaml'
            } else {
                $msg = '已找到 AdGuardHome.exe（该目录下未见 AdGuardHome.yaml）'
            }
        }
    }
    $script:dirDlgHint.Text      = $msg
    $script:dirDlgHint.ForeColor = $col
    $script:dirDlgOk.Enabled     = $ok

    $note = ''
    if ($t) {
        $svcDir = Get-ServiceInstallDir
        if ($svcDir) {
            $a = $t.TrimEnd('\').ToLowerInvariant()
            $b = $svcDir.TrimEnd('\').ToLowerInvariant()
            if ($a -ne $b) {
                $note = "提示：Windows 服务 $ServiceName 当前登记的路径是 $svcDir`n两者不一致时，版本 / 日志可能读不到正在运行的服务。"
            }
        }
    }
    $script:dirDlgNote.Text = $note
}

function Show-InstallDirDialog {
    param([string]$InitialDir = '', [string]$ShotPath = '')

    $dlg = New-Object System.Windows.Forms.Form
    $script:dirDlg = $dlg
    $dlg.Text            = '选择安装位置'
    $dlg.AutoScaleMode   = [System.Windows.Forms.AutoScaleMode]::None
    $dlg.ClientSize      = New-Object System.Drawing.Size((S 520), (S 292))
    $dlg.StartPosition   = 'CenterScreen'
    $dlg.FormBorderStyle = 'FixedDialog'
    $dlg.MaximizeBox     = $false
    $dlg.MinimizeBox     = $false
    $dlg.BackColor       = [System.Drawing.Color]::White
    $dlg.Font            = $fBody
    if (Test-Path $IcoPath) {
        try { $dlg.Icon = New-Object System.Drawing.Icon($IcoPath) } catch { }
    }

    $fDlgTitle = New-Font 'Microsoft YaHei UI' 13 ([System.Drawing.FontStyle]::Bold)
    $null = New-Label '选择 AdGuard Home 的安装位置' 24 18 472 28 $fDlgTitle $cText $dlg
    $null = New-Label '请选择 AdGuard Home 所在的文件夹（里面应包含 AdGuardHome.exe），就像安装软件时选择安装目录一样。' 24 52 472 38 $fSmall $cSub $dlg
    $null = New-Label '安装位置' 24 104 64 24 $fBody $cText $dlg

    $script:dirDlgTb = New-Object System.Windows.Forms.TextBox
    $script:dirDlgTb.Location    = New-Object System.Drawing.Point((S 92), (S 102))
    $script:dirDlgTb.Size        = New-Object System.Drawing.Size((S 324), (S 26))
    $script:dirDlgTb.Font        = $fBody
    $script:dirDlgTb.BorderStyle = 'FixedSingle'
    $script:dirDlgTb.Text        = $InitialDir
    $dlg.Controls.Add($script:dirDlgTb)

    $script:dirDlgBrowse = New-Button '浏览…' 424 100 72 30 $cText $cBorder $dlg

    $script:dirDlgHint = New-Label '' 92 136 404 20 $fSmall $cSub $dlg
    $script:dirDlgNote = New-Label '' 24 166 472 34 $fNote $cSub $dlg
    $script:dirDlgNote.TextAlign = 'TopLeft'

    $null = New-Label '之后可在主界面「安装位置」一行点击「更改…」重新选择。' 24 246 300 18 $fNote $cSub $dlg

    $script:dirDlgOk     = New-Button '确定' 336 236 76 34 $cGreen ([System.Drawing.Color]::FromArgb(134, 239, 172)) $dlg
    $script:dirDlgCancel = New-Button '取消' 420 236 76 34 $cText $cBorder $dlg
    $dlg.AcceptButton = $script:dirDlgOk
    $dlg.CancelButton = $script:dirDlgCancel
    $script:dirDlgResult = ''

    $script:dirDlgTb.Add_TextChanged({ Update-InstallDirDialogState })
    $script:dirDlgBrowse.Add_Click({
        $fb = New-Object System.Windows.Forms.FolderBrowserDialog
        $fb.Description         = '选择 AdGuard Home 安装目录（包含 AdGuardHome.exe）'
        $fb.ShowNewFolderButton = $false
        $cur = ([string]$script:dirDlgTb.Text).Trim().Trim('"')
        if ($cur -and (Test-Path -LiteralPath $cur -PathType Container)) { $fb.SelectedPath = $cur }
        try {
            if ($fb.ShowDialog($script:dirDlg) -eq [System.Windows.Forms.DialogResult]::OK) {
                $script:dirDlgTb.Text = $fb.SelectedPath
            }
        } finally { $fb.Dispose() }
    })
    $script:dirDlgOk.Add_Click({
        $t = ([string]$script:dirDlgTb.Text).Trim().Trim('"')
        if (-not (Test-AdgInstallDir $t)) { return }
        try { $t = (Resolve-Path -LiteralPath $t).Path } catch { }
        $script:dirDlgResult = $t
        $script:dirDlg.DialogResult = [System.Windows.Forms.DialogResult]::OK
        $script:dirDlg.Close()
    })
    $script:dirDlgCancel.Add_Click({
        $script:dirDlgResult = ''
        $script:dirDlg.DialogResult = [System.Windows.Forms.DialogResult]::Cancel
        $script:dirDlg.Close()
    })
    $dlg.Add_Shown({
        try { $script:dirDlgTb.Focus(); $script:dirDlgTb.SelectionStart = $script:dirDlgTb.Text.Length } catch { }
    })

    Update-InstallDirDialogState

    if ($ShotPath -ne '') {
        # 仅用于验证：非阻塞显示后截图再关闭
        $dlg.Show()
        [System.Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 300
        [System.Windows.Forms.Application]::DoEvents()
        $w = $dlg.Width; $h = $dlg.Height
        $bmp = New-Object System.Drawing.Bitmap($w, $h)
        $dlg.DrawToBitmap($bmp, (New-Object System.Drawing.Rectangle(0, 0, $w, $h)))
        $bmp.Save($ShotPath, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        $dlg.Close()
    } else {
        $ownerWin = $script:form
        if ($null -ne $ownerWin -and $ownerWin.Visible) { [void]$dlg.ShowDialog($ownerWin) }
        else { [void]$dlg.ShowDialog() }
    }
    $res = $script:dirDlgResult
    $dlg.Dispose()
    $script:dirDlg = $null; $script:dirDlgTb = $null; $script:dirDlgHint = $null; $script:dirDlgNote = $null
    $script:dirDlgOk = $null; $script:dirDlgCancel = $null; $script:dirDlgBrowse = $null
    return $res
}

# 命令行：只弹出「选择安装位置」框并打印结果；配合 -Shot 可截图后退出（验证对话框布局用）
if ($PickDir) {
    $init = Get-SavedInstallDir
    if (-not (Test-AdgInstallDir $init)) { $init = Get-InstallDirHint }
    $picked = Show-InstallDirDialog $init $Shot
    if ($Shot -ne '') { Write-Output ('对话框截图已保存: ' + $Shot) }
    if ($picked) { Write-Output ('已选择: ' + $picked) } else { Write-Output '未选择（取消或关闭了对话框）' }
    exit 0
}

# 首次启动（或保存的位置已失效）时，弹出「选择安装位置」向导，选好后记住
if (-not ($SelfTest -or $PickZip -or $CheckVersion -or $TryBuiltinUpdate) -and -not $script:InstallDirFromArg) {
    $saved = Get-SavedInstallDir
    if (Test-AdgInstallDir $saved) {
        $InstallDir = $saved
    } else {
        $hint = Get-InstallDirHint
        if (-not $hint -and $saved) { $hint = $saved }
        $picked = Show-InstallDirDialog $hint
        if (-not $picked) { exit 0 }       # 取消选择即退出
        Save-InstallDir $picked
        $InstallDir = $picked
    }
    $LogFile = Join-Path $InstallDir 'AdGuardHome.log'
    $ExePath = Join-Path $InstallDir 'AdGuardHome.exe'
    $script:Version = Get-AgVersion
}

# ---- 顶部：品牌图标 + 标题 ----
$logoSize = 44
if ($null -ne $script:logoImg) {
    $pic = New-Object System.Windows.Forms.PictureBox
    $pic.Location  = New-Object System.Drawing.Point((S 24), (S 10))
    $pic.Size      = New-Object System.Drawing.Size((S $logoSize), (S $logoSize))
    $pic.SizeMode  = [System.Windows.Forms.PictureBoxSizeMode]::Zoom
    $pic.BackColor = [System.Drawing.Color]::Transparent
    $pic.Image     = Get-DownscaledBitmap $script:logoImg (S $logoSize)
    $script:form.Controls.Add($pic)
}

$null = New-Label 'AdGuard Home' 78 6 320 32 $fTitle $cText $null
$null = New-Label '本机 DNS 过滤 · 轻量控制台' 80 40 320 18 $fSmall $cSub $null

# ---- 状态卡 ----
$card1 = New-Card 24 74 452 104
$script:dotColor = $cSub
$script:dot = New-Object System.Windows.Forms.Panel
$script:dot.Location  = New-Object System.Drawing.Point((S 22), (S 31))
$script:dot.Size      = New-Object System.Drawing.Size((S 14), (S 14))
$script:dot.BackColor = $cCard
$script:dot.Add_Paint({
    param($sender, $e)
    $e.Graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $brush = New-Object System.Drawing.SolidBrush($script:dotColor)
    $e.Graphics.FillEllipse($brush, 0, 0, $sender.Width - 1, $sender.Height - 1)
    $brush.Dispose()
})
$card1.Controls.Add($script:dot)

$script:lblState  = New-Label '读取中…' 46 22 340 34 $fState $cText $card1
$script:lblDetail = New-Label '' 48 56 390 20 $fSmall $cSub $card1

# ---- 信息卡 ----
$card2 = New-Card 24 190 452 192
$infoRows = @(
    @{ K = '安装位置';     V = $InstallDir },
    @{ K = 'Web 管理面板'; V = "http://127.0.0.1:$WebPort" },
    @{ K = 'DNS 监听端口'; V = '53（TCP / UDP）' },
    @{ K = '开机自启';     V = '自动' },
    @{ K = '当前版本';     V = $script:Version },
    @{ K = '最新版本';     V = '检测中…' }
)
$ry = 18
foreach ($row in $infoRows) {
    $null = New-Label $row.K 20 $ry 120 22 $fSmall $cSub $card2
    if ($row.K -eq '最新版本') {
        # 拆成两个标签：左边只放版本号，右边放状态——有新版本时它就变成可点的「更新版本」
        $script:lblLatest = New-Label '—' 150 $ry 76 22 $fBody $cText $card2
        $script:lblVerAct = New-Label $row.V 228 $ry 200 22 $fBody $cSub $card2
    } elseif ($row.K -eq '安装位置') {
        $script:lblInstallDir = New-Label $row.V 150 $ry 228 22 $fBody $cText $card2
        $script:lblInstallDir.AutoEllipsis = $true
        $script:tip = New-Object System.Windows.Forms.ToolTip
        $script:tip.SetToolTip($script:lblInstallDir, $row.V)
        $script:lblChangeDir = New-Label '更改…' 382 $ry 54 22 $fLink $cAmber $card2
        $script:lblChangeDir.TextAlign = 'MiddleRight'
        $script:lblChangeDir.Cursor    = [System.Windows.Forms.Cursors]::Hand
    } else {
        $lbl = New-Label $row.V 150 $ry 290 22 $fBody $cText $card2
        if ($row.K -eq '当前版本') { $script:lblCurVer = $lbl }
    }
    $ry += 28
}

# ---- 保护卡 ----
$card3 = New-Card 24 394 452 84
$null = New-Label '广告过滤保护' 20 12 220 24 $fBold $cText $card3
$script:lblProt    = New-Label '—' 20 42 250 22 $fBody $cSub $card3
$script:btnProtect = New-Button '暂停保护' 312 22 120 38 $cText $cBorder $card3

# ---- 操作按钮 ----
$script:btnStart   = New-Button '启动服务' 24 494 140 42 $cGreen ([System.Drawing.Color]::FromArgb(134, 239, 172)) $null
$script:btnStop    = New-Button '停止服务' 176 494 140 42 $cRed ([System.Drawing.Color]::FromArgb(252, 165, 165)) $null
$script:btnRestart = New-Button '重启服务' 328 494 148 42 $cText $cBorder $null

$script:btnOpen    = New-Button '打开面板' 24 544 140 36 $cText $cBorder $null
$script:btnLog     = New-Button '查看日志' 176 544 140 36 $cText $cBorder $null
$script:btnCheck   = New-Button '检查更新' 328 544 148 36 $cText $cBorder $null

$null = New-Label '提示：本机 DNS 指向 127.0.0.1，停止服务会导致无法解析域名（上不了网）。' 24 588 452 18 $fNote $cSub $null

# ============================================================
#  交互逻辑
# ============================================================
function Refresh-UI {
    $state = Get-SvcState
    $proc  = $null
    try { $proc = Get-Process -Name 'AdGuardHome' -ErrorAction SilentlyContinue | Select-Object -First 1 } catch { }

    if ($state -eq 'Running') {
        $script:dotColor           = $cGreen
        $script:lblState.ForeColor = $cGreen
        $script:lblState.Text      = '服务运行中'
        if ($proc) {
            $mb = [Math]::Round($proc.WorkingSet64 / 1MB, 1)
            $line = "PID $($proc.Id) · 内存 $mb MB"
            try { $line += ' · 已运行 ' + (Format-Uptime $proc.StartTime) } catch { }
            $script:lblDetail.Text = $line
        } else {
            $script:lblDetail.Text = '进程信息读取中…'
        }
    }
    elseif ($state -eq 'Stopped') {
        $script:dotColor           = $cRed
        $script:lblState.ForeColor = $cRed
        $script:lblState.Text      = '服务已停止'
        $script:lblDetail.Text     = 'DNS 过滤当前未生效，域名解析可能失败'
    }
    elseif ($state -eq 'Missing') {
        $script:dotColor           = $cRed
        $script:lblState.ForeColor = $cRed
        $script:lblState.Text      = '未找到服务'
        $script:lblDetail.Text     = "未安装名为 $ServiceName 的 Windows 服务"
    }
    else {
        $script:dotColor           = $cAmber
        $script:lblState.ForeColor = $cAmber
        $script:lblState.Text      = '正在' + $state
        $script:lblDetail.Text     = '请稍候…'
    }

    $script:dot.Invalidate()
    $script:btnStart.Enabled   = ($state -ne 'Running' -and $state -ne 'Missing')
    $script:btnStop.Enabled    = ($state -eq 'Running')
    $script:btnRestart.Enabled = ($state -ne 'Missing')

    if ($state -eq 'Running') {
        $p = Get-ProtectionState
        if ($p -eq $true) {
            $script:lblProt.Text       = '已开启 · 广告与跟踪域名正在被拦截'
            $script:lblProt.ForeColor  = $cGreen
            $script:btnProtect.Text    = '暂停保护'
            $script:btnProtect.Enabled = $true
        }
        elseif ($p -eq $false) {
            $script:lblProt.Text       = '已暂停 · 当前不做任何拦截'
            $script:lblProt.ForeColor  = $cAmber
            $script:btnProtect.Text    = '恢复保护'
            $script:btnProtect.Enabled = $true
        }
        else {
            $script:lblProt.Text       = '状态未知 · 需要一次面板密码验证'
            $script:lblProt.ForeColor  = $cSub
            $script:btnProtect.Text    = '暂停保护'
            $script:btnProtect.Enabled = $true
        }
    }
    else {
        $script:lblProt.Text       = '服务未运行，过滤已随之中断'
        $script:lblProt.ForeColor  = $cSub
        $script:btnProtect.Text    = '暂停保护'
        $script:btnProtect.Enabled = $false
    }
}

function Do-UIAction([string]$act) {
    $script:timer.Stop()
    $script:form.Cursor = [System.Windows.Forms.Cursors]::WaitCursor
    try {
        if (-not (Test-Admin)) {
            try {
                $null = Invoke-ElevatedAction $act
            } catch {
                [System.Windows.Forms.MessageBox]::Show("控制系统服务需要管理员权限，本次操作已取消。`n`n$($_.Exception.Message)", '权限不足', 'OK', 'Warning') | Out-Null
                return
            }
        } else {
            try {
                $null = Invoke-ServiceAction $act
            } catch {
                [System.Windows.Forms.MessageBox]::Show("操作失败：$($_.Exception.Message)", '出错了', 'OK', 'Error') | Out-Null
                return
            }
        }

        $want = 'Running'
        if ($act -eq 'stop') { $want = 'Stopped' }
        $ok = Wait-State $want 25
        Refresh-UI
        if (-not $ok) {
            [System.Windows.Forms.MessageBox]::Show("服务没有进入预期状态，当前状态：$((Get-SvcState))`n`n可以点「查看日志」看看具体原因。", '未成功', 'OK', 'Warning') | Out-Null
        }
    } finally {
        $script:form.Cursor = [System.Windows.Forms.Cursors]::Default
        $script:timer.Start()
    }
}

function Show-PasswordDialog {
    param([string]$Purpose = '「暂停保护」')
    $d = New-Object System.Windows.Forms.Form
    $d.Text            = '验证面板密码'
    $d.AutoScaleMode   = [System.Windows.Forms.AutoScaleMode]::None
    $d.ClientSize      = New-Object System.Drawing.Size((S 360), (S 186))
    $d.StartPosition   = 'CenterParent'
    $d.FormBorderStyle = 'FixedDialog'
    $d.MaximizeBox     = $false
    $d.MinimizeBox     = $false
    $d.BackColor       = [System.Drawing.Color]::White
    $d.Font            = $fBody
    try { $d.Icon = $script:form.Icon } catch { }

    $null = New-Label ("首次使用$Purpose需要验证一次面板密码，") 20 16 320 20 $fSmall $cSub $d
    $null = New-Label '密码会加密保存在本机，之后不再询问。' 20 36 320 20 $fSmall $cSub $d
    $null = New-Label '密码' 20 70 40 24 $fBody $cText $d

    $tb = New-Object System.Windows.Forms.TextBox
    $tb.Location  = New-Object System.Drawing.Point((S 64), (S 68))
    $tb.Size      = New-Object System.Drawing.Size((S 276), (S 26))
    $tb.Font      = $fBody
    $tb.UseSystemPasswordChar = $true
    $tb.BorderStyle = 'FixedSingle'
    $d.Controls.Add($tb)

    $ok = New-Button '确定' 200 118 66 32 $cText $cBorder $d
    $ok.DialogResult = [System.Windows.Forms.DialogResult]::OK
    $cancel = New-Button '取消' 274 118 66 32 $cText $cBorder $d
    $cancel.DialogResult = [System.Windows.Forms.DialogResult]::Cancel
    $d.AcceptButton = $ok
    $d.CancelButton = $cancel

    $r = $d.ShowDialog()
    $val = $tb.Text
    $d.Dispose()
    if ($r -eq [System.Windows.Forms.DialogResult]::OK -and $val.Trim().Length -gt 0) { return $val }
    return $null
}

function Toggle-Protection {
    $cur = Get-ProtectionState
    $target = $true
    if ($cur -eq $true) { $target = $false }

    $cred = Get-SavedCred
    if (-not $cred) {
        $pwd = Show-PasswordDialog '「暂停保护」'
        if (-not $pwd) { return }
        $secure = ConvertTo-SecureString $pwd -AsPlainText -Force
        $cred = New-Object System.Management.Automation.PSCredential('admin', $secure)
    }

    $script:apiFail = $false
    try {
        $null = Invoke-Api 'POST' '/control/protection' @{ enabled = $target } $cred
        $cred | Export-Clixml -Path $CredFile -Force
        $script:lblProt.Text = '正在切换…'
        Start-Sleep -Milliseconds 400
    } catch {
        $msg = "$($_.Exception.Message)"
        if ($msg -match '401|403') {
            Remove-Item $CredFile -Force -ErrorAction SilentlyContinue
            [System.Windows.Forms.MessageBox]::Show('面板密码不正确（可能被改过），请重新点击按钮再输入一次。', '验证失败', 'OK', 'Warning') | Out-Null
        } else {
            [System.Windows.Forms.MessageBox]::Show("切换失败：$msg`n`n如果服务刚启动，稍等几秒再试。", '出错了', 'OK', 'Error') | Out-Null
        }
    }
    Refresh-UI
}

# ---- 版本状态渲染 ----
# 右侧那个标签承担两种身份：普通状态文字（灰/绿，不可点）或「更新版本」链接（琥珀色带下划线，可点）
function Set-VerAction([string]$text, $color, [bool]$clickable) {
    if ($null -eq $script:lblVerAct) { return }
    $script:verCanUpdate        = $clickable
    $script:lblVerAct.Text      = $text
    $script:lblVerAct.ForeColor = $color
    $script:lblVerAct.Font      = $(if ($clickable) { $fLink } else { $fBody })
    $script:lblVerAct.Cursor    = $(if ($clickable) { [System.Windows.Forms.Cursors]::Hand } else { [System.Windows.Forms.Cursors]::Default })
}

function Update-VersionUI {
    if ($null -eq $script:lblLatest -or $null -eq $script:lblVerAct) { return }

    if ($script:verBusy) {
        Set-VerAction $script:verBusyText $cSub $false
        return
    }

    if ($script:verState -eq 'checking') {
        $script:lblLatest.Text      = '—'
        $script:lblLatest.ForeColor = $cSub
        Set-VerAction '检测中…' $cSub $false
        return
    }
    if ($script:verState -eq 'fail') {
        $script:lblLatest.Text      = '—'
        $script:lblLatest.ForeColor = $cSub
        Set-VerAction '检测失败，点「检查更新」重试' $cSub $false
        return
    }

    $cmp = Compare-Version $script:verLatest $script:Version
    if ($cmp -gt 0) {
        $script:lblLatest.Text      = "$($script:verLatest)"
        $script:lblLatest.ForeColor = $cAmber
        Set-VerAction '更新版本' $cAmber $true
    } elseif ($cmp -lt 0) {
        $script:lblLatest.Text      = "$($script:verLatest)"
        $script:lblLatest.ForeColor = $cSub
        Set-VerAction '本机更高' $cSub $false
    } else {
        $script:lblLatest.Text      = "$($script:verLatest)"
        $script:lblLatest.ForeColor = $cText
        Set-VerAction '已是最新' $cGreen $false
    }
}

# ---- 更新 ----
# 优先级：① 先调用 AdGuard Home 自己的在线更新（与 Web 面板「立即更新」同一套接口）
#         ② 内置更新不可用 / 失败 → 提示并打开 GitHub 发布页让用户自己下载 zip
#         ③ 下载完回来选择 zip → 离线更新脚本（备份 + 替换 + 失败回滚）

function Get-ApiStatusCode($err) {
    try {
        if ($null -ne $err.Exception.Response -and $null -ne $err.Exception.Response.StatusCode) {
            return [int]$err.Exception.Response.StatusCode
        }
    } catch { }
    return 0
}

# 从错误响应里取出 AdGuard Home 返回的说明文字（aghhttp 写的是纯文本错误）
function Get-ApiErrorText($err) {
    try {
        if ($null -ne $err.ErrorDetails -and $err.ErrorDetails.Message) {
            $t = ([string]$err.ErrorDetails.Message) -replace '<[^>]+>', ' ' -replace '\s+', ' '
            $t = $t.Trim()
            if ($t.Length -gt 200) { $t = $t.Substring(0, 200) + '…' }
            if ($t) { return $t }
        }
    } catch { }
    try { return [string]$err.Exception.Message } catch { return '未知错误' }
}

# 调用 AdGuard Home 自己的更新流程：
#   1) POST /control/version.json {recheck_now:true} 让它自己重新检查版本（会同时刷新它内部的待更新版本）
#   2) POST /control/update 触发下载、校验、替换；该请求会阻塞到更新完成才返回，失败时返回 500 + 错误文字
# 返回 @{ Ok; Message; ReleaseUrl; NewVersion }
function Invoke-AdgBuiltinUpdate {
    $res = @{
        Ok         = $false
        Message    = ''
        ReleaseUrl = 'https://github.com/AdguardTeam/AdGuardHome/releases/latest'
        NewVersion = ''
    }

    if ((Get-SvcState) -ne 'Running') {
        $res.Message = 'AdGuard Home 服务未在运行，无法调用内置更新'
        return $res
    }

    # 内置更新接口需要面板密码（Basic 认证）：已保存过就直接用，否则问一次
    $cred = Get-SavedCred
    $freshCred = $false
    if (-not $cred) {
        $pwd = Show-PasswordDialog '「内置更新」'
        if (-not $pwd) { $res.Message = '没有验证面板密码，无法调用内置更新'; return $res }
        $secure = ConvertTo-SecureString $pwd -AsPlainText -Force
        $cred = New-Object System.Management.Automation.PSCredential('admin', $secure)
        $freshCred = $true
    }

    $oldVer = $script:Version
    $vinfo = $null
    try {
        $vinfo = Invoke-Api 'POST' '/control/version.json' @{ recheck_now = $true } $cred 20
    } catch {
        $e = $_
        $code = Get-ApiStatusCode $e
        if ($code -eq 401 -or $code -eq 403) {
            Remove-Item $CredFile -Force -ErrorAction SilentlyContinue
            $res.Message = '面板密码验证失败（HTTP ' + $code + '），请重新点击「更新版本」再输入一次'
        } elseif ($code -ge 500) {
            $res.Message = 'AdGuard Home 检查更新失败：' + (Get-ApiErrorText $e)
        } else {
            $res.Message = '无法连接 AdGuard Home 的更新接口：' + (Get-ApiErrorText $e)
        }
        return $res
    }
    # 验证通过就把密码存下来，之后「暂停保护」/ 更新都不用再输
    if ($freshCred) { try { $cred | Export-Clixml -Path $CredFile -Force } catch { } }
    $script:apiFail = $false

    # 优先用 AdGuard Home 自己返回的公告链接（指向对应版本的 GitHub Release 页面）
    if ($vinfo -and $vinfo.announcement_url) {
        $u = [string]$vinfo.announcement_url
        if ($u -match '^https://github\.com/AdguardTeam/AdGuardHome/releases') { $res.ReleaseUrl = $u }
    }
    if ($vinfo -and $vinfo.disabled) {
        $res.Message = 'AdGuard Home 已禁用更新功能'
        return $res
    }
    $newVer = ''
    if ($vinfo -and $vinfo.new_version) { $newVer = [string]$vinfo.new_version }
    $res.NewVersion = $newVer
    if (-not $newVer -or (Compare-Version $newVer $oldVer) -le 0) {
        $res.Message = 'AdGuard Home 自己检查后没有发现比当前 ' + $oldVer + ' 更新的版本'
        return $res
    }
    if ($null -ne $vinfo.can_autoupdate -and -not [bool]$vinfo.can_autoupdate) {
        $res.Message = 'AdGuard Home 表示当前环境不允许自动更新（can_autoupdate=false）'
        return $res
    }

    # 真正开始更新：下载、解包、校验配置、备份、替换，全部在这一次请求里完成
    try {
        $null = Invoke-Api 'POST' '/control/update' $null $cred 60
    } catch {
        $e = $_
        $code = Get-ApiStatusCode $e
        $detail = Get-ApiErrorText $e
        if ($code -eq 401 -or $code -eq 403) {
            Remove-Item $CredFile -Force -ErrorAction SilentlyContinue
            $res.Message = '面板密码验证失败（HTTP ' + $code + '）'
        } elseif ($code -eq 400) {
            $res.Message = 'AdGuard Home 拒绝了更新请求：' + $detail
        } elseif ($code -gt 0) {
            $res.Message = '内置更新失败（HTTP ' + $code + '）：' + $detail
        } else {
            $res.Message = '内置更新失败：' + $detail
        }
        return $res
    }

    # 接口返回 200 后 AdGuard Home 会自己重启服务，等新版本真正上线
    $deadline = (Get-Date).AddSeconds(45)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 1000
        try {
            $st = Invoke-Api 'GET' '/control/status' $null $cred 5
            $sv = ''
            if ($st -and $st.version) { $sv = [string]$st.version }
            if ($sv -and (Compare-Version $sv $oldVer) -gt 0) {
                $res.Ok         = $true
                $res.NewVersion = $sv
                $res.Message    = '已更新到 ' + $sv
                return $res
            }
        } catch { }
    }
    $res.Message = '内置更新接口返回成功，但 45 秒内没有等到新版本上线，请稍后点「检查更新」确认'
    return $res
}

# 手动路径：打开 GitHub 发布页 → 用户自己下载 zip → 回来选 zip → 离线更新
function Invoke-ManualUpdateFlow([string]$ReleaseUrl = '') {
    if (-not $ReleaseUrl) { $ReleaseUrl = 'https://github.com/AdguardTeam/AdGuardHome/releases/latest' }
    try {
        Start-Process $ReleaseUrl
    } catch {
        [System.Windows.Forms.MessageBox]::Show(
            "无法自动打开浏览器：`n$($_.Exception.Message)`n`n可以手动访问：`n$ReleaseUrl",
            '打开失败', 'OK', 'Warning') | Out-Null
    }

    $go = [System.Windows.Forms.MessageBox]::Show(
        "已打开 GitHub 发布页（Release）。`n请在浏览器里下载 Windows 版安装包（一般叫 AdGuardHome_windows_amd64.zip）。`n`n下载完成后点击「确定」，选择刚下载的 zip 文件进行更新；还没下载好也可以先点「取消」。",
        '下载安装包', 'OKCancel', 'Information', 'Button1')
    if ($go -ne [System.Windows.Forms.DialogResult]::OK) { return }

    # 让用户自己挑安装包（不自动取默认路径）
    $zip = Select-UpdatePackage
    if (-not $zip) { return }        # 取消选择，什么都不做

    if (-not (Test-Path -LiteralPath $zip)) {
        [System.Windows.Forms.MessageBox]::Show("文件不存在：`n$zip", '找不到文件', 'OK', 'Error') | Out-Null
        return
    }

    $bad = Test-UpdatePackage $zip
    if ($bad -ne '') {
        [System.Windows.Forms.MessageBox]::Show("$bad`n`n$zip", '不是有效的安装包', 'OK', 'Warning') | Out-Null
        return
    }

    Save-LastZipDir (Split-Path -Parent $zip)

    if (-not (Test-Path -LiteralPath $UpdaterPath)) {
        [System.Windows.Forms.MessageBox]::Show("找不到更新脚本：`n$UpdaterPath`n`n无法继续。", '缺少组件', 'OK', 'Error') | Out-Null
        return
    }

    $sizeMb = [Math]::Round((Get-Item -LiteralPath $zip).Length / 1MB, 1)
    $msg = "已选择安装包：`n$zip`n（$sizeMb MB）`n`n将用它做离线升级。升级时服务会停止约 3-10 秒，DNS 短暂中断。`n`n继续吗？"
    $r = [System.Windows.Forms.MessageBox]::Show($msg, '离线更新', 'YesNo', 'Question', 'Button1')
    if ($r -ne [System.Windows.Forms.DialogResult]::Yes) { return }

    $argl = '-NoProfile -ExecutionPolicy Bypass -File "{0}" -Zip "{1}" -InstallDir "{2}"' -f $UpdaterPath, $zip, $script:InstallDir
    try {
        $script:updProc = Start-Process -FilePath 'powershell.exe' -ArgumentList $argl -Verb RunAs -PassThru -ErrorAction Stop
    } catch {
        [System.Windows.Forms.MessageBox]::Show("无法启动更新进程：`n$($_.Exception.Message)`n`n可以双击桌面上的「更新 AdGuard Home.bat」。", '启动失败', 'OK', 'Error') | Out-Null
        return
    }
    $script:verBusy = $true
    $script:verBusyText = '更新中…'
    $null = Update-VersionUI
    $script:timer.Start()
}

function Invoke-UpdateAttempt {
    # 已经确认是最新版就别折腾了
    if ($script:verState -eq 'done' -and $script:verLatest) {
        if ((Compare-Version $script:verLatest $script:Version) -le 0) {
            [System.Windows.Forms.MessageBox]::Show(
                "当前已经是 $($script:Version)，是最新版本，无需更新。",
                '无需更新', 'OK', 'Information') | Out-Null
            return
        }
    }

    # 第一优先级：AdGuard Home 自己的在线更新
    $script:verBusy = $true
    $script:verBusyText = '内置更新中…'
    $null = Update-VersionUI
    [System.Windows.Forms.Application]::DoEvents()
    $builtin = $null
    try {
        $builtin = Invoke-AdgBuiltinUpdate
    } finally {
        $script:verBusy = $false
        $script:verBusyText = '更新中…'
        $null = Update-VersionUI
    }
    if ($builtin -and $builtin.Ok) {
        if ($builtin.NewVersion) {
            $script:Version = $builtin.NewVersion
            if ($null -ne $script:lblCurVer) { $script:lblCurVer.Text = $script:Version }
        }
        $null = Update-VersionUI
        Start-VersionCheck
        Refresh-UI
        [System.Windows.Forms.MessageBox]::Show(
            "AdGuard Home 内置更新成功，当前版本：$($script:Version)。",
            '更新完成', 'OK', 'Information') | Out-Null
        return
    }

    # 内置更新不可用 / 失败：提示并打开 GitHub 发布页，让用户自己下载 zip
    $why = '未知原因'
    $relUrl = 'https://github.com/AdguardTeam/AdGuardHome/releases/latest'
    if ($builtin) {
        if ($builtin.Message) { $why = $builtin.Message }
        if ($builtin.ReleaseUrl) { $relUrl = $builtin.ReleaseUrl }
    }
    $r = [System.Windows.Forms.MessageBox]::Show(
        "AdGuard Home 内置更新没有成功：`n$why`n`n是否打开 GitHub 发布页，自己下载最新安装包？`n下载完成后，再回到这里选择 zip 文件进行离线更新。",
        '内置更新不可用', 'YesNo', 'Warning', 'Button1')
    if ($r -ne [System.Windows.Forms.DialogResult]::Yes) { return }

    Invoke-ManualUpdateFlow $relUrl
}

# 命令行：无界面试一次内置更新并打印结果（排障 / 脚本调用用；有新版本时会真的执行内置更新）
if ($TryBuiltinUpdate) {
    $br = Invoke-AdgBuiltinUpdate
    Write-Output ('当前版本 : ' + $script:Version)
    Write-Output ('执行结果 : ' + $(if ($br.Ok) { '成功' } else { '未完成' }))
    Write-Output ('说明     : ' + $br.Message)
    if ($br.NewVersion) { Write-Output ('目标/新版本: ' + $br.NewVersion) }
    Write-Output ('发布页   : ' + $br.ReleaseUrl)
    if ($br.Ok) { exit 0 } else { exit 1 }
}

# ---- 更改安装位置（主界面「安装位置」一行右侧的「更改…」）----
function Change-InstallDir {
    $picked = Show-InstallDirDialog $script:InstallDir
    if (-not $picked) { return }
    if ($picked -eq $script:InstallDir) { return }
    Save-InstallDir $picked
    $script:InstallDir = $picked
    $script:LogFile    = Join-Path $picked 'AdGuardHome.log'
    $script:ExePath    = Join-Path $picked 'AdGuardHome.exe'
    if ($null -ne $script:lblInstallDir) {
        $script:lblInstallDir.Text = $picked
        if ($null -ne $script:tip) { $script:tip.SetToolTip($script:lblInstallDir, $picked) }
    }
    $script:apiFail = $false
    $script:Version = Get-AgVersion
    if ($null -ne $script:lblCurVer) { $script:lblCurVer.Text = $script:Version }
    $null = Update-VersionUI
    Start-VersionCheck
    Refresh-UI
}

# ---- 事件 ----
$script:btnStart.Add_Click({ Do-UIAction 'start' })

$script:btnStop.Add_Click({
    $r = [System.Windows.Forms.MessageBox]::Show(
        "停止后本机 DNS（127.0.0.1）将无人应答，网页可能全部打不开。`n`n如果只是想临时关掉广告拦截，请改用「暂停保护」——网络不受影响。`n`n确定要停止服务吗？",
        '确认停止服务', 'YesNo', 'Warning', 'Button2')
    if ($r -eq [System.Windows.Forms.DialogResult]::Yes) { Do-UIAction 'stop' }
})

$script:btnRestart.Add_Click({ Do-UIAction 'restart' })

$script:btnOpen.Add_Click({
    if ((Get-SvcState) -eq 'Running') { Start-Process $WebUrl }
    else { [System.Windows.Forms.MessageBox]::Show('服务没在运行，面板打不开。先点「启动服务」。', '提示', 'OK', 'Information') | Out-Null }
})

$script:btnLog.Add_Click({
    if (Test-Path $LogFile) { Start-Process 'notepad.exe' -ArgumentList "`"$LogFile`"" }
    else { [System.Windows.Forms.MessageBox]::Show("没找到日志文件：$LogFile", '提示', 'OK', 'Information') | Out-Null }
})

$script:btnCheck.Add_Click({
    Start-VersionCheck
})

# 版本行右侧的标签：只有显示「更新版本」时才响应点击
$script:lblVerAct.Add_MouseEnter({
    if ($script:verCanUpdate) { $script:lblVerAct.ForeColor = [System.Drawing.Color]::FromArgb(180, 83, 9) }
})
$script:lblVerAct.Add_MouseLeave({
    if ($script:verCanUpdate) { $script:lblVerAct.ForeColor = $cAmber }
})
$script:lblVerAct.Add_Click({
    if ($script:verBusy -or -not $script:verCanUpdate) { return }
    Invoke-UpdateAttempt
})

# 安装位置行右侧的「更改…」链接
$script:lblChangeDir.Add_MouseEnter({
    $script:lblChangeDir.ForeColor = [System.Drawing.Color]::FromArgb(180, 83, 9)
})
$script:lblChangeDir.Add_MouseLeave({
    $script:lblChangeDir.ForeColor = $cAmber
})
$script:lblChangeDir.Add_Click({
    if ($script:verBusy) { return }
    Change-InstallDir
})

$script:btnProtect.Add_Click({ Toggle-Protection })

$script:timer = New-Object System.Windows.Forms.Timer
$script:timer.Interval = 4000

# 检测专用的快轮询：拿到结果就自停
$script:verTimer = New-Object System.Windows.Forms.Timer
$script:verTimer.Interval = 300
$script:verTimer.Add_Tick({
    Complete-VersionCheck
    if ($script:verState -ne 'checking') { $script:verTimer.Stop() }
})

$script:timer.Add_Tick({
    Trace-Line ('tick, verState=' + $script:verState)
    Complete-VersionCheck

    # 离线更新子进程结束（用户关掉那个窗口）后，刷新版本并重新检测
    if ($null -ne $script:updProc) {
        $exited = $false
        try { $exited = $script:updProc.HasExited } catch { $exited = $true }
        if ($exited) {
            $script:updProc = $null
            $script:verBusy = $false
            $script:Version = Get-AgVersion
            if ($null -ne $script:lblCurVer) { $script:lblCurVer.Text = $script:Version }
            Start-VersionCheck
        }
    }

    # 每 20 秒对一次日志里的版本号，防止更新后短时间内读到旧值
    $script:tickCount++
    if (($script:tickCount % 5) -eq 0) {
        $v = Get-AgVersion
        if ($v -ne '—' -and $v -ne $script:Version) {
            $script:Version = $v
            if ($null -ne $script:lblCurVer) { $script:lblCurVer.Text = $v }
            $null = Update-VersionUI
        }
    }

    Refresh-UI

    # 更新进行中，锁住服务按钮，避免和更新脚本抢服务
    if ($null -ne $script:updProc) {
        $script:btnStart.Enabled   = $false
        $script:btnStop.Enabled    = $false
        $script:btnRestart.Enabled = $false
    }
})

$script:form.Add_Shown({
    Refresh-UI
    $null = Update-VersionUI
    if (-not $SelfTest) { Start-VersionCheck }   # 每次打开面板自动检测一次
    $script:timer.Start()
})

# ---- 自检：渲染后截图退出 ----
if ($SelfTest) {
    $script:form.Show()
    [System.Windows.Forms.Application]::DoEvents()
    Refresh-UI
    Start-Sleep -Milliseconds 600
    [System.Windows.Forms.Application]::DoEvents()
    # 把版本行右侧控件的真实状态打印出来，便于验证「可点/不可点」的判定
    Write-Output ('InstallDir            : ' + $InstallDir)
    Write-Output ('lblInstallDir.Text    : ' + $script:lblInstallDir.Text)
    Write-Output ('lblChangeDir.Text     : ' + $script:lblChangeDir.Text)
    Write-Output ('verCanUpdate          : ' + $script:verCanUpdate)
    Write-Output ('lblLatest.Text        : ' + $script:lblLatest.Text)
    Write-Output ('lblVerAct.Text        : ' + $script:lblVerAct.Text)
    Write-Output ('lblVerAct.Underline   : ' + $script:lblVerAct.Font.Underline)
    Write-Output ('lblVerAct.Cursor      : ' + $script:lblVerAct.Cursor.ToString())
    # 不可点时用反射触发一次 Click，确认拦得住（若没拦住会弹框并卡住，立刻就能发现）
    if (-not $script:verCanUpdate) {
        try {
            $mi = $script:lblVerAct.GetType().GetMethod('OnClick', [System.Reflection.BindingFlags]'NonPublic,Instance')
            $mi.Invoke($script:lblVerAct, @([System.EventArgs]::Empty)) | Out-Null
            Write-Output 'guarded click         : 已忽略，未进入更新流程'
        } catch {
            Write-Output ('guarded click         : 异常 ' + $_.Exception.Message)
        }
    }
    if ($Shot -ne '') {
        $w = $script:form.Width
        $h = $script:form.Height
        $bmp = New-Object System.Drawing.Bitmap($w, $h)
        $script:form.DrawToBitmap($bmp, (New-Object System.Drawing.Rectangle(0, 0, $w, $h)))
        $bmp.Save($Shot, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        Write-Output ("截图尺寸: " + $w + "x" + $h)
    }
    $script:form.Close()
    exit 0
}

[void]$script:form.ShowDialog()
