$ErrorActionPreference = 'Stop'

$root  = Split-Path -Parent $PSScriptRoot
$build = $PSScriptRoot
$dist  = Join-Path $root 'dist'
if (-not (Test-Path $dist)) { New-Item -ItemType Directory -Path $dist -Force | Out-Null }

$exe   = Join-Path $dist 'AdGuardHomeConsole.exe'
$ico   = Join-Path $root 'icons\app.ico'
$csExe = Join-Path $build 'Launcher.cs'
$csIco = Join-Path $build 'IconPatch.cs'

# csc 按当前代码页解析源文件，中文必须转成 UTF-8 with BOM，否则字符串会乱码
foreach ($f in @($csExe, $csIco)) {
    $raw = Get-Content -Raw -Encoding UTF8 $f
    [IO.File]::WriteAllText($f, $raw, (New-Object Text.UTF8Encoding($true)))
}

if (Test-Path $exe) { Remove-Item $exe -Force }

Write-Output '--- 编译（WindowsApplication = GUI 子系统）---'
Add-Type -Path $csExe `
         -OutputAssembly $exe `
         -OutputType WindowsApplication `
         -ReferencedAssemblies 'System.dll', 'System.Windows.Forms.dll', 'System.Drawing.dll'

if (-not (Test-Path $exe)) { throw '编译未产出 exe' }
Write-Output ("exe 大小: " + (Get-Item $exe).Length + " 字节")

Write-Output '--- PE 子系统检查（2=GUI, 3=Console）---'
$b = [IO.File]::ReadAllBytes($exe)
$eLfanew = [BitConverter]::ToInt32($b, 0x3C)
$subsystem = [BitConverter]::ToUInt16($b, $eLfanew + 24 + 68)
Write-Output ("Subsystem = $subsystem")

Write-Output '--- 写入图标资源 ---'
if (-not (Test-Path $ico)) { throw '找不到 icons\app.ico' }
Add-Type -Path $csIco
Write-Output ([IconPatch]::Apply($exe, $ico))

# 把运行所需文件复制到 dist，形成可直接运行的绿色目录
foreach ($f in @('AdGuardHomeConsole.ps1', 'Update-AdGuardHome.ps1', 'Update-AdGuardHome.bat')) {
    Copy-Item -LiteralPath (Join-Path $root $f) -Destination (Join-Path $dist $f) -Force
}
$distIcons = Join-Path $dist 'icons'
if (-not (Test-Path $distIcons)) { New-Item -ItemType Directory -Path $distIcons -Force | Out-Null }
foreach ($f in @('logo.png', 'app.ico')) {
    Copy-Item -LiteralPath (Join-Path $root "icons\$f") -Destination (Join-Path $distIcons $f) -Force
}

Write-Output '--- 图标回读校验 ---'
Add-Type -AssemblyName System.Drawing
$ic = [System.Drawing.Icon]::ExtractAssociatedIcon($exe)
Write-Output ("回读尺寸: " + $ic.Width + "x" + $ic.Height)
$bmp = $ic.ToBitmap()
$out = Join-Path $build 'icon_check.png'
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
Write-Output ("预览已保存: $out  " + (Get-Item $out).Length + " 字节")
$bmp.Dispose(); $ic.Dispose()

Write-Output '--- 版本信息 ---'
$v = (Get-Item $exe).VersionInfo
Write-Output ("FileDescription: " + $v.FileDescription)
Write-Output ("FileVersion    : " + $v.FileVersion)
Write-Output ("ProductName    : " + $v.ProductName)
Write-Output ''
Write-Output ("输出目录: " + $dist)
