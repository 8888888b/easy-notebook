using System;
using System.IO;
using System.Threading.Tasks;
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
    public TodoStore TodoStore { get; private set; } = null!;
    public WeatherService Weather { get; private set; } = null!;
    public AiService Ai { get; private set; } = null!;
    public AiInsightService AiInsight { get; private set; } = null!;
    public UpdateService Update { get; private set; } = null!;
    public HabitStore Habits { get; private set; } = null!;
    public FocusStore FocusLog { get; private set; } = null!;
    public StatsService Stats { get; private set; } = null!;
    public SyncService Sync { get; private set; } = null!;
    public TemplateStore Templates { get; private set; } = null!;
    public WidgetWindow Widget { get; private set; } = null!;
    public MainWindow? Main { get; private set; }
    public TaskbarBandWindow? Band { get; private set; }

    /// <summary>应用内通知（待办提醒、同步结果等），主窗口开着时显示成顶部 toast。</summary>
    public event Action<string, string>? Notification;

    private DispatcherQueueTimer? _reminderTimer;

    private QuickNoteWindow? _quickNote;
    private TrayIcon? _tray;
    private NativeMethods.SubclassProc? _hookProc;
    private bool _exiting;
    private int _taskbarCreatedMessage;
    private readonly string _presetTheme = "system";
    private SettingsService? _bootSettings;

    public App()
    {
        try
        {
            // 启动时只读一次 settings.json：主题要先于任何窗口确定，OnLaunched 复用同一份实例
            _bootSettings = new SettingsService();
            _presetTheme = _bootSettings.Current.Theme;
        }
        catch { /* ignore */ }

        // 应用级主题必须在创建任何窗口前设定，TextBox 等原生文本控件按应用主题取色
        if (_presetTheme == "dark")
        {
            RequestedTheme = ApplicationTheme.Dark;
        }
        else if (_presetTheme is "light" or "liquid")
        {
            RequestedTheme = ApplicationTheme.Light;
        }

        InitializeComponent();

        UnhandledException += (_, e) =>
        {
            LogError(e.Exception);
        };
    }

    /// <summary>
    /// 毛玻璃主题：把 Theme.xaml 那一格直接换成 ThemeLiquid.xaml（键名完全一致）。
    /// 不能靠「追加后再覆盖」—— 合并字典里同名键的优先级不保证，实测追加无效。
    /// 另外必须等 Application 初始化完成后再动 Resources：在 App 构造函数里访问会抛
    /// COMException 0x8000FFFF，主题会静默不生效。
    /// </summary>
    private static void ApplyLiquidPalette()
    {
        try
        {
            var dicts = Current.Resources.MergedDictionaries;
            var liquid = new ResourceDictionary
            {
                Source = new Uri("ms-appx:///Styles/ThemeLiquid.xaml")
            };

            for (var i = 0; i < dicts.Count; i++)
            {
                var source = dicts[i].Source?.OriginalString ?? string.Empty;
                if (source.Contains("Theme.xaml", StringComparison.OrdinalIgnoreCase))
                {
                    dicts[i] = liquid;
                    Log.Trace($"liquid palette swapped at {i}, dicts={dicts.Count}");
                    return;
                }
            }

            dicts.Insert(1, liquid);
            Log.Trace($"liquid palette inserted, dicts={dicts.Count}");
        }
        catch (Exception ex)
        {
            Log.Error("liquid theme", ex);
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            SettingsService = _bootSettings ?? new SettingsService();
            _bootSettings = null;
            NoteStore = new NoteStore(SettingsService.Folder);
            TodoStore = new TodoStore(SettingsService.Folder);
            Habits = new HabitStore(SettingsService.Folder);
            FocusLog = new FocusStore(SettingsService.Folder);
            Stats = new StatsService(NoteStore, TodoStore, Habits, FocusLog, SettingsService);
            Weather = new WeatherService(SettingsService);
            Ai = new AiService(SettingsService, NoteStore, TodoStore, Weather);
            AiInsight = new AiInsightService(Ai, NoteStore, TodoStore, SettingsService);
            Update = new UpdateService(SettingsService);

            // 安装位置可能随更新变化：每次启动都把开机启动项同步到当前 exe 路径
            try { StartupHelper.Apply(SettingsService.Current.LaunchAtStartup, Environment.ProcessPath); }
            catch { /* ignore */ }

            if (_presetTheme == "liquid")
            {
                ApplyLiquidPalette();
            }

            Widget = new WidgetWindow(SettingsService, NoteStore, Weather, Ai);
            InstallWindowHook();
            CreateTrayIcon();
            CreateBand();

            // 同步服务：便签 / 待办 / 习惯任一处落盘后，防抖 1.8 秒镜像到用户选择的同步文件夹
            Templates = new TemplateStore(SettingsService.Folder);
            Sync = new SyncService(SettingsService.Folder, NoteStore, TodoStore, Habits, SettingsService,
                action => Widget.DispatcherQueue.TryEnqueue(() => action()));
            NoteStore.NoteChanged += (_, e) =>
            {
                if (!ReferenceEquals(e.Source, Sync)) Sync.ScheduleAutoSync();
            };
            TodoStore.Changed += (_, _) => Sync.ScheduleAutoSync();
            Habits.Changed += (_, _) => Sync.ScheduleAutoSync();
            StartReminders();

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
                Widget.DispatcherQueue.TryEnqueue(() => ShowMain());
            });

            if (SettingsService.Current.ShowDesktopWidget && SettingsService.Current.ShowOnStart)
            {
                Widget.ShowWidget();
            }

            // 首次运行给一个正常窗口，之后交给托盘/任务栏小条
            if (SettingsService.IsFirstRun)
            {
                ShowMain();
                try { SettingsService.UpdateQuiet(s => s.FirstRunDone = true); }
                catch (Exception ex) { Log.Error("mark first run", ex); }
            }

            _ = Weather.RefreshAsync();
            _ = RunUpdateCheckAsync();
            _ = RunAutoBackupAsync();
        }
        catch (Exception ex)
        {
            LogError(ex);
            throw;
        }
    }

    /// <summary>启动几秒后在后台检查更新；有新版本会自动下载，但安装留给用户确认。
    /// 是否真的发请求由 UpdateService 决定（每天一次、失败退避、ETag 缓存、并发去重）。</summary>
    private async Task RunUpdateCheckAsync()
    {
        try
        {
            await Task.Delay(5000).ConfigureAwait(true);
            Update.CleanupStaleFiles();
            await Update.AutoCheckAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Log.Error("auto update", ex);
        }
    }

    /// <summary>每天第一次启动时自动备份一份数据到 backup 目录（保留最近 7 份自动备份）。</summary>
    private async Task RunAutoBackupAsync()
    {
        try
        {
            await Task.Delay(8000).ConfigureAwait(true);
            if (!SettingsService.Current.AutoBackup) return;
            var today = DateTime.Today.ToString("yyyy-MM-dd");
            if (string.Equals(SettingsService.Current.LastAutoBackup, today, StringComparison.Ordinal)) return;

            var backup = new BackupService(SettingsService.Folder);
            var path = backup.CreateAuto(SettingsService.Folder);
            SettingsService.UpdateQuiet(s => s.LastAutoBackup = today);
            Log.Trace("auto backup ok " + path);
        }
        catch (Exception ex)
        {
            Log.Error("auto backup", ex);
        }
    }

    // ---------------- 通知 / 提醒 ----------------

    private void StartReminders()
    {
        try
        {
            _reminderTimer = Widget.DispatcherQueue.CreateTimer();
            _reminderTimer.Interval = TimeSpan.FromSeconds(20);
            _reminderTimer.IsRepeating = true;
            _reminderTimer.Tick += (_, _) => CheckReminders();
            _reminderTimer.Start();
        }
        catch (Exception ex)
        {
            Log.Error("reminder timer", ex);
        }
    }

    private void CheckReminders()
    {
        try
        {
            var due = TodoStore.TakeDueReminders(DateTime.Now);
            foreach (var item in due)
            {
                Notify("待办到点啦", item.Text);
            }
        }
        catch (Exception ex)
        {
            Log.Error("reminders", ex);
        }
    }

    /// <summary>同时走托盘气泡（主窗口没开也能看到）和主窗口顶部 toast。</summary>
    public void Notify(string title, string detail)
    {
        try { _tray?.ShowBalloon(title, detail); } catch { }
        try { if (SettingsService.Current.SoundEnabled) NativeMethods.MessageBeep(0x40); } catch { }
        try { Notification?.Invoke(title, detail); } catch (Exception ex) { Log.Error("notify", ex); }
    }

    // ---------------- 窗口管理 ----------------

    /// <summary>打开主窗口；page 传 0..9 时顺带切到那一页，-1 表示保持当前页。</summary>
    public void ShowMain(int page = -1)
    {
        if (Main == null)
        {
            var window = new MainWindow(SettingsService, NoteStore, TodoStore, Weather, Ai, AiInsight);
            Main = window;
            window.Closed += (_, _) =>
            {
                // 主窗口关掉就真的销毁了：断引用，再让 GC 与工作集把这一块还给系统
                if (ReferenceEquals(Main, window)) Main = null;
                ScheduleMemoryRelease();
            };
        }

        Main.ShowMain();
        if (page >= 0) Main.GoToPage(page);
    }

    /// <summary>主窗口关闭后释放内存：等一帧让窗口对象脱离根，再强制回收并把工作集交还系统。</summary>
    private void ScheduleMemoryRelease()
    {
        try
        {
            var queue = Widget.DispatcherQueue;
            if (queue == null)
            {
                ReleaseMemory();
                return;
            }

            var timer = queue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(700);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                ReleaseMemory();
            };
            timer.Start();
        }
        catch (Exception ex)
        {
            Log.Error("schedule release", ex);
        }
    }

    private static void ReleaseMemory()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Optimized, blocking: true);
            NativeMethods.SetProcessWorkingSetSize(NativeMethods.GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
            using var proc = System.Diagnostics.Process.GetCurrentProcess();
            Log.Trace($"release: managed={GC.GetTotalMemory(false) / 1048576.0:0.0}MB private={proc.PrivateMemorySize64 / 1048576.0:0.0}MB");
        }
        catch { /* 释放失败不影响功能 */ }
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
        if (_quickNote == null)
        {
            _quickNote = new QuickNoteWindow(SettingsService, NoteStore);
            // 只订阅一次；每次按键都挂一个处理器会越积越多
            _quickNote.OpenMainRequested += (_, _) =>
            {
                _quickNote?.HidePopup();
                ShowMain();
            };
        }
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
                // 先交出单实例锁，再拉起新进程，新进程才会成为主实例
                Program.ReleasePrimary();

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
