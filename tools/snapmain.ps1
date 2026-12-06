param(
    [string]$Prefix = "E:\winui3_products\easy_notebook\tools\snap",
    [string]$Steps = "wait:300"
)

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
$refs = @([System.Drawing.Bitmap].Assembly.Location, [System.Windows.Forms.Form].Assembly.Location)

Add-Type -ReferencedAssemblies $refs -TypeDefinition @"
using System;
using System.Text;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public class V
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    public delegate bool EnumProc(IntPtr h, IntPtr lp);

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

    public static IntPtr Main = IntPtr.Zero;
    public static long Area = 0;

    public static void FindLargest(uint target)
    {
        Main = IntPtr.Zero; Area = 0;
        EnumWindows((h, lp) =>
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid != target || !IsWindowVisible(h)) return true;
            RECT r; GetWindowRect(h, out r);
            long a = (long)(r.R - r.L) * (r.B - r.T);
            if (a > Area) { Area = a; Main = h; }
            return true;
        }, IntPtr.Zero);
    }

    public static void Bring(IntPtr h)
    {
        uint fg = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
        uint me = GetCurrentThreadId();
        AttachThreadInput(me, fg, true);
        SetForegroundWindow(h);
        AttachThreadInput(me, fg, false);
    }

    public static int[] Client()
    {
        RECT r; GetClientRect(Main, out r);
        POINT p = new POINT(); ClientToScreen(Main, ref p);
        return new int[] { p.X, p.Y, r.R - r.L, r.B - r.T };
    }

    public static void Snap(int x, int y, int w, int h, string path)
    {
        using (Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(b))
            {
                g.CopyFromScreen(x, y, 0, 0, new Size(w, h));
            }
            b.Save(path, ImageFormat.Png);
        }
    }

    public static void ClickClient(double fx, double fy)
    {
        int[] c = Client();
        SetCursorPos(c[0] + (int)(c[2] * fx), c[1] + (int)(c[3] * fy));
        System.Threading.Thread.Sleep(120);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(60);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(150);
    }
}
"@

[V]::SetProcessDPIAware() | Out-Null

$proc = Get-Process EasyNotebook -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $proc) { "no process"; exit 1 }
[V]::FindLargest([uint32]$proc.Id)
if ([V]::Main -eq [IntPtr]::Zero) { "no window"; exit 1 }
[V]::Bring([V]::Main) | Out-Null
Start-Sleep -Milliseconds 600

$c = [V]::Client()
"client=$($c[0]),$($c[1]) $($c[2])x$($c[3])"

[V]::Snap($c[0], $c[1], $c[2], $c[3], "${Prefix}_0.png") | Out-Null
"step0=start"

$i = 0
foreach ($step in ($Steps -split ';')) {
    if ([string]::IsNullOrWhiteSpace($step)) { continue }
    $parts = $step.Split(':', 2)
    $cmd = $parts[0]
    $arg = if ($parts.Length -gt 1) { $parts[1] } else { "" }
    $i++
    switch ($cmd) {
        "cclick" {
            $xy = $arg.Split(',')
            [V]::ClickClient([double]$xy[0], [double]$xy[1])
        }
        "wait" { Start-Sleep -Milliseconds ([int]$arg) }
    }
    Start-Sleep -Milliseconds 650
    [V]::Snap($c[0], $c[1], $c[2], $c[3], "${Prefix}_$i.png") | Out-Null
    "step$i=$cmd"
}
"done"
