param([string]$In, [string]$Out, [int]$X, [int]$Y, [int]$W, [int]$H, [double]$Scale = 3.0)

Add-Type -AssemblyName System.Drawing

$src = [System.Drawing.Image]::FromFile($In)
$dw = [int]($W * $Scale)
$dh = [int]($H * $Scale)
$bmp = New-Object System.Drawing.Bitmap($dw, $dh)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
$destRect = New-Object System.Drawing.Rectangle(0, 0, $dw, $dh)
$srcRect = New-Object System.Drawing.Rectangle($X, $Y, $W, $H)
$g.DrawImage($src, $destRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)

# 统计最暗的颜色（排除背景）
$minLum = 999
$minColor = ""
for ($yy = 0; $yy -lt $dh; $yy += 2) {
    for ($xx = 0; $xx -lt $dw; $xx += 2) {
        $c = $bmp.GetPixel($xx, $yy)
        $lum = ($c.R + $c.G + $c.B) / 3
        if ($lum -lt $minLum) { $minLum = $lum; $minColor = "R=$($c.R) G=$($c.G) B=$($c.B)" }
    }
}

$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose(); $src.Dispose()
"zoomed -> $Out ; darkest=$minColor (lum=$minLum)"
