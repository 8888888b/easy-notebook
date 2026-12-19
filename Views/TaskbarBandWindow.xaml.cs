using System;
using System.Linq;
using EasyNotebook.Native;
using EasyNotebook.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using static EasyNotebook.Native.NativeMethods;

namespace EasyNotebook.Views;

/// <summary>
/// 任务栏左侧的小条：优先以子窗口方式挂到 Shell_TrayWnd（真正内嵌），
/// 失败时退化成贴在任务栏上的置顶浮窗。显示时间、实时天气与笔记摘要。
/// </summary>
public sealed partial class TaskbarBandWindow : Window
{
    private const int BandWidth = 208;
    private const int BandHeightFallback = 44;

    private readonly SettingsService _settingsService;
    private readonly NoteStore _noteStore;
    private readonly WeatherService _weatherService;

    private readonly DispatcherTimer _clockTimer = new();
    private readonly DispatcherTimer _layoutTimer = new();

    private IntPtr _taskbar;
    private bool _embedded;
    private bool _shown;
    private NativeMethods.SubclassProc? _hookProc;

    // 上一次摆好的位置与尺寸；没变就不再 SetWindowPos（任务栏每 3 秒被重摆一次会闪）
    private int _lastX = int.MinValue, _lastY, _lastW, _lastH;
    private bool _lastEmbedded;

    private string _lastClock = string.Empty;
    private DateTime _lastNoteDay = DateTime.Today;
    private string _lastTitleLine = string.Empty;
    private string _lastWeatherText = string.Empty;
    private bool _lastWeatherOnline;

    public TaskbarBandWindow(SettingsService settingsService, NoteStore noteStore, WeatherService weatherService)
    {
        InitializeComponent();

        _settingsService = settingsService;
        _noteStore = noteStore;
        _weatherService = weatherService;

        Title = "方寸便签小条";
        SetupChrome();

        // 任务栏小条不激活窗口，XAML 的 PointerPressed 收不到消息，改在窗口过程里处理点击
        _hookProc = BandProc;
        NativeMethods.SetWindowSubclass(Hwnd, _hookProc, (IntPtr)21, IntPtr.Zero);

        _clockTimer.Interval = TimeSpan.FromSeconds(1);
        _clockTimer.Tick += (_, _) => RefreshClock();
        _layoutTimer.Interval = TimeSpan.FromSeconds(3);
        _layoutTimer.Tick += (_, _) => EnsureAttachedAndPlaced();

        _noteStore.NoteChanged += OnNoteChanged;
        _weatherService.Updated += OnWeatherUpdated;
        Closed += OnClosed;

        RefreshNote();
        RefreshWeather();
        RefreshClock();
        RefreshTheme();
        Relayout();
        _clockTimer.Start();
        _layoutTimer.Start();
    }

    public IntPtr Hwnd => WindowHelper.Handle(this);
    private int Px(double logical) => WindowHelper.ToPhysical(logical, WindowHelper.GetScale(Hwnd));

    private IntPtr BandProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data)
    {
        const uint WM_LBUTTONUP = 0x0202;
        const uint WM_LBUTTONDBLCLK = 0x0203;
        const uint WM_RBUTTONUP = 0x0205;

        if (msg is WM_LBUTTONUP or WM_LBUTTONDBLCLK)
        {
            App.Current.ToggleDesktopWidget();
            return IntPtr.Zero;
        }

        if (msg == WM_RBUTTONUP)
        {
            App.Current.ShowMain();
            return IntPtr.Zero;
        }

        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    // ---------------- 窗口形态 ----------------

    private void SetupChrome()
    {
        var appWindow = WindowHelper.GetAppWindow(this);
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = false;
        }
        appWindow.IsShownInSwitchers = false;

        var hwnd = Hwnd;
        var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    /// <summary>把自己塞进任务栏；失败则退化为顶层浮窗。</summary>
    private bool TryAttachToTaskbar()
    {
        _taskbar = FindWindow("Shell_TrayWnd", null);
        if (!IsWindow(_taskbar))
        {
            _embedded = false;
            return false;
        }

        var hwnd = Hwnd;
        if (GetParent(hwnd) != _taskbar)
        {
            var style = GetWindowLong(hwnd, GWL_STYLE);
            style = (style & ~WS_POPUP) | WS_CHILD | WS_CLIPSIBLINGS;
            SetWindowLong(hwnd, GWL_STYLE, style);
            SetParent(hwnd, _taskbar);
        }

        _embedded = GetParent(hwnd) == _taskbar;
        if (!_embedded)
        {
            Log.Error("band attach", new InvalidOperationException("SetParent 失败，改用浮窗模式"));
        }
        return _embedded;
    }

    // ---------------- 布局 ----------------

    public void Relayout()
    {
        EnsureAttachedAndPlaced();
    }

    private void EnsureAttachedAndPlaced()
    {
        if (!_settingsService.Current.ShowTaskbarBand)
        {
            HideBand();
            return;
        }

        if (!IsWindow(_taskbar) || GetParent(Hwnd) != _taskbar)
        {
            TryAttachToTaskbar();
        }

        if (!IsWindow(_taskbar))
        {
            return;
        }

        GetWindowRect(_taskbar, out var trayRect);
        if (trayRect.Bottom <= trayRect.Top)
        {
            HideBand();
            return;
        }

        // 任务栏自动隐藏时会移出屏幕，小条跟着隐藏
        if (!IsTaskbarVisible(trayRect))
        {
            HideBand();
            return;
        }

        GetClientRect(_taskbar, out var client);
        var trayWidth = trayRect.Right - trayRect.Left;
        var trayHeight = trayRect.Bottom - trayRect.Top;
        if (trayWidth <= 0 || trayHeight <= 0) return;

        int bandWidth = Math.Min(Px(BandWidth), Math.Max(96, trayWidth / 3));
        int bandHeight = Math.Max(24, trayHeight - 2);

        var side = _settingsService.Current.TaskbarBandSide == "right" ? "right" : "left";
        int x;
        int y = 1;

        if (side == "right")
        {
            x = trayWidth - TrayGapFromRight() - bandWidth;
        }
        else if (StartButtonAtLeft(trayWidth))
        {
            // 任务栏左对齐时左端被开始按钮占着，改放到通知区左侧
            x = trayWidth - TrayGapFromRight() - bandWidth;
        }
        else
        {
            x = 6;
        }

        x = Math.Max(0, Math.Min(x, trayWidth - bandWidth));

        if (_embedded)
        {
            // HWND_TOP：保证在其他任务栏子窗口之上，点击不会被子窗口吃掉
            MoveIfChanged(IntPtr.Zero, x, y, bandWidth, bandHeight, SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
        else
        {
            int screenX = trayRect.Left + x;
            int screenY = trayRect.Top + y;
            MoveIfChanged(HWND_TOPMOST, screenX, screenY, bandWidth, bandHeight, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        if (!_shown)
        {
            ShowWindow(Hwnd, SW_SHOWNOACTIVATE);
            _clockTimer.Start();
            RefreshNote();
            RefreshWeather();
        }

        _shown = true;
    }

    /// <summary>位置没变就不动窗口：每 3 秒无条件 SetWindowPos 会让小条闪烁、丢掉悬停状态。</summary>
    private void MoveIfChanged(IntPtr insertAfter, int x, int y, int w, int h, uint flags)
    {
        if (_lastX == x && _lastY == y && _lastW == w && _lastH == h && _lastEmbedded == _embedded)
        {
            return;
        }

        _lastX = x;
        _lastY = y;
        _lastW = w;
        _lastH = h;
        _lastEmbedded = _embedded;
        SetWindowPos(Hwnd, insertAfter, x, y, w, h, flags);
    }

    /// <summary>通知区左边界的留白（相对任务栏右端）。</summary>
    private int TrayGapFromRight()
    {
        var notify = FindWindowEx(_taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (IsWindow(notify))
        {
            GetWindowRect(_taskbar, out var trayRect);
            GetWindowRect(notify, out var notifyRect);
            var offset = notifyRect.Left - trayRect.Left;
            if (offset > 0 && offset < trayRect.Right - trayRect.Left)
            {
                return (trayRect.Right - trayRect.Left) - offset + 6;
            }
        }
        return 8;
    }

    /// <summary>左端是否被开始按钮占据（任务栏左对齐）。</summary>
    private bool StartButtonAtLeft(int trayWidth)
    {
        foreach (var cls in new[] { "Start", "StartButton", "TrayStartButton" })
        {
            var start = FindWindowEx(_taskbar, IntPtr.Zero, cls, null);
            if (!IsWindow(start)) continue;
            GetWindowRect(_taskbar, out var trayRect);
            GetWindowRect(start, out var startRect);
            if (startRect.Left - trayRect.Left < trayWidth / 3) return true;
        }
        return false;
    }

    private static bool IsTaskbarVisible(RECT trayRect)
    {
        var monitor = MonitorFromWindow(FindWindow("Shell_TrayWnd", null), 2);
        if (monitor == IntPtr.Zero) return true;
        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref mi)) return true;
        return trayRect.Top < mi.rcMonitor.Bottom - 2 && trayRect.Bottom > mi.rcMonitor.Top + 2;
    }

    // ---------------- 显示 / 隐藏 ----------------

    public void ShowBand()
    {
        _shown = true;
        EnsureAttachedAndPlaced();
    }

    public void HideBand()
    {
        if (!_shown && !IsWindowVisible(Hwnd)) return;
        _shown = false;
        _clockTimer.Stop();
        ShowWindow(Hwnd, SW_HIDE);
    }

    public void ApplySettings()
    {
        RefreshTheme();
        // 设置变动后位置可能变了（贴左/贴右），清掉缓存强制重摆一次
        _lastX = int.MinValue;
        Relayout();
    }

    // ---------------- 内容 ----------------

    /// <summary>每秒只做一件事：分钟变了才改时间文字。</summary>
    private void RefreshClock()
    {
        var now = DateTime.Now;
        var clock = now.ToString("HH:mm");
        if (clock != _lastClock)
        {
            _lastClock = clock;
            ClockText.Text = clock;
        }
        // 跨天时刷新便签摘要，否则小条会一直停在昨天的第一行
        if (now.Date != _lastNoteDay)
        {
            _lastNoteDay = now.Date;
            RefreshNote();
        }
    }

    private void RefreshWeather()
    {
        var weather = _weatherService.Current;
        var text = weather != null ? $"{weather.Symbol} {weather.Temperature}°" : "--°";
        var online = weather?.Online == true;
        if (text == _lastWeatherText && online == _lastWeatherOnline) return;
        _lastWeatherText = text;
        _lastWeatherOnline = online;
        WeatherText.Text = text;
        WeatherText.Opacity = online ? 1.0 : 0.55;
    }

    /// <summary>笔记改了才读盘、才重设悬停提示；不再每秒读一次文件。</summary>
    private void RefreshNote()
    {
        var note = _noteStore.LoadToday();
        var firstLine = string.Empty;
        foreach (var raw in note.Split('\r', '\n'))
        {
            var line = raw.Trim();
            if (line.Length > 0)
            {
                firstLine = line;
                break;
            }
        }

        var title = firstLine.Length == 0 ? "写点什么…" : firstLine;
        if (title != _lastTitleLine)
        {
            _lastTitleLine = title;
            NoteText.Text = title;
        }

        var tooltip = note.Length == 0 ? "方寸便签 · 今日还没有内容" : $"今日笔记：\n{note}";
        if (tooltip != _lastTooltip)
        {
            _lastTooltip = tooltip;
            ToolTipService.SetToolTip(BandRoot, tooltip);
        }
    }

    private string _lastTooltip = string.Empty;

    private void OnNoteChanged(object? sender, NoteChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(RefreshNote);
    }

    private void OnWeatherUpdated(object? sender, WeatherSnapshot snapshot)
    {
        DispatcherQueue.TryEnqueue(RefreshWeather);
    }

    // ---------------- 交互 ----------------

    private void OnRootSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // 窗口尺寸由任务栏高度决定，内容跟随缩放即可
    }

    private void OnBandPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(BandRoot);
        if (point.Properties.IsRightButtonPressed)
        {
            e.Handled = true;
            App.Current.ShowMain();
            return;
        }

        if (point.Properties.IsLeftButtonPressed)
        {
            e.Handled = true;
            App.Current.ToggleDesktopWidget();
        }
    }

    // ---------------- 主题 ----------------

    private void RefreshTheme()
    {
        var light = SystemUsesLightTheme();
        BandRoot.Background = new SolidColorBrush(light
            ? Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF3)
            : Color.FromArgb(0xFF, 0x20, 0x20, 0x20));

        var ink = new SolidColorBrush(light
            ? Color.FromArgb(0xFF, 0x1B, 0x1B, 0x1B)
            : Color.FromArgb(0xFF, 0xF2, 0xF2, 0xF2));
        var soft = new SolidColorBrush(light
            ? Color.FromArgb(0xFF, 0x4A, 0x4A, 0x4A)
            : Color.FromArgb(0xFF, 0xC9, 0xC9, 0xC9));

        ClockText.Foreground = ink;
        WeatherText.Foreground = soft;
        NoteText.Foreground = soft;

        var hair = new SolidColorBrush(light
            ? Color.FromArgb(0x40, 0x00, 0x00, 0x00)
            : Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        Divider1.Fill = hair;
        Divider2.Fill = hair;
    }

    private static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("SystemUsesLightTheme");
            return value is int i && i == 1;
        }
        catch
        {
            return false;
        }
    }

    // ---------------- 生命周期 ----------------

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _clockTimer.Stop();
        _layoutTimer.Stop();
        _noteStore.NoteChanged -= OnNoteChanged;
        _weatherService.Updated -= OnWeatherUpdated;
        if (_hookProc != null)
        {
            try { NativeMethods.RemoveWindowSubclass(Hwnd, _hookProc, (IntPtr)21); } catch { /* ignore */ }
        }
    }

    public void CloseForReal()
    {
        try
        {
            if (_embedded)
            {
                SetParent(Hwnd, IntPtr.Zero);
            }
        }
        catch { /* ignore */ }
        Close();
    }
}
