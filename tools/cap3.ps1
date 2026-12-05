param(
    [int]$Wait = 15,
    [string]$App = "E:\winui3_products\easy_notebook\bin\Debug\net9.0-windows10.0.19041.0\win-x64\EasyNotebook.exe",
    [string]$Steps = "",
    [string]$Prefix = "E:\winui3_products\easy_notebook\tools\i1"
)

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
$refs = @([System.Drawing.Bitmap].Assembly.Location, [System.Windows.Forms.Form].Assembly.Location)

Add-Type -ReferencedAssemblies $refs -TypeDefinition @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
public class U
{
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint data, UIntPtr extra);

    public static void Click(int x, int y, bool right)
    {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(120);
        if (right)
        {
            mouse_event(0x0008, 0, 0, 0, UIntPtr.Zero);
            System.Threading.Thread.Sleep(60);
            mouse_event(0x0010, 0, 0, 0, UIntPtr.Zero);
        }
        else
        {
            mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
            System.Threading.Thread.Sleep(60);
            mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        }
        System.Threading.Thread.Sleep(150);
    }

    public static string Snap(int x, int y, int w, int h, string path)
    {
        try
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp)) { g.CopyFromScreen(x, y, 0, 0, new Size(w, h)); }
            bmp.Save(path, ImageFormat.Png);
            bmp.Dispose();
            return "ok";
        }
        catch (Exception ex) { return "fail:" + ex.Message; }
    }
}
"@

[U]::SetProcessDPIAware() | Out-Null
Get-Process EasyNotebook -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
do { Start-Sleep -Milliseconds 250 } while ((Get-Process EasyNotebook -ErrorAction SilentlyContinue) -ne $null)

$p = Start-Process -FilePath $App -PassThru
Start-Sleep -Seconds $Wait
$p.Refresh()
"pid=$($p.Id) exited=$($p.HasExited)"

$index = 0
[U]::Snap(1100, 300, 1640, 1160, "${Prefix}_0.png") | Out-Null
"step0=start"

foreach ($step in ($Steps -split ';')) {
    if ([string]::IsNullOrWhiteSpace($step)) { continue }
    $parts = $step.Split(':', 2)
    $cmd = $parts[0]
    $arg = if ($parts.Length -gt 1) { $parts[1] } else { "" }
    $index++
    switch ($cmd) {
        "click" {
            $xy = $arg.Split(',')
            [U]::Click([int]$xy[0], [int]$xy[1], $false)
        }
        "rightclick" {
            $xy = $arg.Split(',')
            [U]::Click([int]$xy[0], [int]$xy[1], $true)
        }
        "wait" { Start-Sleep -Milliseconds ([int]$arg) }
    }
    Start-Sleep -Milliseconds 700
    [U]::Snap(1100, 300, 1640, 1160, "${Prefix}_$index.png") | Out-Null
    "step$index=$cmd -> main"
}

[U]::Snap(0, 2040, 900, 120, "${Prefix}-taskbar.png") | Out-Null
[U]::Snap(3200, 1280, 640, 820, "${Prefix}-widget.png") | Out-Null
[U]::Snap(0, 0, 3840, 2160, "${Prefix}-full.png") | Out-Null
"done"
