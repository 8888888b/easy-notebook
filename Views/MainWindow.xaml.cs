using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EasyNotebook.Native;
using EasyNotebook.Services;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.ApplicationModel.DataTransfer;

namespace EasyNotebook.Views;

/// <summary>待办列表的一行：模型 + 预先算好的说明文字与颜色，模板里直接绑定。</summary>
public sealed class TodoRowView
{
    public TodoItem Item { get; init; } = null!;
    public string Text => Item.Text;
    public string PriorityMark => Item.PriorityMark;
    public bool HasPriority => Item.HasPriority;
    public bool Done => Item.Done;
    public string MetaText { get; init; } = string.Empty;
    public bool HasMeta => MetaText.Length > 0;
    public Brush MetaBrush { get; init; } = null!;
}

/// <summary>全站搜索面板里的一条结果。</summary>
public sealed class SearchHit
{
    public string Kind { get; init; } = string.Empty;
    public string Glyph { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public DateTime? Date { get; init; }
    public int PageIndex { get; init; } = -1;
}

/// <summary>常规主窗口：左侧分组导航 + Windows 11「设置」风格的卡片页。</summary>
public sealed partial class MainWindow : Window
{
    private const int DefaultWidth = 1100;
    private const int DefaultHeight = 820;

    private const string RepoUrl = "https://github.com/8888888b/easy-notebook";

    private const int PageNoteIndex = 0;
    private const int PageTodayIndex = 1;
    private const int PageTodoIndex = 2;
    private const int PageHistoryIndex = 3;
    private const int PageAiIndex = 4;
    private const int PageToolsIndex = 5;
    private const int PageWeatherIndex = 6;
    private const int PageAppearanceIndex = 7;
    private const int PageThemeIndex = 8;
    private const int PageStartupIndex = 9;
    private const int PageAboutIndex = 10;
    private const int PageCalendarIndex = 11;
    private const int PageHabitsIndex = 12;
    private const int PageStatsIndex = 13;
    private const int PageSyncIndex = 14;

    private readonly SettingsService _settingsService;
    private readonly AppSettings _settings;
    private readonly NoteStore _noteStore;
    private readonly TodoStore _todoStore;
    private readonly WeatherService _weatherService;
    private readonly AiService _ai;
    private readonly AiInsightService _insight;
    private readonly DailyInfoService _dailyInfo = new();
    private readonly ExportService _export;
    private readonly BackupService _backup;
    private readonly UpdateService _update;
    private readonly HabitStore _habits;
    private readonly FocusStore _focusLog;
    private readonly StatsService _stats;
    private readonly SyncService _sync;
    private readonly TemplateStore _templates;
    private readonly List<SearchHit> _searchHits = new();
    private string _searchQuery = string.Empty;
    private bool _updateClosed;
    private bool _updateInstalling;
    private readonly DispatcherTimer _toastTimer = new();
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _introTimer;

    private readonly DispatcherTimer _saveTimer = new();
    private readonly DispatcherTimer _weatherTimer = new();
    private readonly DispatcherTimer _dayTimer = new();
    private readonly DispatcherTimer _glassTimer = new();
    private readonly DispatcherTimer _focusTimer = new();

    private readonly List<Border> _themeTiles = new();
    private readonly ObservableCollection<ChatBubble> _chatBubbles = new();
    private readonly List<StoredChatMessage> _chatStore = new();
    private IReadOnlyList<NoteDigest> _history = Array.Empty<NoteDigest>();
    private IReadOnlyList<BackupEntry> _backups = Array.Empty<BackupEntry>();

    private CancellationTokenSource? _briefCts;
    private bool _chatBusy;
    private bool _briefBusy;
    private string _chatPath = string.Empty;

    // AI 归置 / 计划 / 复盘 / 检索 / 拆解 / 命令面板
    private OrganizeResult? _organized;
    private DayAgenda? _agenda;
    private WeekReview? _week;
    private BreakdownResult? _breakdown;
    private CancellationTokenSource? _organizeCts;
    private CancellationTokenSource? _agendaCts;
    private CancellationTokenSource? _weekCts;
    private CancellationTokenSource? _askCts;
    private CancellationTokenSource? _breakdownCts;
    private CancellationTokenSource? _paletteCts;
    private CancellationTokenSource? _paletteHideCts;
    private bool _organizeBusy;
    private bool _agendaBusy;
    private bool _weekBusy;
    private bool _askBusy;
    private bool _breakdownBusy;
    private bool _paletteThinking;

    private int _focusTotalSeconds = 25 * 60;
    private int _focusRemaining = 25 * 60;
    private bool _focusRunning;

    private bool _suppressTextChanged;
    private bool _suppressSettingsEvents;
    private bool _suppressNav;
    private bool _suppressGlass;
    private bool _reallyClosing;
    private bool _backdropOk;
    private double _pendingGlass;
    private string _historyFilter = string.Empty;
    private string _todoFilter = "all";
    private int _page = PageNoteIndex;
    private DateTime _currentDay = DateTime.Today;
    private DateTime _noteDay = DateTime.Today;

    public MainWindow(
        SettingsService settingsService,
        NoteStore noteStore,
        TodoStore todoStore,
        WeatherService weatherService,
        AiService aiService,
        AiInsightService insightService)
    {
        InitializeComponent();

        _settingsService = settingsService;
        _settings = settingsService.Current;
        _noteStore = noteStore;
        _todoStore = todoStore;
        _weatherService = weatherService;
        _ai = aiService;
        _insight = insightService;
        _chatPath = Path.Combine(settingsService.Folder, "ai-chat.json");
        _export = new ExportService(settingsService.Folder);
        _backup = new BackupService(settingsService.Folder);
        _update = App.Current.Update;
        _habits = App.Current.Habits;
        _focusLog = App.Current.FocusLog;
        _stats = App.Current.Stats;
        _sync = App.Current.Sync;
        _templates = App.Current.Templates;

        Title = "方寸便签";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDrag);
        WindowHelper.ApplyRoundCorners(this, true);

        _themeTiles.AddRange(new[] { TileSystem, TileLight, TileDark, TileLiquid });

        _saveTimer.Interval = TimeSpan.FromMilliseconds(600);
        _saveTimer.Tick += (_, _) => FlushNote();

        _weatherTimer.Interval = TimeSpan.FromMinutes(10);
        _weatherTimer.Tick += async (_, _) => await RefreshWeatherAsync(false);

        _dayTimer.Interval = TimeSpan.FromSeconds(30);
        _dayTimer.Tick += (_, _) => OnTick();

        _glassTimer.Interval = TimeSpan.FromMilliseconds(420);
        _glassTimer.Tick += (_, _) =>
        {
            _glassTimer.Stop();
            PersistGlass();
        };

        _focusTimer.Interval = TimeSpan.FromSeconds(1);
        _focusTimer.Tick += (_, _) => OnFocusTick();

        _toastTimer.Interval = TimeSpan.FromSeconds(3.6);
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastHost.Visibility = Visibility.Collapsed;
        };
        _focusTotalSeconds = Math.Clamp(_settings.FocusMinutes, 5, 180) * 60;
        _focusRemaining = _focusTotalSeconds;

        // 滑块范围在代码里设定：XAML 里同时写 Minimum/Maximum 会触发 LoadComponent 异常
        GlassSlider.Minimum = 55;
        GlassSlider.Maximum = 100;
        GlassSlider.StepFrequency = 1;
        GlassSlider.ValueChanged += OnGlassChanged;

        WireEvents();
        ApplyBackdrop();
        ApplyTheme();
        RefreshSettingsControls();
        PlaceWindow();
        LoadNote();
        RenderTodos();
        LoadHistory();
        ChatList.ItemsSource = _chatBubbles;
        LoadChat();
        SeedAiBrief();
        RefreshInfo();
        RefreshWeatherStatus();
        UpdateThemeTiles();
        UpdateFocusUi();
        RefreshToolsPage();

        PageCalendar.Init(_noteStore, _todoStore);
        PageCalendar.OpenDayRequested += OnCalendarOpenDay;
        PageCalendar.NoteEdited += OnCalendarNoteEdited;
        PageHabits.Init(_habits);
        PageHabits.Notified += ShowToast;
        PageStats.Init(_stats);
        PageStats.Notified += ShowToast;
        PageSync.Init(_sync, _settingsService);
        PageSync.Notified += ShowToast;
        App.Current.Notification += ShowToast;
        _habits.Changed += OnHabitsChanged;
        _focusLog.Changed += OnFocusChanged;
        _sync.Synced += OnSyncSynced;
        RefreshHome();
        RebuildTemplateMenu();

        AboutSubtitle.Text = $"方寸便签 {AppInfo.VersionText} · WinUI 3 · MIT 许可";
        FooterVersionText.Text = $"{AppInfo.DisplayVersion} · 本地存储 · 开源";
        RefreshUpdateUi();
        _update.Changed += OnUpdateChanged;
        GoToPage(PageNoteIndex);

        AppWindow.Closing += OnAppWindowClosing;
        Closed += OnClosed;

        // 升级到 2.2.0 后第一次打开：一条轻提示介绍新功能（只出现一次）
        if (!_settings.WhatsNewSeen)
        {
            try
            {
                _settingsService.Update(s => s.WhatsNewSeen = true);
                _introTimer = DispatcherQueue.CreateTimer();
                _introTimer.Interval = TimeSpan.FromMilliseconds(1500);
                _introTimer.IsRepeating = false;
                _introTimer.Tick += (_, _) =>
                {
                    _introTimer?.Stop();
                    ShowToast("2.2.0 新功能", "全站搜索、每日自动备份、习惯补卡、日出日落与紫外线、自定义模板，更新检查也更克制了。");
                };
                _introTimer.Start();
            }
            catch (Exception ex) { Log.Error("whats new", ex); }
        }

        _weatherTimer.Start();
        _dayTimer.Start();

        _ = RefreshWeatherAsync(false);
    }

    public IntPtr Hwnd => WindowHelper.Handle(this);
    public AppWindow AppWindowRef => WindowHelper.GetAppWindow(this);
    private int Px(double logical) => WindowHelper.ToPhysical(logical, WindowHelper.GetScale(Hwnd));

    // ---------------- 初始化 ----------------

    private void WireEvents()
    {
        NoteBox.TextChanged += OnNoteTextChanged;
        RefreshWeatherButton.Click += async (_, _) => await RefreshWeatherAsync(true);
        WeatherSwitch.Toggled += (_, _) => SaveToggles();
        HumiditySwitch.Toggled += (_, _) => SaveToggles();
        HoroscopeSwitch.Toggled += (_, _) => SaveToggles();
        AlmanacSwitch.Toggled += (_, _) => SaveToggles();
        AlwaysOnTopSwitch.Toggled += (_, _) => SaveToggles();
        StartupSwitch.Toggled += (_, _) => SaveToggles();
        DesktopSwitch.Toggled += (_, _) => SaveWindowModes();
        BandSwitch.Toggled += (_, _) => SaveWindowModes();
        BandSideCombo.SelectionChanged += OnBandSideChanged;
        ZodiacCombo.SelectionChanged += OnZodiacChanged;
        AutoUpdateSwitch.Toggled += (_, _) => SaveAutoUpdate();
        AutoBackupSwitch.Toggled += (_, _) => SaveAutoBackup();
        AiSwitch.Toggled += OnAiToggled;
        AiProviderCombo.SelectionChanged += OnAiProviderChanged;
        AiPresetCombo.SelectionChanged += OnPresetChanged;
        GoalBox.ValueChanged += OnGoalChanged;
        _noteStore.NoteChanged += OnExternalNoteChanged;
        _weatherService.Updated += OnWeatherUpdated;
    }

    private void PlaceWindow()
    {
        var savedX = _settings.MainX;
        var savedY = _settings.MainY;
        var savedW = _settings.MainW;
        var savedH = _settings.MainH;

        if (!double.IsNaN(savedX) && !double.IsNaN(savedY) && savedW >= 640 && savedH >= 480)
        {
            int sx = (int)savedX, sy = (int)savedY, sw = (int)savedW, sh = (int)savedH;
            if (WindowHelper.IsOnAnyScreen(sx, sy, sw, sh))
            {
                WindowHelper.Resize(this, sw, sh);
                WindowHelper.MoveTo(this, sx, sy);
                if (_settings.MainMaximized && AppWindowRef.Presenter is OverlappedPresenter savedPresenter)
                {
                    savedPresenter.Maximize();
                }
                return;
            }
        }

        var work = WindowHelper.GetWorkAreaAtCursor();
        int width = Math.Min(Px(DefaultWidth), work.Width);
        int height = Math.Min(Px(DefaultHeight), work.Height);
        int x = work.X + (work.Width - width) / 2;
        int y = work.Y + (work.Height - height) / 3;

        WindowHelper.Resize(this, width, height);
        WindowHelper.MoveTo(this, x, y);
    }

    /// <summary>关窗时记住位置与大小；最大化时只记「最大化」，还原尺寸保留上一次的。</summary>
    private void SavePlacement()
    {
        try
        {
            var appWindow = AppWindowRef;
            if (appWindow.Presenter is OverlappedPresenter presenter &&
                presenter.State != OverlappedPresenterState.Restored)
            {
                var minimized = presenter.State == OverlappedPresenterState.Minimized;
                if (!minimized)
                {
                    _settingsService.UpdateQuiet(s => s.MainMaximized = true);
                }
                return;
            }

            var pos = appWindow.Position;
            var size = appWindow.Size;
            _settingsService.UpdateQuiet(s =>
            {
                s.MainX = pos.X;
                s.MainY = pos.Y;
                s.MainW = size.Width;
                s.MainH = size.Height;
                s.MainMaximized = false;
            });
        }
        catch (Exception ex)
        {
            Log.Error("save placement", ex);
        }
    }

    // ---------------- 导航 ----------------

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (_suppressNav || sender is not RadioButton { Tag: string tag }) return;
        if (int.TryParse(tag, out var page)) ShowPage(page);
    }

    private void ShowPage(int page)
    {
        // XAML 加载过程中会先触发一次导航事件，此时页面元素可能还没创建
        if (PageNote is null) return;

        _page = page;

        PageNote.Visibility = page == PageNoteIndex ? Visibility.Visible : Visibility.Collapsed;
        PageToday.Visibility = page == PageTodayIndex ? Visibility.Visible : Visibility.Collapsed;
        PageTodo.Visibility = page == PageTodoIndex ? Visibility.Visible : Visibility.Collapsed;
        PageHistory.Visibility = page == PageHistoryIndex ? Visibility.Visible : Visibility.Collapsed;
        PageAi.Visibility = page == PageAiIndex ? Visibility.Visible : Visibility.Collapsed;
        PageTools.Visibility = page == PageToolsIndex ? Visibility.Visible : Visibility.Collapsed;
        PageWeather.Visibility = page == PageWeatherIndex ? Visibility.Visible : Visibility.Collapsed;
        PageAppearance.Visibility = page == PageAppearanceIndex ? Visibility.Visible : Visibility.Collapsed;
        PageTheme.Visibility = page == PageThemeIndex ? Visibility.Visible : Visibility.Collapsed;
        PageStartup.Visibility = page == PageStartupIndex ? Visibility.Visible : Visibility.Collapsed;
        PageAbout.Visibility = page == PageAboutIndex ? Visibility.Visible : Visibility.Collapsed;
        PageCalendar.Visibility = page == PageCalendarIndex ? Visibility.Visible : Visibility.Collapsed;
        PageHabits.Visibility = page == PageHabitsIndex ? Visibility.Visible : Visibility.Collapsed;
        PageStats.Visibility = page == PageStatsIndex ? Visibility.Visible : Visibility.Collapsed;
        PageSync.Visibility = page == PageSyncIndex ? Visibility.Visible : Visibility.Collapsed;

        switch (page)
        {
            case PageNoteIndex:
                NoteBox.Focus(FocusState.Programmatic);
                RefreshHome();
                break;
            case PageTodayIndex:
                RefreshInfo();
                _ = RefreshAgendaAsync(false);
                break;
            case PageTodoIndex:
                RenderTodos();
                TodoInput.Focus(FocusState.Programmatic);
                break;
            case PageHistoryIndex:
                LoadHistory();
                break;
            case PageAiIndex:
                _ = RefreshAiBriefAsync(false);
                _ = RefreshWeekAsync(false);
                ScrollChatToEnd();
                if (_settings.AiEnabled) ChatInput.Focus(FocusState.Programmatic);
                break;
            case PageToolsIndex:
                RefreshToolsPage();
                break;
            case PageWeatherIndex:
                _ = RefreshWeatherAsync(false);
                break;
            case PageThemeIndex:
                UpdateThemeTiles();
                break;
            case PageAboutIndex:
                RefreshUpdateUi();
                if (_update.Stage == UpdateStage.Idle && _update.IsAutoCheckDue())
                {
                    _ = CheckForUpdatesAsync(false);
                }
                break;
            case PageCalendarIndex:
                PageCalendar.Show();
                break;
            case PageHabitsIndex:
                PageHabits.Show();
                break;
            case PageStatsIndex:
                PageStats.Show();
                break;
            case PageSyncIndex:
                PageSync.Show();
                break;
        }
    }

    /// <summary>供外部（托盘、热键）切到指定页，0 = 便签。</summary>
    public void GoToPage(int page)
    {
        _suppressNav = true;
        (page switch
        {
            1 => NavToday,
            2 => NavTodo,
            3 => NavHistory,
            4 => NavAi,
            5 => NavTools,
            6 => NavWeather,
            7 => NavAppearance,
            8 => NavTheme,
            9 => NavStartup,
            10 => NavAbout,
            11 => NavCalendar,
            12 => NavHabits,
            13 => NavStats,
            14 => NavSync,
            _ => NavNote
        }).IsChecked = true;
        _suppressNav = false;
        ShowPage(page);
    }

    // ---------------- 笔记 ----------------

    private void LoadNote()
    {
        _noteDay = DateTime.Today;
        _suppressTextChanged = true;
        NoteBox.Text = _noteStore.Load(_noteDay);
        _suppressTextChanged = false;
        if (NoteCardTitle != null) NoteCardTitle.Text = "今日便签";
        UpdateWordCount();
        UpdateSaveStatus();
    }

    private void OnNoteTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressTextChanged) return;
        UpdateWordCount();
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void OnExternalNoteChanged(object? sender, NoteChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, this)) return;
        // 别的日期（往日补记 / 同步拉取）不要塞进今天正在编辑的编辑框
        if (e.Date.Date != _noteDay.Date)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_page == PageHistoryIndex) LoadHistory();
                if (_page == PageCalendarIndex && e.Source is not CalendarPage) PageCalendar.Show();
                if (_page == PageStatsIndex) PageStats.Refresh();
            });
            return;
        }
        DispatcherQueue.TryEnqueue(() =>
        {
            _suppressTextChanged = true;
            NoteBox.Text = e.Text;
            _suppressTextChanged = false;
            UpdateWordCount();
            UpdateSaveStatus();
            if (_page == PageHistoryIndex) LoadHistory();
            if (_page == PageCalendarIndex && e.Source is not CalendarPage) PageCalendar.Show();
        });
    }

    private void FlushNote()
    {
        _saveTimer.Stop();
        var text = NoteBox.Text ?? string.Empty;

        // 空白的便签不要落盘：否则关一次窗口就多出一个空的 yyyy-MM-dd.md
        if (text.Length == 0 && !_noteStore.ExistsFor(_noteDay))
        {
            UpdateSaveStatus();
            return;
        }

        // 写到「正在编辑的那一天」：跨过午夜后的延迟保存仍落在前一天
        _noteStore.SaveFor(_noteDay, text, this);
        UpdateSaveStatus();
    }

    private void UpdateWordCount()
    {
        var count = (NoteBox.Text ?? string.Empty).Count(c => !char.IsWhiteSpace(c));
        EditorWordCount.Text = count == 0 ? string.Empty : $"{count} 字";
        UpdateGoalUi(count);
    }

    /// <summary>便签页与工具页共用的「今日字数 / 目标」进度。</summary>
    private void UpdateGoalUi(int? known = null)
    {
        if (NoteGoalBar is null || ToolsGoalBar is null) return;

        var count = known ?? (NoteBox.Text ?? string.Empty).Count(c => !char.IsWhiteSpace(c));
        var goal = Math.Max(0, _settings.DailyWordGoal);
        var text = goal <= 0
            ? (count == 0 ? string.Empty : $"{count} 字")
            : count >= goal
                ? $"目标达成 · {count} 字"
                : $"{count} / {goal} 字 · 还差 {goal - count}";

        NoteGoalText.Text = text;
        NoteGoalBar.Visibility = goal > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (goal > 0)
        {
            NoteGoalBar.Maximum = goal;
            NoteGoalBar.Value = Math.Min(count, goal);
        }

        ToolsGoalText.Text = goal <= 0
            ? $"今天写了 {count} 字，没有设目标。"
            : count >= goal
                ? $"今天 {count} 字，目标 {goal} 字，已经达成。"
                : $"今天 {count} 字，目标 {goal} 字，还差 {goal - count} 字。";
        ToolsGoalBar.Visibility = goal > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (goal > 0)
        {
            ToolsGoalBar.Maximum = goal;
            ToolsGoalBar.Value = Math.Min(count, goal);
        }

        UpdateHomeWords(count);
    }

    private void UpdateSaveStatus()
    {
        StatusText.Text = _noteStore.LastSavedTime == DateTime.MinValue
            ? "自动保存已开启"
            : $"已保存 · {_noteStore.LastSavedTime:HH:mm}";
    }

    // ---------------- 待办 ----------------

    private void RenderTodos()
    {
        var all = _todoStore.Sorted.ToList();
        var doneAll = all.Count(i => i.Done);
        var openAll = all.Count - doneAll;
        var overdueAll = all.Count(i => i.IsOverdue);

        var items = _todoFilter switch
        {
            "open" => all.Where(i => !i.Done).ToList(),
            "done" => all.Where(i => i.Done).ToList(),
            "overdue" => all.Where(i => i.IsOverdue).ToList(),
            _ => all
        };

        var inkFaint = ResBrush("TextTertiaryBrush", Color.FromArgb(0x72, 0x16, 0x18, 0x1D));
        var ji = ResBrush("JiBrush", Color.FromArgb(255, 0xC4, 0x2B, 0x1C));
        TodoList.ItemsSource = items.Select(item =>
        {
            var parts = new List<string>();
            if (item.HasDue) parts.Add(item.DueText);
            if (item.HasTags) parts.Add(item.TagsText);
            if (item.HasSubTasks) parts.Add(item.SubTaskText);
            var meta = string.Join(" · ", parts);
            return new TodoRowView
            {
                Item = item,
                MetaText = meta,
                MetaBrush = item.IsOverdue ? ji : inkFaint
            };
        }).ToList();

        TodoEmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TodoEmptyLabel.Text = all.Count == 0
            ? "还没有待办。写下第一件事吧。"
            : _todoFilter switch
            {
                "open" => "没有未完成的待办，全部清空了。",
                "done" => "还没有完成的待办，去勾掉一项吧。",
                "overdue" => "没有逾期的待办，节奏很稳。",
                _ => "这个筛选下没有待办。"
            };

        // 筛选按钮：选中项填主题色，其余保持设置按钮样式
        var filters = new (Button Button, string Label, int Count, bool Active)[]
        {
            (TodoFilterAll, "全部", all.Count, _todoFilter == "all"),
            (TodoFilterOpen, "未完成", openAll, _todoFilter == "open"),
            (TodoFilterDone, "已完成", doneAll, _todoFilter == "done"),
            (TodoFilterOverdue, "已逾期", overdueAll, _todoFilter == "overdue")
        };
        foreach (var f in filters)
        {
            f.Button.Content = $"{f.Label} {f.Count}";
            if (f.Active)
            {
                f.Button.Background = AccentRes;
                f.Button.Foreground = new SolidColorBrush(Colors.White);
                f.Button.BorderThickness = new Thickness(0);
            }
            else
            {
                f.Button.Background = ResBrush("ControlBgBrush", Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
                f.Button.Foreground = ResBrush("TextPrimaryBrush", Color.FromArgb(0xFF, 0x16, 0x18, 0x1D));
                f.Button.BorderThickness = new Thickness(1);
            }
        }

        var urgent = all.Count(i => !i.Done && i.Priority >= 1);
        TodoSummaryText.Text = all.Count == 0
            ? "0 项"
            : overdueAll > 0
                ? $"{openAll} 项未完成 · 共 {all.Count} 项 · {overdueAll} 项已逾期"
                : urgent > 0
                    ? $"{openAll} 项未完成 · 共 {all.Count} 项 · {urgent} 项标了优先级"
                    : $"{openAll} 项未完成 · 共 {all.Count} 项";

        // 没有已完成项时「清除已完成」就没有意义，置灰避免空点
        TodoClearDoneButton.IsEnabled = doneAll > 0;

        UpdateTodoBadge();
        RefreshTodayTodo();
        RefreshHome();
    }

    private void UpdateTodoBadge()
    {
        var remaining = _todoStore.Remaining;
        TodoBadge.Visibility = remaining > 0 ? Visibility.Visible : Visibility.Collapsed;
        TodoBadgeText.Text = remaining.ToString();
    }

    private void RefreshTodayTodo()
    {
        if (TodayTodoText is null) return;

        TodayTodoText.Text = _todoStore.Total == 0
            ? "今天还没有待办，写一件小事开始。"
            : _todoStore.Remaining == 0
                ? $"全部完成，共 {_todoStore.Total} 项。"
                : $"{_todoStore.Remaining} 项未完成，共 {_todoStore.Total} 项。";
    }

    private void OnAddTodo(object sender, RoutedEventArgs e) => AddTodoFromInput();

    private void OnTodoInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        AddTodoFromInput();
    }

    private void AddTodoFromInput()
    {
        if (_todoStore.Add(TodoInput.Text) == null) return;
        TodoInput.Text = string.Empty;
        RenderTodos();
    }

    private void OnTodoChecked(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: TodoRowView row } box) return;
        var item = row.Item;

        // 列表重建时也会触发一次，此时控件状态与模型一致，直接忽略
        if (box.IsChecked == item.Done) return;

        _todoStore.Toggle(item.Id);
        RenderTodos();
    }

    private void OnRemoveTodo(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TodoRowView row }) return;
        _todoStore.Remove(row.Item.Id);
        RenderTodos();
    }

    private void OnCycleTodoPriority(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TodoRowView row }) return;
        _todoStore.CyclePriority(row.Item.Id);
        RenderTodos();
    }

    private void OnTodoFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        _todoFilter = key;
        RenderTodos();
    }

    private async void OnEditTodo(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TodoRowView row } || Root.XamlRoot == null) return;
        var item = row.Item;

        var titleBox = new TextBox
        {
            Text = item.Text,
            PlaceholderText = "待办内容",
            FontFamily = new FontFamily("Segoe UI Variable Text"),
            FontSize = 13.5
        };

        var dueSwitch = new ToggleSwitch
        {
            OnContent = "有截止",
            OffContent = "无截止",
            IsOn = item.HasDue,
            MinWidth = 0
        };
        var initialDay = (item.DueAt ?? DateTime.Today.AddHours(9)).Date;
        var initialTime = item.HasDue && item.DueHasTime
            ? (item.DueAt ?? DateTime.Today).TimeOfDay
            : new TimeSpan(9, 0, 0);
        var datePicker = new CalendarDatePicker
        {
            Date = new DateTimeOffset(initialDay),
            PlaceholderText = "选择日期",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsEnabled = item.HasDue
        };
        var timePicker = new TimePicker
        {
            ClockIdentifier = "24HourClock",
            MinuteIncrement = 5,
            Time = initialTime,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsEnabled = item.HasDue && item.DueHasTime
        };
        var allDayCheck = new CheckBox
        {
            Content = "全天（只记日期，不设具体时刻）",
            IsChecked = item.HasDue && !item.DueHasTime,
            IsEnabled = item.HasDue
        };
        dueSwitch.Toggled += (_, _) =>
        {
            var on = dueSwitch.IsOn;
            datePicker.IsEnabled = on;
            allDayCheck.IsEnabled = on;
            timePicker.IsEnabled = on && allDayCheck.IsChecked != true;
        };
        allDayCheck.Checked += (_, _) => timePicker.IsEnabled = false;
        allDayCheck.Unchecked += (_, _) => timePicker.IsEnabled = dueSwitch.IsOn;

        var tagsBox = new TextBox
        {
            Text = string.Join(" ", item.Tags.Select(t => "#" + t)),
            PlaceholderText = "用空格分开，例如：#工作 #阅读",
            FontFamily = new FontFamily("Segoe UI Variable Text"),
            FontSize = 13
        };

        // 子步骤：每行一个勾选框、一个输入框和一个删除按钮
        var subsPanel = new StackPanel { Spacing = 4 };
        var subRows = new List<(CheckBox Done, TextBox Text)>();
        void AddSubRow(string text, bool done)
        {
            var line = new Grid { ColumnSpacing = 6 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var cb = new CheckBox { IsChecked = done, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            var tb = new TextBox { Text = text, PlaceholderText = "这一步要做什么", FontSize = 12.5 };
            var del = new Button
            {
                Content = "\uE74D",
                FontFamily = new FontFamily("Segoe Fluent Icons"),
                FontSize = 11,
                Width = 28,
                Height = 28,
                Padding = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0)
            };
            line.Children.Add(cb);
            Grid.SetColumn(tb, 1);
            line.Children.Add(tb);
            Grid.SetColumn(del, 2);
            line.Children.Add(del);
            var entry = (Done: cb, Text: tb);
            subRows.Add(entry);
            del.Click += (_, _) =>
            {
                subRows.Remove(entry);
                subsPanel.Children.Remove(line);
            };
            subsPanel.Children.Add(line);
        }
        foreach (var step in item.SubTasks) AddSubRow(step.Text, step.Done);

        var addStepButton = new Button
        {
            Content = "＋ 添加一步",
            Style = (Style)Application.Current.Resources["SettingButton"],
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 4, 10, 4),
            FontSize = 12
        };
        addStepButton.Click += (_, _) => AddSubRow(string.Empty, false);

        var descStyle = (Style)Application.Current.Resources["SettingDesc"];
        var panel = new StackPanel { Spacing = 6, MinWidth = 360 };
        panel.Children.Add(new TextBlock { Text = "内容", Style = descStyle, Margin = new Thickness(0) });
        panel.Children.Add(titleBox);
        panel.Children.Add(new TextBlock { Text = "截止时间", Style = descStyle, Margin = new Thickness(0, 6, 0, 0) });
        panel.Children.Add(dueSwitch);
        var dueRow = new Grid { ColumnSpacing = 8 };
        dueRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
        dueRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dueRow.Children.Add(datePicker);
        Grid.SetColumn(timePicker, 1);
        dueRow.Children.Add(timePicker);
        panel.Children.Add(dueRow);
        panel.Children.Add(allDayCheck);
        panel.Children.Add(new TextBlock { Text = "标签", Style = descStyle, Margin = new Thickness(0, 6, 0, 0) });
        panel.Children.Add(tagsBox);
        panel.Children.Add(new TextBlock { Text = "子步骤", Style = descStyle, Margin = new Thickness(0, 6, 0, 0) });
        panel.Children.Add(subsPanel);
        panel.Children.Add(addStepButton);

        var dialog = new ContentDialog
        {
            Title = "编辑待办",
            Content = new ScrollViewer
            {
                Content = panel,
                MaxHeight = 430,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            },
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root.XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var newText = (titleBox.Text ?? string.Empty).Trim();
        if (newText.Length == 0)
        {
            ShowToast("内容不能为空", "这条待办没有改动。");
            return;
        }

        var tags = (tagsBox.Text ?? string.Empty)
            .Split(new[] { ' ', '#', ',', '，', ';', '；', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Distinct()
            .ToList();

        DateTime? dueAt = null;
        var hasTime = false;
        if (dueSwitch.IsOn)
        {
            var day = datePicker.Date?.Date ?? DateTime.Today;
            if (allDayCheck.IsChecked == true)
            {
                dueAt = day.AddHours(23).AddMinutes(59);
                hasTime = false;
            }
            else
            {
                var t = timePicker.Time;
                if (t < TimeSpan.Zero) t = TimeSpan.Zero;
                dueAt = day + t;
                hasTime = true;
            }
        }

        var newSteps = subRows
            .Where(r => !string.IsNullOrWhiteSpace(r.Text.Text))
            .Select(r => new SubTask { Text = r.Text.Text!.Trim(), Done = r.Done.IsChecked == true })
            .ToList();

        _todoStore.Update(item.Id, t =>
        {
            t.Text = newText;
            t.Tags = tags;
            t.DueAt = dueAt;
            t.DueHasTime = hasTime;
            t.SubTasks = newSteps;
        });
        RenderTodos();
        if (dueAt.HasValue && hasTime && dueAt.Value <= DateTime.Now)
        {
            ShowToast("已保存", "截止时间已经过了，这条会显示为已逾期。");
        }
    }

    private void OnClearDoneTodo(object sender, RoutedEventArgs e)
    {
        _todoStore.ClearDone();
        RenderTodos();
    }

    private void OnGoTodo(object sender, RoutedEventArgs e) => GoToPage(PageTodoIndex);

    // ---------------- 首页工作台 ----------------

    private Brush ResBrush(string key, Color fallback)
    {
        try
        {
            if (Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush) return brush;
        }
        catch { /* ignore */ }
        return new SolidColorBrush(fallback);
    }

    private Brush AccentRes => ResBrush("AccentBrush", Color.FromArgb(255, 0x4A, 0x56, 0xD6));

    private void RefreshHome()
    {
        if (HomeGreeting is null) return;
        var hour = DateTime.Now.Hour;
        HomeGreeting.Text = hour switch
        {
            >= 5 and < 9 => "早上好",
            >= 9 and < 12 => "上午好",
            >= 12 and < 14 => "中午好",
            >= 14 and < 18 => "下午好",
            >= 18 and < 23 => "晚上好",
            _ => "夜深了"
        };
        UpdateHomeWords();
        RefreshHomeTodo();
        RefreshHomeHabits();
        RefreshHomeFocus();
    }

    private void UpdateHomeWords(int? known = null)
    {
        if (HomeWordsValue is null) return;
        var count = known ?? (NoteBox.Text ?? string.Empty).Count(c => !char.IsWhiteSpace(c));
        var goal = Math.Max(0, _settings.DailyWordGoal);
        HomeWordsValue.Text = count == 0 ? "0 字" : $"{count:N0} 字";
        HomeWordsHint.Text = goal <= 0
            ? "还没有设每日目标"
            : count >= goal
                ? "今日目标已达成"
                : $"目标 {goal} 字 · 还差 {goal - count} 字";
    }

    private void RefreshHomeTodo()
    {
        if (HomeTodoPanel is null) return;
        var items = _todoStore.Sorted.ToList();
        var total = items.Count;
        var done = items.Count(i => i.Done);
        var remaining = total - done;

        HomeTodoValue.Text = total == 0 ? "0 项" : $"{remaining} 项";
        HomeTodoHint.Text = total == 0
            ? "今天还没有待办"
            : remaining == 0
                ? "全部完成，干得漂亮"
                : $"已完成 {done} 项 · 共 {total} 项";
        HomeTodoChip.Text = $"{done} / {total}";

        var ink = ResBrush("TextPrimaryBrush", Color.FromArgb(0xFF, 0x16, 0x18, 0x1D));
        var faint = ResBrush("TextTertiaryBrush", Color.FromArgb(0x72, 0x16, 0x18, 0x1D));
        var ji = ResBrush("JiBrush", Color.FromArgb(255, 0xC4, 0x2B, 0x1C));

        HomeTodoPanel.Children.Clear();
        const int limit = 5;
        foreach (var item in items.Take(limit))
        {
            var row = new Grid
            {
                ColumnSpacing = 2,
                MinHeight = 36,
                Padding = new Thickness(6, 4, 6, 4)
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var box = new CheckBox
            {
                MinWidth = 0,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -3, 0, 0),
                IsChecked = item.Done,
                DataContext = item
            };
            box.Checked += OnHomeTodoChecked;
            box.Unchecked += OnHomeTodoChecked;
            row.Children.Add(box);

            var metaParts = new List<string>();
            if (item.HasDue) metaParts.Add(item.DueText);
            if (item.HasTags) metaParts.Add(item.TagsText);
            if (item.HasSubTasks) metaParts.Add(item.SubTaskText);

            var textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
            textCol.Children.Add(new TextBlock
            {
                Text = item.Text,
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontSize = 13,
                Foreground = ink,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Opacity = item.Done ? 0.5 : 1
            });
            if (metaParts.Count > 0)
            {
                textCol.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", metaParts),
                    FontFamily = new FontFamily("Segoe UI Variable Text"),
                    FontSize = 10.5,
                    Foreground = item.IsOverdue ? ji : faint,
                    TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Opacity = item.Done ? 0.5 : 1
                });
            }
            Grid.SetColumn(textCol, 1);
            row.Children.Add(textCol);
            HomeTodoPanel.Children.Add(row);
        }

        HomeTodoEmpty.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
        HomeTodoMore.Visibility = total > limit ? Visibility.Visible : Visibility.Collapsed;
        if (total > limit) HomeTodoMore.Content = $"还有 {total - limit} 项，去待办页看全部 ›";
    }

    private void RefreshHomeHabits()
    {
        if (HomeHabitPanel is null) return;
        var active = _habits.Active;
        var today = DateTime.Today;
        var (done, total) = _habits.TodayProgress;

        HomeHabitValue.Text = total == 0 ? "—" : $"{done}/{total}";
        int best = 0;
        foreach (var h in active) best = Math.Max(best, _habits.CurrentStreak(h, today));
        HomeHabitHint.Text = total == 0
            ? "还没有添加习惯"
            : done >= total
                ? $"今天全部完成 · 最长连续 {best} 天"
                : $"最长连续 {best} 天";

        HomeHabitPanel.Children.Clear();
        HomeHabitScroll.Visibility = total == 0 ? Visibility.Collapsed : Visibility.Visible;
        HomeHabitEmpty.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (total == 0) return;

        var accent = AccentRes;
        var accentColor = accent is SolidColorBrush sb ? sb.Color : Color.FromArgb(255, 0x4A, 0x56, 0xD6);
        var ink = ResBrush("TextPrimaryBrush", Color.FromArgb(0xFF, 0x16, 0x18, 0x1D));
        var soft = ResBrush("TextSecondaryBrush", Color.FromArgb(0x9E, 0x16, 0x18, 0x1D));
        var chip = ResBrush("ChipBrush", Color.FromArgb(0x1A, 0x16, 0x18, 0x1D));
        var accentSoft = new SolidColorBrush(Color.FromArgb(0x26, accentColor.R, accentColor.G, accentColor.B));

        foreach (var h in active)
        {
            bool on = HabitStore.IsCheckedOn(h, today);
            var col = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
            col.Children.Add(new TextBlock
            {
                Text = h.Emoji,
                FontSize = 18,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            col.Children.Add(new TextBlock
            {
                Text = h.Name,
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontSize = 10.5,
                Foreground = ink,
                HorizontalAlignment = HorizontalAlignment.Center,
                MaxWidth = 60,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            col.Children.Add(new TextBlock
            {
                Text = on ? "✓ 已打卡" : $"连续 {_habits.CurrentStreak(h, today)} 天",
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontSize = 9.5,
                Foreground = on ? accent : soft,
                HorizontalAlignment = HorizontalAlignment.Center
            });

            var button = new Button
            {
                Content = col,
                Tag = h.Id,
                Width = 68,
                Padding = new Thickness(4, 7, 4, 8),
                CornerRadius = new CornerRadius(10),
                Background = on ? accentSoft : chip,
                BorderBrush = on ? accent : new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(on ? 1.2 : 0),
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            ToolTipService.SetToolTip(button, on ? $"再点一下取消 {h.Name} 今天的打卡" : $"点一下给 {h.Name} 打卡");
            button.Click += OnHomeHabitClick;
            HomeHabitPanel.Children.Add(button);
        }
    }

    private void OnHomeHabitClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;
        var habit = _habits.Active.FirstOrDefault(h => h.Id == id);
        if (habit == null) return;
        var now = _habits.Toggle(id, DateTime.Today);
        RefreshHome();
        if (now) ShowToast("已打卡", $"{habit.Emoji} {habit.Name} · 连续 {_habits.CurrentStreak(habit, DateTime.Today)} 天");
    }

    private void RefreshHomeFocus()
    {
        if (HomeFocusValue is null) return;
        var todayMin = _focusLog.TodayMinutes;
        var weekMin = _focusLog.WeekMinutes;
        var sessions = _focusLog.TotalSessions;
        var defaultMin = Math.Clamp(_settings.FocusMinutes, 5, 180);
        HomeFocusValue.Text = $"{todayMin} 分";
        HomeFocusHint.Text = sessions == 0 ? "还没有专注记录" : $"本周 {weekMin} 分钟 · 累计 {sessions} 次";
        HomeFocusText.Text = _focusRunning
            ? $"专注中 · 还剩 {Math.Max(0, _focusRemaining) / 60:00}:{Math.Max(0, _focusRemaining) % 60:00}"
            : todayMin > 0
                ? $"今天已专注 {todayMin} 分钟 · 再点「开始」来 {defaultMin} 分钟"
                : $"点「开始」来一段 {defaultMin} 分钟的专注";
    }

    private void OnHomeStartFocus(object sender, RoutedEventArgs e)
    {
        if (_focusRunning)
        {
            GoToPage(PageToolsIndex);
            return;
        }
        StartFocus(_settings.FocusMinutes);
        RefreshHomeFocus();
    }

    private void OnHomeTodoChecked(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: TodoItem item } box) return;
        if (box.IsChecked == item.Done) return;
        _todoStore.Toggle(item.Id);
        RenderTodos();
    }

    private void OnHomeTodoKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        AddHomeTodo();
    }

    private void OnHomeAddTodo(object sender, RoutedEventArgs e) => AddHomeTodo();

    private void AddHomeTodo()
    {
        if (_todoStore.Add(HomeTodoInput.Text) == null) return;
        HomeTodoInput.Text = string.Empty;
        RenderTodos();
    }

    private void OnHomeGoTodo(object sender, RoutedEventArgs e) => GoToPage(PageTodoIndex);
    private void OnHomeGoHabits(object sender, RoutedEventArgs e) => GoToPage(PageHabitsIndex);
    private void OnHomeGoTools(object sender, RoutedEventArgs e) => GoToPage(PageToolsIndex);
    private void OnHomeOpenCalendar(object sender, RoutedEventArgs e) => GoToPage(PageCalendarIndex);
    private void OnHomeOpenStats(object sender, RoutedEventArgs e) => GoToPage(PageStatsIndex);
    private void OnHomeOpenSync(object sender, RoutedEventArgs e) => GoToPage(PageSyncIndex);

    // ---------------- 日历 / 习惯 / 同步 联动 ----------------

    private void OnCalendarOpenDay(object? sender, DateTime date)
    {
        if (date.Date == _noteDay.Date)
        {
            GoToPage(PageNoteIndex);
            return;
        }

        if (date.Date == DateTime.Today)
        {
            // 之前可能在首页编辑某个往日，切回今天前先落盘并重新载入今天的便签
            FlushNote();
            LoadNote();
            GoToPage(PageNoteIndex);
            return;
        }

        // 往日补记：切到首页编辑所选日期，保存时仍写回那一天
        FlushNote();
        _noteDay = date.Date;
        _suppressTextChanged = true;
        NoteBox.Text = _noteStore.Load(_noteDay);
        _suppressTextChanged = false;
        NoteCardTitle.Text = $"{_noteDay:M月d日} 便签";
        UpdateWordCount();
        StatusText.Text = $"正在编辑 {_noteDay:yyyy年M月d日} · 自动保存";
        GoToPage(PageNoteIndex);
    }

    private void OnCalendarNoteEdited(object? sender, DateTime date)
    {
        if (_page == PageHistoryIndex) LoadHistory();
    }

    private void OnHabitsChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            RefreshHomeHabits();
            if (_page == PageHabitsIndex) PageHabits.Show();
            if (_page == PageStatsIndex) PageStats.Refresh();
        });
    }

    private void OnFocusChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(RefreshHomeFocus);
    }

    private void OnSyncSynced(object? sender, SyncResult result)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!result.Ok) return;
            if (result.Conflicts > 0)
            {
                ShowToast("同步遇到冲突", $"{result.Conflicts} 个文件两边都改过：本地版本已保留，远处版本存进了冲突文件夹。");
            }
        });
    }

    /// <summary>主窗口右上角的轻提示，几秒后自动收起。</summary>
    private void ShowToast(string title, string detail)
    {
        if (ToastHost is null) return;
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => ShowToast(title, detail));
            return;
        }
        ToastTitleText.Text = title ?? string.Empty;
        ToastBodyText.Text = detail ?? string.Empty;
        ToastBodyText.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;
        ToastHost.Visibility = Visibility.Visible;
        ToastHost.Opacity = 1;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    // ---------------- 历史 ----------------

    private void LoadHistory()
    {
        // 只有真正写过字的日期才算「一天记录」：空文件不该以「（空）」的条目出现在历史里
        _history = _noteStore.Enumerate().Where(n => n.WordCount > 0).ToList();

        var words = _history.Sum(n => n.WordCount);
        HistoryCountText.Text = _history.Count == 0
            ? "还没有历史笔记。"
            : $"共 {_history.Count} 天记录，合计 {words:N0} 字。";

        ApplyHistoryFilter();
    }

    private void ApplyHistoryFilter()
    {
        var filter = _historyFilter;
        var list = string.IsNullOrEmpty(filter)
            ? _history.ToList()
            : _history
                .Where(n => n.Text.Contains(filter, StringComparison.OrdinalIgnoreCase)
                            || n.Preview.Contains(filter, StringComparison.OrdinalIgnoreCase)
                            || n.Date.ToString("yyyy-MM-dd").Contains(filter))
                .ToList();

        var previous = (HistoryList.SelectedItem as NoteDigest)?.Date;
        HistoryList.ItemsSource = list;
        HistoryEmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (list.Count == 0)
        {
            HistoryTitleText.Text = string.IsNullOrEmpty(filter) ? "还没有笔记" : "没有匹配的笔记";
            HistoryMetaText.Text = string.IsNullOrEmpty(filter)
                ? "在便签页写下第一行字，第二天就能在这里翻到。"
                : $"换个关键词试试，当前搜索「{filter}」。";
            HistoryPreviewText.Text = string.Empty;
            return;
        }

        var index = previous.HasValue ? list.FindIndex(n => n.Date == previous.Value) : -1;
        HistoryList.SelectedIndex = index >= 0 ? index : 0;
    }

    private void OnHistorySelected(object sender, SelectionChangedEventArgs e)
    {
        if (HistoryList.SelectedItem is not NoteDigest digest) return;

        HistoryTitleText.Text = $"{digest.Date.Month} 月 {digest.Date.Day} 日";
        HistoryMetaText.Text = string.IsNullOrEmpty(digest.CountText)
            ? $"{digest.Date.Year} 年 · {digest.DayText}"
            : $"{digest.Date.Year} 年 · {digest.DayText} · {digest.CountText}";
        HistoryPreviewText.Text = string.IsNullOrWhiteSpace(digest.Text)
            ? "（这一天没有写东西）"
            : digest.Text;
    }

    private static readonly (int Index, string Name, string Aliases)[] SearchPages =
    {
        (0, "便签", "笔记 写字 首页 工作台 note home"),
        (1, "今日", "一览 黄历 星座 运势 today"),
        (2, "待办", "todo 清单 任务 提醒"),
        (3, "历史", "history 回顾 过去 旧笔记"),
        (4, "AI 助手", "ai 建议 对话 复盘 计划 归置"),
        (5, "工具", "tool 专注 番茄 目标 模板 剪贴板 导出 备份 恢复"),
        (11, "日历", "calendar 热力 月历 补记"),
        (12, "习惯打卡", "habit 打卡 连续 补卡"),
        (13, "统计", "stats 数据 热力图 看板"),
        (14, "同步与迁移", "sync 同步 迁移 导入 导出"),
        (6, "天气与位置", "weather 天气 城市 气温 预报"),
        (7, "显示与外观", "外观 显示 窗口 卡片 小条"),
        (8, "主题", "theme 配色 毛玻璃 深色 浅色"),
        (9, "启动与位置", "startup 开机 启动 自启"),
        (10, "关于", "about 更新 版本 升级 检查更新 卸载 自动更新")
    };

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        _historyFilter = (NavSearchBox.Text ?? string.Empty).Trim();
        if (_page == PageHistoryIndex) ApplyHistoryFilter();
        RebuildSearchHits(_historyFilter);
    }

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            CancelSearch();
            return;
        }
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        if (_searchHits.Count > 0 && SearchPopup.Visibility == Visibility.Visible)
        {
            ExecuteSearchHit(_searchHits[0]);
            return;
        }
        GoToPage(PageHistoryIndex);
        ApplyHistoryFilter();
    }

    private void OnSearchAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        NavSearchBox.Focus(FocusState.Programmatic);
        NavSearchBox.SelectAll();
    }

    private void OnSearchGotFocus(object sender, RoutedEventArgs e)
    {
        var q = (NavSearchBox.Text ?? string.Empty).Trim();
        if (q.Length > 0) RebuildSearchHits(q);
    }

    private async void OnSearchLostFocus(object sender, RoutedEventArgs e)
    {
        await Task.Delay(180);
        if (NavSearchBox.FocusState == FocusState.Unfocused && SearchPopup.Visibility == Visibility.Visible)
        {
            HideSearchPopup();
        }
    }

    private void HideSearchPopup()
    {
        _searchHits.Clear();
        if (SearchPopup is not null) SearchPopup.Visibility = Visibility.Collapsed;
    }

    private void CancelSearch()
    {
        HideSearchPopup();
        NavSearchBox.Text = string.Empty;
        _historyFilter = string.Empty;
        if (_page == PageHistoryIndex) ApplyHistoryFilter();
    }

    private static string SnippetFor(string text, string query)
    {
        var flat = Regex.Replace(text ?? string.Empty, "\\s+", " ").Trim();
        if (flat.Length == 0) return string.Empty;
        var idx = flat.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return flat.Length <= 36 ? flat : flat[..36] + "…";
        int start = Math.Max(0, idx - 12);
        int len = Math.Min(flat.Length - start, query.Length + 30);
        var piece = flat.Substring(start, len);
        return (start > 0 ? "…" : string.Empty) + piece + (start + len < flat.Length ? "…" : string.Empty);
    }

    private void RebuildSearchHits(string raw)
    {
        if (SearchResultsPanel is null) return;
        var q = (raw ?? string.Empty).Trim();
        _searchQuery = q;
        _searchHits.Clear();
        if (q.Length == 0)
        {
            SearchPopup.Visibility = Visibility.Collapsed;
            return;
        }

        int noteLimit = 6;
        foreach (var n in _history.OrderByDescending(n => n.Date))
        {
            var hay = n.Text + " " + n.Date.ToString("yyyy-MM-dd") + " " + n.Date.ToString("M月d日");
            if (hay.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
            _searchHits.Add(new SearchHit
            {
                Kind = "note",
                Glyph = "\uE70F",
                Title = $"{n.Date:M月d日} 便签 · {n.WordCount} 字",
                Detail = SnippetFor(n.Text, q),
                Date = n.Date
            });
            if (--noteLimit <= 0) break;
        }

        int todoLimit = 4;
        foreach (var t in _todoStore.Sorted)
        {
            bool tagHit = t.Tags is { Count: > 0 } && t.Tags.Any(tag => tag.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
            if (t.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && !tagHit) continue;
            var tags = t.Tags is { Count: > 0 } ? " · #" + string.Join(" #", t.Tags) : string.Empty;
            var state = t.Done ? "已完成" : t.IsOverdue ? "已逾期" : "未完成";
            _searchHits.Add(new SearchHit
            {
                Kind = "todo",
                Glyph = "\uE73A",
                Title = (t.Done ? "✓ " : string.Empty) + t.Text,
                Detail = $"今日待办 · {state}{tags}"
            });
            if (--todoLimit <= 0) break;
        }

        int habitLimit = 3;
        foreach (var h in _habits.Active)
        {
            if (h.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
            _searchHits.Add(new SearchHit
            {
                Kind = "habit",
                Glyph = "\uE735",
                Title = $"{h.Emoji} {h.Name}",
                Detail = $"习惯打卡 · 连续 {_habits.CurrentStreak(h, DateTime.Today)} 天"
            });
            if (--habitLimit <= 0) break;
        }

        int pageLimit = 4;
        foreach (var p in SearchPages)
        {
            if (p.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                && p.Aliases.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
            _searchHits.Add(new SearchHit
            {
                Kind = "page",
                Glyph = "\uE8A9",
                Title = p.Name,
                Detail = "打开页面",
                PageIndex = p.Index
            });
            if (--pageLimit <= 0) break;
        }

        RenderSearchPopup();
    }

    private void RenderSearchPopup()
    {
        SearchResultsPanel.Children.Clear();
        var ink = ResBrush("TextPrimaryBrush", Color.FromArgb(0xFF, 0x16, 0x18, 0x1D));
        var soft = ResBrush("TextSecondaryBrush", Color.FromArgb(0x9E, 0x16, 0x18, 0x1D));
        var faint = ResBrush("TextTertiaryBrush", Color.FromArgb(0x72, 0x16, 0x18, 0x1D));
        var accent = AccentRes;
        var chip = ResBrush("ChipBrush", Color.FromArgb(0x1A, 0x16, 0x18, 0x1D));
        var clear = new SolidColorBrush(Colors.Transparent);

        if (_searchHits.Count == 0)
        {
            SearchPopupHint.Text = $"没有找到与「{_searchQuery}」相关的便签、待办、习惯或功能";
            SearchResultsPanel.Children.Add(new TextBlock
            {
                Text = "换个关键词试试，比如「会议」「统计」「备份」「主题」",
                Margin = new Thickness(8, 4, 8, 10),
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontSize = 12,
                Foreground = faint,
                TextWrapping = TextWrapping.Wrap
            });
            SearchPopup.Visibility = Visibility.Visible;
            return;
        }

        SearchPopupHint.Text = $"找到 {_searchHits.Count} 条 · Enter 打开第一条 · Esc 关闭";
        for (int i = 0; i < _searchHits.Count; i++)
        {
            var hit = _searchHits[i];
            var grid = new Grid { ColumnSpacing = 10 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var icon = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(8),
                Background = chip,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new FontIcon { Glyph = hit.Glyph, FontSize = 12, Foreground = accent }
            };
            grid.Children.Add(icon);

            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
            texts.Children.Add(new TextBlock
            {
                Text = hit.Title,
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = ink,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1
            });
            texts.Children.Add(new TextBlock
            {
                Text = hit.Detail,
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontSize = 11.5,
                Foreground = soft,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1
            });
            Grid.SetColumn(texts, 1);
            grid.Children.Add(texts);

            var row = new Border
            {
                Tag = i,
                Padding = new Thickness(8, 6, 8, 6),
                CornerRadius = new CornerRadius(8),
                Background = clear,
                Child = grid
            };
            row.PointerEntered += (s, _) => { if (s is Border b) b.Background = chip; };
            row.PointerExited += (s, _) => { if (s is Border b) b.Background = clear; };
            row.Tapped += OnSearchHitTapped;
            SearchResultsPanel.Children.Add(row);
        }
        SearchPopup.Visibility = Visibility.Visible;
    }

    private void OnSearchHitTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int index } && index >= 0 && index < _searchHits.Count)
        {
            ExecuteSearchHit(_searchHits[index]);
        }
    }

    private void ExecuteSearchHit(SearchHit hit)
    {
        HideSearchPopup();
        NavSearchBox.Text = string.Empty;
        _historyFilter = string.Empty;
        switch (hit.Kind)
        {
            case "note":
                GoToPage(PageHistoryIndex);
                if (hit.Date.HasValue)
                {
                    var digest = _history.FirstOrDefault(n => n.Date == hit.Date.Value);
                    if (digest != null)
                    {
                        HistoryList.SelectedItem = digest;
                        HistoryList.ScrollIntoView(digest);
                    }
                }
                break;
            case "todo":
                GoToPage(PageTodoIndex);
                break;
            case "habit":
                GoToPage(PageHabitsIndex);
                break;
            case "page":
                if (hit.PageIndex >= 0) GoToPage(hit.PageIndex);
                break;
        }
    }

    // ---------------- AI ----------------

    private sealed class StoredChatMessage
    {
        public string Role { get; set; } = "user";
        public string Content { get; set; } = string.Empty;
        public DateTime Time { get; set; }
    }

    private sealed class StoredChat
    {
        public string Date { get; set; } = string.Empty;
        public List<StoredChatMessage> Messages { get; set; } = new();
    }

    private static readonly JsonSerializerOptions ChatJson = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    private void SeedAiBrief()
    {
        if (!_settings.AiEnabled)
        {
            AiBriefText.Text = "AI 建议已关闭。打开下方开关后，这里会结合天气、星座、待办和笔记生成一条建议。";
            AiBriefMetaText.Text = string.Empty;
            UpdateAiAvailability();
            return;
        }

        var cached = _ai.PeekCache();
        if (cached is not null && !string.IsNullOrWhiteSpace(cached.Text))
        {
            AiBriefText.Text = cached.Text;
            AiBriefMetaText.Text = $"{cached.SourceText} · {cached.CreatedAt:HH:mm} 生成";
        }

        UpdateAiAvailability();
    }

    private async Task RefreshAiBriefAsync(bool force)
    {
        if (!_settings.AiEnabled)
        {
            AiBriefText.Text = "AI 建议已关闭。打开下方开关后，这里会结合天气、星座、待办和笔记生成一条建议。";
            AiBriefMetaText.Text = string.Empty;
            AiBriefRefreshButton.IsEnabled = false;
            return;
        }

        if (_briefBusy) return;
        _briefBusy = true;
        AiBriefRefreshButton.IsEnabled = false;
        AiBriefMetaText.Text = force ? "正在重新生成…" : "正在整理今天的天气、待办和笔记…";

        _briefCts?.Cancel();
        _briefCts?.Dispose();
        _briefCts = new CancellationTokenSource();

        try
        {
            var brief = await _ai.GetBriefAsync(force, _briefCts.Token);
            AiBriefText.Text = brief.Text;
            AiBriefMetaText.Text = $"{brief.SourceText} · {brief.CreatedAt:HH:mm} 生成";
        }
        catch (OperationCanceledException)
        {
            // 页面关闭或连续刷新，忽略
        }
        catch (Exception ex)
        {
            AiBriefText.Text = "生成建议时出错：" + ex.Message;
            AiBriefMetaText.Text = string.Empty;
        }
        finally
        {
            _briefBusy = false;
            AiBriefRefreshButton.IsEnabled = true;
        }
    }

    private async void OnRefreshAiBrief(object sender, RoutedEventArgs e) => await RefreshAiBriefAsync(true);

    private void OnAiToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressSettingsEvents) return;
        var on = AiSwitch.IsOn;
        if (on == _settings.AiEnabled) return;

        _settingsService.Update(s => s.AiEnabled = on);
        UpdateAiAvailability();
        App.Current.ApplySettingsToWindows();

        if (on)
        {
            _ = RefreshAiBriefAsync(false);
            _ = RefreshAgendaAsync(false);
            _ = RefreshWeekAsync(false);
        }
        else
        {
            AiBriefText.Text = "AI 建议已关闭。打开上方开关后，这里会结合天气、星座、待办和笔记生成一条建议。";
            AiBriefMetaText.Text = string.Empty;
            AiOrganizeCard.Visibility = Visibility.Collapsed;
        }
    }

    private void OnAiProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSettingsEvents) return;

        var mode = AiProviderCombo.SelectedIndex switch
        {
            2 => "custom",
            1 => "preset",
            _ => "builtin"
        };

        AiCustomPanel.Visibility = mode == "custom" ? Visibility.Visible : Visibility.Collapsed;
        AiPresetPanel.Visibility = mode == "preset" ? Visibility.Visible : Visibility.Collapsed;

        if (mode != _settings.AiProvider)
        {
            _settingsService.Update(s => s.AiProvider = mode);
            _ = RefreshAiBriefAsync(true);
            App.Current.ApplySettingsToWindows();
        }

        AiTestText.Text = mode switch
        {
            "custom" => "填好地址和密钥后点「保存并测试」，会按顺序试每条线路。",
            "preset" => "选一家、填上免费 key 就能用；额度用完会自动退回内置线路。",
            _ => "内置两条免费线路，一条不通会自动换下一条。"
        };
        UpdateAiRouteText();
    }

    private void OnPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSettingsEvents || AiPresetCombo.SelectedIndex < 0) return;
        if (AiPresetCombo.SelectedIndex >= AiService.Presets.Count) return;

        var preset = AiService.Presets[AiPresetCombo.SelectedIndex];
        _settingsService.Update(s => s.AiPreset = preset.Id);

        _suppressSettingsEvents = true;
        AiPresetModelBox.Text = preset.Model;
        _suppressSettingsEvents = false;
        _settingsService.Update(s => s.AiPresetModel = preset.Model);

        AiPresetHint.Text = $"默认模型 {preset.Model}，额度用完会自动退回内置线路。";
        AiPresetKeyHint.Text = $"没有 key 可以去 {preset.ApplyUrl} 免费申请；key 只写进本机的 settings.json。";
        UpdateAiRouteText();
        _ = RefreshAiBriefAsync(true);
    }

    private async void OnSaveAiSettings(object sender, RoutedEventArgs e)
    {
        var mode = AiProviderCombo.SelectedIndex switch
        {
            2 => "custom",
            1 => "preset",
            _ => "builtin"
        };

        var preset = AiPresetCombo.SelectedIndex >= 0 && AiPresetCombo.SelectedIndex < AiService.Presets.Count
            ? AiService.Presets[AiPresetCombo.SelectedIndex]
            : AiService.Presets[0];

        _settingsService.Update(s =>
        {
            s.AiProvider = mode;
            if (mode == "preset")
            {
                s.AiPreset = preset.Id;
                s.AiPresetKey = AiPresetKeyBox.Password ?? string.Empty;
                s.AiPresetModel = (AiPresetModelBox.Text ?? string.Empty).Trim();
            }
            else if (mode == "custom")
            {
                s.AiBaseUrl = (AiBaseUrlBox.Text ?? string.Empty).Trim();
                s.AiApiKey = AiKeyBox.Password ?? string.Empty;
                s.AiModel = (AiModelBox.Text ?? string.Empty).Trim();
            }
        });

        AiTestButton.IsEnabled = false;
        AiProbeButton.IsEnabled = false;
        AiTestText.Text = "正在按顺序测试线路…";

        var results = await _ai.ProbeAllAsync();
        AiTestText.Text = results.Count == 0
            ? "没有可用的线路。"
            : string.Join("\n", results.Select(r => (r.Ok ? "✓ " : "✕ ") + r.Line));

        AiTestButton.IsEnabled = true;
        AiProbeButton.IsEnabled = true;
        UpdateAiRouteText();

        if (results.Any(r => r.Ok)) _ = RefreshAiBriefAsync(true);
        App.Current.ApplySettingsToWindows();
    }

    private async void OnProbeAllRoutes(object sender, RoutedEventArgs e)
    {
        AiProbeButton.IsEnabled = false;
        AiTestButton.IsEnabled = false;
        AiTestText.Text = "正在逐条测速…";

        var results = await _ai.ProbeAllAsync();
        AiTestText.Text = results.Count == 0
            ? "没有可用的线路。"
            : string.Join("\n", results.Select(r => (r.Ok ? "✓ " : "✕ ") + r.Line));

        AiProbeButton.IsEnabled = true;
        AiTestButton.IsEnabled = true;
        UpdateAiRouteText();
    }

    private void UpdateAiRouteText()
    {
        if (AiRouteText is null) return;
        var summary = _ai.RouteSummary;
        AiRouteText.Text = string.IsNullOrWhiteSpace(_ai.LastError)
            ? summary
            : summary + "\n最近一次失败：" + _ai.LastError;
    }

    private void OnInsertBriefToNote(object sender, RoutedEventArgs e)
    {
        var text = (AiBriefText.Text ?? string.Empty).Trim();
        if (text.Length == 0 || text.StartsWith("AI 建议已关闭", StringComparison.Ordinal))
        {
            AiTestText.Text = "还没有可写入的建议。";
            return;
        }

        var current = (NoteBox.Text ?? string.Empty).TrimEnd();
        NoteBox.Text = current + (current.Length > 0 ? "\r" : string.Empty) + "✦ " + text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r");
        FlushNote();
        UpdateWordCount();
        AiTestText.Text = "已把这条建议写进今天的便签。";
    }

    private void OnQuickAsk(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string prompt }) return;
        if (!_settings.AiEnabled)
        {
            AiTestText.Text = "AI 建议已关闭，先在上面打开开关。";
            return;
        }

        ChatInput.Text = prompt;
        _ = SendChatAsync();
    }

    private void OnClearChat(object sender, RoutedEventArgs e)
    {
        if (_chatBubbles.Count == 0)
        {
            AiTestText.Text = "今天还没有对话记录。";
            return;
        }

        _chatStore.Clear();
        _chatBubbles.Clear();
        SaveChat();
        UpdateChatEmpty();
        AiTestText.Text = "今天的对话已清空。";
    }

    private void UpdateAiAvailability()
    {
        var on = _settings.AiEnabled;
        ChatInput.IsEnabled = on;
        ChatSendButton.IsEnabled = on && !_chatBusy;
        AiBriefRefreshButton.IsEnabled = on && !_briefBusy;
        AiBriefInsertButton.IsEnabled = on;
        AiCustomPanel.Visibility = AiProviderCombo.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        AiPresetPanel.Visibility = AiProviderCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;

        if (AgendaRefreshButton is not null) AgendaRefreshButton.IsEnabled = on;
        if (WeekRefreshButton is not null) WeekRefreshButton.IsEnabled = on;
        if (WeekInsertButton is not null) WeekInsertButton.IsEnabled = on;
    }

    private void OnChatInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        _ = SendChatAsync();
    }

    private async void OnSendChat(object sender, RoutedEventArgs e) => await SendChatAsync();

    private async Task SendChatAsync()
    {
        if (_chatBusy) return;
        if (!_settings.AiEnabled)
        {
            AiTestText.Text = "AI 建议已关闭，先在上方打开开关。";
            return;
        }

        var text = (ChatInput.Text ?? string.Empty).Trim();
        if (text.Length == 0) return;

        ChatInput.Text = string.Empty;
        FlushNote();
        _chatBusy = true;
        ChatSendButton.IsEnabled = false;

        var now = DateTime.Now;
        _chatStore.Add(new StoredChatMessage { Role = "user", Content = text, Time = now });
        _chatBubbles.Add(MakeBubble(text, true, now));
        UpdateChatEmpty();
        SaveChat();

        var thinking = MakeBubble("正在想…", false);
        _chatBubbles.Add(thinking);
        ScrollChatToEnd();

        try
        {
            var history = _chatStore
                .Select(m => new AiMessage { Role = m.Role, Content = m.Content })
                .TakeLast(12)
                .ToList();

            var reply = (await _ai.ChatAsync(history)).Trim();
            if (reply.Length == 0) reply = "这次没拿到回复，稍后再问一次试试。";

            thinking.Text = reply;
            _chatStore.Add(new StoredChatMessage { Role = "assistant", Content = reply, Time = DateTime.Now });
            SaveChat();
        }
        catch (Exception ex)
        {
            thinking.Text = "这次没连上：" + ex.Message + "\n也可以在下面「AI 设置」换成自己的接口，或过一会儿再试。";
        }
        finally
        {
            _chatBusy = false;
            ChatSendButton.IsEnabled = _settings.AiEnabled;
            ScrollChatToEnd();
        }
    }

    private ChatBubble MakeBubble(string text, bool isUser, DateTime? time = null)
    {
        var dark = IsDarkNow();
        var accent = Root.Resources.TryGetValue("AccentBrush", out var value) && value is SolidColorBrush brush
            ? brush.Color
            : Color.FromArgb(0xFF, 0x4A, 0x56, 0xD6);

        var bubbleColor = isUser
            ? Color.FromArgb(0x24, accent.R, accent.G, accent.B)
            : dark
                ? Color.FromArgb(0xFF, 0x26, 0x28, 0x30)
                : Color.FromArgb(0xFF, 0xF3, 0xF4, 0xF8);

        var textColor = dark
            ? Color.FromArgb(0xFF, 0xF3, 0xF4, 0xF7)
            : Color.FromArgb(0xFF, 0x16, 0x18, 0x1D);

        var stamp = (time ?? DateTime.Now).ToString("HH:mm");
        return new ChatBubble
        {
            Text = text,
            IsUser = isUser,
            Author = isUser ? $"我 · {stamp}" : $"AI · {stamp}",
            BubbleBrush = new SolidColorBrush(bubbleColor),
            TextBrush = new SolidColorBrush(textColor)
        };
    }

    private void UpdateChatEmpty()
    {
        if (ChatEmptyText is null) return;
        ChatEmptyText.Visibility = _chatBubbles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ScrollChatToEnd()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            try { ChatScroll.ChangeView(null, ChatScroll.ScrollableHeight, null, true); }
            catch { /* 布局尚未完成 */ }
        });
    }

    private void LoadChat()
    {
        try
        {
            if (!File.Exists(_chatPath)) return;

            var stored = JsonSerializer.Deserialize<StoredChat>(File.ReadAllText(_chatPath), ChatJson);
            if (stored is null || stored.Date != DateTime.Today.ToString("yyyy-MM-dd")) return;

            foreach (var message in stored.Messages.TakeLast(40))
            {
                if (string.IsNullOrWhiteSpace(message.Content)) continue;
                _chatStore.Add(message);
                _chatBubbles.Add(MakeBubble(message.Content, message.Role == "user", message.Time));
            }

            UpdateChatEmpty();
            ScrollChatToEnd();
        }
        catch (Exception ex)
        {
            Log.Error("ai chat load", ex);
        }
    }

    private void SaveChat()
    {
        try
        {
            var payload = new StoredChat
            {
                Date = DateTime.Today.ToString("yyyy-MM-dd"),
                Messages = _chatStore.TakeLast(60).ToList()
            };
            var tmp = _chatPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(payload, ChatJson), new UTF8Encoding(false));
            File.Move(tmp, _chatPath, true);
        }
        catch (Exception ex)
        {
            Log.Error("ai chat save", ex);
        }
    }

    // ---------------- AI：归置 / 今日计划 / 周复盘 / 历史检索 / 任务拆解 ----------------

    private static CancellationTokenSource NewCts(ref CancellationTokenSource? field)
    {
        field?.Cancel();
        field?.Dispose();
        field = new CancellationTokenSource();
        return field;
    }

    private void OnOrganizeNote(object sender, RoutedEventArgs e) => _ = OrganizeNoteAsync();

    private async Task OrganizeNoteAsync()
    {
        FlushNote();
        AiOrganizeCard.Visibility = Visibility.Visible;
        AiOrganizeStatus.Text = string.Empty;

        if (!_settings.AiEnabled)
        {
            AiOrganizeMeta.Text = "AI 已关闭";
            AiOrganizeSummary.Text = "去「AI 助手」页打开开关，这里就能把便签拆成要点与待办。";
            AiMoodText.Text = "心情 · —";
            AiPointsPanel.Visibility = Visibility.Collapsed;
            AiTodoPanel.Visibility = Visibility.Collapsed;
            AiSparkPanel.Visibility = Visibility.Collapsed;
            return;
        }

        var text = NoteBox.Text ?? string.Empty;
        if (text.Trim().Length == 0)
        {
            AiOrganizeMeta.Text = "还没有内容";
            AiOrganizeSummary.Text = "今天的便签还是空的，先写两行再归置。";
            AiMoodText.Text = "心情 · 空白";
            AiPointsPanel.Visibility = Visibility.Collapsed;
            AiTodoPanel.Visibility = Visibility.Collapsed;
            AiSparkPanel.Visibility = Visibility.Collapsed;
            return;
        }

        if (_organizeBusy) return;
        _organizeBusy = true;
        AiOrganizeButton.IsEnabled = false;
        AiOrganizeAgainButton.IsEnabled = false;
        AiOrganizeMeta.Text = "整理中…";
        AiOrganizeSummary.Text = "正在读今天的便签…";

        var cts = NewCts(ref _organizeCts);
        try
        {
            var result = await _insight.OrganizeAsync(text, _organized is not null, cts.Token);
            if (cts.IsCancellationRequested) return;
            _organized = result;
            RenderOrganize(result);
        }
        catch (OperationCanceledException)
        {
            // 换了内容或关窗，忽略
        }
        catch (Exception ex)
        {
            AiOrganizeMeta.Text = "没整理成";
            AiOrganizeSummary.Text = "这次出错：" + ex.Message;
        }
        finally
        {
            _organizeBusy = false;
            AiOrganizeButton.IsEnabled = true;
            AiOrganizeAgainButton.IsEnabled = true;
        }
    }

    private void RenderOrganize(OrganizeResult result)
    {
        AiMoodText.Text = "心情 · " + (string.IsNullOrWhiteSpace(result.Mood) ? "平静" : result.Mood);
        AiOrganizeSummary.Text = string.IsNullOrWhiteSpace(result.Summary) ? "（没有摘要）" : result.Summary;

        AiPointsList.ItemsSource = null;
        AiPointsList.ItemsSource = result.Points;
        AiPointsPanel.Visibility = result.Points.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        AiTodoList.ItemsSource = null;
        AiTodoList.ItemsSource = result.Todos;
        AiTodoPanel.Visibility = result.Todos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AiAddTodosButton.IsEnabled = result.Todos.Count > 0;

        AiSparkList.ItemsSource = null;
        AiSparkList.ItemsSource = result.Sparks;
        AiSparkPanel.Visibility = result.Sparks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        AiOrganizeMeta.Text = $"{result.Source} · {result.CreatedAt:HH:mm} 归置";
        AiOrganizeStatus.Text = result.FromLocal
            ? "接口暂时不通，先用本地规则整理；过会儿再点「重新归置」也可以。"
            : "勾掉不想加的，再点「全部加入」。";
    }

    private void OnAddOrganizedTodos(object sender, RoutedEventArgs e)
    {
        if (_organized is null) return;

        var picked = _organized.Todos.Where(t => t.Checked).ToList();
        if (picked.Count == 0)
        {
            AiOrganizeStatus.Text = "没有勾选的项。";
            return;
        }

        var added = 0;
        foreach (var todo in picked)
        {
            if (_todoStore.Today.Any(t => t.Text == todo.Text)) continue;
            var prefix = todo.Priority >= 2 ? "!!" : todo.Priority == 1 ? "!" : string.Empty;
            if (_todoStore.Add(prefix + todo.Text) is not null) added++;
        }

        foreach (var todo in picked) todo.Checked = false;
        RenderTodos();
        AiTodoList.ItemsSource = null;
        AiTodoList.ItemsSource = _organized.Todos.ToList();
        AiOrganizeStatus.Text = added == 0
            ? "这几条已经在待办里了。"
            : $"已加入 {added} 项待办。";
    }

    private string BuildOrganizeNote()
    {
        if (_organized is null) return string.Empty;

        var lines = new List<string> { $"【AI 归置 · {DateTime.Now:HH:mm}】" };
        if (!string.IsNullOrWhiteSpace(_organized.Summary)) lines.Add("摘要：" + _organized.Summary);
        if (!string.IsNullOrWhiteSpace(_organized.Mood)) lines.Add("心情：" + _organized.Mood);

        if (_organized.Points.Count > 0)
        {
            lines.Add("要点：");
            lines.AddRange(_organized.Points.Select(p => "- " + p));
        }

        if (_organized.Todos.Count > 0)
        {
            lines.Add("待办：");
            lines.AddRange(_organized.Todos.Select(t => "- " + t.DisplayText));
        }

        if (_organized.Sparks.Count > 0)
        {
            lines.Add("灵感：");
            lines.AddRange(_organized.Sparks.Select(s => "- " + s));
        }

        return string.Join("\n", lines).Replace("\n", "\r");
    }

    private void OnAppendOrganized(object sender, RoutedEventArgs e)
    {
        var block = BuildOrganizeNote();
        if (block.Length == 0)
        {
            AiOrganizeStatus.Text = "还没有归置结果。";
            return;
        }

        var current = (NoteBox.Text ?? string.Empty).TrimEnd();
        NoteBox.Text = current + (current.Length > 0 ? "\r\r" : string.Empty) + block;
        FlushNote();
        UpdateWordCount();
        AiOrganizeStatus.Text = "已追加到便签末尾。";
    }

    private void OnReplaceNoteWithOrganized(object sender, RoutedEventArgs e)
    {
        var block = BuildOrganizeNote();
        if (block.Length == 0)
        {
            AiOrganizeStatus.Text = "还没有归置结果。";
            return;
        }

        NoteBox.Text = block;
        FlushNote();
        UpdateWordCount();
        AiOrganizeStatus.Text = "已换成整理版；手滑了可以按 Ctrl+Z 撤销。";
    }

    private void OnCloseOrganize(object sender, RoutedEventArgs e)
        => AiOrganizeCard.Visibility = Visibility.Collapsed;

    // ---------------- AI：今日计划 ----------------

    private async void OnRefreshAgenda(object sender, RoutedEventArgs e) => await RefreshAgendaAsync(true);

    private async Task RefreshAgendaAsync(bool force)
    {
        if (AgendaList is null) return;

        if (!_settings.AiEnabled)
        {
            _agenda = null;
            AgendaList.ItemsSource = null;
            AgendaHeadline.Text = "AI 已关闭";
            AgendaEmptyText.Text = "去「AI 助手」页打开开关，这里会按待办和当前时间排一份计划。";
            AgendaEmptyText.Visibility = Visibility.Visible;
            AgendaMeta.Text = string.Empty;
            AgendaRefreshButton.IsEnabled = false;
            return;
        }

        AgendaRefreshButton.IsEnabled = true;
        if (_agendaBusy) return;
        _agendaBusy = true;
        AgendaRefreshButton.IsEnabled = false;
        if (_agenda is null) AgendaHeadline.Text = "正在按待办和天气排今天的时间…";

        var cts = NewCts(ref _agendaCts);
        try
        {
            var agenda = await _insight.AgendaAsync(force, cts.Token);
            if (cts.IsCancellationRequested) return;
            _agenda = agenda;
            RenderAgenda();
        }
        catch (OperationCanceledException)
        {
            // ignore
        }
        catch (Exception ex)
        {
            AgendaHeadline.Text = "这次没排成：" + ex.Message;
        }
        finally
        {
            _agendaBusy = false;
            AgendaRefreshButton.IsEnabled = _settings.AiEnabled;
        }
    }

    private void RenderAgenda()
    {
        if (_agenda is null) return;

        AgendaHeadline.Text = string.IsNullOrWhiteSpace(_agenda.Headline) ? "今天的节奏" : _agenda.Headline;
        AgendaList.ItemsSource = null;
        AgendaList.ItemsSource = _agenda.Items.ToList();
        AgendaEmptyText.Text = "还没有排上计划，点「重新规划」让 AI 按待办排一遍。";
        AgendaEmptyText.Visibility = _agenda.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AgendaMeta.Text = $"{_agenda.Source} · {_agenda.CreatedAt:HH:mm} 排好 · 勾掉一块就是走完一块";
    }

    private void OnAgendaChecked(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: AgendaItem item } box || _agenda is null) return;

        var done = box.IsChecked == true;
        if (done == item.Done) return;

        item.Done = done;
        _insight.SaveAgendaState(_agenda);
        AgendaList.ItemsSource = null;
        AgendaList.ItemsSource = _agenda.Items.ToList();
    }

    // ---------------- AI：本周复盘 ----------------

    private async void OnRefreshWeek(object sender, RoutedEventArgs e) => await RefreshWeekAsync(true);

    private async Task RefreshWeekAsync(bool force)
    {
        if (WeekCard is null) return;

        if (!_settings.AiEnabled)
        {
            _week = null;
            WeekHeadline.Text = "AI 已关闭";
            WeekReviewText.Text = "在下面的 AI 设置里打开开关，这里会翻最近 7 天的笔记，写一份复盘。";
            WeekMetaText.Text = string.Empty;
            WeekBarsList.ItemsSource = null;
            WeekStatDays.Text = "—";
            WeekStatWords.Text = "—";
            WeekStatStreak.Text = "—";
            WeekStatRate.Text = "—";
            WeekRefreshButton.IsEnabled = false;
            WeekInsertButton.IsEnabled = false;
            return;
        }

        if (_weekBusy) return;
        _weekBusy = true;
        WeekRefreshButton.IsEnabled = false;
        if (_week is null) WeekReviewText.Text = "正在翻最近 7 天的笔记…";

        var cts = NewCts(ref _weekCts);
        try
        {
            var review = await _insight.WeeklyAsync(force, cts.Token);
            if (cts.IsCancellationRequested) return;
            _week = review;
            RenderWeek(review);
        }
        catch (OperationCanceledException)
        {
            // ignore
        }
        catch (Exception ex)
        {
            WeekReviewText.Text = "这次没写成：" + ex.Message;
        }
        finally
        {
            _weekBusy = false;
            WeekRefreshButton.IsEnabled = _settings.AiEnabled;
            WeekInsertButton.IsEnabled = _settings.AiEnabled;
        }
    }

    private void RenderWeek(WeekReview review)
    {
        WeekHeadline.Text = review.Headline;
        WeekStatDays.Text = $"{review.Stats.WrittenDays} 天";
        WeekStatWords.Text = review.Stats.TotalWords >= 1000
            ? $"{review.Stats.TotalWords / 1000.0:0.#}k"
            : $"{review.Stats.TotalWords}";
        WeekStatStreak.Text = $"{review.Stats.StreakDays} 天";
        WeekStatRate.Text = review.Stats.TodoTotal == 0 ? "—" : $"{review.Stats.DoneRate:0}%";

        WeekBarsList.ItemsSource = null;
        WeekBarsList.ItemsSource = review.Stats.Bars;
        WeekReviewText.Text = review.Text;
        WeekMetaText.Text = $"{review.Source} · {review.CreatedAt:HH:mm} 生成";
    }

    private void OnInsertWeekToNote(object sender, RoutedEventArgs e)
    {
        if (_week is null)
        {
            WeekMetaText.Text = "还没有复盘内容。";
            return;
        }

        var block = $"【AI 复盘 · {DateTime.Now:M 月 d 日}】{_week.Headline}\n{_week.Text}".Replace("\n", "\r");
        var current = (NoteBox.Text ?? string.Empty).TrimEnd();
        NoteBox.Text = current + (current.Length > 0 ? "\r\r" : string.Empty) + block;
        FlushNote();
        UpdateWordCount();
        WeekMetaText.Text = "已写进今天的便签。";
    }

    // ---------------- AI：历史检索 ----------------

    private async void OnAskHistory(object sender, RoutedEventArgs e) => await AskHistoryAsync();

    private void OnHistoryAskKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        _ = AskHistoryAsync();
    }

    private async Task AskHistoryAsync()
    {
        var query = (HistoryAskBox.Text ?? string.Empty).Trim();
        if (query.Length == 0)
        {
            HistoryAskBox.Focus(FocusState.Programmatic);
            return;
        }

        FlushNote();
        if (_askBusy) return;
        _askBusy = true;
        HistoryAskButton.IsEnabled = false;
        HistoryAnswerDivider.Visibility = Visibility.Visible;
        HistoryAnswerBody.Visibility = Visibility.Visible;
        HistoryAnswerText.Text = "正在翻这几天的笔记…";
        HistoryHitList.ItemsSource = null;
        HistoryAnswerMeta.Text = string.Empty;

        var cts = NewCts(ref _askCts);
        try
        {
            var answer = await _insight.AskHistoryAsync(query, cts.Token);
            if (cts.IsCancellationRequested) return;

            HistoryAnswerText.Text = answer.Answer;
            HistoryHitList.ItemsSource = null;
            HistoryHitList.ItemsSource = answer.Hits;
            HistoryAnswerMeta.Text = answer.Hits.Count == 0
                ? $"{answer.Source} · 没有命中"
                : $"{answer.Source} · 命中 {answer.Hits.Count} 天 · 点日期跳到那一天";
        }
        catch (OperationCanceledException)
        {
            // ignore
        }
        catch (Exception ex)
        {
            HistoryAnswerText.Text = "这次没查到：" + ex.Message;
        }
        finally
        {
            _askBusy = false;
            HistoryAskButton.IsEnabled = true;
        }
    }

    private void OnHistoryAskChip(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string query }) return;
        HistoryAskBox.Text = query;
        _ = AskHistoryAsync();
    }

    private void OnClearHistoryAsk(object sender, RoutedEventArgs e)
    {
        HistoryAskBox.Text = string.Empty;
        HistoryAnswerDivider.Visibility = Visibility.Collapsed;
        HistoryAnswerBody.Visibility = Visibility.Collapsed;
        HistoryHitList.ItemsSource = null;
        HistoryAnswerText.Text = string.Empty;
        HistoryAnswerMeta.Text = string.Empty;
    }

    private void OnHistoryHitClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SearchHit hit }) return;

        _historyFilter = string.Empty;
        NavSearchBox.Text = string.Empty;
        ApplyHistoryFilter();

        if (HistoryList.ItemsSource is IEnumerable<NoteDigest> list)
        {
            var index = list.ToList().FindIndex(n => n.Date == hit.Date);
            if (index < 0) return;
            HistoryList.SelectedIndex = index;
            HistoryList.ScrollIntoView(HistoryList.Items[index]);
        }
    }

    // ---------------- AI：任务拆解 ----------------

    private async void OnBreakdownTodo(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TodoRowView row }) return;
        var item = row.Item;

        TodoBreakCard.Visibility = Visibility.Visible;
        TodoBreakTask.Text = item.Text;
        TodoBreakList.ItemsSource = null;
        TodoBreakAddButton.IsEnabled = false;

        if (!_settings.AiEnabled)
        {
            TodoBreakTask.Text = item.Text + " · AI 已关闭";
            return;
        }

        if (_breakdownBusy) return;
        _breakdownBusy = true;

        var cts = NewCts(ref _breakdownCts);
        try
        {
            var result = await _insight.BreakdownAsync(item.Text, cts.Token);
            if (cts.IsCancellationRequested) return;

            _breakdown = result;
            TodoBreakTask.Text = $"{item.Text} · {result.Source}";
            TodoBreakList.ItemsSource = result.Steps;
            TodoBreakAddButton.IsEnabled = result.Steps.Count > 0;
        }
        catch (OperationCanceledException)
        {
            // ignore
        }
        catch (Exception ex)
        {
            TodoBreakTask.Text = "这次没拆成：" + ex.Message;
        }
        finally
        {
            _breakdownBusy = false;
        }
    }

    private void OnAddBreakdownSteps(object sender, RoutedEventArgs e)
    {
        if (_breakdown is null) return;

        var steps = _breakdown.Steps.Where(s => s.Checked).ToList();
        if (steps.Count == 0)
        {
            TodoBreakTask.Text = "没有勾选的步骤。";
            return;
        }

        foreach (var step in steps) _todoStore.Add("↳ " + step.Text);
        RenderTodos();
        TodoBreakCard.Visibility = Visibility.Collapsed;
        TodoBreakList.ItemsSource = null;
        _breakdown = null;
    }

    private void OnCloseBreakdown(object sender, RoutedEventArgs e)
    {
        TodoBreakCard.Visibility = Visibility.Collapsed;
        TodoBreakList.ItemsSource = null;
        _breakdown = null;
    }

    // ---------------- AI：命令面板（Ctrl+J） ----------------

    private static readonly (string Key, int Page, string Name)[] PalettePages =
    {
        ("便签", PageNoteIndex, "便签"),
        ("今天", PageTodayIndex, "今日"),
        ("今日", PageTodayIndex, "今日"),
        ("待办", PageTodoIndex, "待办"),
        ("历史", PageHistoryIndex, "历史"),
        ("助手", PageAiIndex, "AI 助手"),
        ("AI", PageAiIndex, "AI 助手"),
        ("工具", PageToolsIndex, "工具"),
        ("天气", PageWeatherIndex, "天气与位置"),
        ("外观", PageAppearanceIndex, "显示与外观"),
        ("主题", PageThemeIndex, "主题"),
        ("启动", PageStartupIndex, "启动与位置"),
        ("同步", PageSyncIndex, "同步与迁移"),
        ("日历", PageCalendarIndex, "日历"),
        ("习惯", PageHabitsIndex, "习惯打卡"),
        ("打卡", PageHabitsIndex, "习惯打卡"),
        ("统计", PageStatsIndex, "统计"),
        ("关于", PageAboutIndex, "关于")
    };

    private void OnPaletteAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (PaletteLayer.Visibility == Visibility.Visible) HidePalette();
        else ShowPalette();
    }

    private void ShowPalette()
    {
        _paletteHideCts?.Cancel();
        PaletteLayer.Visibility = Visibility.Visible;
        PaletteBox.Text = string.Empty;
        PaletteResultText.Text = string.Empty;
        PaletteResultText.Visibility = Visibility.Collapsed;
        PaletteStatusText.Text = string.Empty;
        PaletteBusy.IsActive = false;
        PaletteBusy.Visibility = Visibility.Collapsed;
        PaletteBox.Focus(FocusState.Programmatic);
    }

    private void HidePalette()
    {
        _paletteCts?.Cancel();
        _paletteHideCts?.Cancel();
        PaletteLayer.Visibility = Visibility.Collapsed;
        PaletteBusy.IsActive = false;
        PaletteBusy.Visibility = Visibility.Collapsed;
        PaletteBox.Text = string.Empty;
        PaletteResultText.Text = string.Empty;
        PaletteResultText.Visibility = Visibility.Collapsed;
        PaletteStatusText.Text = string.Empty;
    }

    private void OnPaletteBackdropTapped(object sender, TappedRoutedEventArgs e) => HidePalette();

    private void OnOpenPalette(object sender, RoutedEventArgs e) => ShowPalette();

    /// <summary>面板里的示例芯片：点一下就等于把这句话敲进去执行。</summary>
    private async void OnPaletteSample(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string command } || command.Length == 0) return;
        _paletteHideCts?.Cancel();
        PaletteBox.Text = command;
        await RunPaletteAsync();
    }

    private void OnClosePalette(object sender, RoutedEventArgs e) => HidePalette();

    private async void OnPaletteKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            HidePalette();
            return;
        }

        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        await RunPaletteAsync();
    }

    private async Task RunPaletteAsync()
    {
        var raw = (PaletteBox.Text ?? string.Empty).Trim();
        if (raw.Length == 0 || _paletteThinking) return;

        FlushNote();
        _paletteThinking = true;
        _paletteHideCts?.Cancel();
        PaletteBusy.Visibility = Visibility.Visible;
        PaletteBusy.IsActive = true;
        PaletteStatusText.Text = "正在处理…";
        var cts = NewCts(ref _paletteCts);

        try
        {
            // 1) 专注计时
            if (Contains(raw, "专注", "番茄钟", "计时"))
            {
                var minutes = ParseMinutes(raw, _settings.FocusMinutes);
                StartFocus(minutes);
                ShowPaletteResult($"已开始 {minutes} 分钟专注。到点会响一声，想暂停在「工具」页。");
                PaletteStatusText.Text = "工具 · 专注计时";
                GoToPage(PageToolsIndex);
                return;
            }

            // 1.5) 给习惯打卡
            if (Contains(raw, "打卡", "签到") && !Contains(raw, "打开"))
            {
                var query = raw.Replace("打卡", string.Empty).Replace("签到", string.Empty).Trim();
                var habit = query.Length > 0
                    ? _habits.Active.FirstOrDefault(h => h.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                                                         || query.Contains(h.Name, StringComparison.OrdinalIgnoreCase))
                    : null;
                habit ??= _habits.Active.FirstOrDefault();
                if (habit == null)
                {
                    ShowPaletteResult("还没有习惯，先到「习惯打卡」页加一个。");
                    PaletteStatusText.Text = "习惯 · 还没有";
                    return;
                }
                var nowChecked = _habits.Toggle(habit.Id, DateTime.Today);
                ShowPaletteResult(nowChecked
                    ? $"{habit.Emoji} {habit.Name} 已打卡，连续 {_habits.CurrentStreak(habit, DateTime.Today)} 天。"
                    : $"已取消 {habit.Emoji} {habit.Name} 今天的打卡。");
                PaletteStatusText.Text = "习惯 · " + (nowChecked ? "已打卡" : "已取消");
                return;
            }

            // 2) 打开某个页面
            if (Contains(raw, "打开", "切到", "跳到"))
            {
                var page = PalettePages.FirstOrDefault(p => raw.Contains(p.Key, StringComparison.OrdinalIgnoreCase));
                if (page.Name is not null)
                {
                    GoToPage(page.Page);
                    ShowPaletteResult("已经打开「" + page.Name + "」。");
                    PaletteStatusText.Text = "导航";
                    return;
                }
            }

            // 3) 加到待办
            var todoText = ExtractBefore(raw, "加到待办", "加进待办", "新增待办")
                           ?? ExtractAfter(raw, "提醒我", "加个待办", "待办：", "待办:");
            if (todoText is not null)
            {
                if (todoText.Length == 0)
                {
                    PaletteStatusText.Text = "要加什么？例如：把「准备周会」加到待办";
                    return;
                }

                var item = _todoStore.Add(todoText);
                RenderTodos();
                ShowPaletteResult(item is null ? "这条待办没加进去。" : $"已加到待办：{item.Text}");
                PaletteStatusText.Text = "待办 · 已更新";
                return;
            }

            // 4) 记进便签
            var noteText = ExtractBefore(raw, "记进便签", "写进便签")
                           ?? ExtractAfter(raw, "记一下", "记下来", "便签：", "便签:");
            if (noteText is not null)
            {
                if (noteText.Length == 0)
                {
                    PaletteStatusText.Text = "要记什么？例如：记一下今天面试的感受";
                    return;
                }

                AppendToNote(noteText);
                ShowPaletteResult("已写进今天的便签：" + noteText);
                PaletteStatusText.Text = "便签 · 已保存";
                return;
            }

            // 4.5) 立即同步
            if (raw is "同步" or "立即同步" or "同步一下" || Contains(raw, "同步盘", "云同步"))
            {
                PaletteStatusText.Text = "正在同步…";
                var result = await Task.Run(() => _sync.SyncNow(true));
                ShowPaletteResult(result.Ok ? "同步完成：" + result.Message : "同步没成：" + result.Message);
                PaletteStatusText.Text = "同步与迁移";
                return;
            }

            // 5) 问过去写过什么
            if (Contains(raw, "上次", "之前", "前几天", "上周", "上个月", "记过", "写过", "历史"))
            {
                var answer = await _insight.AskHistoryAsync(raw, cts.Token);
                ShowPaletteResult(answer.Answer);
                PaletteStatusText.Text = answer.Hits.Count == 0
                    ? answer.Source
                    : $"{answer.Source} · 命中 {answer.Hits.Count} 天";
                return;
            }

            // 6) 其余都交给 AI
            PaletteStatusText.Text = "正在问 AI…";
            var reply = await _ai.ChatAsync(new[] { new AiMessage { Role = "user", Content = raw } }, cts.Token);
            ShowPaletteResult(reply.Trim());
            PaletteStatusText.Text = _ai.ActiveRouteLabel;
        }
        catch (OperationCanceledException)
        {
            // 面板关掉或再次回车
        }
        catch (Exception ex)
        {
            ShowPaletteResult("这次没成：" + ex.Message);
            PaletteStatusText.Text = "可以换个说法，或去「AI 助手」页换条线路。";
        }
        finally
        {
            _paletteThinking = false;
            PaletteBusy.IsActive = false;
            PaletteBusy.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowPaletteResult(string text, bool autoHide = true)
    {
        PaletteResultText.Text = text;
        PaletteResultText.Visibility = string.IsNullOrWhiteSpace(text)
            ? Visibility.Collapsed
            : Visibility.Visible;

        if (autoHide) SchedulePaletteAutoHide(text);
    }

    /// <summary>执行完一次命令后按结果长度等一会儿自动收起，避免面板一直盖住页面。</summary>
    private void SchedulePaletteAutoHide(string text)
    {
        _paletteHideCts?.Cancel();
        _paletteHideCts?.Dispose();
        _paletteHideCts = new CancellationTokenSource();
        var token = _paletteHideCts.Token;

        var wait = TimeSpan.FromMilliseconds(
            Math.Clamp(1700 + (text?.Length ?? 0) * 60, 1700, 9000));

        _ = Task.Run(async () =>
        {
            try { await Task.Delay(wait, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            if (token.IsCancellationRequested) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!token.IsCancellationRequested) HidePalette();
            });
        });
    }

    private void StartFocus(int minutes)
    {
        minutes = Math.Clamp(minutes, 5, 120);
        _focusRunning = false;
        _focusTimer.Stop();
        _focusTotalSeconds = minutes * 60;
        _focusRemaining = _focusTotalSeconds;
        _settingsService.Update(s => s.FocusMinutes = minutes);
        _focusRunning = true;
        _focusTimer.Start();
        UpdateFocusUi();
        RefreshToolsPage();
    }

    private void AppendToNote(string text)
    {
        var block = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r").Trim();
        if (block.Length == 0) return;

        var current = (NoteBox.Text ?? string.Empty).TrimEnd();
        NoteBox.Text = current + (current.Length > 0 ? "\r· " : string.Empty) + block;
        FlushNote();
        UpdateWordCount();
    }

    private static bool Contains(string text, params string[] keys)
        => keys.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));

    private static int ParseMinutes(string text, int fallback)
    {
        var match = Regex.Match(text, @"(\d{1,3})");
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var minutes)) return fallback;
        return Math.Clamp(minutes, 5, 120);
    }

    private static string? ExtractBefore(string text, params string[] markers)
    {
        foreach (var marker in markers)
        {
            var index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index <= 0) continue;
            var value = CleanCommand(text[..index]);
            if (value.Length > 0) return value;
        }
        return null;
    }

    private static string? ExtractAfter(string text, params string[] markers)
    {
        foreach (var marker in markers)
        {
            var index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index < 0) continue;
            var value = CleanCommand(text[(index + marker.Length)..]);
            return value;
        }
        return null;
    }

    private static string CleanCommand(string value)
    {
        var text = (value ?? string.Empty).Trim();
        text = Regex.Replace(text, @"^(帮我|帮忙|请|麻烦)?\s*(把|将)?\s*", string.Empty);
        return text.Trim(' ', '，', ',', '。', '；', ';', '：', ':', '"', '“', '”', '「', '」', '《', '》');
    }

    // ---------------- 工具：模板 / 剪贴板 / 导出 / 备份 ----------------

    private const string MorningTemplate =
        "\n【晨间三问】\n1. 今天最重要的一件事：\n2. 最想避开的一件事：\n3. 想留一点时间做什么：";

    private const string EveningTemplate =
        "\n【晚间复盘】\n今天完成了：\n卡住的地方：\n明天第一件事：";

    private const string WeekTemplate =
        "\n【本周计划】\n目标：\n拆成三步：1)  2)  3)\n需要谁帮忙：";

    private void OnInsertMorningTemplate(object sender, RoutedEventArgs e) => InsertTemplate(MorningTemplate, "晨间三问");

    private void OnInsertEveningTemplate(object sender, RoutedEventArgs e) => InsertTemplate(EveningTemplate, "晚间复盘");

    private void OnInsertWeekTemplate(object sender, RoutedEventArgs e) => InsertTemplate(WeekTemplate, "本周计划");

    private void RebuildTemplateMenu()
    {
        if (TemplateFlyout is null) return;
        TemplateFlyout.Items.Clear();
        TemplateFlyout.Items.Add(BuiltinTemplateItem("晨间三问", MorningTemplate));
        TemplateFlyout.Items.Add(BuiltinTemplateItem("晚间复盘", EveningTemplate));
        TemplateFlyout.Items.Add(BuiltinTemplateItem("本周计划", WeekTemplate));
        var customs = _templates?.All ?? Array.Empty<NoteTemplate>();
        if (customs.Count > 0)
        {
            TemplateFlyout.Items.Add(new MenuFlyoutSeparator());
            foreach (var t in customs)
            {
                var item = new MenuFlyoutItem { Text = "自定义 · " + t.Name, Tag = t.Id };
                item.Click += OnInsertCustomTemplate;
                TemplateFlyout.Items.Add(item);
            }
        }
        TemplateFlyout.Items.Add(new MenuFlyoutSeparator());
        var save = new MenuFlyoutItem { Text = "把今天的便签存为模板…" };
        save.Click += OnSaveTemplateClick;
        TemplateFlyout.Items.Add(save);
    }

    private MenuFlyoutItem BuiltinTemplateItem(string name, string block)
    {
        var item = new MenuFlyoutItem { Text = name, Tag = block };
        item.Click += OnInsertBuiltinTemplate;
        return item;
    }

    private void OnInsertBuiltinTemplate(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: string block } item) return;
        InsertTemplate(block, item.Text);
    }

    private void OnInsertCustomTemplate(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: string id } item) return;
        var template = _templates.All.FirstOrDefault(t => t.Id == id);
        if (template == null) return;
        InsertTemplate("\n" + template.Text, template.Name);
    }

    private async void OnSaveTemplateClick(object sender, RoutedEventArgs e)
    {
        if (Root.XamlRoot == null) return;
        var current = (NoteBox.Text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (current.Length == 0)
        {
            ShowToast("便签还是空的", "先写点内容，再存成模板。");
            return;
        }
        if (_templates.All.Count >= TemplateStore.MaxCount)
        {
            ShowToast("模板已满", $"最多保存 {TemplateStore.MaxCount} 个自定义模板，先在工具页删掉不用的。");
            return;
        }

        var nameBox = new TextBox
        {
            PlaceholderText = "例如：会议纪要 / 周报骨架",
            MaxLength = 16,
            Text = $"模板 {_templates.All.Count + 1}"
        };
        var panel = new StackPanel { Spacing = 8, MinWidth = 280 };
        panel.Children.Add(new TextBlock { Text = "模板名称", Style = (Style)Application.Current.Resources["SettingDesc"], Margin = new Thickness(0) });
        panel.Children.Add(nameBox);
        panel.Children.Add(new TextBlock
        {
            Text = $"会保存今天便签的 {current.Length} 个字；之后可以在便签页「模板」菜单里直接插入。",
            Style = (Style)Application.Current.Resources["SettingDesc"],
            Margin = new Thickness(0),
            TextWrapping = TextWrapping.Wrap
        });

        var dialog = new ContentDialog
        {
            Title = "存为自定义模板",
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root.XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var name = (nameBox.Text ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            ShowToast("还没写名称", "给模板起个名字再保存。");
            return;
        }
        var added = _templates.Add(name, current);
        if (added == null)
        {
            ShowToast("保存失败", "模板名或内容为空，或者已经存满 12 个。");
            return;
        }
        RebuildTemplateMenu();
        RefreshToolsPage();
        ReportTools($"已保存模板「{added.Name}」，在便签页「模板」里可以直接插入。");
        ShowToast("已保存模板", $"「{added.Name}」已加入便签页的模板菜单。");
    }

    private async void OnDeleteTemplateClick(object sender, RoutedEventArgs e)
    {
        if (TemplateCombo.SelectedItem is not NoteTemplate template)
        {
            ShowToast("还没有模板", "先把今天的便签存为模板。");
            return;
        }
        var dialog = new ContentDialog
        {
            Title = $"删除模板「{template.Name}」？",
            Content = new TextBlock { Text = "只删除模板本身，已经插入便签里的内容不受影响。", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Root.XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        _templates.Remove(template.Id);
        RebuildTemplateMenu();
        RefreshToolsPage();
        ReportTools($"已删除模板「{template.Name}」。");
    }

    /// <summary>在今天的便签末尾接一段模板；不覆盖已有内容。</summary>
    private void InsertTemplate(string block, string name)
    {
        if (_page != PageNoteIndex) GoToPage(PageNoteIndex);

        var current = (NoteBox.Text ?? string.Empty).TrimEnd();
        NoteBox.Text = current + "\r" + block.Replace("\n", "\r") + "\r";
        NoteBox.SelectionStart = NoteBox.Text.Length;
        NoteBox.Focus(FocusState.Programmatic);
        FlushNote();
        UpdateWordCount();

        StatusText.Text = $"已插入「{name}」";
        ReportTools($"已把「{name}」接到今天的便签末尾。");
    }

    private async void OnPasteClipboard(object sender, RoutedEventArgs e)
    {
        string text;
        try
        {
            var view = Clipboard.GetContent();
            if (!view.Contains(StandardDataFormats.Text))
            {
                ReportTools("剪贴板里没有文字。");
                StatusText.Text = "剪贴板里没有文字";
                return;
            }

            text = (await view.GetTextAsync()).Trim();
        }
        catch (Exception ex)
        {
            Log.Error("clipboard read", ex);
            ReportTools("读取剪贴板失败，可能被其他程序占用。");
            return;
        }

        if (text.Length == 0)
        {
            ReportTools("剪贴板里没有文字。");
            return;
        }

        var current = (NoteBox.Text ?? string.Empty).TrimEnd();
        var separator = current.Length == 0 ? string.Empty : "\r";
        NoteBox.Text = current + separator + text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r");
        NoteBox.SelectionStart = NoteBox.Text.Length;
        FlushNote();
        UpdateWordCount();

        ReportTools($"已把剪贴板里的 {text.Length} 字贴进今天的便签。");
        StatusText.Text = "已贴入剪贴板内容";
    }

    private void OnExportToday(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = _export.ExportToday(NoteBox.Text ?? string.Empty);
            ExportHintText.Text = "上次导出：" + Path.GetFileName(path);
            ReportTools("已导出今天的笔记：" + path);
        }
        catch (Exception ex)
        {
            Log.Error("export today", ex);
            ReportTools("导出失败：" + ex.Message);
        }
    }

    private void OnExportAll(object sender, RoutedEventArgs e)
    {
        try
        {
            var history = _noteStore.Enumerate();
            var path = _export.ExportAll(history);
            ExportHintText.Text = "上次导出：" + Path.GetFileName(path);
            ReportTools($"已把 {history.Count} 天的笔记合并导出：" + path);
        }
        catch (Exception ex)
        {
            Log.Error("export all", ex);
            ReportTools("导出失败：" + ex.Message);
        }
    }

    private void OnOpenExportFolder(object sender, RoutedEventArgs e)
        => OpenFolder(_export.Folder, "export");

    private void OnCreateBackup(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = _backup.Create(_settingsService.Folder);
            RefreshBackupList();
            ReportTools("已备份到：" + path);
            PlayBeep();
        }
        catch (Exception ex)
        {
            Log.Error("backup create", ex);
            ReportTools("备份失败：" + ex.Message);
        }
    }

    private void OnOpenBackupFolder(object sender, RoutedEventArgs e)
        => OpenFolder(_backup.Folder, "backup");

    private async void OnRestoreBackup(object sender, RoutedEventArgs e)
    {
        var index = BackupCombo.SelectedIndex;
        if (index < 0 || index >= _backups.Count)
        {
            ReportTools("先选一份备份再恢复。");
            return;
        }

        var entry = _backups[index];
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "从备份恢复",
            Content = $"将用「{entry.TimeText} · {entry.SizeText}」覆盖同名的笔记与待办，现在的内容会被替换，且无法撤销。",
            PrimaryButtonText = "恢复",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        try
        {
            _backup.Restore(entry.Path);
            _settingsService.Reload();
            LoadNote();
            _todoStore.Reload();
            RenderTodos();
            LoadHistory();
            ReportTools("已恢复。若发现主题、天气等设置没变，重启一次即可全部生效。");
            PlayBeep();
        }
        catch (Exception ex)
        {
            Log.Error("backup restore", ex);
            ReportTools("恢复失败：" + ex.Message);
        }
    }

    private void RefreshBackupList()
    {
        _backups = _backup.List();

        if (BackupCombo is not null)
        {
            BackupCombo.Items.Clear();
            foreach (var entry in _backups)
            {
                BackupCombo.Items.Add(entry.Line);
            }
            if (_backups.Count > 0) BackupCombo.SelectedIndex = 0;
            RestoreButton.IsEnabled = _backups.Count > 0;
        }

        if (BackupHintText is not null)
        {
            BackupHintText.Text = _backups.Count == 0
                ? "还没有备份，点「立即备份」生成第一份。"
                : $"共 {_backups.Count} 份，最近一次 {_backups[0].TimeText}。";
        }
    }

    private void ReportTools(string message)
    {
        if (ToolsResultText is not null) ToolsResultText.Text = message;
    }

    private static void OpenFolder(string path, string label)
    {
        try
        {
            Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Error("open " + label, ex);
        }
    }

    private void RefreshToolsPage()
    {
        if (PageTools is null) return;
        RefreshBackupList();
        UpdateGoalUi();
        UpdateFocusUi();
        if (GoalBox is not null) GoalBox.Value = Math.Max(0, _settings.DailyWordGoal);
        if (FocusCustomBox is not null)
        {
            var cur = Math.Clamp(_settings.FocusMinutes, 5, 180);
            if (double.IsNaN(FocusCustomBox.Value) || Math.Abs(FocusCustomBox.Value - cur) > 0.5) FocusCustomBox.Value = cur;
        }
        RefreshTemplateTools();
        RefreshAutoBackupHint();
    }

    private void RefreshTemplateTools()
    {
        if (TemplateCombo is null) return;
        var templates = _templates.All;
        TemplateCombo.ItemsSource = templates;
        TemplateCombo.IsEnabled = templates.Count > 0;
        DeleteTemplateButton.IsEnabled = templates.Count > 0;
        TemplateCombo.PlaceholderText = templates.Count == 0 ? "还没有自定义模板" : "选择要删除的模板";
        TemplateHintText.Text = templates.Count == 0
            ? "存下今天的便签，在便签页「模板」菜单直接插入（最多 12 个）"
            : $"已有 {templates.Count} / {TemplateStore.MaxCount} 个模板；便签页「模板」菜单里可直接插入";
    }

    private void RefreshAutoBackupHint()
    {
        if (AutoBackupHintText is null) return;
        if (!_settings.AutoBackup)
        {
            AutoBackupHintText.Text = "已关闭 · 仍可在上方手动备份";
            return;
        }
        if (DateTime.TryParse(_settings.LastAutoBackup, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var last))
        {
            var day = last.Date == DateTime.Today ? $"今天 {last:MM-dd}" : last.ToString("MM-dd");
            AutoBackupHintText.Text = $"每天第一次打开时自动备份 · 上次 {day} · 保留最近 7 份";
        }
        else
        {
            AutoBackupHintText.Text = "每天第一次打开时自动打包一份，保留最近 7 份自动备份";
        }
    }

    private void SaveAutoBackup()
    {
        if (_suppressSettingsEvents) return;
        var on = AutoBackupSwitch.IsOn;
        if (on == _settings.AutoBackup) return;
        _settingsService.UpdateQuiet(s => s.AutoBackup = on);
        RefreshAutoBackupHint();
        ReportTools(on ? "已开启每日自动备份：每天第一次打开会自动打包一份。" : "已关闭每日自动备份，已有备份不受影响。");
    }

    private void OnApplyCustomFocus(object sender, RoutedEventArgs e)
    {
        if (FocusCustomBox is null) return;
        var raw = FocusCustomBox.Value;
        if (double.IsNaN(raw)) raw = 25;
        var minutes = Math.Clamp((int)Math.Round(raw), 5, 180);
        FocusCustomBox.Value = minutes;
        _focusRunning = false;
        _focusTimer.Stop();
        _focusTotalSeconds = minutes * 60;
        _focusRemaining = _focusTotalSeconds;
        _settingsService.Update(s => s.FocusMinutes = minutes);
        UpdateFocusUi($"已选 {minutes} 分钟，点「开始」。");
        ShowToast("专注时长已设置", $"下一次专注 {minutes} 分钟，首页与工具页都会按它倒计时。");
    }

    // ---------------- 工具：专注计时 ----------------

    private void OnFocusPreset(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out var minutes)) return;
        _focusRunning = false;
        _focusTimer.Stop();
        _focusTotalSeconds = minutes * 60;
        _focusRemaining = _focusTotalSeconds;
        _settingsService.Update(s => s.FocusMinutes = minutes);
        UpdateFocusUi($"已选 {minutes} 分钟，点「开始」。");
    }

    private void OnFocusStartPause(object sender, RoutedEventArgs e)
    {
        if (_focusRemaining <= 0) _focusRemaining = _focusTotalSeconds;

        _focusRunning = !_focusRunning;
        if (_focusRunning)
        {
            _focusTimer.Start();
            UpdateFocusUi();
        }
        else
        {
            _focusTimer.Stop();
            UpdateFocusUi("已暂停，再点一次继续。");
        }
    }

    private void OnFocusReset(object sender, RoutedEventArgs e)
    {
        _focusRunning = false;
        _focusTimer.Stop();
        _focusRemaining = _focusTotalSeconds;
        UpdateFocusUi("已重置。");
    }

    private void OnFocusTick()
    {
        if (_focusRemaining > 0) _focusRemaining--;

        if (_focusRemaining <= 0)
        {
            _focusRunning = false;
            _focusTimer.Stop();
            var minutesDone = Math.Max(1, _focusTotalSeconds / 60);
            try { _focusLog.Record(minutesDone); } catch (Exception ex) { Log.Error("focus record", ex); }
            PlayBeep();
            UpdateFocusUi($"这 {minutesDone} 分钟走完了，起来动一下。");
            ShowToast("专注完成", $"刚刚专注了 {minutesDone} 分钟，起身动一动吧。");
        }
        else
        {
            UpdateFocusUi();
        }
    }

    private void UpdateFocusUi(string? state = null)
    {
        if (FocusClockText is null) return;

        var minutes = Math.Max(0, _focusRemaining) / 60;
        var seconds = Math.Max(0, _focusRemaining) % 60;
        FocusClockText.Text = $"{minutes:00}:{seconds:00}";

        FocusBar.Value = _focusTotalSeconds <= 0
            ? 0
            : (1 - (double)_focusRemaining / _focusTotalSeconds) * 100;

        FocusStartButton.Content = _focusRunning ? "暂停" : "开始";

        if (state is not null)
        {
            FocusStateText.Text = state;
        }
        else if (_focusRunning)
        {
            FocusStateText.Text = $"专注中 · 共 {_focusTotalSeconds / 60} 分钟";
        }
        else if (_focusRemaining < _focusTotalSeconds && _focusRemaining > 0)
        {
            FocusStateText.Text = $"剩 {_focusTotalSeconds / 60} 分钟里的 {_focusRemaining / 60} 分 {_focusRemaining % 60} 秒。";
        }
        else
        {
            FocusStateText.Text = "选一段时间，然后开始。到点会响一声。";
        }

        foreach (var (button, minutes2) in new[] { (FocusPreset25, 25), (FocusPreset45, 45), (FocusPreset60, 60) })
        {
            if (button is null) continue;
            var selected = _focusTotalSeconds == minutes2 * 60;
            button.FontWeight = selected
                ? Microsoft.UI.Text.FontWeights.SemiBold
                : Microsoft.UI.Text.FontWeights.Normal;
        }

        RefreshHomeFocus();
    }

    private void PlayBeep()
    {
        if (!_settings.SoundEnabled) return;
        try
        {
            NativeMethods.MessageBeep(0);
        }
        catch { /* 没有声卡就算了 */ }
    }

    // ---------------- 工具：目标 ----------------

    private void OnGoalChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_suppressSettingsEvents) return;
        var goal = double.IsNaN(args.NewValue) ? 0 : (int)Math.Round(args.NewValue);
        goal = Math.Max(0, goal);
        if (goal == _settings.DailyWordGoal) return;

        _settingsService.Update(s => s.DailyWordGoal = goal);
        UpdateGoalUi();
        GoalHintText.Text = goal <= 0
            ? "已关闭目标，便签页只显示字数。"
            : $"每天写满 {goal} 字，进度条会填满。";
    }

    // ---------------- 今日信息 ----------------

    private void OnTick()
    {
        if (DateTime.Today != _currentDay)
        {
            // 先把昨天的内容按昨天日期落盘，再切到今天的新页
            FlushNote();
            _currentDay = DateTime.Today;
            LoadNote();
            _todoStore.Reload();
            RenderTodos();
            LoadHistory();
            // 日期、农历、星座、黄历要立刻换到新的一天，不能等天气请求（断网时可能要拖很久）
            RefreshInfo();
            if (_page == PageCalendarIndex) PageCalendar.Show();
            if (_page == PageHabitsIndex) PageHabits.Show();
            if (_page == PageStatsIndex) PageStats.Show();

            // 新的一天：清空对话记录，重新生成建议、计划与复盘
            _chatStore.Clear();
            _chatBubbles.Clear();
            LoadChat();
            UpdateChatEmpty();
            _ = RefreshAiBriefAsync(true);
            _agenda = null;
            _week = null;
            _organized = null;
            AiOrganizeCard.Visibility = Visibility.Collapsed;
            _ = RefreshAgendaAsync(true);
            _ = RefreshWeekAsync(true);

            _ = RefreshWeatherAsync(true);
        }
    }

    private static string WeekText(DateTime now) => now.DayOfWeek switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日"
    };

    /// <summary>-0.3° 四舍五入成整数会得到 "-0°"，看着很怪；这里把负零并回 0。</summary>
    private static string Deg(double value)
    {
        var rounded = Math.Round(value);
        if (rounded == 0) rounded = 0;
        return $"{rounded:0}°";
    }

    private string CurrentZodiac()
    {
        var today = DateTime.Now;
        return string.IsNullOrEmpty(_settings.Zodiac) || _settings.Zodiac == SettingsService.AutoZodiac
            ? SettingsService.ZodiacForDate(today)
            : _settings.Zodiac;
    }

    private void RefreshInfo()
    {
        var now = DateTime.Now;
        var info = _dailyInfo.Build(now, CurrentZodiac(), _weatherService.Current);
        var snapshot = _weatherService.Current;

        TitleDateText.Text = $"{now:M月d日} {WeekText(now)}";
        TodayDateText.Text = $"{now:M月d日} {WeekText(now)}";
        TodayLunarText.Text = info.Almanac.Lunar.FullText;
        LunarText.Text = info.Almanac.Lunar.FullText;
        HomeDateLine.Text = $"{now:M月d日} {WeekText(now)}";

        if (snapshot == null)
        {
            WeatherIconText.Text = "⏳";
            WeatherTempText.Text = "—°";
            WeatherConditionText.Text = "待联网";
            WeatherRangeText.Text = "联网后会自动获取实时天气";
            RangeText.Text = "—";
            HumidityText.Text = "—";
            ApparentText.Text = "—";
            WindText.Text = "—";
            AirText.Text = "—";
            TitleCityText.Text = string.Empty;
            TitleWeatherIcon.Text = string.Empty;
            TitleWeatherText.Text = "待联网";

            TodayWeatherIcon.Text = "⏳";
            TodayTempText.Text = "—°";
            TodayWeatherMeta.Text = "待联网";

            HomeWeatherIcon.Text = "⏳";
            HomeWeatherTemp.Text = "—°";
            HomeWeatherMeta.Text = "待联网";
            HomeWeatherSub.Text = "联网后会自动获取实时天气";
            TodayExtraText.Text = string.Empty;
            TodayExtraText.Visibility = Visibility.Collapsed;
        }
        else
        {
            WeatherIconText.Text = snapshot.Symbol;
            WeatherTempText.Text = Deg(snapshot.Temperature);
            WeatherConditionText.Text = snapshot.Condition;
            WeatherRangeText.Text = $"体感 {Deg(snapshot.Apparent)} · {snapshot.WindText}";

            RangeText.Text = $"{snapshot.Low}° ~ {snapshot.High}°";
            HumidityText.Text = $"{snapshot.Humidity}%";
            ApparentText.Text = Deg(snapshot.Apparent);
            WindText.Text = snapshot.WindSpeed > 0
                ? $"{snapshot.WindText} · {snapshot.WindSpeed:0} km/h"
                : snapshot.WindText;
            AirText.Text = snapshot.Pm25 > 0
                ? $"{snapshot.AirQuality} · AQI {snapshot.Aqi} · PM2.5 {snapshot.Pm25:0}"
                : snapshot.AirQuality;

            TitleCityText.Text = snapshot.City;
            TitleWeatherIcon.Text = snapshot.Symbol;
            TitleWeatherText.Text = $"{Deg(snapshot.Temperature)} {snapshot.Condition}";

            TodayWeatherIcon.Text = snapshot.Symbol;
            TodayTempText.Text = Deg(snapshot.Temperature);
            TodayWeatherMeta.Text = $"{snapshot.Condition} · {snapshot.City}";

            HomeWeatherIcon.Text = snapshot.Symbol;
            HomeWeatherTemp.Text = Deg(snapshot.Temperature);
            HomeWeatherMeta.Text = $"{snapshot.Condition} · {snapshot.City}";
            HomeWeatherSub.Text = $"体感 {Deg(snapshot.Apparent)} · {snapshot.WindText}";

            var extras = new List<string>();
            if (!string.IsNullOrEmpty(snapshot.Sunrise)) extras.Add($"日出 {snapshot.Sunrise}");
            if (!string.IsNullOrEmpty(snapshot.Sunset)) extras.Add($"日落 {snapshot.Sunset}");
            if (snapshot.PrecipProb >= 0) extras.Add($"降水概率 {snapshot.PrecipProb}%");
            if (snapshot.UvMax >= 0) extras.Add($"紫外线 {snapshot.UvMax:0.#}（{snapshot.UvLevel}）");
            TodayExtraText.Text = string.Join(" · ", extras);
            TodayExtraText.Visibility = extras.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        TodayZodiacSymbol.Text = info.Horoscope.Symbol;
        TodayZodiacName.Text = info.Horoscope.Zodiac;
        TodayZodiacStars.Text = info.Horoscope.StarText;
        TodayZodiacComment.Text = info.Horoscope.Comment;

        TodayYiText.Text = info.Almanac.YiLine;
        TodayJiText.Text = info.Almanac.JiLine;

        var showZodiac = _settings.ShowHoroscope;
        var showAlmanac = _settings.ShowAlmanac;

        HumidityRow.Visibility = _settings.ShowHumidity ? Visibility.Visible : Visibility.Collapsed;
        ApparentRow.Visibility = _settings.ShowHumidity ? Visibility.Visible : Visibility.Collapsed;

        TodayZodiacHeader.Visibility = showZodiac ? Visibility.Visible : Visibility.Collapsed;
        TodayZodiacCard.Visibility = showZodiac ? Visibility.Visible : Visibility.Collapsed;
        TodayAlmanacHeader.Visibility = showAlmanac ? Visibility.Visible : Visibility.Collapsed;
        TodayAlmanacCard.Visibility = showAlmanac ? Visibility.Visible : Visibility.Collapsed;

        TitleWeather.Visibility = _settings.ShowWeather ? Visibility.Visible : Visibility.Collapsed;

        RefreshTodayTodo();
        RefreshHome();
    }

    private void RefreshWeatherStatus()
    {
        var snapshot = _weatherService.Current;
        if (snapshot == null)
        {
            WeatherSourceText.Text = "尚未取得天气数据，点「立即刷新」重试。";
            return;
        }

        var hub = snapshot.Online ? "实时" : "离线缓存";
        WeatherSourceText.Text = $"数据来源 Open-Meteo · {snapshot.City} · {hub} {snapshot.UpdatedAt:HH:mm} 更新";
    }

    private async Task RefreshWeatherAsync(bool manual)
    {
        if (manual)
        {
            WeatherRing.IsActive = true;
            WeatherSourceText.Text = "正在联网更新…";
        }

        try
        {
            await _weatherService.RefreshAsync();
        }
        catch (Exception ex)
        {
            Log.Error("main refresh weather", ex);
        }
        finally
        {
            WeatherRing.IsActive = false;
            RefreshInfo();
            RefreshWeatherStatus();
        }
    }

    private void OnWeatherUpdated(object? sender, WeatherSnapshot snapshot)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            RefreshInfo();
            RefreshWeatherStatus();
        });
    }

    // ---------------- 设置 ----------------

    private void RefreshSettingsControls()
    {
        _suppressSettingsEvents = true;

        WeatherSwitch.IsOn = _settings.ShowWeather;
        HumiditySwitch.IsOn = _settings.ShowHumidity;
        HoroscopeSwitch.IsOn = _settings.ShowHoroscope;
        AlmanacSwitch.IsOn = _settings.ShowAlmanac;
        AlwaysOnTopSwitch.IsOn = _settings.AlwaysOnTop;
        StartupSwitch.IsOn = _settings.LaunchAtStartup;
        AutoUpdateSwitch.IsOn = _settings.AutoCheckUpdate;
        AutoBackupSwitch.IsOn = _settings.AutoBackup;
        DesktopSwitch.IsOn = _settings.ShowDesktopWidget;
        BandSwitch.IsOn = _settings.ShowTaskbarBand;

        if (ZodiacCombo.Items.Count == 0)
        {
            ZodiacCombo.Items.Add(SettingsService.AutoZodiac);
            foreach (var name in SettingsService.ZodiacNames)
            {
                ZodiacCombo.Items.Add(name);
            }
        }
        ZodiacCombo.SelectedItem = _settings.Zodiac;
        if (ZodiacCombo.SelectedIndex < 0) ZodiacCombo.SelectedItem = SettingsService.AutoZodiac;

        if (BandSideCombo.Items.Count == 0)
        {
            BandSideCombo.Items.Add("任务栏左侧");
            BandSideCombo.Items.Add("任务栏右侧");
        }
        BandSideCombo.SelectedIndex = _settings.TaskbarBandSide == "right" ? 1 : 0;

        AiSwitch.IsOn = _settings.AiEnabled;
        if (AiProviderCombo.Items.Count == 0)
        {
            AiProviderCombo.Items.Add("内置免费线路（自动切换）");
            AiProviderCombo.Items.Add("免费额度服务商（填 key）");
            AiProviderCombo.Items.Add("自定义接口");
        }

        var mode = (_settings.AiProvider ?? "builtin").ToLowerInvariant();
        AiProviderCombo.SelectedIndex = mode switch
        {
            "custom" => 2,
            "preset" => 1,
            _ => 0
        };

        if (AiPresetCombo.Items.Count == 0)
        {
            foreach (var preset in AiService.Presets)
            {
                AiPresetCombo.Items.Add(preset.Name);
            }
        }

        var presets = AiService.Presets.ToList();
        var presetIndex = presets.FindIndex(p => p.Id == (_settings.AiPreset ?? string.Empty));
        AiPresetCombo.SelectedIndex = presetIndex >= 0 ? presetIndex : 0;
        var activePreset = presets[Math.Max(0, AiPresetCombo.SelectedIndex)];
        AiPresetKeyBox.Password = _settings.AiPresetKey ?? string.Empty;
        AiPresetModelBox.Text = string.IsNullOrWhiteSpace(_settings.AiPresetModel) ? activePreset.Model : _settings.AiPresetModel;
        AiPresetHint.Text = $"默认模型 {activePreset.Model}，额度用完会自动退回内置线路。";
        AiPresetKeyHint.Text = $"没有 key 可以去 {activePreset.ApplyUrl} 免费申请；key 只写进本机的 settings.json。";

        AiPresetPanel.Visibility = mode == "preset" ? Visibility.Visible : Visibility.Collapsed;
        AiCustomPanel.Visibility = mode == "custom" ? Visibility.Visible : Visibility.Collapsed;
        AiBaseUrlBox.Text = _settings.AiBaseUrl;
        AiKeyBox.Password = _settings.AiApiKey;
        AiModelBox.Text = _settings.AiModel;
        UpdateAiAvailability();
        UpdateAiRouteText();

        CityBox.Text = _settings.WeatherCity;
        CityHintText.Text = string.IsNullOrEmpty(_settings.WeatherCity)
            ? "当前按公网 IP 自动定位"
            : $"当前使用：{_settings.WeatherCity}";

        AboutText.Text = _noteStore.NotesFolder;

        _suppressGlass = true;
        GlassSlider.Value = Math.Round(Math.Clamp(_settings.GlassOpacity, 0.55, 1.0) * 100);
        _suppressGlass = false;

        _suppressSettingsEvents = false;
    }

    private void SaveToggles()
    {
        if (_suppressSettingsEvents) return;

        _settingsService.Update(s =>
        {
            s.ShowWeather = WeatherSwitch.IsOn;
            s.ShowHumidity = HumiditySwitch.IsOn;
            s.ShowHoroscope = HoroscopeSwitch.IsOn;
            s.ShowAlmanac = AlmanacSwitch.IsOn;
            s.AlwaysOnTop = AlwaysOnTopSwitch.IsOn;
            s.LaunchAtStartup = StartupSwitch.IsOn;
        });

        StartupHelper.Apply(_settings.LaunchAtStartup, Environment.ProcessPath);
        App.Current.ApplySettingsToWindows();
        RefreshInfo();
    }

    private void SaveWindowModes()
    {
        if (_suppressSettingsEvents) return;

        _settingsService.Update(s =>
        {
            s.ShowDesktopWidget = DesktopSwitch.IsOn;
            s.ShowTaskbarBand = BandSwitch.IsOn;
        });

        App.Current.ApplySettingsToWindows();
    }

    private void OnBandSideChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSettingsEvents) return;
        var side = BandSideCombo.SelectedIndex == 1 ? "right" : "left";
        _settingsService.Update(s => s.TaskbarBandSide = side);
        App.Current.ApplySettingsToWindows();
    }

    private void OnZodiacChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSettingsEvents || ZodiacCombo.SelectedItem is not string zodiac) return;
        _settingsService.Update(s => s.Zodiac = zodiac);
        RefreshInfo();
        App.Current.ApplySettingsToWindows();
    }

    // ---------------- 主题 ----------------

    private void OnThemeTileTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is not Border { Tag: string value } || value == _settings.Theme) return;

        FlushNote();
        PersistGlass();
        _settingsService.Update(s => s.Theme = value);
        App.Current.Restart();
    }

    private void UpdateThemeTiles()
    {
        var accent = Root.Resources.TryGetValue("AccentBrush", out var brush) && brush is Brush b
            ? b
            : new SolidColorBrush(Color.FromArgb(0xFF, 0x4A, 0x56, 0xD6));

        foreach (var tile in _themeTiles)
        {
            var selected = (tile.Tag as string) == _settings.Theme;
            if (selected)
            {
                tile.BorderBrush = accent;
                tile.BorderThickness = new Thickness(2);
            }
            else
            {
                tile.ClearValue(Border.BorderBrushProperty);
                tile.ClearValue(Border.BorderThicknessProperty);
            }
        }
    }

    private void OnGlassChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressGlass || GlassValueText is null) return;

        var value = Math.Clamp(e.NewValue / 100.0, 0.55, 1.0);
        _pendingGlass = value;

        _suppressGlass = true;
        GlassValueText.Text = $"{value * 100:0}%";
        _suppressGlass = false;

        ApplyPageBackdrop(value);

        // 拖动过程中不写盘，停手后统一保存
        _glassTimer.Stop();
        _glassTimer.Start();
    }

    private void PersistGlass()
    {
        if (Math.Abs(_settings.GlassOpacity - _pendingGlass) < 0.001) return;
        if (_pendingGlass <= 0) return;

        _suppressGlass = true;
        _settingsService.Update(s => s.GlassOpacity = _pendingGlass);
        _suppressGlass = false;
    }

    public void ApplyTheme()
    {
        var dark = IsDarkNow();
        Root.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;

        // 用系统强调色画导航指示条与开关，和「设置」应用一致；
        // 毛玻璃主题固定用 iOS 蓝，因为它整套配色是照着那套语言调的
        try
        {
            var accent = _settings.Theme == "liquid"
                ? Color.FromArgb(255, 10, 132, 255)
                : new UISettings().GetColorValue(UIColorType.Accent);
            var brush = new SolidColorBrush(accent);
            Root.Resources["AccentBrush"] = brush;
            Application.Current.Resources["AccentBrush"] = brush;
        }
        catch (Exception ex)
        {
            Log.Error("accent color", ex);
        }

        // 便签编辑区去掉输入框的描边与聚焦下划线，让它像一张纸。
        // 注意：聚焦态是模板 Storyboard 直接改 BorderElement 的 BorderThickness/BorderBrush，
        // 用的是 TextControlBorderThemeThicknessFocused 与 TextControlBorderBrushFocused
        // （后者在主题字典里已 StaticResource 成蓝色渐变，只覆盖 ElevationBrush 无效）。
        var noLine = new SolidColorBrush(Colors.Transparent);
        var noThickness = new Thickness(0);
        foreach (var box in new[] { NoteBox, TodoInput, ChatInput })
        {
            box.Resources["TextControlElevationBorderBrush"] = noLine;
            box.Resources["TextControlElevationBorderFocusedBrush"] = noLine;
            box.Resources["TextControlBorderBrush"] = noLine;
            box.Resources["TextControlBorderBrushPointerOver"] = noLine;
            box.Resources["TextControlBorderBrushFocused"] = noLine;
            box.Resources["TextControlBorderThemeThickness"] = noThickness;
            box.Resources["TextControlBorderThemeThicknessFocused"] = noThickness;
            box.Resources["TextControlBackground"] = noLine;
            box.Resources["TextControlBackgroundPointerOver"] = noLine;
            box.Resources["TextControlBackgroundFocused"] = noLine;
        }

        ApplyPageBackdrop(Math.Clamp(_settings.GlassOpacity, 0.55, 1.0));

        try
        {
            var bar = AppWindow.TitleBar;
            bar.ButtonBackgroundColor = Colors.Transparent;
            bar.ButtonInactiveBackgroundColor = Colors.Transparent;
            if (dark)
            {
                bar.ButtonForegroundColor = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
                bar.ButtonHoverBackgroundColor = Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF);
                bar.ButtonPressedBackgroundColor = Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF);
                bar.ButtonHoverForegroundColor = Colors.White;
            }
            else
            {
                bar.ButtonForegroundColor = Color.FromArgb(0xFF, 0x00, 0x00, 0x00);
                bar.ButtonHoverBackgroundColor = Color.FromArgb(0x14, 0x00, 0x00, 0x00);
                bar.ButtonPressedBackgroundColor = Color.FromArgb(0x24, 0x00, 0x00, 0x00);
                bar.ButtonHoverForegroundColor = Colors.Black;
            }
        }
        catch (Exception ex)
        {
            Log.Error("titlebar colors", ex);
        }

        UpdateThemeTiles();
    }

    /// <summary>
    /// 窗口毛玻璃：Win11 22H2+ 用 Acrylic 实时模糊；不支持时退回不透明背景。
    /// </summary>
    private void ApplyBackdrop()
    {
        try
        {
            if (DesktopAcrylicController.IsSupported())
            {
                SystemBackdrop = new DesktopAcrylicBackdrop();
                _backdropOk = true;
            }
            else
            {
                SystemBackdrop = null;
                _backdropOk = false;
            }
        }
        catch (Exception ex)
        {
            Log.Error("backdrop", ex);
            _backdropOk = false;
            SystemBackdrop = null;
        }
    }

    private void ApplyPageBackdrop(double opacity)
    {
        var dark = IsDarkNow();
        var liquid = _settings.Theme == "liquid";
        var alpha = _backdropOk ? (byte)Math.Round(255 * opacity) : (byte)255;

        if (liquid)
        {
            // 毛玻璃：底色是一层极淡的蓝紫渐变，透过 Acrylic 看会更像玻璃而不是白纸
            var brush = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1)
            };

            if (dark)
            {
                brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(alpha, 18, 20, 28), Offset = 0 });
                brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(alpha, 24, 22, 34), Offset = 0.55 });
                brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(alpha, 16, 22, 30), Offset = 1 });
            }
            else
            {
                // 毛玻璃：极淡的蓝紫渐层，透过 Acrylic 才像玻璃而不是白纸
                brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(alpha, 226, 238, 255), Offset = 0 });
                brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(alpha, 236, 231, 255), Offset = 0.52 });
                brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(alpha, 248, 240, 255), Offset = 1 });
            }

            Root.Background = brush;
        }
        else
        {
            Color tint = dark
                ? Color.FromArgb(255, 28, 29, 34)
                : Color.FromArgb(255, 250, 250, 252);

            Root.Background = new SolidColorBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B));
        }

        GlassSheen.Opacity = liquid ? 1 : 0;

        _suppressGlass = true;
        GlassValueText.Text = $"{opacity * 100:0}%";
        GlassSlider.IsEnabled = _backdropOk;
        _suppressGlass = false;

        GlassHintText.Text = _backdropOk
            ? "越往上拖，背景越透，窗户后的内容越清楚。"
            : "当前系统不支持毛玻璃，滑块暂不可用。";

        BackdropStatusText.Text = _backdropOk
            ? liquid
                ? "已启用 Acrylic 实时模糊：身后的窗口与壁纸会被虚化后透出来。"
                : "已启用系统毛玻璃；浅色下是接近纯白的半透明，深色下偏灰。"
            : "当前系统或远程会话不支持毛玻璃，背景会保持不透明。";
    }

    private bool IsDarkNow()
    {
        if (_settings.Theme == "dark") return true;
        if (_settings.Theme is "light" or "liquid") return false;
        return Application.Current.RequestedTheme == ApplicationTheme.Dark;
    }

    // ---------------- 显示 / 关闭 ----------------

    public void ShowMain()
    {
        AppWindowRef.Show();
        Activate();
        WindowHelper.BringToFront(this);
        _ = RefreshWeatherAsync(false);
        RefreshInfo();
        RefreshUpdateUi();
        RefreshHome();
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_reallyClosing) return;

        // 关闭按钮＝把主窗口整个关掉（释放它的 XAML 树与渲染资源），程序留在托盘继续跑；
        // 下次从托盘/热键打开时由 App 重新 new 一个。不取消关闭，让窗口真正销毁。
        _reallyClosing = true;
        FlushNote();
        PersistGlass();
        SavePlacement();
        args.Cancel = false;
    }

    public void CloseForReal()
    {
        if (_reallyClosing)
        {
            return;
        }

        _reallyClosing = true;
        try
        {
            FlushNote();
            PersistGlass();
            SavePlacement();
        }
        catch { /* 退出路径上不拦异常 */ }
        Close();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _saveTimer.Stop();
        _weatherTimer.Stop();
        _dayTimer.Stop();
        _glassTimer.Stop();
        _focusTimer.Stop();
        _briefCts?.Cancel();
        _organizeCts?.Cancel();
        _agendaCts?.Cancel();
        _weekCts?.Cancel();
        _askCts?.Cancel();
        _breakdownCts?.Cancel();
        _paletteCts?.Cancel();
        _paletteHideCts?.Cancel();
        _updateClosed = true;
        _toastTimer.Stop();
        _update.Changed -= OnUpdateChanged;
        _noteStore.NoteChanged -= OnExternalNoteChanged;
        _weatherService.Updated -= OnWeatherUpdated;
        _habits.Changed -= OnHabitsChanged;
        _focusLog.Changed -= OnFocusChanged;
        _sync.Synced -= OnSyncSynced;
        App.Current.Notification -= ShowToast;
        PageCalendar.OpenDayRequested -= OnCalendarOpenDay;
        PageCalendar.NoteEdited -= OnCalendarNoteEdited;
        AppWindow.Closing -= OnAppWindowClosing;

        // 窗口关闭后把系统背景（亚克力控制器）摘掉，别让它跟着窗口对象拖着 GPU 资源
        try { SystemBackdrop = null; } catch { /* ignore */ }
    }

    public void SyncFromSettings()
    {
        RefreshSettingsControls();
        ApplyTheme();
        RefreshInfo();
        RenderTodos();
        UpdateGoalUi();
        if (_page == PageAiIndex && _settings.AiEnabled)
        {
            _ = RefreshAiBriefAsync(false);
            _ = RefreshWeekAsync(false);
        }
        if (_page == PageTodayIndex) _ = RefreshAgendaAsync(false);
        if (_page == PageToolsIndex) RefreshToolsPage();
        if (_page == PageSyncIndex) PageSync.Show();
        if (_page == PageNoteIndex) RefreshHome();
    }

    // ---------------- 按钮 ----------------

    private async void OnApplyCity(object sender, RoutedEventArgs e) => await ApplyCityAsync();

    private void OnCityBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        _ = ApplyCityAsync();
    }

    private async Task ApplyCityAsync()
    {
        var name = (CityBox.Text ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            CityHintText.Text = "请输入城市名，例如：杭州";
            return;
        }

        CityHintText.Text = $"正在解析「{name}」…";
        var geo = await WeatherService.GeocodeAsync(name);
        if (geo == null)
        {
            CityHintText.Text = $"找不到「{name}」，换个写法试试（例如：杭州 / 苏州）";
            return;
        }

        _settingsService.Update(s =>
        {
            s.WeatherCity = geo.Value.City;
            s.WeatherLat = geo.Value.Latitude;
            s.WeatherLon = geo.Value.Longitude;
            s.WeatherAutoLocate = false;
        });

        CityHintText.Text = $"当前使用：{geo.Value.City}";
        CityBox.Text = geo.Value.City;
        await RefreshWeatherAsync(true);
        App.Current.ApplySettingsToWindows();
    }

    private async void OnAutoLocate(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s =>
        {
            s.WeatherCity = string.Empty;
            s.WeatherLat = double.NaN;
            s.WeatherLon = double.NaN;
            s.WeatherAutoLocate = true;
        });

        CityBox.Text = string.Empty;
        CityHintText.Text = "正在按公网 IP 定位…";
        await RefreshWeatherAsync(true);
        CityHintText.Text = string.IsNullOrEmpty(_settings.WeatherCity)
            ? "定位失败，可手动输入城市"
            : $"当前使用：{_settings.WeatherCity}";
        CityBox.Text = _settings.WeatherCity;
        App.Current.ApplySettingsToWindows();
    }

    private async void OnRefreshWeatherClick(object sender, RoutedEventArgs e)
    {
        await RefreshWeatherAsync(true);
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _noteStore.NotesFolder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Error("open folder", ex);
        }
    }

    private void OnOpenRepo(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = RepoUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Error("open repo", ex);
        }
    }

    private void OnExitApp(object sender, RoutedEventArgs e) => App.Current.ExitApp();

    private void OnShowDesktopWidget(object sender, RoutedEventArgs e)
    {
        var next = !_settings.ShowDesktopWidget;
        _settingsService.Update(s => s.ShowDesktopWidget = next);
        RefreshSettingsControls();
        App.Current.ApplySettingsToWindows();
    }

    private void OnToggleWidget(object sender, RoutedEventArgs e) => App.Current.ToggleDesktopWidget();

    private void OnToggleBand(object sender, RoutedEventArgs e)
    {
        var next = !_settings.ShowTaskbarBand;
        _settingsService.Update(s => s.ShowTaskbarBand = next);
        RefreshSettingsControls();
        App.Current.ApplySettingsToWindows();
    }

    private void OnOpenQuickNote(object sender, RoutedEventArgs e) => App.Current.ShowQuickNote();

    // ---------------- 自动更新 ----------------

    private void OnUpdateChanged(object? sender, EventArgs e)
    {
        if (_updateClosed) return;
        DispatcherQueue.TryEnqueue(RefreshUpdateUi);
    }

    private void SaveAutoUpdate()
    {
        if (_suppressSettingsEvents) return;
        var on = AutoUpdateSwitch.IsOn;
        if (on == _settings.AutoCheckUpdate) return;

        // 只写设置与盘，不触发整轮 SyncShell（控制面板会自己刷新）
        _settingsService.UpdateQuiet(s => s.AutoCheckUpdate = on);
        if (on && _update.Stage == UpdateStage.Idle)
        {
            _ = CheckForUpdatesAsync(true);
        }
        else
        {
            RefreshUpdateUi();
        }
    }

    private async Task CheckForUpdatesAsync(bool userInitiated)
    {
        try
        {
            var info = await _update.CheckAsync(userInitiated);
            if (info != null && _update.Stage == UpdateStage.Available)
            {
                try
                {
                    await _update.DownloadAsync();
                }
                catch (OperationCanceledException)
                {
                    // 退出或超时
                }
                catch (Exception ex)
                {
                    Log.Error("update download", ex);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("update check", ex);
        }
        RefreshUpdateUi();
    }

    private async void OnUpdateActionClick(object sender, RoutedEventArgs e) => await HandleUpdateActionAsync();

    private async Task HandleUpdateActionAsync()
    {
        switch (_update.Stage)
        {
            case UpdateStage.Ready:
                await InstallUpdateAsync();
                break;
            case UpdateStage.Available:
                try { await _update.DownloadAsync(); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { Log.Error("update download", ex); }
                RefreshUpdateUi();
                break;
            case UpdateStage.Checking:
            case UpdateStage.Downloading:
            case UpdateStage.Installing:
                break;
            default:
                await CheckForUpdatesAsync(true);
                break;
        }
    }

    private async Task InstallUpdateAsync()
    {
        if (_updateInstalling || _update.Stage != UpdateStage.Ready) return;
        _updateInstalling = true;
        RefreshUpdateUi();
        try
        {
            FlushNote();
            PersistGlass();
            Log.Trace("update: install requested stage=" + _update.Stage + " ready=" + _update.ReadyPath + " installed=" + _update.IsInstalled);
            var started = await _update.ApplyAndExitAsync();
            Log.Trace("update: apply returned " + started);
            if (started)
            {
                // 安装程序 / 升级脚本会等本进程退出后接管，这里直接退出
                App.Current.ExitApp();
                return;
            }
        }
        catch (Exception ex)
        {
            Log.Error("update install", ex);
        }
        finally
        {
            _updateInstalling = false;
        }
        RefreshUpdateUi();
    }

    private async void OnUpdateBannerActionClick(object sender, RoutedEventArgs e)
    {
        if (_update.Stage == UpdateStage.Ready || _update.Stage == UpdateStage.Available)
        {
            await HandleUpdateActionAsync();
            return;
        }
        GoToPage(PageAboutIndex);
    }

    private void OnUpdateBannerLaterClick(object sender, RoutedEventArgs e)
    {
        _update.SkipCurrent();
        RefreshUpdateUi();
    }

    private void OnUpdateLaterClick(object sender, RoutedEventArgs e)
    {
        _update.SkipCurrent();
        RefreshUpdateUi();
    }

    private void OnUpdateReleaseClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var url = _update.Latest?.ReleaseUrl;
            if (string.IsNullOrWhiteSpace(url)) url = AppInfo.RepoUrl + "/releases";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Error("open release", ex);
        }
    }

    /// <summary>把更新服务的状态同步到顶部横幅、导航徽标与关于页卡片。</summary>
    private void RefreshUpdateUi()
    {
        if (UpdateBanner is null || UpdateActionButton is null) return;

        var u = _update;
        var info = u.Latest;
        var showBanner = u.ShouldPrompt && info != null;

        UpdateBanner.Visibility = showBanner ? Visibility.Visible : Visibility.Collapsed;
        UpdateNavBadge.Visibility = showBanner ? Visibility.Visible : Visibility.Collapsed;

        if (showBanner && info != null)
        {
            UpdateBannerTitle.Text = u.Stage switch
            {
                UpdateStage.Ready => $"新版本 {info.Tag} 已就绪",
                UpdateStage.Downloading => $"正在下载新版本 {info.Tag}",
                UpdateStage.Installing => $"正在准备升级到 {info.Tag}",
                _ => $"发现新版本 {info.Tag}"
            };
            UpdateBannerText.Text = u.Stage switch
            {
                UpdateStage.Downloading => $"{u.Progress * 100:0}% · 下载完成后可一键重启更新",
                UpdateStage.Ready => "已下载并校验完成，重启即可完成升级",
                UpdateStage.Installing => "即将退出并自动完成升级",
                _ => $"当前 {AppInfo.DisplayVersion} · 正在准备下载更新包"
            };
            UpdateBannerAction.Content = u.Stage == UpdateStage.Ready ? "立即更新" : "查看详情";
            UpdateBannerAction.IsEnabled = u.Stage != UpdateStage.Installing;
        }

        // 关于页卡片
        UpdateStatusText.Text = u.Message;
        UpdateScheduleText.Text = u.ScheduleText;
        UpdateActionButton.Content = u.IsBlockedNow
            ? "限流中"
            : u.Stage switch
            {
                UpdateStage.Checking => "正在检查…",
                UpdateStage.Downloading => "下载中…",
                UpdateStage.Ready => "立即更新并重启",
                UpdateStage.Installing => "正在准备…",
                UpdateStage.Failed => "重试",
                _ => "检查更新"
            };
        UpdateActionButton.IsEnabled = !u.IsBusy && !u.IsBlockedNow;

        var hasDetail = info != null && u.Stage is UpdateStage.Available or UpdateStage.Downloading or UpdateStage.Ready or UpdateStage.Installing or UpdateStage.Failed;
        UpdateDetailPanel.Visibility = hasDetail ? Visibility.Visible : Visibility.Collapsed;
        if (hasDetail && info != null)
        {
            var title = string.IsNullOrWhiteSpace(info.Title) ? info.Tag : info.Title;
            if (!title.Contains(info.VersionText, StringComparison.OrdinalIgnoreCase)) title = $"{title} · {info.Tag}";
            UpdateTitleText.Text = info.PublishedAt > DateTime.MinValue
                ? $"{title} · {info.PublishedAt:yyyy-MM-dd} 发布"
                : title;

            UpdateProgressBar.Visibility = u.Stage is UpdateStage.Downloading or UpdateStage.Installing
                ? Visibility.Visible
                : Visibility.Collapsed;
            UpdateProgressBar.Value = Math.Clamp(u.Progress * 100, 0, 100);

            var notes = UpdateService.FormatReleaseNotes(info.Notes);
            UpdateNotesText.Text = notes.Length == 0 ? "这个版本没有附带更新说明。" : notes;
            UpdateNotesText.Visibility = Visibility.Visible;

            UpdateLaterButton.Visibility = u.IsSkipped(info) ? Visibility.Collapsed : Visibility.Visible;
            UpdateLaterButton.IsEnabled = u.Stage is UpdateStage.Available or UpdateStage.Downloading or UpdateStage.Ready or UpdateStage.Installing;
        }
    }
}
