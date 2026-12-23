$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# 游译 GameTrans 应用图标生成器（方案 E · 暗色霓虹）
# 设计：深色渐变圆角方块 + 左上紫、右下青两处光晕 + 发光渐变“译”字
# 1024 画布矢量绘制后逐尺寸缩放；16 / 24px 使用放大字号的简化主图，保证小尺寸可读。

$root = Split-Path $PSScriptRoot -Parent
$outIco = Join-Path $root 'src\GameTrans\app.ico'
$outPng = Join-Path $root 'docs\images\icon.png'

$S = 1024
$K = $S / 256.0

function U([double]$v) { return [single]($v * $K) }

function Hex-Rgb([string]$hex) {
    $hex = $hex.TrimStart('#')
    return @(
        [Convert]::ToInt32($hex.Substring(0, 2), 16),
        [Convert]::ToInt32($hex.Substring(2, 2), 16),
        [Convert]::ToInt32($hex.Substring(4, 2), 16)
    )
}

function New-Color([int]$a, [string]$hex) {
    $c = Hex-Rgb $hex
    return [System.Drawing.Color]::FromArgb($a, $c[0], $c[1], $c[2])
}

function Add-RoundRect($path, [double]$x, [double]$y, [double]$w, [double]$h, [double]$rad) {
    $x = U $x; $y = U $y; $w = U $w; $h = U $h; $d = U ($rad * 2)
    $path.AddArc([single]$x, [single]$y, [single]$d, [single]$d, 180, 90)
    $path.AddArc([single]($x + $w - $d), [single]$y, [single]$d, [single]$d, 270, 90)
    $path.AddArc([single]($x + $w - $d), [single]($y + $h - $d), [single]$d, [single]$d, 0, 90)
    $path.AddArc([single]$x, [single]($y + $h - $d), [single]$d, [single]$d, 90, 90)
    $path.CloseFigure()
}

function New-LinearBrush([string]$c0, [string]$c1, [single]$angle) {
    return [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        [System.Drawing.RectangleF]::new(0, 0, $S, $S),
        (New-Color 255 $c0), (New-Color 255 $c1), $angle)
}

function Add-RadialGlow($g, [double]$cx, [double]$cy, [double]$rad, [string]$hex, [int]$alpha) {
    $cx = U $cx; $cy = U $cy; $rad = U $rad
    $col = New-Color $alpha $hex
    $gp = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $gp.AddEllipse([single]($cx - $rad), [single]($cy - $rad), [single]($rad * 2), [single]($rad * 2))
    $pgb = [System.Drawing.Drawing2D.PathGradientBrush]::new($gp)
    $pgb.CenterPoint = [System.Drawing.PointF]::new([single]$cx, [single]$cy)
    $pgb.CenterColor = $col
    $pgb.SurroundColors = [System.Drawing.Color[]]@([System.Drawing.Color]::FromArgb(0, $col.R, $col.G, $col.B))
    $g.FillPath($pgb, $gp)
    $pgb.Dispose()
    $gp.Dispose()
}

# 画布：紫色描边圆角方块（宽 10）+ 深色渐变底 + 左上紫、右下青两处径向光晕
function New-Canvas() {
    $bmp = [System.Drawing.Bitmap]::new($S, $S, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    # 外圈紫色边框
    $borderW = 10
    $border = [System.Drawing.Drawing2D.GraphicsPath]::new()
    Add-RoundRect $border 0 0 256 256 58
    $bb = New-LinearBrush '#9484FF' '#6C5CE7' 45
    $g.FillPath($bb, $border)
    $bb.Dispose()
    $border.Dispose()

    # 内圈深色底
    $bg = [System.Drawing.Drawing2D.GraphicsPath]::new()
    Add-RoundRect $bg $borderW $borderW (256 - $borderW * 2) (256 - $borderW * 2) (58 - $borderW)
    $brush = New-LinearBrush '#2C2D4A' '#12131F' 45
    $g.FillPath($brush, $bg)
    $brush.Dispose()

    $g.SetClip($bg)
    Add-RadialGlow $g 60 50 160 '#7C6BFF' 140
    Add-RadialGlow $g 210 215 150 '#38BDF8' 107
    $g.ResetClip()
    $bg.Dispose()
    return @{ Bitmap = $bmp; Graphics = $g }
}

# 用掩码生成柔和光晕：先缩到 cells 网格再放大回去（近似高斯模糊），再用 ColorMatrix 着色叠加
function Add-MaskGlow($g, [System.Drawing.Bitmap]$mask, [string]$hex, [single]$strength, [int]$cells) {
    $attr = [System.Drawing.Imaging.ImageAttributes]::new()
    $attr.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)

    $small = [System.Drawing.Bitmap]::new($cells, $cells, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $sg = [System.Drawing.Graphics]::FromImage($small)
    $sg.Clear([System.Drawing.Color]::Black)
    $sg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $sg.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $sg.DrawImage($mask, [System.Drawing.Rectangle]::new(0, 0, $cells, $cells), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $attr)
    $sg.Dispose()

    $big = [System.Drawing.Bitmap]::new($S, $S, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $bg = [System.Drawing.Graphics]::FromImage($big)
    $bg.Clear([System.Drawing.Color]::Black)
    $bg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $bg.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $bg.DrawImage($small, [System.Drawing.Rectangle]::new(0, 0, $S, $S), 0, 0, $cells, $cells, [System.Drawing.GraphicsUnit]::Pixel, $attr)
    $bg.Dispose()
    $small.Dispose()

    $c = Hex-Rgb $hex
    $k = 0.3333 * $strength
    $cm = [System.Drawing.Imaging.ColorMatrix]::new()
    $cm.Matrix00 = 0; $cm.Matrix01 = 0; $cm.Matrix02 = 0; $cm.Matrix03 = 0; $cm.Matrix04 = $c[0] / 255.0
    $cm.Matrix10 = 0; $cm.Matrix11 = 0; $cm.Matrix12 = 0; $cm.Matrix13 = 0; $cm.Matrix14 = $c[1] / 255.0
    $cm.Matrix20 = 0; $cm.Matrix21 = 0; $cm.Matrix22 = 0; $cm.Matrix23 = 0; $cm.Matrix24 = $c[2] / 255.0
    $cm.Matrix30 = $k; $cm.Matrix31 = $k; $cm.Matrix32 = $k; $cm.Matrix33 = 0; $cm.Matrix34 = 0
    $cm.Matrix40 = 0; $cm.Matrix41 = 0; $cm.Matrix42 = 0; $cm.Matrix43 = 0; $cm.Matrix44 = 1
    $ia = [System.Drawing.Imaging.ImageAttributes]::new()
    $ia.SetColorMatrix($cm)
    $g.DrawImage($big, [System.Drawing.Rectangle]::new(0, 0, $S, $S), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose()
    $attr.Dispose()
    $big.Dispose()
}

# “译”字轮廓路径（按墨迹外框居中）
function New-TextPath([string]$text, [double]$emSize, [double]$cx, [double]$cy) {
    $family = [System.Drawing.FontFamily]::new('Microsoft YaHei')
    $p = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $sf = [System.Drawing.StringFormat]::GenericTypographic.Clone()
    $p.AddString($text, $family, [int][System.Drawing.FontStyle]::Bold, (U $emSize),
        [System.Drawing.PointF]::new(0, 0), $sf)
    $b = $p.GetBounds()
    $m = [System.Drawing.Drawing2D.Matrix]::new()
    $m.Translate([single]((U $cx) - ($b.X + $b.Width / 2)), [single]((U $cy) - ($b.Y + $b.Height / 2)))
    $p.Transform($m)
    $m.Dispose(); $sf.Dispose(); $family.Dispose()
    return $p
}

# 生成一张主图：霓虹“译”字（双层发光 + 渐变填充）
function New-Master([double]$emSize, [double]$cx, [double]$cy, [single]$glowPurple, [single]$glowCyan) {
    $c = New-Canvas
    $g = $c.Graphics
    $path = New-TextPath '译' $emSize $cx $cy

    # 发光掩码与字形同源，保证位置一致
    $mask = [System.Drawing.Bitmap]::new($S, $S, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $mg = [System.Drawing.Graphics]::FromImage($mask)
    $mg.Clear([System.Drawing.Color]::Black)
    $mg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $mg.FillPath([System.Drawing.Brushes]::White, $path)
    $mg.Dispose()
    Add-MaskGlow $g $mask '#7C6BFF' $glowPurple 32
    Add-MaskGlow $g $mask '#38BDF8' $glowCyan 64
    $mask.Dispose()

    $g.FillPath([System.Drawing.Brushes]::White, $path)
    $path.Dispose()
    $g.Dispose()
    return $c.Bitmap
}

function Resize-Master([System.Drawing.Bitmap]$master, [int]$size) {
    $bmp = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $attr = [System.Drawing.Imaging.ImageAttributes]::new()
    $attr.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)
    $dest = [System.Drawing.Rectangle]::new(0, 0, $size, $size)
    $g.DrawImage($master, $dest, 0, 0, $master.Width, $master.Height,
        [System.Drawing.GraphicsUnit]::Pixel, $attr)
    $attr.Dispose()
    $g.Dispose()
    return $bmp
}

# ICO DIB：40 字节 BITMAPINFOHEADER + 自底向上 32bpp BGRA 像素 + AND 掩码
function New-IconDib([System.Drawing.Bitmap]$bmp) {
    $size = $bmp.Width
    $rect = [System.Drawing.Rectangle]::new(0, 0, $size, $size)
    $locked = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $locked.Stride
    $pixels = New-Object byte[] ($stride * $size)
    [System.Runtime.InteropServices.Marshal]::Copy($locked.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($locked)

    $ms = [System.IO.MemoryStream]::new()
    $bw = [System.IO.BinaryWriter]::new($ms)
    $bw.Write([int]40)
    $bw.Write([int]$size)
    $bw.Write([int]($size * 2))
    $bw.Write([int16]1)
    $bw.Write([int16]32)
    $bw.Write([int]0)
    $bw.Write([int]($stride * $size))
    $bw.Write([int]0)
    $bw.Write([int]0)
    $bw.Write([int]0)
    $bw.Write([int]0)

    for ($y = $size - 1; $y -ge 0; $y--) {
        $bw.Write($pixels, $y * $stride, $stride)
    }

    $maskRow = [int]([Math]::Ceiling($size / 32.0) * 4)
    $bw.Write((New-Object byte[] ($maskRow * $size)))

    $bw.Flush()
    $arr = $ms.ToArray()
    $bw.Dispose()
    $ms.Dispose()
    return , $arr
}

# 完整主图：字形 128，居中
$full = New-Master 128 128 130 0.85 0.55
# 小尺寸主图（16 / 24px）：字形放大到 178，光晕减弱避免糊成一团
$small = New-Master 178 128 132 0.55 0.35

# 预览图（docs/images/icon.png）
$png = Resize-Master $full 256
$png.Save($outPng, [System.Drawing.Imaging.ImageFormat]::Png)
$png.Dispose()

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$entries = @()
foreach ($s in $sizes) {
    $master = if ($s -le 24) { $small } else { $full }
    $bmp = Resize-Master $master $s
    $data = New-IconDib $bmp
    $entries += , @{ Size = $s; Data = $data }
    $bmp.Dispose()
}

$fs = [System.IO.File]::Create($outIco)
$bw = [System.IO.BinaryWriter]::new($fs)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$entries.Count)

$offset = 6 + 16 * $entries.Count
foreach ($e in $entries) {
    $dim = 0
    if ($e.Size -lt 256) { $dim = $e.Size }
    $bw.Write([Byte]$dim)
    $bw.Write([Byte]$dim)
    $bw.Write([Byte]0)
    $bw.Write([Byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$e.Data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $e.Data.Length
}
foreach ($e in $entries) { $bw.Write($e.Data) }
$bw.Flush()
$bw.Dispose()
$fs.Dispose()

$full.Dispose()
$small.Dispose()

$icon = [System.Drawing.Icon]::new($outIco)
Write-Host ("app.ico: {0} 字节 / {1} 个尺寸 / 默认 {2}x{3}" -f `
    (Get-Item $outIco).Length, $sizes.Count, $icon.Width, $icon.Height) -ForegroundColor Green
Write-Host ("icon.png: {0} 字节" -f (Get-Item $outPng).Length) -ForegroundColor Green
$icon.Dispose()
