using System;
using EasyNotebook.Native;
using EasyNotebook.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.Graphics;
using Windows.System;

namespace EasyNotebook.Views;

/// <summary>托盘右键弹出的速记小窗：与悬浮窗共用「今日笔记」，自动保存。</summary>
public sealed partial class QuickNoteWindow : Window
{
    private const int WindowWidth = 340;
    private const int WindowHeight = 232;

    private int Px(double logical) => WindowHelper.ToPhysical(logical, WindowHelper.GetScale(Hwnd));
    private IntPtr Hwnd => WindowHelper.Handle(this);

    private readonly SettingsService _settings;
    private readonly NoteStore _noteStore;
    private readonly DispatcherTimer _saveTimer = new();

    private bool _suppressTextChanged;
    private string _currentText = string.Empty;
    private DateTime _noteDay = DateTime.Today;
    private bool _isOpen;

    public QuickNoteWindow(SettingsService settings, NoteStore noteStore)
    {
        InitializeComponent();
        _settings = settings;
        _noteStore = noteStore;

        Title = "速记";
        TrySetBackdrop();
        WindowHelper.ConfigureBorderless(this, true);

        _saveTimer.Interval = TimeSpan.FromMilliseconds(500);
        _saveTimer.Tick += (_, _) => FlushSave();

        RootHost.RequestedTheme = settings.Current.Theme switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        ApplyNoteForeground();

        NoteBox.TextChanged += OnNoteTextChanged;
        NoteBox.KeyDown += OnNoteKeyDown;
        CloseButton.Click += (_, _) => HidePopup();
        OpenMainButton.Click += (_, _) => OpenMainRequested?.Invoke(this, EventArgs.Empty);
        Activated += OnActivated;
        _noteStore.NoteChanged += OnExternalNoteChanged;
    }

    public event EventHandler? OpenMainRequested;

    public bool IsOpen => _isOpen;

    public void ShowNearCursor()
    {
        _noteDay = DateTime.Today;
        _currentText = _noteStore.Load(_noteDay);
        _suppressTextChanged = true;
        NoteBox.Text = _currentText;
        _suppressTextChanged = false;

        var now = DateTime.Now;
        var lunar = LunarCalendar.Get(now).ShortText;
        HeaderDateText.Text = string.IsNullOrEmpty(lunar)
            ? $"{now:M月d日} {now:HH:mm}"
            : $"{now:M月d日} · {lunar}";
        SaveStatusText.Text = "自动保存 · " + now.ToString("HH:mm");

        var work = WindowHelper.GetWorkAreaAtCursor();
        var cursor = WindowHelper.GetCursorPosition();

        int w = Px(WindowWidth), h = Px(WindowHeight);
        int x = cursor.X + 14;
        int y = cursor.Y + 10;
        if (x + w > work.X + work.Width - 8) x = cursor.X - w - 14;
        if (y + h > work.Y + work.Height - 8) y = cursor.Y - h - 10;

        x = Math.Max(work.X + 8, Math.Min(x, work.X + work.Width - w - 8));
        y = Math.Max(work.Y + 8, Math.Min(y, work.Y + work.Height - h - 8));

        WindowHelper.Resize(this, w, h);
        WindowHelper.MoveTo(this, x, y);
        WindowHelper.SetAlwaysOnTop(this, true);
        AppWindowRef.Show();
        Activate();
        ApplyNoteForeground();
        NoteBox.Focus(FocusState.Programmatic);
        _isOpen = true;
    }

    public void HidePopup()
    {
        if (!_isOpen) return;
        FlushSave();
        _isOpen = false;
        AppWindowRef.Hide();
    }

    public AppWindow AppWindowRef => WindowHelper.GetAppWindow(this);

    private void ApplyNoteForeground()
    {
        var dark = RootHost.ActualTheme == ElementTheme.Dark ||
                   (_settings.Current.Theme == "system" && Application.Current.RequestedTheme == ApplicationTheme.Dark);
        var fg = new SolidColorBrush(dark
            ? Color.FromArgb(0xFF, 0xF3, 0xF4, 0xF7)
            : Color.FromArgb(0xFF, 0x16, 0x18, 0x1D));
        NoteBox.Foreground = fg;
        NoteBox.Resources["TextControlForeground"] = fg;
        NoteBox.Resources["TextControlForegroundPointerOver"] = fg;
        NoteBox.Resources["TextControlForegroundFocused"] = fg;
    }

    private void TrySetBackdrop()
    {
        try
        {
            SystemBackdrop = new DesktopAcrylicBackdrop();
        }
        catch
        {
            try
            {
                SystemBackdrop = new MicaBackdrop { Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt };
            }
            catch { /* ignore */ }
        }
    }

    private void OnActivated(object sender, WindowActivatedEventArgs e)
    {
        if (e.WindowActivationState == WindowActivationState.Deactivated && _isOpen)
        {
            HidePopup();
        }
    }

    private void OnNoteKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            HidePopup();
        }
    }

    private void OnNoteTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressTextChanged) return;
        SaveStatusText.Text = "正在保存…";
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void FlushSave()
    {
        _saveTimer.Stop();
        var text = NoteBox.Text ?? string.Empty;
        if (text == _currentText) return;
        _currentText = text;
        if (text.Length == 0 && !_noteStore.ExistsFor(_noteDay))
        {
            SaveStatusText.Text = "自动保存 · " + DateTime.Now.ToString("HH:mm");
            return;
        }
        _noteStore.SaveFor(_noteDay, text, this);
        SaveStatusText.Text = "自动保存 · " + DateTime.Now.ToString("HH:mm");
    }

    private void OnExternalNoteChanged(object? sender, NoteChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, this) || !_isOpen) return;
        // 别的窗口在补记往日便签、或同步拉回了旧日期文件：不是速记窗显示的那天就不管
        if (e.Date.Date != _noteDay.Date) return;
        _suppressTextChanged = true;
        NoteBox.Text = e.Text;
        _suppressTextChanged = false;
        _currentText = e.Text;
        SaveStatusText.Text = "已同步 · " + DateTime.Now.ToString("HH:mm");
    }
}
