param(
    [int]$Wait = 15,
    [string]$App = "E:\winui3_products\easy_notebook\bin\Debug\net9.0-windows10.0.19041.0\win-x64\EasyNotebook.exe",
    [string]$Steps = "wait:300",
    [string]$Prefix = "E:\winui3_products\easy_notebook\tools\j1",
    [string]$WinPos = ""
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

public class U
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    public delegate bool EnumProc(IntPtr h, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint flags);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, System.Text.StringBuilder sb, int n);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, System.Text.StringBuilder sb, int n);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    public static IntPtr MainWindow;
    public static int MainArea;

    public static void FindLargest(uint target)
    {
        MainWindow = IntPtr.Zero; MainArea = 0;
        EnumWindows((h, lp) =>
        {
            if (!IsWindowVisible(h)) return true;
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid != target) return true;
            RECT r; if (!GetWindowRect(h, out r)) return true;
            var area = (r.R - r.L) * (r.B - r.T);
            if (area > MainArea) { MainArea = area; MainWindow = h; }
            return true;
        }, IntPtr.Zero);
    }

    public static void Bring(IntPtr h)
    {
        uint fg = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
        uint me = GetCurrentThreadId();
        AttachThreadInput(me, fg, true);
        ShowWindow(h, 5);
        SetForegroundWindow(h);
        SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x0002 | 0x0001 | 0x0010);
        AttachThreadInput(me, fg, false);
    }

    public static string Hit(int x, int y)
    {
        var p = new POINT(); p.X = x; p.Y = y;
        var hit = WindowFromPoint(p);
        var sb = new System.Text.StringBuilder(128);
        GetClassNameW(hit, sb, 128);
        var t = new System.Text.StringBuilder(256);
        GetWindowTextW(hit, t, 256);
        uint pid; GetWindowThreadProcessId(hit, out pid);
        return string.Format("hit={0} pid={1} class={2} title={3}", hit, pid, sb.ToString(), t.ToString());
    }

    public static void ClickRel(double fx, double fy)
    {
        SetWindowPos(MainWindow, new IntPtr(-1), 0, 0, 0, 0, 0x0002 | 0x0001 | 0x0010);
        SetForegroundWindow(MainWindow);
        System.Threading.Thread.Sleep(150);
        RECT r; GetWindowRect(MainWindow, out r);
        int x = r.L + (int)((r.R - r.L) * fx);
        int y = r.T + (int)((r.B - r.T) * fy);
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(120);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(60);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(150);
    }

    public static void HotkeyCtrlAlt(string key)
    {
        byte vk = (byte)char.ToUpper(key[0]);
        keybd_event(0x11, 0, 0, UIntPtr.Zero);
        keybd_event(0x12, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(90);
        keybd_event(vk, 0, 2, UIntPtr.Zero);
        keybd_event(0x12, 0, 2, UIntPtr.Zero);
        keybd_event(0x11, 0, 2, UIntPtr.Zero);
        System.Threading.Thread.Sleep(200);
    }

    public static void ClickAbs(int x, int y, bool right)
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

    public static string Rect()
    {
        RECT r; GetWindowRect(MainWindow, out r);
        return r.L + "," + r.T + "," + (r.R - r.L) + "," + (r.B - r.T);
    }

    public static int[] RectArr()
    {
        RECT r; GetWindowRect(MainWindow, out r);
        return new int[] { r.L, r.T, r.R - r.L, r.B - r.T };
    }

    /// <summary>按客户区比例点击：fx/fy 直接对应截图里的像素比例，不受窗口边框影响。</summary>
    public static void ClickClient(double fx, double fy)
    {
        SetWindowPos(MainWindow, new IntPtr(-1), 0, 0, 0, 0, 0x0002 | 0x0001 | 0x0010);
        SetForegroundWindow(MainWindow);
        System.Threading.Thread.Sleep(150);
        int[] c = ClientArr();
        int x = c[0] + (int)(c[2] * fx);
        int y = c[1] + (int)(c[3] * fy);
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(120);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(60);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(150);
    }

    /// <summary>客户区在屏幕上的矩形：不含 DWM 边框与阴影，正好是窗口可见内容。</summary>
    public static int[] ClientArr()
    {
        RECT r; GetClientRect(MainWindow, out r);
        var p = new POINT(); p.X = 0; p.Y = 0;
        ClientToScreen(MainWindow, ref p);
        return new int[] { p.X, p.Y, r.R - r.L, r.B - r.T };
    }
}
"@

[U]::SetProcessDPIAware() | Out-Null
Get-Process EasyNotebook -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
do { Start-Sleep -Milliseconds 250 } while ((Get-Process EasyNotebook -ErrorAction SilentlyContinue) -ne $null)

# 主窗口通过任务栏小条右键唤出，这里不动 settings.json

$p = Start-Process -FilePath $App -PassThru
Start-Sleep -Seconds $Wait
$p.Refresh()

# 通过任务栏小条右键唤出主窗口（不依赖首次运行逻辑）
for ($i = 0; $i -lt 3; $i++) {
    [U]::ClickAbs(150, 2115, $true)
    Start-Sleep -Milliseconds 1500
    [U]::FindLargest([uint32]$p.Id)
    if ([U]::MainArea -gt 900000) { break }
}

[U]::FindLargest([uint32]$p.Id)
"pid=$($p.Id) main=$([U]::MainWindow) rect=$([U]::Rect())"

[U]::Bring([U]::MainWindow) | Out-Null
Start-Sleep -Milliseconds 600

if ($WinPos -ne "") {
    $wp = $WinPos.Split(',')
    [U]::SetWindowPos([U]::MainWindow, (New-Object IntPtr(-1)), [int]$wp[0], [int]$wp[1], 0, 0, 0x0001 -bor 0x0010) | Out-Null
    Start-Sleep -Milliseconds 500
}

$rp = [U]::RectArr()
[U]::SetCursorPos(($rp[0] + 400), ($rp[1] + 6)) | Out-Null
Start-Sleep -Milliseconds 250

# 直接抓客户区，避免带进 DWM 边框、阴影和桌面背景
$cp = [U]::ClientArr()
$mx = $cp[0]; $my = $cp[1]; $mw = $cp[2]; $mh = $cp[3]
[U]::Snap($mx, $my, $mw, $mh, "${Prefix}_0.png") | Out-Null
"step0=start"

$index = 0
foreach ($step in ($Steps -split ';')) {
    if ([string]::IsNullOrWhiteSpace($step)) { continue }
    $parts = $step.Split(':', 2)
    $cmd = $parts[0]
    $arg = if ($parts.Length -gt 1) { $parts[1] } else { "" }
    $index++
    switch ($cmd) {
        "click" {
            $xy = $arg.Split(',')
            [U]::ClickRel([double]$xy[0], [double]$xy[1])
        }
        "cclick" {
            $xy = $arg.Split(',')
            [U]::ClickClient([double]$xy[0], [double]$xy[1])
        }
        "absclick" {
            $xy = $arg.Split(',')
            [U]::Hit([int]$xy[0], [int]$xy[1])
            [U]::ClickAbs([int]$xy[0], [int]$xy[1], $false)
        }
        "hit" {
            $xy = $arg.Split(',')
            [U]::Hit([int]$xy[0], [int]$xy[1])
        }
        "type" {
            [System.Windows.Forms.SendKeys]::SendWait($arg) | Out-Null
        }
        "hotkey" {
            [U]::HotkeyCtrlAlt($arg)
        }
        "absright" {
            $xy = $arg.Split(',')
            [U]::ClickAbs([int]$xy[0], [int]$xy[1], $true)
        }
        "move" {
            $xy = $arg.Split(',')
            [U]::SetCursorPos([int]$xy[0], [int]$xy[1]) | Out-Null
        }
        "wait" { Start-Sleep -Milliseconds ([int]$arg) }
    }
    Start-Sleep -Milliseconds 700
    # 把鼠标挪到标题栏空白处，避免自动隐藏的任务栏浮起来压住窗口
    [U]::SetCursorPos(($rp[0] + 400), ($rp[1] + 6)) | Out-Null
    Start-Sleep -Milliseconds 220
    [U]::Snap($mx, $my, $mw, $mh, "${Prefix}_$index.png") | Out-Null
    "step$index=$cmd"
}

[U]::Snap(0, 2040, 900, 120, "${Prefix}-taskbar.png") | Out-Null
[U]::Snap(3200, 1280, 640, 820, "${Prefix}-widget.png") | Out-Null
"done"
