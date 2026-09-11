# Generates the GhostDPI icon: blurple circle with a white ghost, multi-size .ico
# Usage: powershell -File gen-icon.ps1 [-OutPath ..\assets\ghostdpi.ico]
param([string]$OutPath = "$PSScriptRoot\..\assets\ghostdpi.ico")

Add-Type -AssemblyName System.Drawing

function New-GhostBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias

    $blurple = [System.Drawing.Color]::FromArgb(88, 101, 242)
    $bgBrush = New-Object System.Drawing.SolidBrush($blurple)
    $g.FillEllipse($bgBrush, 0, 0, $size - 1, $size - 1)

    # ghost body: dome + straight sides + wavy hem
    $s = [float]$size
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0.24 * $s, 0.18 * $s, 0.52 * $s, 0.52 * $s, 180, 180)
    $path.AddLine(0.76 * $s, 0.44 * $s, 0.76 * $s, 0.78 * $s)
    $wave = @(
        (New-Object System.Drawing.PointF((0.76 * $s), (0.78 * $s))),
        (New-Object System.Drawing.PointF((0.673 * $s), (0.70 * $s))),
        (New-Object System.Drawing.PointF((0.587 * $s), (0.78 * $s))),
        (New-Object System.Drawing.PointF((0.50 * $s), (0.70 * $s))),
        (New-Object System.Drawing.PointF((0.413 * $s), (0.78 * $s))),
        (New-Object System.Drawing.PointF((0.327 * $s), (0.70 * $s))),
        (New-Object System.Drawing.PointF((0.24 * $s), (0.78 * $s)))
    )
    $path.AddLines($wave)
    $path.CloseFigure()
    $g.FillPath([System.Drawing.Brushes]::White, $path)

    # eyes
    if ($size -ge 24) {
        $eyeBrush = New-Object System.Drawing.SolidBrush($blurple)
        $er = 0.055 * $s
        $g.FillEllipse($eyeBrush, (0.38 * $s - $er), (0.44 * $s - $er), (2 * $er), (2 * $er))
        $g.FillEllipse($eyeBrush, (0.62 * $s - $er), (0.44 * $s - $er), (2 * $er), (2 * $er))
    }

    $g.Dispose()
    return $bmp
}

$sizes = @(16, 32, 48, 64, 128, 256)
$pngBlobs = @()
foreach ($size in $sizes) {
    $bmp = New-GhostBitmap $size
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngBlobs += ,@($size, $ms.ToArray())
    $bmp.Dispose()
}

$outDir = Split-Path -Parent $OutPath
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Force $outDir | Out-Null }

# ICO container: each size embedded as PNG (supported on Vista+)
$fs = [System.IO.File]::Create($OutPath)
$bw = New-Object System.IO.BinaryWriter($fs)

$count = $pngBlobs.Count
$bw.Write([UInt16]0)      # reserved
$bw.Write([UInt16]1)      # type: icon
$bw.Write([UInt16]$count)

$offset = 6 + (16 * $count)
foreach ($blob in $pngBlobs) {
    $size = $blob[0]
    $bytes = $blob[1]
    $dim = if ($size -ge 256) { 0 } else { $size }
    $bw.Write([Byte]$dim)          # width
    $bw.Write([Byte]$dim)          # height
    $bw.Write([Byte]0)             # palette
    $bw.Write([Byte]0)             # reserved
    $bw.Write([UInt16]1)           # planes
    $bw.Write([UInt16]32)          # bpp
    $bw.Write([UInt32]$bytes.Length)
    $bw.Write([UInt32]$offset)
    $offset += $bytes.Length
}
foreach ($blob in $pngBlobs) {
    $bw.Write($blob[1])
}

$bw.Close()
$fs.Close()
Write-Output "Icon written: $OutPath ($count sizes)"
