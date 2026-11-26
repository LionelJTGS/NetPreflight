#Requires -Version 5.1
<#
.SYNOPSIS
    生成纯几何品牌无关图标 assets/icon.png (1024x1024) 与多尺寸 assets/app.ico。
#>
param(
    [string]$AssetsDir = (Join-Path (Split-Path $PSScriptRoot -Parent) 'assets')
)

Add-Type -AssemblyName System.Drawing

if (-not (Test-Path -LiteralPath $AssetsDir)) {
    $null = New-Item -ItemType Directory -Path $AssetsDir -Force
}

function New-RoundedRectPath {
    param([float]$X, [float]$Y, [float]$W, [float]$H, [float]$R)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $R * 2.0
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $W - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $W - $d, $Y + $H - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $H - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Render-IconPngBytes {
    param([int]$Size)
    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)

        $pad = $Size * 0.04
        $boxSize = $Size - ($pad * 2.0)
        $radius = $Size * 0.22
        $bgPath = New-RoundedRectPath -X $pad -Y $pad -W $boxSize -H $boxSize -R $radius
        $bgColor = [System.Drawing.ColorTranslator]::FromHtml('#1565C0')
        $bgBrush = New-Object System.Drawing.SolidBrush($bgColor)
        $g.FillPath($bgBrush, $bgPath)
        $bgBrush.Dispose()
        $bgPath.Dispose()

        # 白色盾牌外框（无任何第三方商标元素）
        $s = [float]$Size
        $shieldPts = [System.Drawing.PointF[]]@(
            (New-Object System.Drawing.PointF(($s * 0.50), ($s * 0.17))),
            (New-Object System.Drawing.PointF(($s * 0.78), ($s * 0.27))),
            (New-Object System.Drawing.PointF(($s * 0.78), ($s * 0.49))),
            (New-Object System.Drawing.PointF(($s * 0.50), ($s * 0.83))),
            (New-Object System.Drawing.PointF(($s * 0.22), ($s * 0.49))),
            (New-Object System.Drawing.PointF(($s * 0.22), ($s * 0.27)))
        )
        $shieldPath = New-Object System.Drawing.Drawing2D.GraphicsPath
        $shieldPath.AddPolygon($shieldPts)
        $shieldPen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, [Math]::Max(2.0, $s * 0.068))
        $shieldPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        $g.DrawPath($shieldPen, $shieldPath)
        $shieldPen.Dispose()
        $shieldPath.Dispose()

        # 白色对勾
        $checkPts = [System.Drawing.PointF[]]@(
            (New-Object System.Drawing.PointF(($s * 0.36), ($s * 0.50))),
            (New-Object System.Drawing.PointF(($s * 0.46), ($s * 0.61))),
            (New-Object System.Drawing.PointF(($s * 0.66), ($s * 0.39)))
        )
        $checkPen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, [Math]::Max(2.0, $s * 0.075))
        $checkPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $checkPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $checkPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        $g.DrawLines($checkPen, $checkPts)
        $checkPen.Dispose()

        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        return ,$ms.ToArray()
    } finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

$png1024 = Render-IconPngBytes -Size 1024
$iconPngPath = Join-Path $AssetsDir 'icon.png'
[System.IO.File]::WriteAllBytes($iconPngPath, $png1024)

# 生成多尺寸 PNG 封装的 ICO 文件 (16, 32, 48, 64, 128, 256)
$sizes = @(16, 32, 48, 64, 128, 256)
$entries = foreach ($sz in $sizes) {
    [PSCustomObject]@{
        Size  = $sz
        Bytes = (Render-IconPngBytes -Size $sz)
    }
}

$icoPath = Join-Path $AssetsDir 'app.ico'
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
try {
    # ICONDIR header: reserved=0, type=1 (icon), count=6
    $bw.Write([UInt16]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]$entries.Count)

    $offset = 6 + (16 * $entries.Count)
    foreach ($e in $entries) {
        $dimByte = if ($e.Size -ge 256) { [byte]0 } else { [byte]$e.Size }
        $bw.Write($dimByte)                 # bWidth
        $bw.Write($dimByte)                 # bHeight
        $bw.Write([byte]0)                  # bColorCount
        $bw.Write([byte]0)                  # bReserved
        $bw.Write([UInt16]1)                # wPlanes
        $bw.Write([UInt16]32)               # wBitCount
        $bw.Write([UInt32]$e.Bytes.Length)  # dwBytesInRes
        $bw.Write([UInt32]$offset)          # dwImageOffset
        $offset += $e.Bytes.Length
    }

    foreach ($e in $entries) {
        [byte[]]$pngBytes = $e.Bytes
        $bw.Write($pngBytes, 0, $pngBytes.Length)
    }
} finally {
    $bw.Dispose()
    $fs.Dispose()
}

Write-Output "Generated: $iconPngPath, $icoPath"
