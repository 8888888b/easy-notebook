param(
    [int]$X = 3072, [int]$Y = 1146, [int]$W = 1000, [int]$H = 1000,
    [string]$Out = "E:\winui3_products\easy_notebook\tools\inspect.png"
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

public class M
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
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);

    public static void Snap(int x, int y, int w, int h, string path)
    {
        var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp)) { g.CopyFromScreen(x, y, 0, 0, new Size(w, h)); }
        bmp.Save(path, ImageFormat.Png);
        bmp.Dispose();
    }

    public static void ListWindows(int x, int y, int w, int h)
    {
        EnumWindows((handle, lp) =>
        {
            if (!IsWindowVisible(handle)) return true;
            RECT r;
            if (!GetWindowRect(handle, out r)) return true;
            if (r.R <= x || r.L >= x + w || r.B <= y || r.T >= y + h) return true;
            var sb = new StringBuilder(256);
            GetWindowTextW(handle, sb, 256);
            var title = sb.ToString();
            var cb = new StringBuilder(128);
            GetClassNameW(handle, cb, 128);
            uint pid; GetWindowThreadProcessId(handle, out pid);
            Console.WriteLine("hwnd={0} pid={1} ex={2} rect={3},{4},{5},{6} class={7} title={8}",
                handle, pid, GetWindowLong(handle, -20), r.L, r.T, r.R, r.B, cb.ToString(), title);
            return true;
        }, IntPtr.Zero);
    }
}
"@

[M]::SetProcessDPIAware() | Out-Null
[M]::Snap($X, $Y, $W, $H, $Out)
"captured $Out ($W x $H) at $X,$Y"
"--- windows overlapping region ---"
[M]::ListWindows($X, $Y, $W, $H)
