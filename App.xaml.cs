using System;
using System.IO;
using EasyNotebook.Native;
using EasyNotebook.Services;
using EasyNotebook.Views;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace EasyNotebook;

public partial class App : Application
{
    public static new App Current => (App)Application.Current;

    public SettingsService SettingsService { get; private set; } = null!;
    public NoteStore NoteStore { get; private set; } = null!;
    public WeatherService Weather { get; private set; } = null!;
    public WidgetWindow Widget { get; private set; } = null!;
    public MainWindow? Main { get; private set; }
    public TaskbarBandWindow? Band { get; private set; }

    private QuickNoteWindow? _quickNote;
    private TrayIcon? _tray;
    private NativeMethods.SubclassProc? _hookProc;
    private bool _exiting;
    private int _taskbarCreatedMessage;

    public App()
    {
        // 应用级主题必须在创建任何窗口前设定，TextBox 等原生文本控件按应用主题取色
        try
        {
            var preload = new SettingsService();
            if (preload.Current.Theme == "dark")
            {
                RequestedTheme = ApplicationTheme.Dark;
            }
            else if (preload.Current.Theme == "light")
            {
                RequestedTheme = ApplicationTheme.Light;
            }
        }
        catch { /* ignore */ }

        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            LogError(e.Exception);
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            SettingsService = new SettingsService();
            NoteStore = new NoteStore(SettingsService.Folder);
            Weather = new WeatherService(SettingsService);

            Widget = new WidgetWindow(SettingsService, NoteStore, Weather);
            InstallWindowHook();
            CreateTrayIcon();
            CreateBand();

            SettingsService.Changed += (_, _) =>
            {
                // 天气等后台线程也可能写设置，统一切回 UI 线程再动窗口
                Widget?.DispatcherQueue.TryEnqueue(() =>
                {
                    try { SyncShell(); }
                    catch (Exception ex) { Log.Error("sync shell", ex); }
                });
            };

            SingleInstance.Initialize(() =>
            {
                Widget.DispatcherQueue.TryEnqueue(ShowMain);
            });

            if (SettingsService.Current.ShowDesktopWidget && SettingsService.Current.ShowOnStart)
            {
                Widget.ShowWidget();
            }

            // 首次运行给一个正常窗口，之后交给托盘/任务栏小条
            if (SettingsService.IsFirstRun)
            {
                ShowMain();
            }

            _ = Weather.RefreshAsync();
        }
        catch (Exception ex)
        {
            LogError(ex);
            throw;
        }
    }

    // ---------------- 窗口管理 ----------------

    public void ShowMain()
    {
        if (Main == null)
        {
            Main = new MainWindow(SettingsService, NoteStore, Weather);
            Main.AppWindow.Closing += OnMainClosing;
        }

        Main.ShowMain();
    }

    private void OnMainClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        // MainWindow 自己处理「关闭就收进托盘」，这里只在真正退出时清理引用
        if (_exiting)
        {
            Main = null;
        }
    }

    public void CreateBand()
    {
        if (Band != null) return;
        if (!SettingsService.Current.ShowTaskbarBand) return;

        try
        {
            Band = new TaskbarBandWindow(SettingsService, NoteStore, Weather);
        }
        catch (Exception ex)
        {
            Log.Error("create band", ex);
            Band = null;
        }
    }

    /// <summary>把设置变化同步到桌面卡片与任务栏小条。</summary>
    public void ApplySettingsToWindows()
    {
        if (_exiting) return;
        SyncShell();
    }

    private void SyncShell()
    {
        var s = SettingsService.Current;

        if (s.ShowDesktopWidget)
        {
            if (Widget.IsCollapsed) Widget.Expand();
            Widget.ApplySettingsFromService();
            if (!Widget.IsWidgetVisible) Widget.ShowWidget();
        }
        else
        {
            Widget.HideToTray();
        }

        if (s.ShowTaskbarBand)
        {
            CreateBand();
            Band?.ApplySettings();
        }
        else
        {
            Band?.HideBand();
        }

        Main?.SyncFromSettings();
    }

    public void ToggleDesktopWidget()
    {
        if (!SettingsService.Current.ShowDesktopWidget)
        {
            SettingsService.Update(x => x.ShowDesktopWidget = true);
        }

        if (Widget.IsWidgetVisible)
        {
            Widget.HideToTray();
        }
        else
        {
            if (Widget.IsCollapsed) Widget.Expand();
            Widget.ShowWidget();
        }
    }

    // ---------------- 托盘 / 快捷键 ----------------

    private void InstallWindowHook()
    {
        _hookProc = HookProc;
        NativeMethods.SetWindowSubclass(Widget.Hwnd, _hookProc, (IntPtr)1, IntPtr.Zero);
        _taskbarCreatedMessage = (int)NativeMethods.RegisterWindowMessage("TaskbarCreated");
    }

    private IntPtr HookProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data)
    {
        if (_tray != null && _tray.HandleMessage(msg, wParam, lParam))
        {
            return IntPtr.Zero;
        }

        if (msg == NativeMethods.WM_NCHITTEST)
        {
            return (IntPtr)NativeMethods.HTCLIENT;
        }

        if (msg == NativeMethods.WM_HOTKEY)
        {
            var hotkeyId = wParam.ToInt32();
            if (hotkeyId == 1) ShowQuickNote();
            else if (hotkeyId == 2) Widget.ToggleVisible();
            else if (hotkeyId == 3) ShowMain();
            return IntPtr.Zero;
        }

        if (_taskbarCreatedMessage != 0 && msg == (uint)_taskbarCreatedMessage)
        {
            RecreateBandAfterExplorerRestart();
        }

        const uint WM_SETTINGCHANGE = 0x001A;
        if (msg == WM_SETTINGCHANGE)
        {
            Band?.ApplySettings();
        }

        const uint WM_CLOSE = 0x0010;
        if (msg == WM_CLOSE && !_exiting)
        {
            Widget.HideToTray();
            return IntPtr.Zero;
        }

        return NativeMethods.DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    /// <summary>Explorer 重启会销毁任务栏子窗口，等任务栏就绪后重新创建小条。</summary>
    private void RecreateBandAfterExplorerRestart()
    {
        if (Band != null)
        {
            try { Band.CloseForReal(); } catch { /* ignore */ }
            Band = null;
        }

        if (!SettingsService.Current.ShowTaskbarBand) return;

        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue == null) return;

        var timer = queue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(1800);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            try { CreateBand(); } catch (Exception ex) { Log.Error("recreate band", ex); }
        };
        timer.Start();
    }

    private void CreateTrayIcon()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        _tray = new TrayIcon(Widget.Hwnd, iconPath, "方寸便签 · 单击显示/隐藏卡片，右键速记");
        _tray.LeftClick += (_, _) => ToggleDesktopWidget();
        _tray.RightClick += (_, _) => ShowQuickNote();
        NativeMethods.RegisterHotKey(Widget.Hwnd, 1, 0x0002 | 0x0001, 0x4E); // Ctrl+Alt+N 速记
        NativeMethods.RegisterHotKey(Widget.Hwnd, 2, 0x0002 | 0x0001, 0x57); // Ctrl+Alt+W 卡片显隐
        NativeMethods.RegisterHotKey(Widget.Hwnd, 3, 0x0002 | 0x0001, 0x4D); // Ctrl+Alt+M 主窗口
        _tray.Show();
    }

    public void ShowQuickNote()
    {
        _quickNote ??= new QuickNoteWindow(SettingsService, NoteStore);
        _quickNote.OpenMainRequested += (_, _) =>
        {
            _quickNote?.HidePopup();
            ShowMain();
        };
        _quickNote.ShowNearCursor();
    }

    // ---------------- 退出 / 重启 ----------------

    public void ExitApp()
    {
        _exiting = true;
        try
        {
            Widget.FlushPendingSave();
            _quickNote?.HidePopup();
            Main?.CloseForReal();
            Band?.CloseForReal();
            _tray?.Dispose();
            if (_hookProc != null)
            {
                NativeMethods.RemoveWindowSubclass(Widget.Hwnd, _hookProc, (IntPtr)1);
            }
        }
        catch { /* ignore */ }

        Exit();
    }

    /// <summary>主题等需要重建进程的改动。</summary>
    public void Restart()
    {
        try
        {
            Widget.FlushPendingSave();
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = exe,
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            Log.Error("restart", ex);
        }

        ExitApp();
    }

    private static void LogError(Exception? ex)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EasyNotebook");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n");
        }
        catch { /* ignore */ }
    }
}
