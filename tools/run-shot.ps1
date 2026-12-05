param(
    [int]$Wait = 8,
    [string]$OutPrefix = "E:\winui3_products\easy_notebook\tools\w",
    [string]$ClickRel = "",
    [string]$ClickRel2 = "",
    [switch]$Screen,
    [switch]$Region,
    [string]$Hotkey = "",
    [string]$Steps = "",
    [string]$HotkeyOut = "",
    [switch]$KeepAlive,
    [string]$App = "E:\winui3_products\easy_notebook\bin\Debug\net9.0-windows10.0.19041.0\win-x64\EasyNotebook.exe"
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
    public delegate bool EnumProc(IntPtr h, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    public static IntPtr Found = IntPtr.Zero;
    public static bool MatchPid(IntPtr h, IntPtr lp)
    {
        IntPtr pid;
        GetWindowThreadProcessId(h, out pid);
        if (pid == lp) { Found = h; return false; }
        return true;
    }
    public static IntPtr FindForPid(int pid)
    {
        Found = IntPtr.Zero;
        EnumWindows(MatchPid, (IntPtr)pid);
        return Found;
    }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out IntPtr pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    public static void DragFrom(int x, int y, int dx, int dy, int holdMs)
    {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(150);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(holdMs);
        int steps = 12;
        for (int i = 1; i <= steps; i++)
        {
            SetCursorPos(x + (dx * i / steps), y + (dy * i / steps));
            System.Threading.Thread.Sleep(30);
        }
        System.Threading.Thread.Sleep(150);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
    }

    public static void WheelAt(int x, int y, int delta)
    {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(120);
        mouse_event(0x0800, 0, 0, (uint)delta, UIntPtr.Zero);
        System.Threading.Thread.Sleep(120);
    }

    public static void HotkeyCtrlAlt(char key)
    {
        keybd_event(0x11, 0, 0, UIntPtr.Zero);
        keybd_event(0x12, 0, 0, UIntPtr.Zero);
        keybd_event((byte)char.ToUpper(key), 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(80);
        keybd_event((byte)char.ToUpper(key), 0, 2, UIntPtr.Zero);
        keybd_event(0x12, 0, 2, UIntPtr.Zero);
        keybd_event(0x11, 0, 2, UIntPtr.Zero);
    }



    public static void Bring(IntPtr h)
    {
        uint fg = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
        uint me = GetCurrentThreadId();
        AttachThreadInput(me, fg, true);
        ShowWindow(h, 5);
        SetForegroundWindow(h);
        AttachThreadInput(me, fg, false);
    }

    public static string Snap(IntPtr h, string path)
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
                PrintWindow(h, hdc, 2);
                g.ReleaseHdc(hdc);
            }
            bmp.Save(path, ImageFormat.Png);
        }
        return string.Format("{0}x{1} at {2},{3}", w, ht, r.Left, r.Top);
    }

    public static bool ClickAt(int x, int y)
    {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(120);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(60);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        return true;
    }

    public static string RectOf(IntPtr h)
    {
        RECT r;
        GetWindowRect(h, out r);
        return r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom;
    }
}
"@

[W]::SetProcessDPIAware() | Out-Null

Get-Process EasyNotebook -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
do { Start-Sleep -Milliseconds 300 } while ((Get-Process EasyNotebook -ErrorAction SilentlyContinue) -ne $null)

$p = Start-Process -FilePath $App -PassThru
Start-Sleep -Seconds $Wait

$p.Refresh(); "proc exited=" + $p.HasExited + " title=" + $p.MainWindowTitle
$hwnd = [W]::FindForPid($p.Id)
"hwnd=$hwnd"
if ($hwnd -eq 0) { Get-Content "$env:APPDATA\EasyNotebook\debug.log" -Tail 8 }
[W]::Bring($hwnd) | Out-Null
Start-Sleep -Milliseconds 400

function Snap-Region([string]$path) {
    $rp = ([W]::RectOf($hwnd)) -split ','
    $m = 26
    $wd = ([int]$rp[2] - [int]$rp[0]) + 2 * $m
    $ht = ([int]$rp[3] - [int]$rp[1]) + 2 * $m
    $bb = New-Object System.Drawing.Bitmap($wd, $ht)
    $gg = [System.Drawing.Graphics]::FromImage($bb)
    $gg.CopyFromScreen(([int]$rp[0] - $m), ([int]$rp[1] - $m), 0, 0, $bb.Size)
    $bb.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $gg.Dispose(); $bb.Dispose()
    return "region $wd x $ht at $($rp[0]),$($rp[1])"
}

# 激活窗口（点击一次即可获得前台权限，截图才会包含真实合成效果）
[W]::ClickAt(($left + 30), ($top + 14)) | Out-Null
Start-Sleep -Milliseconds 700

$r = Snap-Region "${OutPrefix}0.png"
"snap0=$r  rect=" + [W]::RectOf($hwnd)

$rectParts = ([W]::RectOf($hwnd)) -split ','
$left = [int]$rectParts[0]
$top = [int]$rectParts[1]

if ($Region) {
    $m = 26
    $bmp2 = New-Object System.Drawing.Bitmap((([int]$rectParts[2] - $left) + 2 * $m), (([int]$rectParts[3] - $top) + 2 * $m))
    $g2 = [System.Drawing.Graphics]::FromImage($bmp2)
    $g2.CopyFromScreen(($left - $m), ($top - $m), 0, 0, $bmp2.Size)
    $bmp2.Save("${OutPrefix}r.png", [System.Drawing.Imaging.ImageFormat]::Png)
    $g2.Dispose(); $bmp2.Dispose()
    "regionsaved"
}

if ($ClickRel -ne "") {
    $xy = $ClickRel -split ','
    [W]::ClickAt(($left + [int]$xy[0]), ($top + [int]$xy[1])) | Out-Null
    Start-Sleep -Milliseconds 900
    $r1 = [W]::Snap($hwnd, "${OutPrefix}1.png")
    "snap1=$r1"
}

if ($ClickRel2 -ne "") {
    $xy2 = $ClickRel2 -split ','
    [W]::ClickAt(($left + [int]$xy2[0]), ($top + [int]$xy2[1])) | Out-Null
    Start-Sleep -Milliseconds 900
    $r2 = [W]::Snap($hwnd, "${OutPrefix}2.png")
    "snap2=$r2"
}

if ($Steps -ne "") {
    $stepIndex = 1
    foreach ($step in $Steps.Split(';')) {
        $parts = $step.Split(':', 2)
        $cmd = $parts[0]
        $arg = if ($parts.Length -gt 1) { $parts[1] } else { "" }
        switch ($cmd) {
            "click" {
                $xy = $arg.Split(',')
                [W]::ClickAt(($left + [int]$xy[0]), ($top + [int]$xy[1])) | Out-Null
            }
            "clickabs" {
                $xy = $arg.Split(',')
                [W]::ClickAt([int]$xy[0], [int]$xy[1]) | Out-Null
            }
            "type" {
                [System.Windows.Forms.SendKeys]::SendWait($arg) | Out-Null
            }
            "wait" {
                Start-Sleep -Milliseconds ([int]$arg)
            }
            "drag" {
                $v = $arg.Split(',')
                [W]::DragFrom(($left + [int]$v[0]), ($top + [int]$v[1]), [int]$v[2], [int]$v[3], 800)
            }
            "hotkey" {
                [W]::HotkeyCtrlAlt([char]$arg)
            }
            "move" {
                $xy = $arg.Split(',')
                [W]::ClickAt(($left + [int]$xy[0]), ($top + [int]$xy[1])) | Out-Null
            }
            "wheel" {
                $v = $arg.Split(',')
                [W]::WheelAt(($left + [int]$v[0]), ($top + [int]$v[1]), [int]$v[2])
            }
        }
        Start-Sleep -Milliseconds 850
        $r = Snap-Region "${OutPrefix}_$stepIndex.png"
        "step$stepIndex=$cmd -> $r"
        $stepIndex++
    }
}

if ($Hotkey -ne "") {
    [W]::HotkeyCtrlAlt([char]$Hotkey)
    Start-Sleep -Milliseconds 1200
    $all = [W]::FindForPid($p.Id)
    "after hotkey hwnd=$all"
    $shot = [W]::Snap($all, $HotkeyOut)
    "hotkey snap=$shot"
}

if ($Screen) {
    Add-Type -AssemblyName System.Windows.Forms
    $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bmp = New-Object System.Drawing.Bitmap($b.Width, $b.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.X, $b.Y, 0, 0, (New-Object System.Drawing.Size($b.Width, $b.Height)))
    $bmp.Save("${OutPrefix}s.png", [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    "screensaved"
}

if ($KeepAlive) {
    Start-Sleep -Seconds 3600
}
