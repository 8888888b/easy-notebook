param(
    [string]$From = "E9A0",
    [string]$To = "E9D0",
    [string]$Out = "E:\winui3_products\easy_notebook\tools\glyphs.png",
    [string]$FontName = "Segoe Fluent Icons"
)

Add-Type -AssemblyName System.Drawing

$start = [Convert]::ToInt32($From, 16)
$end = [Convert]::ToInt32($To, 16)
$count = $end - $start + 1
$cols = 12
$cellW = 78
$cellH = 62
$rows = [math]::Ceiling($count / $cols)

$w = $cols * $cellW
$h = $rows * $cellH
$bmp = New-Object System.Drawing.Bitmap($w, $h)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.Clear([System.Drawing.Color]::White)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit

$glyphFont = New-Object System.Drawing.Font($FontName, 22)
$labelFont = New-Object System.Drawing.Font("Consolas", 8)
$glyphBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(28, 28, 32))
$labelBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(130, 130, 140))
$linePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(235, 235, 240))

for ($i = 0; $i -lt $count; $i++) {
    $code = $start + $i
    $col = $i % $cols
    $row = [math]::Floor($i / $cols)
    $x = $col * $cellW
    $y = $row * $cellH
    $g.DrawRectangle($linePen, $x, $y, $cellW, $cellH)
    $ch = [char]$code
    $g.DrawString([string]$ch, $glyphFont, $glyphBrush, [float]($x + 24), [float]($y + 8))
    $label = "{0:X4}" -f $code
    $g.DrawString($label, $labelFont, $labelBrush, [float]($x + 6), [float]($y + 44))
}

$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
"rendered $count glyphs -> $Out"
