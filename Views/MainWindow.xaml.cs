using System;
using System.Linq;
using System.Threading.Tasks;
using EasyNotebook.Native;
using EasyNotebook.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace EasyNotebook.Views;

/// <summary>常规主窗口：左侧导航 + Windows 11「设置」风格的卡片页。</summary>
public sealed partial class MainWindow : Window
{
    private const int DefaultWidth = 1100;
    private const int DefaultHeight = 820;

    private const string RepoUrl = "https://github.com/8888888b/easy-notebook";

    private readonly SettingsService _settingsService;
    private readonly AppSettings _settings;
    private readonly NoteStore _noteStore;
    private readonly WeatherService _weatherService;
    private readonly DailyInfoService _dailyInfo = new();

    private readonly DispatcherTimer _saveTimer = new();
    private readonly DispatcherTimer _weatherTimer = new();
    private readonly DispatcherTimer _dayTimer = new();

    private bool _suppressTextChanged;
    private bool _suppressSettingsEvents;
    private bool _suppressNav;
    private bool _reallyClosing;
    private DateTime _currentDay = DateTime.Today;

    public MainWindow(SettingsService settingsService, NoteStore noteStore, WeatherService weatherService)
    {
        InitializeComponent();

        _settingsService = settingsService;
        _settings = settingsService.Current;
        _noteStore = noteStore;
        _weatherService = weatherService;

        Title = "方寸便签";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDrag);
        WindowHelper.ApplyRoundCorners(this, true);

        _saveTimer.Interval = TimeSpan.FromMilliseconds(600);
        _saveTimer.Tick += (_, _) => FlushNote();

        _weatherTimer.Interval = TimeSpan.FromMinutes(10);
        _weatherTimer.Tick += async (_, _) => await RefreshWeatherAsync(false);

        _dayTimer.Interval = TimeSpan.FromSeconds(30);
        _dayTimer.Tick += (_, _) => OnTick();

        WireEvents();
        ApplyTheme();
        RefreshSettingsControls();
        PlaceWindow();
        LoadNote();
        RefreshInfo();
        RefreshWeatherStatus();
        GoToPage(0);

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
        ThemeCombo.SelectionChanged += OnThemeChanged;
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

        PageNote.Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageWeather.Visibility = page == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageAppearance.Visibility = page == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageStartup.Visibility = page == 3 ? Visibility.Visible : Visibility.Collapsed;
        PageAbout.Visibility = page == 4 ? Visibility.Visible : Visibility.Collapsed;

        if (page == 1) _ = RefreshWeatherAsync(false);
        if (page == 0) NoteBox.Focus(FocusState.Programmatic);
    }

    /// <summary>供外部（托盘、热键）切到指定页，0 = 便签。</summary>
    public void GoToPage(int page)
    {
        _suppressNav = true;
        (page switch
        {
            1 => NavWeather,
            2 => NavAppearance,
            3 => NavStartup,
            4 => NavAbout,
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
    }

    private void UpdateSaveStatus()
    {
        StatusText.Text = _noteStore.LastSavedTime == DateTime.MinValue
            ? "自动保存已开启"
            : $"已保存 · {_noteStore.LastSavedTime:HH:mm}";
    }

    // ---------------- 今日信息 ----------------

    private void OnTick()
    {
        if (DateTime.Today != _currentDay)
        {
            _currentDay = DateTime.Today;
            LoadNote();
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
        var weather = info.Weather;
        var snapshot = _weatherService.Current;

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
        }

        LunarText.Text = $"{now:M月d日} {WeekText(now)} · {info.Almanac.Lunar.FullText}";

        ZodiacSymbol.Text = info.Horoscope.Symbol;
        ZodiacName.Text = info.Horoscope.Zodiac;
        ZodiacStars.Text = info.Horoscope.StarText;
        ZodiacComment.Text = info.Horoscope.Comment;

        YiText.Text = info.Almanac.YiLine;
        JiText.Text = info.Almanac.JiLine;

        var showZodiac = _settings.ShowHoroscope;
        var showAlmanac = _settings.ShowAlmanac;

        HumidityRow.Visibility = _settings.ShowHumidity ? Visibility.Visible : Visibility.Collapsed;
        ApparentRow.Visibility = _settings.ShowHumidity ? Visibility.Visible : Visibility.Collapsed;

        ZodiacRow.Visibility = showZodiac ? Visibility.Visible : Visibility.Collapsed;
        AlmanacRow.Visibility = showAlmanac ? Visibility.Visible : Visibility.Collapsed;
        InfoTopDivider.Visibility = showZodiac || showAlmanac ? Visibility.Visible : Visibility.Collapsed;
        InfoMidDivider.Visibility = showZodiac && showAlmanac ? Visibility.Visible : Visibility.Collapsed;

        TitleWeather.Visibility = _settings.ShowWeather ? Visibility.Visible : Visibility.Collapsed;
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

        if (ThemeCombo.Items.Count == 0)
        {
            ThemeCombo.Items.Add("跟随系统");
            ThemeCombo.Items.Add("浅色");
            ThemeCombo.Items.Add("深色");
        }
        ThemeCombo.SelectedIndex = _settings.Theme switch { "light" => 1, "dark" => 2, _ => 0 };

        if (BandSideCombo.Items.Count == 0)
        {
            BandSideCombo.Items.Add("任务栏左侧");
            BandSideCombo.Items.Add("任务栏右侧");
        }
        BandSideCombo.SelectedIndex = _settings.TaskbarBandSide == "right" ? 1 : 0;

        CityBox.Text = _settings.WeatherCity;
        CityHintText.Text = string.IsNullOrEmpty(_settings.WeatherCity)
            ? "当前按公网 IP 自动定位"
            : $"当前使用：{_settings.WeatherCity}";

        AboutText.Text = _noteStore.NotesFolder;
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

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSettingsEvents) return;
        var value = ThemeCombo.SelectedIndex switch { 1 => "light", 2 => "dark", _ => "system" };
        if (value == _settings.Theme) return;

        FlushNote();
        _settingsService.Update(s => s.Theme = value);
        App.Current.Restart();
    }

    private async void OnApplyCity(object sender, RoutedEventArgs e) => await ApplyCityAsync();

    private void OnCityBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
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

    private void OnOpenQuickNote(object sender, RoutedEventArgs e) => App.Current.ShowQuickNote();

    // ---------------- 主题 ----------------

    public void ApplyTheme()
    {
        var dark = IsDarkNow();
        Root.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;

        // 用系统强调色画导航指示条与开关，和「设置」应用一致
        try
        {
            var accent = new UISettings().GetColorValue(UIColorType.Accent);
            var brush = new SolidColorBrush(accent);
            Root.Resources["AccentBrush"] = brush;
            Application.Current.Resources["AccentBrush"] = brush;
        }
        catch (Exception ex)
        {
            Log.Error("accent color", ex);
        }

        // 便签编辑区去掉输入框的描边与聚焦下划线，让它像一张纸
        var noLine = new SolidColorBrush(Colors.Transparent);
        NoteBox.Resources["TextControlElevationBorderBrush"] = noLine;
        NoteBox.Resources["TextControlElevationBorderFocusedBrush"] = noLine;
        NoteBox.Resources["TextControlBackground"] = noLine;
        NoteBox.Resources["TextControlBackgroundPointerOver"] = noLine;
        NoteBox.Resources["TextControlBackgroundFocused"] = noLine;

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
    }

    private bool IsDarkNow()
    {
        if (_settings.Theme == "dark") return true;
        if (_settings.Theme == "light") return false;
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
        _noteStore.NoteChanged -= OnExternalNoteChanged;
        _weatherService.Updated -= OnWeatherUpdated;
        AppWindow.Closing -= OnAppWindowClosing;
    }

    public void SyncFromSettings()
    {
        RefreshSettingsControls();
        ApplyTheme();
        RefreshInfo();
    }
}
