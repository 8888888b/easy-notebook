$Tools = "E:\winui3_products\easy_notebook\tools"
$Assets = "E:\winui3_products\easy_notebook\Assets"
Add-Type -AssemblyName System.Drawing

"main exists: " + (Test-Path "$Tools\fin_0.png")
"band exists: " + (Test-Path "$Tools\fin-taskbar.png")

Copy-Item -LiteralPath "$Tools\fin_0.png" -Destination "$Assets\preview-main.png" -Force -ErrorAction Continue
"main copied: " + (Test-Path "$Assets\preview-main.png")

try {
    $src = [System.Drawing.Image]::FromFile("$Tools\fin-taskbar.png")
    "band size: " + $src.Width + "x" + $src.Height
    $w = 350; $h = 58
    $dst = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($dst)
    $srcRect = New-Object System.Drawing.Rectangle(0, ($src.Height - $h), $w, $h)
    $dstRect = New-Object System.Drawing.Rectangle(0, 0, $w, $h)
    $g.DrawImage($src, $dstRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    $dst.Save("$Assets\preview-band.png", [System.Drawing.Imaging.ImageFormat]::Png)
    $dst.Dispose(); $src.Dispose()
    "band ok"
} catch {
    "band fail: " + $_.Exception.Message
}

Get-ChildItem "$Assets\preview-*.png" | ForEach-Object { $_.Name + "  " + $_.Length }
