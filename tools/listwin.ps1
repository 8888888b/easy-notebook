Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

$refs = @([System.Drawing.Bitmap].Assembly.Location, [System.Windows.Forms.Form].Assembly.Location)

Add-Type -ReferencedAssemblies $refs -TypeDefinition @"
using System;
using System.Text;
using System.Runtime.InteropServices;

public class L
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    public delegate bool EnumProc(IntPtr h, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);

    public static void ListAll(uint target)
    {
        EnumWindows((h, lp) =>
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid != target) return true;
            RECT r; GetWindowRect(h, out r);
            var sb = new StringBuilder(256); GetWindowTextW(h, sb, 256);
            var cb = new StringBuilder(128); GetClassNameW(h, cb, 128);
            Console.WriteLine("hwnd={0} vis={1} ex=0x{2:X} rect={3},{4},{5},{6} class={7} title={8}",
                h, IsWindowVisible(h), GetWindowLong(h, -20), r.L, r.T, r.B - 0, r.B, cb.ToString(), sb.ToString());
            return true;
        }, IntPtr.Zero);
    }
}
"@

$proc = Get-Process EasyNotebook -ErrorAction SilentlyContinue
if (-not $proc) { "no process"; exit }
"pid=$($proc.Id)"
[L]::ListAll([uint32]$proc.Id)
