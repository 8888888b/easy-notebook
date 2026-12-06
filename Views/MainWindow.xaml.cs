using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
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

    private readonly SettingsService _settingsService;
    private readonly AppSettings _settings;
    private readonly NoteStore _noteStore;
    private readonly TodoStore _todoStore;
    private readonly WeatherService _weatherService;
    private readonly AiService _ai;
    private readonly DailyInfoService _dailyInfo = new();
    private readonly ExportService _export;
    private readonly BackupService _backup;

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
    private int _page = PageNoteIndex;
    private DateTime _currentDay = DateTime.Today;

    public MainWindow(
        SettingsService settingsService,
        NoteStore noteStore,
        TodoStore todoStore,
        WeatherService weatherService,
        AiService aiService)
    {
        InitializeComponent();

        _settingsService = settingsService;
        _settings = settingsService.Current;
        _noteStore = noteStore;
        _todoStore = todoStore;
        _weatherService = weatherService;
        _ai = aiService;
        _chatPath = Path.Combine(settingsService.Folder, "ai-chat.json");
        _export = new ExportService(settingsService.Folder);
        _backup = new BackupService(settingsService.Folder);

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
        GoToPage(PageNoteIndex);

        AppWindow.Closing += OnAppWindowClosing;
        Closed += OnClosed;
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
        AiSwitch.Toggled += OnAiToggled;
        AiProviderCombo.SelectionChanged += OnAiProviderChanged;
        AiPresetCombo.SelectionChanged += OnPresetChanged;
        GoalBox.ValueChanged += OnGoalChanged;
        _noteStore.NoteChanged += OnExternalNoteChanged;
        _weatherService.Updated += OnWeatherUpdated;
    }

    private void PlaceWindow()
    {
        var work = WindowHelper.GetWorkAreaAtCursor();
        int width = Math.Min(Px(DefaultWidth), work.Width);
        int height = Math.Min(Px(DefaultHeight), work.Height);
        int x = work.X + (work.Width - width) / 2;
        int y = work.Y + (work.Height - height) / 3;

        WindowHelper.Resize(this, width, height);
        WindowHelper.MoveTo(this, x, y);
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

        switch (page)
        {
            case PageNoteIndex:
                NoteBox.Focus(FocusState.Programmatic);
                break;
            case PageTodayIndex:
                RefreshInfo();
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
            _ => NavNote
        }).IsChecked = true;
        _suppressNav = false;
        ShowPage(page);
    }

    // ---------------- 笔记 ----------------

    private void LoadNote()
    {
        _suppressTextChanged = true;
        NoteBox.Text = _noteStore.LoadToday();
        _suppressTextChanged = false;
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
        DispatcherQueue.TryEnqueue(() =>
        {
            _suppressTextChanged = true;
            NoteBox.Text = e.Text;
            _suppressTextChanged = false;
            UpdateWordCount();
            UpdateSaveStatus();
            if (_page == PageHistoryIndex) LoadHistory();
        });
    }

    private void FlushNote()
    {
        _saveTimer.Stop();
        _noteStore.SaveToday(NoteBox.Text, this);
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
        var items = _todoStore.Sorted.ToList();
        TodoList.ItemsSource = items;

        TodoEmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var urgent = _todoStore.UrgentCount;
        TodoSummaryText.Text = items.Count == 0
            ? "0 项"
            : urgent > 0
                ? $"{_todoStore.Remaining} 项未完成 · 共 {items.Count} 项 · {urgent} 项标了优先级"
                : $"{_todoStore.Remaining} 项未完成 · 共 {items.Count} 项";

        UpdateTodoBadge();
        RefreshTodayTodo();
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
        if (sender is not CheckBox { DataContext: TodoItem item } box) return;

        // 列表重建时也会触发一次，此时控件状态与模型一致，直接忽略
        if (box.IsChecked == item.Done) return;

        _todoStore.Toggle(item.Id);
        RenderTodos();
    }

    private void OnRemoveTodo(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TodoItem item }) return;
        _todoStore.Remove(item.Id);
        RenderTodos();
    }

    private void OnCycleTodoPriority(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TodoItem item }) return;
        _todoStore.CyclePriority(item.Id);
        RenderTodos();
    }

    private void OnClearDoneTodo(object sender, RoutedEventArgs e)
    {
        _todoStore.ClearDone();
        RenderTodos();
    }

    private void OnGoTodo(object sender, RoutedEventArgs e) => GoToPage(PageTodoIndex);

    // ---------------- 历史 ----------------

    private void LoadHistory()
    {
        _history = _noteStore.Enumerate();

        var withContent = _history.Count(n => n.WordCount > 0);
        var words = _history.Sum(n => n.WordCount);
        HistoryCountText.Text = _history.Count == 0
            ? "还没有历史笔记。"
            : withContent == 0
                ? $"共 {_history.Count} 天记录，都还是空的。"
                : $"共 {_history.Count} 天记录，其中 {withContent} 天写过，合计 {words:N0} 字。";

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

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        _historyFilter = (NavSearchBox.Text ?? string.Empty).Trim();
        if (_page == PageHistoryIndex) ApplyHistoryFilter();
    }

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        GoToPage(PageHistoryIndex);
        ApplyHistoryFilter();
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
        }
        else
        {
            AiBriefText.Text = "AI 建议已关闭。打开上方开关后，这里会结合天气、星座、待办和笔记生成一条建议。";
            AiBriefMetaText.Text = string.Empty;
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
                s.AiModel = (AiPresetModelBox.Text ?? string.Empty).Trim();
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
            PlayBeep();
            UpdateFocusUi($"这 {_focusTotalSeconds / 60} 分钟走完了，起来动一下。");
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
            _currentDay = DateTime.Today;
            LoadNote();
            _todoStore.Reload();
            RenderTodos();
            LoadHistory();

            // 新的一天：清空对话记录，重新生成建议
            _chatStore.Clear();
            _chatBubbles.Clear();
            LoadChat();
            UpdateChatEmpty();
            _ = RefreshAiBriefAsync(true);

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
        }
        else
        {
            WeatherIconText.Text = snapshot.Symbol;
            WeatherTempText.Text = $"{snapshot.Temperature:0}°";
            WeatherConditionText.Text = snapshot.Condition;
            WeatherRangeText.Text = $"体感 {snapshot.Apparent:0}° · {snapshot.WindText}";

            RangeText.Text = $"{snapshot.Low}° ~ {snapshot.High}°";
            HumidityText.Text = $"{snapshot.Humidity}%";
            ApparentText.Text = $"{snapshot.Apparent:0}°";
            WindText.Text = snapshot.WindSpeed > 0
                ? $"{snapshot.WindText} · {snapshot.WindSpeed:0} km/h"
                : snapshot.WindText;
            AirText.Text = snapshot.Pm25 > 0
                ? $"{snapshot.AirQuality} · AQI {snapshot.Aqi} · PM2.5 {snapshot.Pm25:0}"
                : snapshot.AirQuality;

            TitleCityText.Text = snapshot.City;
            TitleWeatherIcon.Text = snapshot.Symbol;
            TitleWeatherText.Text = $"{snapshot.Temperature:0}° {snapshot.Condition}";

            TodayWeatherIcon.Text = snapshot.Symbol;
            TodayTempText.Text = $"{snapshot.Temperature:0}°";
            TodayWeatherMeta.Text = $"{snapshot.Condition} · {snapshot.City}";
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
        AiPresetModelBox.Text = string.IsNullOrWhiteSpace(_settings.AiModel) ? activePreset.Model : _settings.AiModel;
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
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_reallyClosing) return;

        // 关闭按钮收进托盘，程序继续在后台更新天气、保存笔记
        args.Cancel = true;
        FlushNote();
        PersistGlass();
        AppWindowRef.Hide();
    }

    public void CloseForReal()
    {
        _reallyClosing = true;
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
        _noteStore.NoteChanged -= OnExternalNoteChanged;
        _weatherService.Updated -= OnWeatherUpdated;
        AppWindow.Closing -= OnAppWindowClosing;
    }

    public void SyncFromSettings()
    {
        RefreshSettingsControls();
        ApplyTheme();
        RefreshInfo();
        RenderTodos();
        UpdateGoalUi();
        if (_page == PageAiIndex && _settings.AiEnabled) _ = RefreshAiBriefAsync(false);
        if (_page == PageToolsIndex) RefreshToolsPage();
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
}
