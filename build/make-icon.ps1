# 生成项目自绘图标：绿色圆角底 + 白色盾牌 + 电源符号
# 输出 icons\logo.png (256x256) 与 icons\app.ico (16/20/24/32/48/64/128)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$iconDir = Join-Path $root 'icons'
if (-not (Test-Path $iconDir)) { New-Item -ItemType Directory -Path $iconDir -Force | Out-Null }

Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

$size = 256
$bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.Clear([System.Drawing.Color]::Transparent)
$g.SmoothingMode     = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.PixelOffsetMode   = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
$g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality

# 1) 绿色圆角底板（渐变）
$bgPath = New-RoundedRectPath 14 14 228 228 56
$bgRect = New-Object System.Drawing.RectangleF(14, 14, 228, 228)
$bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    $bgRect,
    [System.Drawing.Color]::FromArgb(255, 52, 199, 123),
    [System.Drawing.Color]::FromArgb(255, 14, 128, 72),
    60.0)
$g.FillPath($bgBrush, $bgPath)
$bgBrush.Dispose(); $bgPath.Dispose()

# 2) 白色盾牌
$shield = New-Object System.Drawing.Drawing2D.GraphicsPath
$shield.StartFigure()
$shield.AddBezier(76, 68, 98, 58, 158, 58, 180, 68)
$shield.AddLine(180, 68, 180, 122)
$shield.AddBezier(180, 122, 180, 164, 152, 190, 128, 206)
$shield.AddBezier(128, 206, 104, 190, 76, 164, 76, 122)
$shield.AddLine(76, 122, 76, 68)
$shield.CloseFigure()
$white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 255, 255))
$g.FillPath($white, $shield)
$white.Dispose(); $shield.Dispose()

# 3) 盾牌内的电源符号（与底板同系的深绿）
$pGreen = [System.Drawing.Color]::FromArgb(255, 12, 110, 62)
$penArc = New-Object System.Drawing.Pen($pGreen, 13)
$penArc.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$penArc.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round
$arcRect = New-Object System.Drawing.RectangleF(98, 100, 60, 60)
$g.DrawArc($penArc, $arcRect, -52, 284)
$g.DrawLine($penArc, 128, 82, 128, 130)
$penArc.Dispose()

$g.Dispose()

$png = Join-Path $iconDir 'logo.png'
$bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)

# ---------- 多尺寸 ICO ----------
function Get-HighQualityBitmap($srcImage, [int]$w, [int]$h) {
    $b = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $gg = [System.Drawing.Graphics]::FromImage($b)
    $gg.CompositingMode    = [System.Drawing.Drawing2D.CompositingMode]::SourceOver
    $gg.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $gg.InterpolationMode  = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $gg.PixelOffsetMode    = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $gg.SmoothingMode      = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $gg.Clear([System.Drawing.Color]::Transparent)
    $gg.DrawImage($srcImage, (New-Object System.Drawing.Rectangle(0, 0, $w, $h)))
    $gg.Dispose()
    return $b
}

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

function Get-DibForIcon($b) {
    $w = $b.Width; $h = $b.Height
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    $bw.Write([int]40); $bw.Write([int]$w); $bw.Write([int]($h * 2))
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
    for ($y = $h - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $w; $x++) {
            $c = $b.GetPixel($x, $y)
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

$sizes = @(16, 20, 24, 32, 48, 64, 128)
$entries = @()
foreach ($s in $sizes) {
    $sb = Get-DownscaledBitmap $bmp $s
    $data = Get-DibForIcon $sb
    $sb.Dispose()
    $entries += ,@{ Size = $s; Data = $data }
}
$bmp.Dispose()

$ms2 = New-Object System.IO.MemoryStream
$bw2 = New-Object System.IO.BinaryWriter($ms2)
$bw2.Write([uint16]0); $bw2.Write([uint16]1); $bw2.Write([uint16]$entries.Count)
$offset = 6 + 16 * $entries.Count
foreach ($e in $entries) {
    $bw2.Write([byte]($e.Size % 256)); $bw2.Write([byte]($e.Size % 256))
    $bw2.Write([byte]0); $bw2.Write([byte]0)
    $bw2.Write([uint16]1); $bw2.Write([uint16]32)
    $bw2.Write([uint32]$e.Data.Length); $bw2.Write([uint32]$offset)
    $offset += $e.Data.Length
}
foreach ($e in $entries) { $bw2.Write($e.Data) }
$bw2.Flush()
$ico = Join-Path $iconDir 'app.ico'
[System.IO.File]::WriteAllBytes($ico, $ms2.ToArray())
$bw2.Dispose(); $ms2.Dispose()

Write-Output ("已生成: " + $png + "  " + (Get-Item $png).Length + " 字节")
Write-Output ("已生成: " + $ico + "  " + (Get-Item $ico).Length + " 字节")
