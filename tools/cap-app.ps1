param(
    [int]$Wait = 14,
    [string]$App = "E:\winui3_products\easy_notebook\bin\Debug\net9.0-windows10.0.19041.0\win-x64\EasyNotebook.exe",
    [string]$Prefix = "E:\winui3_products\easy_notebook\tools\app"
)

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

$refs = @([System.Drawing.Bitmap].Assembly.Location, [System.Windows.Forms.Form].Assembly.Location)

Add-Type -ReferencedAssemblies $refs -TypeDefinition @"
using System;
using System.Text;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Drawing.Imaging;

public class C
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    public delegate bool EnumProc(IntPtr h, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);

    public static void Snap(int x, int y, int w, int h, string path)
    {
        var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp)) { g.CopyFromScreen(x, y, 0, 0, new Size(w, h)); }
        bmp.Save(path, ImageFormat.Png);
        bmp.Dispose();
    }

    public static void List(uint target)
    {
        EnumWindows((h, lp) =>
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid != target) return true;
            RECT r; GetWindowRect(h, out r);
            var sb = new StringBuilder(256); GetWindowTextW(h, sb, 256);
            var cb = new StringBuilder(128); GetClassNameW(h, cb, 128);
            Console.WriteLine("hwnd={0} vis={1} parent={2} rect={3},{4},{5},{6} class={7} title={8}",
                h, IsWindowVisible(h), GetParent(h), r.L, r.T, r.R, r.B, cb.ToString(), sb.ToString());
            return true;
        }, IntPtr.Zero);
    }
}
"@

[C]::SetProcessDPIAware() | Out-Null

Get-Process EasyNotebook -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
do { Start-Sleep -Milliseconds 250 } while ((Get-Process EasyNotebook -ErrorAction SilentlyContinue) -ne $null)

$p = Start-Process -FilePath $App -PassThru
Start-Sleep -Seconds $Wait
$p.Refresh()
"pid=$($p.Id) exited=$($p.HasExited)"
"--- windows ---"
[C]::List([uint32]$p.Id)

# 主窗口区域（居中偏上）
try { [C]::Snap(1100, 300, 1640, 1160, "${Prefix}-main.png") } catch { "main snap failed: $_" }
# 任务栏左段
try { [C]::Snap(0, 2040, 900, 120, "${Prefix}-taskbar.png") } catch { "taskbar snap failed: $_" }
# 桌面卡片区域（右下）
try { [C]::Snap(3200, 1280, 640, 820, "${Prefix}-widget.png") } catch { "widget snap failed: $_" }
Get-ChildItem "${Prefix}-*.png" | Select-Object Name, Length | Format-Table -AutoSize
"captured"
