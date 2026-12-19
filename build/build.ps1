$ErrorActionPreference = 'Stop'

$root  = Split-Path -Parent $PSScriptRoot
$build = $PSScriptRoot
$dist  = Join-Path $root 'dist'
if (-not (Test-Path $dist)) { New-Item -ItemType Directory -Path $dist -Force | Out-Null }

$exe   = Join-Path $dist 'AdGuardHomeConsole.exe'
$ico   = Join-Path $root 'icons\app.ico'
$logo  = Join-Path $root 'icons\logo.png'
$manifest = Join-Path $build 'app.manifest'

if (-not (Test-Path $ico)) { throw '找不到 icons\app.ico' }
if (-not (Test-Path $logo)) { throw '找不到 icons\logo.png' }

# 找系统自带的 .NET Framework 4.x 编译器（Windows 10/11 均内置，无需安装 SDK）
$compiler = ''
$cands = @(
    (Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    (Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
)
foreach ($c in $cands) { if (Test-Path -LiteralPath $c) { $compiler = $c; break } }
if (-not $compiler) { throw '未找到 .NET Framework 4.x 编译器' }

# 源文件为 UTF-8 with BOM，避免编译器按当前代码页解析中文导致乱码
$srcFiles = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | Sort-Object Name)
if ($srcFiles.Count -eq 0) { throw 'src 目录下没有 C# 源文件' }
foreach ($f in $srcFiles) {
    $raw = [IO.File]::ReadAllText($f.FullName, [Text.Encoding]::UTF8)
    [IO.File]::WriteAllText($f.FullName, $raw, (New-Object Text.UTF8Encoding($true)))
}

if (Test-Path -LiteralPath $exe) { Remove-Item -LiteralPath $exe -Force }

$refs = @(
    'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
    'System.ServiceProcess.dll', 'System.Security.dll',
    'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll'
)

$cscArgs = New-Object System.Collections.ArrayList
[void]$cscArgs.Add('/nologo')
[void]$cscArgs.Add('/target:winexe')
[void]$cscArgs.Add('/platform:anycpu')
[void]$cscArgs.Add('/optimize+')
[void]$cscArgs.Add('/debug-')
[void]$cscArgs.Add('/out:' + $exe)
foreach ($r in $refs) { [void]$cscArgs.Add('/r:' + $r) }
[void]$cscArgs.Add('/win32icon:' + $ico)
[void]$cscArgs.Add('/win32manifest:' + $manifest)
[void]$cscArgs.Add('/resource:' + $logo + ',AdGuardHomeConsole.logo.png')
[void]$cscArgs.Add('/resource:' + $ico + ',AdGuardHomeConsole.app.ico')
foreach ($f in $srcFiles) { [void]$cscArgs.Add($f.FullName) }

Write-Output '--- 编译原生 C# WinForms 程序 ---'
& $compiler @cscArgs
if ($LASTEXITCODE -ne 0) { throw ('编译失败，退出码 ' + $LASTEXITCODE) }
if (-not (Test-Path -LiteralPath $exe)) { throw '编译未产出 exe' }
Write-Output ("exe 大小: " + (Get-Item $exe).Length + " 字节")

Write-Output '--- PE 子系统检查（2=GUI, 3=Console）---'
$b = [IO.File]::ReadAllBytes($exe)
$eLfanew = [BitConverter]::ToInt32($b, 0x3C)
$subsystem = [BitConverter]::ToUInt16($b, $eLfanew + 24 + 68)
Write-Output ("Subsystem = " + $subsystem)

# 离线更新脚本仍用 PowerShell；随绿色目录一起分发
foreach ($f in @('Update-AdGuardHome.ps1', 'Update-AdGuardHome.bat')) {
    Copy-Item -LiteralPath (Join-Path $root $f) -Destination (Join-Path $dist $f) -Force
}

Write-Output '--- 版本信息 ---'
$v = (Get-Item $exe).VersionInfo
Write-Output ("FileDescription: " + $v.FileDescription)
Write-Output ("FileVersion    : " + $v.FileVersion)
Write-Output ("ProductName    : " + $v.ProductName)
Write-Output ''
Write-Output ("输出目录: " + $dist)
