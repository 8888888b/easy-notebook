param(
    [Parameter(Mandatory = $true)][string]$Action,
    [string]$Title = "方寸便签",
    [string]$Out = "E:\winui3_products\easy_notebook\tools\win.png",
    [int]$X = 0, [int]$Y = 0, [int]$W = 400, [int]$H = 560
)

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

$refs = @([System.Drawing.Bitmap].Assembly.Location, [System.Windows.Forms.Form].Assembly.Location)

Add-Type -ReferencedAssemblies $refs -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Drawing.Imaging;

public class W
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);

    public static IntPtr Find(string title)
    {
        IntPtr h = FindWindow(null, title);
        return h;
    }

    public static string Bring(IntPtr h)
    {
        if (h == IntPtr.Zero) return "no window";
        uint fg = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
        uint me = GetCurrentThreadId();
        AttachThreadInput(me, fg, true);
        ShowWindow(h, 5);
        SetForegroundWindow(h);
        AttachThreadInput(me, fg, false);
        return "ok";
    }

    public static string Snap(IntPtr h, string path, uint flags)
    {
        if (h == IntPtr.Zero) return "no window";
        RECT r;
        GetWindowRect(h, out r);
        int w = r.Right - r.Left;
        int ht = r.Bottom - r.Top;
        if (w <= 0 || ht <= 0) return "bad rect";
        using (Bitmap bmp = new Bitmap(w, ht, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                PrintWindow(h, hdc, flags);
                g.ReleaseHdc(hdc);
            }
            bmp.Save(path, ImageFormat.Png);
        }
        return string.Format("saved {0}x{1}", w, ht);
    }

    public static void Click(int x, int y)
    {
        SetCursorPos(x, y);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
    }
}
"@

$hwnd = [W]::Find($Title)

switch ($Action) {
    "snap" {
        $r = [W]::Snap($hwnd, $Out, 2)
        if ($r -ne "no window") { $r = [W]::Snap($hwnd, $Out, 2) }
        "snap: $r"
    }
    "snap0" { "snap0: " + [W]::Snap($hwnd, $Out, 0) }
    "bring" { "bring: " + [W]::Bring($hwnd) }
    "click" { [W]::Click($X, $Y); "clicked $X,$Y" }
    default { "unknown action" }
}
