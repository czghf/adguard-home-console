# ============================================================
#  AdGuard Home 一键更新（本地安装包模式）
#  用途：本机到 static.adtidy.org 的下载会被中途掐断，面板内自动更新
#        永远报 unexpected EOF。此脚本改用已下载的官方 zip 离线升级。
#
#  流程：校验 zip → 备份 exe/yaml → 停服务 → 换 exe → 起服务 → 校验版本
#        起不来则自动回滚到旧版本
#
#  用法：双击同目录的「更新 AdGuard Home.bat」
#        或  powershell -ExecutionPolicy Bypass -File Update-AdGuardHome.ps1
#        预演：加 -DryRun（只校验不动手）
# ============================================================
param(
    [string]$Zip        = '',
    [string]$ServiceName = 'AdGuardHome',
    [string]$InstallDir  = '',
    [switch]$DryRun,
    [switch]$Elevated
)

$ErrorActionPreference = 'Stop'
$ExeName = 'AdGuardHome.exe'
$YamlName = 'AdGuardHome.yaml'
$ScriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }

# 安装目录：-InstallDir 参数 > 控制台保存的位置 > 环境变量 ADGUARD_HOME > 服务登记的路径 > 常见安装目录
$AppDir = Join-Path $env:LOCALAPPDATA 'AdGuardHomeControl'
$InstallDirFile = Join-Path $AppDir 'installdir.txt'
function Get-SavedInstallDir {
    try {
        if (Test-Path -LiteralPath $InstallDirFile) {
            $d = (Get-Content -LiteralPath $InstallDirFile -TotalCount 1 -Encoding UTF8).Trim()
            if ($d) { return $d }
        }
    } catch { }
    return ''
}
function Resolve-InstallDir {
    param([string]$Preferred)
    $cands = New-Object System.Collections.ArrayList
    if ($Preferred) { [void]$cands.Add($Preferred) }
    $saved = Get-SavedInstallDir
    if ($saved) { [void]$cands.Add($saved) }
    if ($env:ADGUARD_HOME) { [void]$cands.Add($env:ADGUARD_HOME) }
    try {
        $svc = Get-CimInstance Win32_Service -Filter "Name='$ServiceName'" -ErrorAction Stop
        if ($svc -and $svc.PathName) {
            $p = $svc.PathName.Trim()
            if ($p -match '^"([^"]+)"') { $p = $Matches[1] }
            elseif ($p -match '^(.*?\.exe)(\s|$)') { $p = $Matches[1] }
            if ($p) { [void]$cands.Add((Split-Path -Parent $p)) }
        }
    } catch { }
    if ($env:ProgramFiles) { [void]$cands.Add((Join-Path $env:ProgramFiles 'AdGuardHome')) }
    if (${env:ProgramFiles(x86)}) { [void]$cands.Add((Join-Path ${env:ProgramFiles(x86)} 'AdGuardHome')) }
    if ($env:LOCALAPPDATA) { [void]$cands.Add((Join-Path $env:LOCALAPPDATA 'AdGuardHome')) }
    foreach ($c in $cands) {
        if (-not $c) { continue }
        try {
            if (Test-Path -LiteralPath ([System.IO.Path]::Combine($c, 'AdGuardHome.exe')) -PathType Leaf) {
                return (Resolve-Path -LiteralPath $c).Path
            }
        } catch { }
    }
    if ($Preferred) { return $Preferred }
    return ''
}
$InstallDir = Resolve-InstallDir $InstallDir

function Write-Step([string]$t) {
    Write-Host ''
    Write-Host ('  ' + $t) -ForegroundColor Cyan
}
function Write-Ok([string]$t)   { Write-Host ('    [OK]   ' + $t) -ForegroundColor Green }
function Write-Warn2([string]$t){ Write-Host ('    [注意] ' + $t) -ForegroundColor Yellow }
function Write-Err([string]$t)  { Write-Host ('    [失败] ' + $t) -ForegroundColor Red }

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

function Wait-SvcState([string]$want, [int]$timeoutSec) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        if ((Get-SvcState) -eq $want) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return ((Get-SvcState) -eq $want)
}

function Get-AdgVersion {
    $log = Join-Path $InstallDir 'AdGuardHome.log'
    if (-not (Test-Path $log)) { return '未知' }
    $hits = Select-String -Path $log -Pattern 'AdGuard Home, version (v[0-9\.]+)|current_version=(v[0-9\.]+)' -ErrorAction SilentlyContinue
    if (-not $hits) { return '未知' }
    $last = $hits[-1].Matches[0]
    if ($last.Groups[1].Value) { return $last.Groups[1].Value }
    return $last.Groups[2].Value
}

# 从 AdGuardHome.yaml 读取真实的 Web 面板地址与端口（默认 3000），用于更新后的验收
function Get-PanelBaseUrl {
    $url = 'http://127.0.0.1:3000'
    try {
        $cfg = Join-Path $InstallDir $YamlName
        if (-not (Test-Path -LiteralPath $cfg)) { return $url }
        $h = '127.0.0.1'; $p = 3000; $tls = $false
        $section = ''; $sub = ''
        foreach ($raw in [IO.File]::ReadAllLines($cfg)) {
            if ($null -eq $raw) { continue }
            $line = $raw.TrimEnd()
            $t = $line.Trim()
            if ($t -eq '' -or $t.StartsWith('#')) { continue }
            $indent = $line.Length - $line.TrimStart().Length
            if ($indent -eq 0) {
                if ($t -match '^([A-Za-z0-9_]+):') { $section = $Matches[1] } else { $section = '' }
                $sub = ''
                continue
            }
            if ($section -eq 'http') {
                if ($indent -eq 2) {
                    if ($t -match '^([A-Za-z0-9_]+):\s*(.*)$') {
                        $k = $Matches[1]; $v = $Matches[2].Trim(); $sub = $k
                        if ($k -eq 'address' -and $v) {
                            $v = $v.Trim('"').Trim("'")
                            $hostPart = ''; $port = 0
                            if ($v -match '^\[([^\]]+)\]:(\d+)$') { $hostPart = $Matches[1]; $port = [int]$Matches[2] }
                            elseif ($v -match '^([^:]*):(\d+)$') { $hostPart = $Matches[1]; $port = [int]$Matches[2] }
                            elseif ($v -match '^\d+$') { $port = [int]$v }
                            if ($port -gt 0) { $p = $port; if ($hostPart) { $h = $hostPart } }
                        }
                    }
                } elseif ($indent -ge 4) {
                    if ($sub -eq 'tls' -and $t -match '^enabled:\s*(true|false)' -and $Matches[1] -eq 'true') { $tls = $true }
                }
            }
        }
        if (-not $h -or $h -eq '0.0.0.0' -or $h -eq '::' -or $h -eq '*') { $h = '127.0.0.1' }
        if ($h -eq 'localhost') { $h = '127.0.0.1' }
        if ($h.Contains(':')) { $h = '[' + $h + ']' }
        $scheme = if ($tls) { 'https' } else { 'http' }
        return ('{0}://{1}:{2}' -f $scheme, $h, $p)
    } catch { return $url }
}

# 没给 -Zip 或给的路径不存在时，让用户自己挑（控制台的 Read-Host 只作兜底）
function Select-ZipInteractive {
    param([string]$StartDir)
    try {
        Add-Type -AssemblyName System.Windows.Forms -ErrorAction Stop
        $dlg = New-Object System.Windows.Forms.OpenFileDialog
        $dlg.Title            = '选择 AdGuard Home 安装包'
        $dlg.Filter           = '安装包 (*.zip)|*.zip|所有文件 (*.*)|*.*'
        $dlg.FilterIndex      = 1
        $dlg.CheckFileExists  = $true
        $dlg.Multiselect      = $false
        $dlg.RestoreDirectory = $true
        if ($StartDir -and (Test-Path -LiteralPath $StartDir)) { $dlg.InitialDirectory = $StartDir }
        $picked = ''
        if ($dlg.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) { $picked = [string]$dlg.FileName }
        $dlg.Dispose()
        return $picked
    } catch {
        return ''
    }
}

function Get-DefaultZipDir {
    $cands = New-Object System.Collections.ArrayList
    try {
        $uf = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders' -ErrorAction Stop
        $dl = [Environment]::ExpandEnvironmentVariables([string]$uf.'{374DE290-123F-4565-9164-39C4925E467B}')
        if ($dl) { [void]$cands.Add($dl) }
    } catch { }
    if ($env:USERPROFILE) {
        [void]$cands.Add((Join-Path $env:USERPROFILE 'Downloads'))
        [void]$cands.Add((Join-Path $env:USERPROFILE 'Desktop'))
    }
    [void]$cands.Add($ScriptDir)
    foreach ($d in $cands) {
        if ($d -and (Test-Path -LiteralPath $d)) { return $d }
    }
    return ''
}

Write-Host ''
Write-Host '  ============================================' -ForegroundColor DarkCyan
Write-Host '   AdGuard Home 一键更新' -ForegroundColor White
Write-Host '  ============================================' -ForegroundColor DarkCyan

# ---------- 1. 权限 ----------
Write-Step '1/8  检查管理员权限'
if (-not (Test-Admin)) {
    if ($DryRun) {
        Write-Warn2 '预演模式只读检查，不要求管理员'
    } elseif ($Elevated) {
        Write-Err '提权后仍不是管理员，已中止'; Read-Host '按回车退出'; exit 1
    } else {
        Write-Warn2 '当前不是管理员，正在请求提权…'
        $ql = '"' + $PSCommandPath + '"'
        $args2 = @(
            '-NoProfile', '-ExecutionPolicy', 'Bypass',
            '-File', $ql,
            '-Zip', ('"' + $Zip + '"'),
            '-InstallDir', ('"' + $InstallDir + '"'),
            '-ServiceName', $ServiceName,
            '-Elevated'
        )
        try {
            Start-Process -FilePath 'powershell.exe' -ArgumentList $args2 -Verb RunAs | Out-Null
            Write-Ok '已弹出提权窗口，请在那个窗口中继续'
            exit 0
        } catch {
            Write-Err ('提权失败: ' + $_.Exception.Message)
            Write-Warn2 '请右键此脚本 / 对应的 bat，选择「以管理员身份运行」'
            Read-Host '按回车退出'
            exit 1
        }
    }
} else {
    Write-Ok '已是管理员'
}

# ---------- 2. 基本检查 ----------
Write-Step '2/8  检查安装目录与压缩包'
if (-not $InstallDir) {
    Write-Err '未找到 AdGuard Home 安装目录：请先在控制台里选择安装位置，或用 -InstallDir 参数 / 环境变量 ADGUARD_HOME 指定'
    Read-Host '按回车退出'; exit 1
}
$curExe = Join-Path $InstallDir $ExeName
if (-not (Test-Path $curExe)) { Write-Err "找不到 $curExe"; Read-Host '按回车退出'; exit 1 }
Write-Ok ("当前程序: " + $curExe + "  " + (Get-Item $curExe).Length + " 字节")

if (-not $Zip -or -not (Test-Path -LiteralPath $Zip)) {
    if ($Zip) { Write-Warn2 ("指定的安装包不存在: " + $Zip) } else { Write-Warn2 '未指定安装包' }
    Write-Host '    正在打开文件选择框，请挑选 AdGuard Home 的 zip…' -ForegroundColor Yellow
    $pick = Select-ZipInteractive (Get-DefaultZipDir)
    if ($pick) {
        $Zip = $pick
    } else {
        Write-Host ''
        Write-Warn2 '没有选择文件，可以手动输入路径（直接回车退出）'
        $typed = Read-Host '    zip 路径'
        if ($typed -and (Test-Path -LiteralPath $typed)) { $Zip = $typed } else { Write-Err '未提供有效安装包，已退出'; exit 1 }
    }
}

if (-not (Test-Path -LiteralPath $Zip)) { Write-Err "找不到压缩包: $Zip"; Read-Host '按回车退出'; exit 1 }
Write-Ok ("安装包  : " + $Zip + "  " + (Get-Item $Zip).Length + " 字节")
$oldVersion = Get-AdgVersion
Write-Ok ("当前版本: " + $oldVersion)
$state0 = Get-SvcState
Write-Ok ("服务状态: " + $state0)

# ---------- 3. 解包校验 ----------
Write-Step '3/8  解包并校验新版本'
$tmp = Join-Path $env:TEMP ('adg_upd_' + (Get-Date -Format 'HHmmss'))
if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
New-Item -ItemType Directory -Path $tmp -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($Zip, $tmp)
$newExe = Get-ChildItem $tmp -Recurse -Filter $ExeName | Select-Object -First 1
if (-not $newExe) { Write-Err '压缩包里没有 AdGuardHome.exe'; Read-Host '按回车退出'; exit 1 }
if ($newExe.Length -lt 20MB) { Write-Err '新 exe 体积异常，可能下载不完整'; Read-Host '按回车退出'; exit 1 }
$fs = [IO.File]::OpenRead($newExe.FullName)
$hdr = New-Object byte[] 2
[void]$fs.Read($hdr, 0, 2)
$fs.Close()
if ([Text.Encoding]::ASCII.GetString($hdr) -ne 'MZ') { Write-Err '新 exe 不是有效程序'; Read-Host '按回车退出'; exit 1 }
$newHash = (Get-FileHash $newExe.FullName -Algorithm SHA256).Hash
$oldHash = (Get-FileHash $curExe -Algorithm SHA256).Hash
Write-Ok ("新程序  : " + $newExe.Length + " 字节")
Write-Ok ("SHA256  : " + $newHash.Substring(0, 24) + '…')
if ($newHash -eq $oldHash) {
    Write-Warn2 '新包与当前程序完全相同，无需更新'
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    Read-Host '按回车退出'
    exit 0
}

# 顺带读一下 CHANGELOG 的版本号
# 注意：CHANGELOG 顶部常有 "v1.1.0 – TBA"、"v1.0.1 - 2026-12-01 (APPROX.)" 这类占位标题，
# 必须只取"标题后紧跟真实日期、且行尾无附加说明"的那一条。
$clPath = Get-ChildItem $tmp -Recurse -Filter 'CHANGELOG.md' | Select-Object -First 1
$newVersion = '未知'
if ($clPath) {
    $m = Select-String -Path $clPath.FullName `
            -Pattern '^## \[(v[0-9]+\.[0-9]+\.[0-9]+)\] - \d{4}-\d{2}-\d{2}\s*$' |
         Select-Object -First 1
    if ($m) { $newVersion = $m.Matches[0].Groups[1].Value }
}
Write-Ok ("目标版本: " + $newVersion)

if ($DryRun) {
    Write-Step '预演模式结束'
    Write-Ok '一切检查通过，未做任何修改'
    Write-Host ('    将执行的替换: ' + $oldVersion + '  ->  ' + $newVersion) -ForegroundColor Gray
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    Read-Host '按回车退出'
    exit 0
}

# ---------- 4. 备份 ----------
Write-Step '4/8  备份当前程序与配置'
$bkRoot = Join-Path $InstallDir 'backup'
$bk = Join-Path $bkRoot ((Get-Date -Format 'yyyyMMdd-HHmmss') + '_' + $oldVersion)
New-Item -ItemType Directory -Path $bk -Force | Out-Null
Copy-Item $curExe (Join-Path $bk $ExeName) -Force
$curYaml = Join-Path $InstallDir $YamlName
if (Test-Path $curYaml) { Copy-Item $curYaml (Join-Path $bk $YamlName) -Force }
Write-Ok ("备份目录: " + $bk)
Write-Ok ((Get-ChildItem $bk | Measure-Object).Count.ToString() + ' 个文件已备份')

# ---------- 5. 停服务 ----------
Write-Step '5/8  停止服务'
$needRestart = $false
if ((Get-SvcState) -eq 'Running') {
    Write-Warn2 '停止期间本机 DNS 会中断，通常几秒钟'
    try {
        Stop-Service -Name $ServiceName -Force -ErrorAction Stop
    } catch {
        Write-Err ('停止失败: ' + $_.Exception.Message)
        Read-Host '按回车退出'
        exit 1
    }
    if (-not (Wait-SvcState 'Stopped' 30)) {
        Write-Err '服务未能在 30 秒内停止'
        Read-Host '按回车退出'
        exit 1
    }
    $needRestart = $true
    Write-Ok '服务已停止'
} else {
    Write-Ok ('服务当前为 ' + (Get-SvcState) + '，无需停止')
}

# ---------- 6. 替换 ----------
Write-Step '6/8  替换程序文件'
$ok = $false
try {
    $stage = Join-Path $InstallDir 'AdGuardHome.exe.new'
    Copy-Item $newExe.FullName $stage -Force
    for ($i = 1; $i -le 10; $i++) {
        try {
            Move-Item -Path $stage -Destination $curExe -Force -ErrorAction Stop
            $ok = $true
            break
        } catch {
            if ($i -eq 10) { throw }
            Start-Sleep -Milliseconds 800
        }
    }
} catch {
    Write-Err ('替换失败: ' + $_.Exception.Message)
}
if ($ok) {
    $installedHash = (Get-FileHash $curExe -Algorithm SHA256).Hash
    if ($installedHash -ne $newHash) {
        Write-Err '替换后哈希不一致，中止'
        $ok = $false
    } else {
        Write-Ok '文件已替换，哈希校验一致'
    }
}

if (-not $ok) {
    Write-Warn2 '正在回滚…'
    Copy-Item (Join-Path $bk $ExeName) $curExe -Force
    if ($needRestart) { Start-Service -Name $ServiceName -ErrorAction SilentlyContinue }
    Write-Err '已回滚到原版本，服务状态: ' + (Get-SvcState)
    Read-Host '按回车退出'
    exit 1
}

# ---------- 7. 启动 ----------
Write-Step '7/8  启动服务'
try {
    Start-Service -Name $ServiceName -ErrorAction Stop
} catch {
    Write-Err ('启动失败: ' + $_.Exception.Message)
}
if (-not (Wait-SvcState 'Running' 45)) {
    Write-Err '服务未能启动（新版本可能与本机配置不兼容）'
    Write-Warn2 '正在回滚…'
    Copy-Item (Join-Path $bk $ExeName) $curExe -Force
    if (Test-Path (Join-Path $bk $YamlName)) { Copy-Item (Join-Path $bk $YamlName) $curYaml -Force }
    Start-Service -Name $ServiceName -ErrorAction SilentlyContinue
    if (Wait-SvcState 'Running' 30) {
        Write-Ok '回滚成功，已回到 ' + $oldVersion
    } else {
        Write-Err '回滚后仍未能启动，请手工检查日志: ' + (Join-Path $InstallDir 'AdGuardHome.log')
    }
    Read-Host '按回车退出'
    exit 1
}
Write-Ok '服务已启动'

# ---------- 8. 验收 ----------
Write-Step '8/8  验收'
Start-Sleep -Seconds 3
$runningVersion = Get-AdgVersion
if ($runningVersion -eq $newVersion -or $runningVersion -ne $oldVersion) {
    Write-Ok ('运行版本: ' + $oldVersion + '  ->  ' + $runningVersion)
} else {
    Write-Warn2 ('日志里读到的版本仍是 ' + $runningVersion + '，请到面板确认')
}
try {
    $panelUrl = Get-PanelBaseUrl
    if ($panelUrl -like 'https://*') { [System.Net.ServicePointManager]::ServerCertificateValidationCallback = { $true } }
    $r = Invoke-WebRequest -Uri ($panelUrl + '/') -TimeoutSec 8 -UseBasicParsing -ErrorAction Stop
    Write-Ok ('Web 面板响应: HTTP ' + [int]$r.StatusCode + '  (' + $panelUrl + ')')
} catch {
    Write-Warn2 ('Web 面板暂未响应: ' + $_.Exception.Message)
}
$proc = Get-Process -Name 'AdGuardHome' -ErrorAction SilentlyContinue
if ($proc) {
    Write-Ok ('进程 PID: ' + ($proc | Select-Object -First 1).Id)
}

Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue

Write-Host ''
Write-Host '  ============================================' -ForegroundColor Green
Write-Host '   更新完成' -ForegroundColor Green
Write-Host '  ============================================' -ForegroundColor Green
Write-Host ('   备份保留在: ' + $bk) -ForegroundColor Gray
Write-Host '   如需回退，把该目录里的 exe 与 yaml 覆盖回去再重启服务即可' -ForegroundColor Gray
Write-Host ''
Read-Host '按回车退出'
