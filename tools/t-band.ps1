param(
    [int]$Wait = 15,
    [string]$App = "E:\winui3_products\easy_notebook\bin\Debug\net9.0-windows10.0.19041.0\win-x64\EasyNotebook.exe"
)

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
$refs = @([System.Drawing.Bitmap].Assembly.Location, [System.Windows.Forms.Form].Assembly.Location)

Add-Type -ReferencedAssemblies $refs -TypeDefinition @"
using System;
using System.Text;
using System.Drawing;
using System.Runtime.InteropServices;

public class B
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    public delegate bool EnumProc(IntPtr h, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern IntPtr ChildWindowFromPointEx(IntPtr parent, POINT p, uint flags);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    public static void Click(int x, int y, bool right)
    {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(200);
        var p = new POINT(); p.X = x; p.Y = y;
        var hit = WindowFromPoint(p);
        var sb = new StringBuilder(128); GetClassNameW(hit, sb, 128);
        Console.WriteLine("  hit window at ({0},{1}) = {2} class={3}", x, y, hit, sb.ToString());
        if (right)
        {
            mouse_event(0x0008, 0, 0, 0, UIntPtr.Zero);
            System.Threading.Thread.Sleep(80);
            mouse_event(0x0010, 0, 0, 0, UIntPtr.Zero);
        }
        else
        {
            mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
            System.Threading.Thread.Sleep(80);
            mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        }
        System.Threading.Thread.Sleep(200);
    }

    public static void DumpChildren(uint target, string label)
    {
        var tray = FindWindow("Shell_TrayWnd", null);
        Console.WriteLine("--- {0} : tray children ---", label);
        EnumChildWindows(tray, (h, lp) =>
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid != target) return true;
            RECT r; GetWindowRect(h, out r);
            var sb = new StringBuilder(128); GetClassNameW(h, sb, 128);
            Console.WriteLine("  band hwnd={0} vis={1} rect={2},{3},{4},{5} class={6}",
                h, IsWindowVisible(h), r.L, r.T, r.R, r.B, sb.ToString());
            return true;
        }, IntPtr.Zero);
    }

    public static void DumpTop(uint target, string label)
    {
        Console.WriteLine("--- {0} : top-level ---", label);
        EnumWindows((h, lp) =>
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid != target) return true;
            RECT r; GetWindowRect(h, out r);
            Console.WriteLine("  top hwnd={0} vis={1} rect={2},{3},{4},{5}", h, IsWindowVisible(h), r.L, r.T, r.R, r.B);
            return true;
        }, IntPtr.Zero);
    }
}
"@

[B]::SetProcessDPIAware() | Out-Null
Get-Process EasyNotebook -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
do { Start-Sleep -Milliseconds 250 } while ((Get-Process EasyNotebook -ErrorAction SilentlyContinue) -ne $null)

$p = Start-Process -FilePath $App -PassThru
Start-Sleep -Seconds $Wait
$p.Refresh()
"pid=$($p.Id) exited=$($p.HasExited)"

[B]::DumpChildren([uint32]$p.Id, "after start")
[B]::DumpTop([uint32]$p.Id, "after start")

"click band left"
[B]::Click(150, 2115, $false)
Start-Sleep -Milliseconds 900
[B]::DumpTop([uint32]$p.Id, "after left click")

"click band right"
[B]::Click(150, 2115, $true)
Start-Sleep -Milliseconds 1500
[B]::DumpTop([uint32]$p.Id, "after right click")
