using System;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace EasyNotebook.Native;

public static class WindowHelper
{
    public static IntPtr Handle(Window window) => WinRT.Interop.WindowNative.GetWindowHandle(window);

    public static AppWindow GetAppWindow(Window window)
    {
        var hwnd = Handle(window);
        return AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
    }

    /// <summary>去掉系统边框与标题栏，按小组件的方式呈现。</summary>
    public static void ConfigureBorderless(Window window, bool alwaysOnTop, bool hideFromTaskbar = true)
    {
        var appWindow = GetAppWindow(window);
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = alwaysOnTop;
        }

        appWindow.IsShownInSwitchers = !hideFromTaskbar;

        if (hideFromTaskbar)
        {
            var toolHwnd = Handle(window);
            var ex = NativeMethods.GetWindowLong(toolHwnd, NativeMethods.GWL_EXSTYLE);
            NativeMethods.SetWindowLong(toolHwnd, NativeMethods.GWL_EXSTYLE, ex | NativeMethods.WS_EX_TOOLWINDOW);
        }

        // 保留 thick frame 以让 DWM 绘制窗口阴影；通过 WM_NCHITTEST 阻止边缘拖拽缩放
        var hwnd = Handle(window);
        var style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_STYLE);
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_STYLE, style | NativeMethods.WS_THICKFRAME);
        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER |
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);

        ApplyRoundCorners(window, true);
    }

    public static void ApplyRoundCorners(Window window, bool round)
    {
        var hwnd = Handle(window);
        int pref = round ? NativeMethods.DWMWCP_ROUND : 1;
        _ = NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));

        uint borderNone = NativeMethods.DWMWA_COLOR_NONE;
        _ = NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref borderNone, sizeof(uint));
    }

    public static void SetAlwaysOnTop(Window window, bool topmost)
    {
        // 启动瞬间 SyncShell 可能早于窗口句柄就绪，这里直接跳过，避免空引用
        var hwnd = Handle(window);
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
        if (appWindow?.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = topmost;
        }

        NativeMethods.SetWindowPos(hwnd, topmost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST,
            0, 0, 0, 0, NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public static void BringToFront(Window window)
    {
        var hwnd = Handle(window);
        NativeMethods.SetForegroundWindow(hwnd);
    }

    public static IntPtr GetMonitor(IntPtr hwnd) => NativeMethods.MonitorFromWindow(hwnd, 2);

    /// <summary>当前窗口所在显示器的缩放比例（1.0 = 96 DPI）。</summary>
    public static double GetScale(IntPtr hwnd)
    {
        var dpi = NativeMethods.GetDpiForWindow(hwnd);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    public static int ToPhysical(double logical, double scale) => (int)Math.Round(logical * scale);

    public static RectInt32 GetWorkArea(IntPtr hwnd)
    {
        var mi = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        var monitor = NativeMethods.MonitorFromWindow(hwnd, 2);
        if (monitor != IntPtr.Zero && NativeMethods.GetMonitorInfo(monitor, ref mi))
        {
            return new RectInt32(mi.rcWork.Left, mi.rcWork.Top,
                mi.rcWork.Right - mi.rcWork.Left, mi.rcWork.Bottom - mi.rcWork.Top);
        }
        return new RectInt32(0, 0, 1920, 1080);
    }

    public static RectInt32 GetWorkAreaAtCursor()
    {
        NativeMethods.GetCursorPos(out var pt);
        var monitor = NativeMethods.MonitorFromPoint(pt, 2 /* MONITOR_DEFAULTTONEAREST */);
        var mi = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (monitor != IntPtr.Zero && NativeMethods.GetMonitorInfo(monitor, ref mi))
        {
            return new RectInt32(mi.rcWork.Left, mi.rcWork.Top,
                mi.rcWork.Right - mi.rcWork.Left, mi.rcWork.Bottom - mi.rcWork.Top);
        }
        return new RectInt32(0, 0, 1920, 1080);
    }

    public static PointInt32 GetCursorPosition()
    {
        NativeMethods.GetCursorPos(out var pt);
        return new PointInt32(pt.X, pt.Y);
    }

    public static bool IsOnAnyScreen(int x, int y, int width, int height)
    {
        NativeMethods.GetCursorPos(out _);
        var monitor = NativeMethods.MonitorFromPoint(new NativeMethods.POINT(x + width / 2, y + height / 2), 2);
        if (monitor == IntPtr.Zero) return false;
        var mi = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        return NativeMethods.GetMonitorInfo(monitor, ref mi);
    }

    public static void MoveTo(Window window, int x, int y)
    {
        GetAppWindow(window).Move(new PointInt32(x, y));
    }

    public static void Resize(Window window, int width, int height, bool keepTopLeft = true)
    {
        var appWindow = GetAppWindow(window);
        var old = appWindow.Position;
        appWindow.Resize(new SizeInt32(width, height));
        if (keepTopLeft)
        {
            appWindow.Move(old);
        }
    }
}
