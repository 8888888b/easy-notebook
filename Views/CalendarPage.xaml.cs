using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using EasyNotebook.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace EasyNotebook.Views;

/// <summary>月历页：按天铺开写作热度，点任意日期就能读或补记当天的便签。</summary>
public sealed partial class CalendarPage : UserControl
{
    private NoteStore? _notes;
    private TodoStore? _todos;
    private readonly DispatcherTimer _saveTimer = new();
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime _selected = DateTime.Today;
    private bool _suppressEdit;
    private bool _ready;

    /// <summary>用户点了「在首页继续写」，主窗口切回首页并把编辑日期切到这一天。</summary>
    public event EventHandler<DateTime>? OpenDayRequested;
    /// <summary>某天的便签被改写（用于刷新首页统计 / 历史列表）。</summary>
    public event EventHandler<DateTime>? NoteEdited;

    public CalendarPage()
    {
        InitializeComponent();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(700);
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            FlushEdit();
        };
    }

    public void Init(NoteStore notes, TodoStore todos)
    {
        _notes = notes;
        _todos = todos;
        _ready = true;
    }

    public void Show()
    {
        if (!_ready) return;
        var today = DateTime.Today;
        _month = new DateTime(today.Year, today.Month, 1);
        _selected = today;
        RefreshMonth();
        LoadSelected();
    }

    private bool IsDark => ActualTheme == ElementTheme.Dark;

    private Color AccentColor
    {
        get
        {
            try
            {
                if (Application.Current.Resources.TryGetValue("AccentBrush", out var v) && v is SolidColorBrush b)
                    return b.Color;
            }
            catch { /* ignore */ }
            return IsDark ? Color.FromArgb(255, 0x9A, 0xA4, 0xFF) : Color.FromArgb(255, 0x4A, 0x56, 0xD6);
        }
    }

    private Color ColorOf(string key, Color light, Color dark) => IsDark ? dark : light;

    private static string WeekText(DateTime d) => d.DayOfWeek switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日"
    };

    private void RefreshMonth()
    {
        if (!_ready || _notes == null) return;
        var monthStart = new DateTime(_month.Year, _month.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var words = new Dictionary<DateTime, int>();
        foreach (var n in _notes.Enumerate(monthStart, monthEnd))
        {
            if (n.WordCount > 0) words[n.Date] = n.WordCount;
        }

        MonthTitleText.Text = $"{_month.Year} 年 {_month.Month} 月";
        var total = words.Values.Sum();
        MonthSummaryText.Text = total == 0
            ? "这个月还没有记录，选一天开始写吧。"
            : $"本月写了 {words.Count} 天 · 合计 {total:N0} 字";

        var goal = 300;
        try { goal = App.Current.SettingsService.Current.DailyWordGoal; } catch { /* ignore */ }
        var accent = AccentColor;
        var ink = ColorOf("ink", Color.FromArgb(0xFF, 0x16, 0x18, 0x1D), Color.FromArgb(0xFF, 0xF3, 0xF4, 0xF7));
        var inkSoft = ColorOf("soft", Color.FromArgb(0x9E, 0x16, 0x18, 0x1D), Color.FromArgb(0xC5, 0xE8, 0xEA, 0xEF));
        var inkFaint = ColorOf("faint", Color.FromArgb(0x72, 0x16, 0x18, 0x1D), Color.FromArgb(0x87, 0xE8, 0xEA, 0xEF));
        var hair = ColorOf("hair", Color.FromArgb(0x14, 0x16, 0x18, 0x1D), Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF));
        var today = DateTime.Today;

        CalGrid.Children.Clear();
        CalGrid.ColumnDefinitions.Clear();
        CalGrid.RowDefinitions.Clear();
        for (int i = 0; i < 7; i++) CalGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 6; i++) CalGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var start = monthStart.AddDays(-(((int)monthStart.DayOfWeek + 6) % 7));
        for (int i = 0; i < 42; i++)
        {
            var date = start.AddDays(i);
            bool inMonth = date.Month == _month.Month && date.Year == _month.Year;
            words.TryGetValue(date, out var w);
            bool isToday = date == today;
            bool isSelected = date == _selected;

            Color bg;
            if (inMonth && w > 0)
            {
                double ratio = goal > 0 ? w / (double)goal : w / 500.0;
                int alpha = 0x20 + (int)(Math.Min(1.0, ratio) * 0x6E);
                bg = Color.FromArgb((byte)alpha, accent.R, accent.G, accent.B);
            }
            else bg = Colors.Transparent;

            var border = new Border
            {
                Tag = date,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 5, 7, 5),
                MinHeight = 56,
                Background = new SolidColorBrush(bg),
                BorderBrush = new SolidColorBrush(isSelected || isToday ? accent : hair),
                BorderThickness = new Thickness(isSelected ? 2 : (isToday ? 1.2 : 1)),
                Opacity = inMonth ? 1 : 0.62
            };
            border.Tapped += OnCellTapped;

            var panel = new StackPanel { Spacing = 1 };
            panel.Children.Add(new TextBlock
            {
                Text = date.Day.ToString(CultureInfo.InvariantCulture),
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontSize = 14,
                FontWeight = isToday ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = new SolidColorBrush(isToday || isSelected ? accent : (inMonth ? ink : inkFaint))
            });
            if (inMonth && w > 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = w >= 10000 ? $"{w / 10000.0:0.#}万" : $"{w} 字",
                    FontFamily = new FontFamily("Segoe UI Variable Text"),
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(inkSoft)
                });
            }
            else if (inMonth)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = " ",
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(inkFaint)
                });
            }

            border.Child = panel;
            Grid.SetColumn(border, i % 7);
            Grid.SetRow(border, i / 7);
            CalGrid.Children.Add(border);
        }
    }

    private void OnCellTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is not Border { Tag: DateTime date }) return;
        if (date.Date == _selected.Date) return;
        FlushEdit();
        _selected = date.Date;
        if (_selected.Month != _month.Month || _selected.Year != _month.Year)
        {
            _month = new DateTime(_selected.Year, _selected.Month, 1);
        }
        RefreshMonth();
        LoadSelected();
    }

    private void LoadSelected()
    {
        if (!_ready || _notes == null || _todos == null) return;
        var d = _selected;
        var today = DateTime.Today;
        var lunar = LunarCalendar.Get(d);
        CalSelTitle.Text = d == today ? $"今天 · {d:M月d日}" : $"{d:yyyy年M月d日} {WeekText(d)}";
        CalSelMeta.Text = (string.IsNullOrEmpty(lunar.FullText) ? string.Empty : lunar.FullText)
                          + (d == today ? " · 今天" : string.Empty);

        _suppressEdit = true;
        CalEditBox.Text = _notes.Load(d);
        _suppressEdit = false;
        CalSaveStatus.Text = _notes.ExistsFor(d) ? "已保存 · 改完自动存回这一天" : "这一天还没有记录，直接写就会保存到这一天";

        var items = _todos.Load(d);
        CalTodoHeader.Text = items.Count == 0
            ? "当天的待办 · 没有记录"
            : $"当天的待办 · {items.Count(i => i.Done)}/{items.Count} 已完成";
        CalTodoList.ItemsSource = items
            .Select(i => (i.Done ? "✓  " : "○  ") + i.Text + (i.HasDue ? "   ·   " + i.DueText : string.Empty))
            .ToList();
    }

    private void OnCalTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEdit || !_ready) return;
        _saveTimer.Stop();
        _saveTimer.Start();
        CalSaveStatus.Text = "正在写…";
    }

    public void FlushEdit()
    {
        _saveTimer.Stop();
        if (!_ready || _notes == null) return;
        var text = CalEditBox.Text ?? string.Empty;
        if (text.Length == 0 && !_notes.ExistsFor(_selected))
        {
            CalSaveStatus.Text = "这一天还没有记录";
            return;
        }
        _notes.SaveFor(_selected, text, this);
        CalSaveStatus.Text = "已保存 · " + DateTime.Now.ToString("HH:mm");
        RefreshMonth();
        NoteEdited?.Invoke(this, _selected);
    }

    private void OnPrevMonth(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        FlushEdit();
        _month = _month.AddMonths(-1);
        PickDefaultDay();
    }

    private void OnNextMonth(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        FlushEdit();
        _month = _month.AddMonths(1);
        PickDefaultDay();
    }

    private void OnThisMonth(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        FlushEdit();
        var today = DateTime.Today;
        _month = new DateTime(today.Year, today.Month, 1);
        _selected = today;
        RefreshMonth();
        LoadSelected();
    }

    private void PickDefaultDay()
    {
        var today = DateTime.Today;
        _selected = (_month.Year == today.Year && _month.Month == today.Month)
            ? today
            : new DateTime(_month.Year, _month.Month, 1);
        RefreshMonth();
        LoadSelected();
    }

    private void OnOpenInHome(object sender, RoutedEventArgs e)
    {
        FlushEdit();
        OpenDayRequested?.Invoke(this, _selected);
    }
}
