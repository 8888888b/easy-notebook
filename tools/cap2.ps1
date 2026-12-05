param(
    [int]$Wait = 12,
    [string]$App = "E:\winui3_products\easy_notebook\bin\Debug\net9.0-windows10.0.19041.0\win-x64\EasyNotebook.exe"
)

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
$refs = @([System.Drawing.Bitmap].Assembly.Location, [System.Windows.Forms.Form].Assembly.Location)

Add-Type -ReferencedAssemblies $refs -TypeDefinition @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
public class S
{
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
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
        catch (Exception ex) { return "fail:" + ex.GetType().Name + ":" + ex.Message; }
    }
}
"@

[S]::SetProcessDPIAware() | Out-Null
Get-Process EasyNotebook -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
do { Start-Sleep -Milliseconds 250 } while ((Get-Process EasyNotebook -ErrorAction SilentlyContinue) -ne $null)
$p = Start-Process -FilePath $App -PassThru
Start-Sleep -Seconds $Wait
$p.Refresh()
"pid=$($p.Id) exited=$($p.HasExited)"

$dir = "E:\winui3_products\easy_notebook\tools"
"main:    " + [S]::Snap(1100, 300, 1640, 1160, "$dir\n1-main.png")
"taskbar: " + [S]::Snap(0, 2040, 900, 120, "$dir\n1-taskbar.png")
"widget:  " + [S]::Snap(3200, 1280, 640, 820, "$dir\n1-widget.png")
Get-ChildItem "$dir\n1-*.png" | Select-Object Name, Length | Format-Table -AutoSize
