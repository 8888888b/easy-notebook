Add-Type -AssemblyName System.Drawing

$outDir = "E:\winui3_products\easy_notebook\Assets"
if (!(Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$pngs = @{}

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [float]($s * 0.045)
    $side = [float]($s - 2 * $pad)
    $path = New-RoundedPath $pad $pad $side $side ([float]($s * 0.27))

    $c1 = [System.Drawing.Color]::FromArgb(255, 92, 110, 240)
    $c2 = [System.Drawing.Color]::FromArgb(255, 141, 92, 246)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(0, 0)),
        (New-Object System.Drawing.PointF($s, $s)), $c1, $c2)
    $g.FillPath($brush, $path)

    # top inner highlight
    if ($s -ge 24) {
        $hp = New-RoundedPath $pad $pad $side $side ([float]($s * 0.27))
        $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(38, 255, 255, 255), [float]([Math]::Max(1, $s * 0.02)))
        $g.DrawPath($pen, $hp)
        $pen.Dispose()
        $hp.Dispose()
    }

    # note lines
    $white = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
    $w1 = [float]($s * 0.44); $w2 = [float]($s * 0.34); $w3 = [float]($s * 0.24)
    $lh = [float]([Math]::Max(1.4, $s * 0.072))
    $cx = [float]($s / 2)
    $ys = @(($s * 0.33), ($s * 0.50), ($s * 0.67))
    $ws = @($w1, $w2, $w3)
    $wb = New-Object System.Drawing.SolidBrush($white)
    for ($i = 0; $i -lt 3; $i++) {
        $lw = $ws[$i]
        $x = $cx - $w1 / 2
        $p2 = New-RoundedPath $x ($ys[$i] - $lh / 2) $lw $lh ([float]($lh / 2))
        $g.FillPath($wb, $p2)
        $p2.Dispose()
    }
    $wb.Dispose()

    if ($s -ge 32) {
        # detached accent dot as a "saved" marker, clear of the text lines
        $db = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 206, 122))
        $ds = [float]($s * 0.10)
        $g.FillEllipse($db, [float]($s * 0.635), [float]($s * 0.645), $ds, $ds)
        $db.Dispose()
    }

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs[$s] = $ms.ToArray()
    $ms.Dispose()
    $g.Dispose()
    $bmp.Dispose()
    $brush.Dispose()
    $path.Dispose()
}

# pack PNG-compressed ICO
$fs = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($s in $sizes) {
    $dim = if ($s -ge 256) { 0 } else { $s }
    $data = $pngs[$s]
    $bw.Write([Byte]$dim); $bw.Write([Byte]$dim)
    $bw.Write([Byte]0); $bw.Write([Byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($s in $sizes) { $bw.Write($pngs[$s]) }
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $outDir "app.ico"), $fs.ToArray())
$bw.Dispose(); $fs.Dispose()

# preview png (256)
[System.IO.File]::WriteAllBytes((Join-Path $outDir "preview-256.png"), $pngs[256])
[System.IO.File]::WriteAllBytes((Join-Path $outDir "preview-32.png"), $pngs[32])
Write-Output "icon ok: $((Get-Item (Join-Path $outDir 'app.ico')).Length) bytes"
