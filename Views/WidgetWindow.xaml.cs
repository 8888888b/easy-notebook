using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EasyNotebook.Native;
using EasyNotebook.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;

namespace EasyNotebook.Views;

public sealed partial class WidgetWindow : Window
{
    private const int ExpandedWidth = 360;
    private const int ExpandedHeight = 560;
    private const int BubbleSize = 68;
    
    private double Scale => WindowHelper.GetScale(Hwnd);
    private int Px(double logical) => WindowHelper.ToPhysical(logical, Scale);
    private int PhysicalWidth => Px(ExpandedWidth);
    private int PhysicalHeight => Px(ExpandedHeight);

    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;
    private readonly NoteStore _noteStore;
    private readonly WeatherService _weatherService;
    private readonly AiService _ai;
    private readonly DailyInfoService _dailyInfo = new();

    private readonly DispatcherTimer _clockTimer = new();
    private readonly DispatcherTimer _saveTimer = new();
    private readonly DispatcherTimer _holdTimer = new();
    private readonly DispatcherTimer _briefTimer = new();

    private CancellationTokenSource? _briefCts;
    private bool _briefBusy;
    private bool _aiWasEnabled;

    private Point _pressOrigin;
    private bool _dragging;
    private PointInt32 _dragCursorStart;
    private PointInt32 _dragWindowStart;
    private bool _pointerDown;
    private bool _draggingStarted;
    private bool _bubblePress;
    private bool _suppressTextChanged;
    private bool _suppressSettingsEvents;
    private bool _isCollapsed;
    private bool _settingsOpen;
    private string _currentText = string.Empty;
    private DateTime _currentDay = DateTime.Today;
    private DateTime _noteDay = DateTime.Today;
    private Storyboard? _settingsStory;

    public WidgetWindow(
        SettingsService settingsService,
        NoteStore noteStore,
        WeatherService weatherService,
        AiService aiService)
    {
        InitializeComponent();

        _settingsService = settingsService;
        _settings = settingsService.Current;
        _noteStore = noteStore;
        _weatherService = weatherService;
        _ai = aiService;

        Title = "方寸便签";
        TrySetBackdrop();
        WindowHelper.ConfigureBorderless(this, _settings.AlwaysOnTop);

        _saveTimer.Interval = TimeSpan.FromMilliseconds(650);
        _saveTimer.Tick += (_, _) => FlushSave();

        _clockTimer.Interval = TimeSpan.FromSeconds(1);
        _clockTimer.Tick += (_, _) => RefreshClock();

        _holdTimer.Interval = TimeSpan.FromMilliseconds(380);
        _holdTimer.Tick += (_, _) => OnHoldElapsed();

        // 输入停下后稍等片刻再刷新 AI 提醒，避免每敲一个字都发请求
        _briefTimer.Interval = TimeSpan.FromSeconds(4);
        _briefTimer.Tick += (_, _) =>
        {
            _briefTimer.Stop();
            _ = RefreshAiCardAsync(false);
        };

        WireEvents();
        RestorePlacement();
        ApplyTheme();
        _aiWasEnabled = _settings.AiEnabled;
        ApplySettings();
        LoadNote();
        RefreshDaily();
        RefreshClock();
        // 定时器由 ShowWidget 启动：卡片收着的时候不每秒空转
        _ = StartFirstBriefAsync();

        _noteStore.NoteChanged += OnExternalNoteChanged;
        _weatherService.Updated += OnWeatherUpdated;
        Closed += (_, _) =>
        {
            _noteStore.NoteChanged -= OnExternalNoteChanged;
            _weatherService.Updated -= OnWeatherUpdated;
            _briefCts?.Cancel();
            _briefTimer.Stop();
            _clockTimer.Stop();
        };
    }

    private void OnWeatherUpdated(object? sender, WeatherSnapshot snapshot)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            RefreshDaily();
            _ = RefreshAiCardAsync(false);
        });
    }

    /// <summary>点一下头部天气，手动联网刷新。</summary>
    private async void OnWeatherRefreshRequested(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        await RefreshWeatherAsync();
    }

    public async Task RefreshWeatherAsync()
    {
        WeatherDot.Opacity = 0.35;
        try
        {
            await _weatherService.RefreshAsync();
        }
        catch (Exception ex)
        {
            Log.Error("refresh weather", ex);
        }
        finally
        {
            WeatherDot.Opacity = 1;
            RefreshDaily();
        }
    }

    public IntPtr Hwnd => WindowHelper.Handle(this);
    public AppWindow AppWindowRef => WindowHelper.GetAppWindow(this);

    private void TrySetBackdrop()
    {
        try
        {
            SystemBackdrop = new DesktopAcrylicBackdrop();
        }
        catch (Exception ex)
        {
            Log.Error("backdrop acrylic", ex);
            try
            {
                SystemBackdrop = new MicaBackdrop { Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt };
            }
            catch (Exception ex2)
            {
                Log.Error("backdrop mica", ex2);
                Card.Background = new SolidColorBrush(Color.FromArgb(0xF2, 0xF6, 0xF7, 0xFA));
            }
        }
    }

    private void WireEvents()
    {
        NoteBox.TextChanged += OnNoteTextChanged;
        PinButton.Click += (_, _) => TogglePin();
        SettingsButton.Click += (_, _) => ShowSettings();
        HeaderWeather.PointerPressed += OnWeatherRefreshRequested;
        ToolTipService.SetToolTip(HeaderWeather, "点击刷新实时天气");
        BackButton.Click += (_, _) => HideSettings();
        OpenMainButton.Click += (_, _) => App.Current.ShowMain();
        CollapseButton.Click += (_, _) => Collapse();
        HideButton.Click += (_, _) => HideToTray();

        RootHost.KeyDown += OnRootKeyDown;
        Card.PointerPressed += OnCardPointerPressed;
        Card.PointerMoved += OnCardPointerMoved;
        Card.PointerReleased += OnPointerReleased;
        Card.PointerCanceled += OnPointerReleased;
        Card.PointerCaptureLost += OnPointerReleased;

        BubbleRoot.PointerPressed += OnBubblePointerPressed;
        BubbleRoot.PointerMoved += OnCardPointerMoved;
        BubbleRoot.PointerReleased += OnPointerReleased;
        BubbleRoot.PointerCanceled += OnPointerReleased;
        BubbleRoot.PointerCaptureLost += OnPointerReleased;

        WeatherSwitch.Toggled += (_, _) => SaveToggles();
        HumiditySwitch.Toggled += (_, _) => SaveToggles();
        HoroscopeSwitch.Toggled += (_, _) => SaveToggles();
        AlmanacSwitch.Toggled += (_, _) => SaveToggles();
        AiSwitch.Toggled += (_, _) => SaveToggles();
        AlwaysOnTopSwitch.Toggled += (_, _) => SaveToggles();
        StartupSwitch.Toggled += (_, _) => SaveToggles();
        ZodiacCombo.SelectionChanged += OnZodiacChanged;
        ThemeCombo.SelectionChanged += OnThemeChanged;
        OpenFolderButton.Click += (_, _) => OpenNotesFolder();
        ExitButton.Click += (_, _) => App.Current.ExitApp();
        SettingsScroll.ViewChanged += (_, _) => UpdateSettingsFade();
    }

    /// <summary>滚到底时收起底部渐隐，否则提示下方还有内容。</summary>
    private void UpdateSettingsFade()
    {
        // 布局尚未完成时 ScrollableHeight 为 0，此时保持渐隐可见（设置项始终超出一屏）
        if (SettingsScroll.ScrollableHeight <= 0)
        {
            SettingsFade.Visibility = Visibility.Visible;
            return;
        }

        var remaining = SettingsScroll.ScrollableHeight - SettingsScroll.VerticalOffset;
        SettingsFade.Visibility = remaining > 4 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------- 数据 ----------------

    private void LoadNote()
    {
        _noteDay = DateTime.Today;
        _currentText = _noteStore.Load(_noteDay);
        _suppressTextChanged = true;
        NoteBox.Text = _currentText;
        _suppressTextChanged = false;
        UpdateWordCount();
        UpdateSaveStatus(_noteStore.LastSavedTime == DateTime.MinValue ? "今日新页" : "已保存");
    }

    private void OnNoteTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressTextChanged) return;
        UpdateWordCount();
        UpdateSaveStatus("正在保存…", 0.35);
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void FlushSave()
    {
        _saveTimer.Stop();
        var text = NoteBox.Text ?? string.Empty;
        if (text == _currentText) return;
        // 空便签不落盘，免得留下空的 yyyy-MM-dd.md
        if (text.Length == 0 && !_noteStore.ExistsFor(_noteDay))
        {
            _currentText = text;
            UpdateSaveStatus("今日新页");
            return;
        }
        _currentText = text;
        _noteStore.SaveFor(_noteDay, text, this);
        UpdateSaveStatus("已保存");
        ScheduleAiBrief();
    }

    private void OnExternalNoteChanged(object? sender, NoteChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, this)) return;
        // 卡片只显示今天：往日补记 / 同步拉回的旧文件不该覆盖今天的编辑框
        if (e.Date.Date != _noteDay.Date && DateTime.Today != e.Date.Date) return;
        // 别的窗口写入了新一天的内容：先切到新的一天，别把今天的内容写回昨天的文件
        if (DateTime.Today != _noteDay)
        {
            _noteDay = DateTime.Today;
            _currentDay = _noteDay;
            RefreshDaily();
        }
        _suppressTextChanged = true;
        NoteBox.Text = e.Text;
        _suppressTextChanged = false;
        _currentText = e.Text;
        UpdateWordCount();
        UpdateSaveStatus("已保存");
    }

    private void UpdateSaveStatus(string text, double dotOpacity = 0.75)
    {
        SaveStatusText.Text = text;
        SaveDot.Opacity = dotOpacity;
        if (text == "已保存")
        {
            SaveStatusText.Text = "已保存 · " + DateTime.Now.ToString("HH:mm");
        }
    }

    private void RefreshClock()
    {
        var now = DateTime.Now;
        var clock = now.ToString("HH:mm");
        if (ClockText.Text != clock)
        {
            ClockText.Text = clock;
        }

        if (now.Date != _currentDay)
        {
            // 先把昨天尚未保存的内容按昨天日期落盘，再载入今天的新页
            FlushSave();
            _currentDay = now.Date;
            LoadNote();
            RefreshDaily();
            _ = RefreshAiCardAsync(true);
        }
    }

    private void RefreshDaily()
    {
        var now = DateTime.Now;
        var zodiac = string.IsNullOrEmpty(_settings.Zodiac) || _settings.Zodiac == SettingsService.AutoZodiac
            ? SettingsService.ZodiacForDate(now)
            : _settings.Zodiac;
        var snapshot = _weatherService.Current;
        var info = _dailyInfo.Build(now, zodiac, snapshot);
        var hasWeather = snapshot != null;

        var week = now.DayOfWeek switch
        {
            DayOfWeek.Monday => "周一",
            DayOfWeek.Tuesday => "周二",
            DayOfWeek.Wednesday => "周三",
            DayOfWeek.Thursday => "周四",
            DayOfWeek.Friday => "周五",
            DayOfWeek.Saturday => "周六",
            _ => "周日"
        };

        var lunarPart = string.IsNullOrEmpty(info.Almanac.Lunar.ShortText)
            ? string.Empty
            : "  ·  " + info.Almanac.Lunar.ShortText;
        DateText.Text = $"{now.Month}月{now.Day}日 {week}{lunarPart}";

        if (hasWeather)
        {
            WeatherTempText.Text = info.Weather.TempText;
            WeatherCondText.Text = info.Weather.Condition;
            WeatherDot.Fill = new SolidColorBrush(WeatherAccent(info.Weather.Condition));

            WeatherValueText.Text = $"{info.Weather.Low}°~{info.Weather.High}° · {info.Weather.Wind}";
            WeatherSourceText.Text = info.Weather.CityLine;
            HumidityValueText.Text = string.IsNullOrEmpty(info.Weather.AirQuality)
                ? $"{info.Weather.Humidity}%"
                : $"{info.Weather.Humidity}% · 空气{info.Weather.AirQuality}";
        }
        else
        {
            WeatherTempText.Text = "—°";
            WeatherCondText.Text = "待联网";
            WeatherDot.Fill = new SolidColorBrush(Color.FromArgb(0xFF, 0x8A, 0x90, 0x9C));

            WeatherValueText.Text = "天气数据待更新";
            WeatherSourceText.Text = "点击此处联网获取";
            HumidityValueText.Text = "—";
        }

        ZodiacSymbolText.Text = info.Horoscope.Symbol;
        ZodiacNameText.Text = info.Horoscope.Zodiac;
        StarFilledText.Text = new string('\uE735', Math.Clamp(info.Horoscope.Stars, 0, 5));
        StarEmptyText.Text = new string('\uE734', 5 - Math.Clamp(info.Horoscope.Stars, 0, 5));
        HoroscopeCommentText.Text = info.Horoscope.Comment;

        AlmanacYiText.Text = info.Almanac.YiLine;
        AlmanacJiText.Text = info.Almanac.JiLine;
    }

    // ---------------- AI 提醒 ----------------

    private void OnAiCardTapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        App.Current.ShowMain(4);
    }

    /// <summary>等首次天气请求落定再生成建议，避免用「未联网」的上下文写提醒。</summary>
    private async Task StartFirstBriefAsync()
    {
        for (var i = 0; i < 24 && _weatherService.Current is null; i++)
        {
            await Task.Delay(500);
        }

        await RefreshAiCardAsync(false);
    }

    private void ScheduleAiBrief()
    {
        if (!_settings.AiEnabled) return;
        _briefTimer.Stop();
        _briefTimer.Start();
    }

    private async Task RefreshAiCardAsync(bool force)
    {
        if (!_settings.AiEnabled)
        {
            AiCard.Visibility = Visibility.Collapsed;
            return;
        }

        AiCard.Visibility = Visibility.Visible;
        if (_briefBusy) return;

        _briefBusy = true;
        AiBriefText.Opacity = 0.55;

        _briefCts?.Cancel();
        _briefCts?.Dispose();
        _briefCts = new CancellationTokenSource();

        try
        {
            var brief = await _ai.GetBriefAsync(force, _briefCts.Token);
            if (string.IsNullOrWhiteSpace(brief.Text))
            {
                AiBriefText.Text = "暂时没有可用的提醒。";
                AiSourceText.Text = string.Empty;
            }
            else
            {
                AiBriefText.Text = brief.Text;
                AiSourceText.Text = (brief.FromLocal ? "本地 · " : "AI · ") + brief.CreatedAt.ToString("HH:mm");
                ToolTipService.SetToolTip(AiCard, brief.SourceText + "，点击打开主窗口的 AI 建议");
            }
        }
        catch (OperationCanceledException)
        {
            // 连续刷新或窗口关闭，忽略
        }
        catch (Exception ex)
        {
            AiBriefText.Text = "AI 提醒暂不可用：" + ShortenText(ex.Message, 42);
            AiSourceText.Text = string.Empty;
        }
        finally
        {
            AiBriefText.Opacity = 1;
            _briefBusy = false;
        }
    }

    private static string ShortenText(string text, int max)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var clean = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return clean.Length <= max ? clean : clean[..max] + "…";
    }

    private static Color WeatherAccent(string condition) => condition switch
    {
        "晴" => Color.FromArgb(0xFF, 0xC7, 0x8A, 0x2E),
        "晴间多云" => Color.FromArgb(0xFF, 0xC2, 0x94, 0x3C),
        "多云" => Color.FromArgb(0xFF, 0x8A, 0x90, 0x9C),
        "阴" => Color.FromArgb(0xFF, 0x6E, 0x74, 0x80),
        "雾" => Color.FromArgb(0xFF, 0x9A, 0x9E, 0xA6),
        "毛毛雨" => Color.FromArgb(0xFF, 0x6C, 0x94, 0xB8),
        "小雨" => Color.FromArgb(0xFF, 0x4F, 0x80, 0xB8),
        "中雨" => Color.FromArgb(0xFF, 0x42, 0x71, 0xA8),
        "大雨" => Color.FromArgb(0xFF, 0x35, 0x63, 0x99),
        "冻雨" => Color.FromArgb(0xFF, 0x5C, 0x88, 0xB2),
        "阵雨" => Color.FromArgb(0xFF, 0x3F, 0x74, 0xB0),
        "强阵雨" => Color.FromArgb(0xFF, 0x35, 0x66, 0xA0),
        "暴雨" => Color.FromArgb(0xFF, 0x2E, 0x59, 0x8C),
        "雷阵雨" => Color.FromArgb(0xFF, 0x6B, 0x6F, 0xC2),
        "雷暴冰雹" => Color.FromArgb(0xFF, 0x7A, 0x5F, 0xB8),
        "小雪" => Color.FromArgb(0xFF, 0x7F, 0xA8, 0xBE),
        "中雪" => Color.FromArgb(0xFF, 0x6C, 0x97, 0xAF),
        "大雪" => Color.FromArgb(0xFF, 0x5C, 0x86, 0xA0),
        "雪粒" => Color.FromArgb(0xFF, 0x7F, 0xA8, 0xBE),
        "阵雪" => Color.FromArgb(0xFF, 0x74, 0x9D, 0xB4),
        "强阵雪" => Color.FromArgb(0xFF, 0x5C, 0x86, 0xA0),
        _ => Color.FromArgb(0xFF, 0x8A, 0x90, 0x9C)
    };

    private void UpdateWordCount()
    {
        var text = NoteBox.Text ?? string.Empty;
        var count = text.Count(c => !char.IsWhiteSpace(c));
        WordCountText.Text = count == 0 ? string.Empty : $"{count} 字";
    }

    // ---------------- 设置应用 ----------------

    private void ApplySettings()
    {
        WeatherRow.Visibility = _settings.ShowWeather ? Visibility.Visible : Visibility.Collapsed;
        HeaderWeather.Visibility = _settings.ShowWeather ? Visibility.Visible : Visibility.Collapsed;
        HumidityRow.Visibility = _settings.ShowHumidity ? Visibility.Visible : Visibility.Collapsed;
        HoroscopeRow.Visibility = _settings.ShowHoroscope ? Visibility.Visible : Visibility.Collapsed;
        AlmanacRow.Visibility = _settings.ShowAlmanac ? Visibility.Visible : Visibility.Collapsed;

        var anyInfo = _settings.ShowWeather || _settings.ShowHumidity || _settings.ShowHoroscope || _settings.ShowAlmanac;
        InfoCard.Visibility = anyInfo ? Visibility.Visible : Visibility.Collapsed;
        InfoCard.Margin = new Thickness(16, anyInfo ? 6 : 0, 16, anyInfo ? 6 : 0);

        var aiOn = _settings.AiEnabled;
        AiCard.Visibility = aiOn ? Visibility.Visible : Visibility.Collapsed;
        if (aiOn && !_aiWasEnabled) _ = RefreshAiCardAsync(true);
        _aiWasEnabled = aiOn;

        PinButton.Content = _settings.AlwaysOnTop ? "\uE840" : "\uE718";
        ToolTipService.SetToolTip(PinButton, _settings.AlwaysOnTop ? "已置顶（点击取消）" : "置顶显示");

        WindowHelper.SetAlwaysOnTop(this, _settings.AlwaysOnTop);
        ApplyTheme();
        RefreshSettingsControls();
    }

    private void ApplyTheme()
    {
        var theme = _settings.Theme switch
        {
            "light" or "liquid" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        RootHost.RequestedTheme = theme;
        NoteBox.RequestedTheme = theme;

        // TextBox 的正文颜色来自 TextControlForeground 主题资源，显式覆盖以跟随当前主题
        var fg = new SolidColorBrush(IsDarkNow()
            ? Color.FromArgb(0xFF, 0xF3, 0xF4, 0xF7)
            : Color.FromArgb(0xFF, 0x16, 0x18, 0x1D));
        NoteBox.Foreground = fg;
        NoteBox.Resources["TextControlForeground"] = fg;
        NoteBox.Resources["TextControlForegroundPointerOver"] = fg;
        NoteBox.Resources["TextControlForegroundFocused"] = fg;
        NoteBox.Resources["TextControlForegroundDisabled"] = fg;
    }

    private bool IsDarkNow()
    {
        if (_settings.Theme == "dark") return true;
        if (_settings.Theme is "light" or "liquid") return false;
        return Application.Current.RequestedTheme == ApplicationTheme.Dark;
    }

    private void RefreshSettingsControls()
    {
        _suppressSettingsEvents = true;

        WeatherSwitch.IsOn = _settings.ShowWeather;
        HumiditySwitch.IsOn = _settings.ShowHumidity;
        HoroscopeSwitch.IsOn = _settings.ShowHoroscope;
        AlmanacSwitch.IsOn = _settings.ShowAlmanac;
        AiSwitch.IsOn = _settings.AiEnabled;
        AlwaysOnTopSwitch.IsOn = _settings.AlwaysOnTop;
        StartupSwitch.IsOn = _settings.LaunchAtStartup;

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

        if (ThemeCombo.Items.Count == 0)
        {
            ThemeCombo.Items.Add("跟随系统");
            ThemeCombo.Items.Add("浅色");
            ThemeCombo.Items.Add("深色");
            ThemeCombo.Items.Add("毛玻璃");
        }
        ThemeCombo.SelectedIndex = _settings.Theme switch { "light" => 1, "dark" => 2, "liquid" => 3, _ => 0 };

        VersionText.Text = $"方寸便签 · {AppInfo.VersionText} · " + _noteStore.NotesFolder;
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
            s.AiEnabled = AiSwitch.IsOn;
            s.AlwaysOnTop = AlwaysOnTopSwitch.IsOn;
            s.LaunchAtStartup = StartupSwitch.IsOn;
        });

        StartupHelper.Apply(_settings.LaunchAtStartup, Environment.ProcessPath);
        ApplySettings();
    }

    private void OnZodiacChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSettingsEvents || ZodiacCombo.SelectedItem is not string zodiac) return;
        _settingsService.Update(s => s.Zodiac = zodiac);
        RefreshDaily();
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSettingsEvents) return;
        var value = ThemeCombo.SelectedIndex switch { 1 => "light", 2 => "dark", 3 => "liquid", _ => "system" };
        if (value == _settings.Theme) return;

        FlushSave();
        _settingsService.Update(s => s.Theme = value);
        // 走统一的 Restart：它先交出单实例锁再拉起新进程，否则新进程会被当成第二实例直接退出
        App.Current.Restart();
    }

    private void TogglePin()
    {
        var next = !_settings.AlwaysOnTop;
        _settingsService.Update(s => s.AlwaysOnTop = next);
        ApplySettings();
    }

    private void OpenNotesFolder()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{_noteStore.NotesFolder}\"",
                UseShellExecute = true
            });
        }
        catch { /* ignore */ }
    }

    // ---------------- 设置面板动画 ----------------

    private void ShowSettings()
    {
        if (_settingsOpen) return;
        _settingsOpen = true;
        RefreshSettingsControls();

        var transform = new TranslateTransform();
        SettingsLayer.RenderTransform = transform;
        SettingsLayer.Visibility = Visibility.Visible;

        // 下拉框填充项目时会触发 BringIntoView 把滚动条带偏，这里强制回到顶部
        SettingsScroll.ChangeView(null, 0, null, true);
        DispatcherQueue.TryEnqueue(UpdateSettingsFade);

        var storyboard = new Storyboard();
        storyboard.Children.Add(CreateAnimation(transform, "X", 32, 0, 260));
        storyboard.Children.Add(CreateAnimation(SettingsLayer, "Opacity", 0, 1, 200));
        _settingsStory = storyboard;
        storyboard.Begin();
    }

    private void HideSettings()
    {
        if (!_settingsOpen) return;
        _settingsOpen = false;

        var transform = SettingsLayer.RenderTransform as TranslateTransform ?? new TranslateTransform();
        SettingsLayer.RenderTransform = transform;

        var storyboard = new Storyboard();
        storyboard.Children.Add(CreateAnimation(transform, "X", 0, 26, 180));
        storyboard.Children.Add(CreateAnimation(SettingsLayer, "Opacity", 1, 0, 150));
        _settingsStory = storyboard;
        storyboard.Completed += (_, _) =>
        {
            if (!_settingsOpen)
            {
                SettingsLayer.Visibility = Visibility.Collapsed;
            }
        };
        storyboard.Begin();
    }

    private static DoubleAnimation CreateAnimation(DependencyObject target, string property, double from, double to, double ms)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        return animation;
    }

    // ---------------- 拖动 ----------------

    private void OnCardPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_settingsOpen) return;
        var point = e.GetCurrentPoint((UIElement)sender);
        if (!point.Properties.IsLeftButtonPressed) return;

        _pressOrigin = point.Position;
        _pointerDown = true;
        _draggingStarted = false;
        _bubblePress = false;
        try { Card.CapturePointer(e.Pointer); } catch { }

        _holdTimer.Start();
    }

    private void OnBubblePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint((UIElement)sender);
        if (!point.Properties.IsLeftButtonPressed) return;

        _pressOrigin = point.Position;
        _pointerDown = true;
        _draggingStarted = false;
        _bubblePress = true;
        try { BubbleRoot.CapturePointer(e.Pointer); } catch { }

        _holdTimer.Start();
    }

    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape && _settingsOpen)
        {
            e.Handled = true;
            HideSettings();
        }
    }

    private void OnCardPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragging)
        {
            NativeMethods.GetCursorPos(out var cursor);
            var x = _dragWindowStart.X + (cursor.X - _dragCursorStart.X);
            var y = _dragWindowStart.Y + (cursor.Y - _dragCursorStart.Y);
            WindowHelper.MoveTo(this, x, y);
            return;
        }

        if (!_pointerDown || _draggingStarted) return;
        var p = sender is UIElement element ? e.GetCurrentPoint(element).Position : e.GetCurrentPoint(Card).Position;
        if (Math.Abs(p.X - _pressOrigin.X) > 10 || Math.Abs(p.Y - _pressOrigin.Y) > 10)
        {
            _pointerDown = false;
            _holdTimer.Stop();
        }
    }

    private static bool IsLeftButtonDown() => (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON) & 0x8000) != 0;

    private void OnHoldElapsed()
    {
        _holdTimer.Stop();
        if (!_pointerDown || _draggingStarted) return;
        if (!IsLeftButtonDown())
        {
            // 按键已经抬起但没收到释放事件：视为一次普通点击
            _pointerDown = false;
            return;
        }
        StartDrag();
    }

    private void StartDrag()
    {
        _holdTimer.Stop();
        _draggingStarted = true;
        _pointerDown = false;

        try
        {
            NativeMethods.GetCursorPos(out var cursor);
            _dragCursorStart = new PointInt32(cursor.X, cursor.Y);
            _dragWindowStart = AppWindowRef.Position;
            _dragging = true;
            Card.Opacity = 0.97;
            BubbleCard.Opacity = 0.97;
        }
        catch { /* ignore */ }
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _holdTimer.Stop();
        var wasBubble = _bubblePress;
        var dragged = _draggingStarted;

        _pointerDown = false;
        _draggingStarted = false;
        _bubblePress = false;

        if (_dragging)
        {
            _dragging = false;
            _draggingStarted = false;
            Card.Opacity = 1;
            BubbleCard.Opacity = 1;
            SavePlacement();
        }

        try { Card.ReleasePointerCapture(e.Pointer); } catch { }
        try { BubbleRoot.ReleasePointerCapture(e.Pointer); } catch { }

        if (wasBubble && !dragged && _isCollapsed)
        {
            Expand();
        }
    }

    // ---------------- 收起 / 展开 ----------------

    public void Collapse()
    {
        if (_isCollapsed) return;
        FlushSave();
        _isCollapsed = true;

        ExpandedRoot.Visibility = Visibility.Collapsed;
        BubbleRoot.Visibility = Visibility.Visible;
        WindowHelper.Resize(this, Px(BubbleSize), Px(BubbleSize));
        _settingsService.UpdateQuiet(s => s.Collapsed = true);
    }

    public void Expand()
    {
        if (!_isCollapsed) return;
        _isCollapsed = false;

        var pos = AppWindowRef.Position;
        var work = WindowHelper.GetWorkArea(Hwnd);
        int w = PhysicalWidth, h = PhysicalHeight;
        int x = Math.Clamp(pos.X, work.X, Math.Max(work.X, work.X + work.Width - w));
        int y = Math.Clamp(pos.Y, work.Y, Math.Max(work.Y, work.Y + work.Height - h));
        WindowHelper.MoveTo(this, x, y);

        BubbleRoot.Visibility = Visibility.Collapsed;
        ExpandedRoot.Visibility = Visibility.Visible;
        WindowHelper.Resize(this, w, h);
        _settingsService.UpdateQuiet(s => s.Collapsed = false);
        RefreshClock();
    }

    public bool IsCollapsed => _isCollapsed;

    // ---------------- 显示 / 隐藏 ----------------

    public void ShowWidget()
    {
        EnsurePlacementValid();
        AppWindowRef.Show();
        Activate();
        if (_settings.AlwaysOnTop)
        {
            WindowHelper.SetAlwaysOnTop(this, true);
        }
        _clockTimer.Start();
        RefreshClock();
    }

    public void HideToTray()
    {
        FlushSave();
        _clockTimer.Stop();
        AppWindowRef.Hide();
    }

    public bool IsWidgetVisible
    {
        get
        {
            // 启动瞬间窗口句柄可能还没就绪，此时当作不可见
            try
            {
                return AppWindowRef?.IsVisible == true;
            }
            catch
            {
                return false;
            }
        }
    }

    public void ToggleVisible()
    {
        if (IsWidgetVisible)
        {
            HideToTray();
        }
        else
        {
            ShowWidget();
        }
    }

    // ---------------- 位置 ----------------

    private void RestorePlacement()
    {
        var work = WindowHelper.GetWorkAreaAtCursor();
        int width = _settings.Collapsed ? Px(BubbleSize) : PhysicalWidth;
        int height = _settings.Collapsed ? Px(BubbleSize) : PhysicalHeight;

        double left = _settings.Left;
        double top = _settings.Top;

        // 记住的位置只要还在任意一块屏幕上就原样恢复（可能是在副屏上），否则回到光标所在屏幕右下角
        if (double.IsNaN(left) || double.IsNaN(top) || !WindowHelper.IsOnAnyScreen((int)left, (int)top, width, height))
        {
            left = work.X + work.Width - width - 28;
            top = work.Y + work.Height - height - 28;
            left = Math.Clamp(left, work.X, Math.Max(work.X, work.X + work.Width - width));
            top = Math.Clamp(top, work.Y, Math.Max(work.Y, work.Y + work.Height - height));
        }

        WindowHelper.Resize(this, width, height);
        WindowHelper.MoveTo(this, (int)left, (int)top);

        if (_settings.Collapsed)
        {
            _isCollapsed = true;
            ExpandedRoot.Visibility = Visibility.Collapsed;
            BubbleRoot.Visibility = Visibility.Visible;
        }
    }

    private void SavePlacement()
    {
        try
        {
            var pos = AppWindowRef.Position;
            _settingsService.UpdateQuiet(s =>
            {
                s.Left = pos.X;
                s.Top = pos.Y;
            });
        }
        catch { /* ignore */ }
    }

    private void EnsurePlacementValid()
    {
        var pos = AppWindowRef.Position;
        var size = AppWindowRef.Size;
        var work = WindowHelper.GetWorkArea(Hwnd);
        if (pos.X + size.Width > work.X && pos.X < work.X + work.Width && pos.Y + size.Height > work.Y && pos.Y < work.Y + work.Height)
        {
            return;
        }

        int x = Math.Clamp(pos.X, work.X, Math.Max(work.X, work.X + work.Width - size.Width));
        int y = Math.Clamp(pos.Y, work.Y, Math.Max(work.Y, work.Y + work.Height - size.Height));
        WindowHelper.MoveTo(this, x, y);
    }

    public void ApplySettingsFromService()
    {
        ApplySettings();
        RefreshDaily();
    }

    public void FlushPendingSave() => FlushSave();
}
