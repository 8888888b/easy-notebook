using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using EasyNotebook.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace EasyNotebook.Views;

/// <summary>统计页：写作热力图、星期与月份分布、待办 / 习惯 / 专注一览。</summary>
public sealed partial class StatsPage : UserControl
{
    private StatsService? _stats;
    private StatsSnapshot? _snap;

    public event Action<string, string>? Notified;

    public StatsPage()
    {
        InitializeComponent();
    }

    public void Init(StatsService stats)
    {
        _stats = stats;
    }

    public void Show()
    {
        Refresh();
    }

    public void Refresh()
    {
        if (_stats == null) return;
        try
        {
            _snap = _stats.Build();
            Render(_snap);
        }
        catch (Exception ex)
        {
            Log.Error("stats render", ex);
            StatsStatusText.Text = "统计生成失败：" + ex.Message;
            StatsStatusText.Visibility = Visibility.Visible;
        }
    }

    private bool IsDark => ActualTheme == ElementTheme.Dark;

    private Brush BrushOf(string key, Color light, Color dark)
    {
        try
        {
            if (Application.Current.Resources.TryGetValue(key, out var v) && v is Brush b) return b;
        }
        catch { /* ignore */ }
        return new SolidColorBrush(IsDark ? dark : light);
    }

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

    private static string FormatMinutes(int minutes)
    {
        if (minutes < 60) return $"{minutes} 分钟";
        return minutes % 60 == 0 ? $"{minutes / 60} 小时" : $"{minutes / 60} 小时 {minutes % 60} 分";
    }

    private void Render(StatsSnapshot s)
    {
        StatTotalWords.Text = $"{s.TotalWords:N0}";
        StatTotalHint.Text = $"有记录 {s.TotalDays} 天 · 平均 {s.AvgActiveWords:0} 字/天";

        StatDays.Text = s.TotalDays.ToString(CultureInfo.InvariantCulture);
        StatDaysHint.Text = $"本月写了 {s.WritingDaysThisMonth} 天";

        StatStreak.Text = $"{s.CurrentStreak} 天";
        StatStreakHint.Text = s.Goal > 0 ? $"每日目标 {s.Goal} 字" : "没有设每日目标";

        StatTodoRate.Text = $"{s.TodoRate * 100:0}%";
        StatTodoHint.Text = s.TodoTotal > 0 ? $"累计完成 {s.TodoDone}/{s.TodoTotal} 项" : "还没有待办记录";

        StatToday.Text = $"{s.TodayWords:N0}";
        StatTodayHint.Text = $"本周 {s.WeekWords:N0} 字 · 本月 {s.MonthWords:N0} 字";

        StatHabit.Text = s.HabitCount > 0 ? $"{s.HabitTodayDone}/{s.HabitCount}" : "—";
        StatHabitHint.Text = s.HabitCount > 0
            ? $"累计 {s.HabitTotalCheckIns} 次 · 最长连续 {s.HabitBestStreak} 天"
            : "还没有习惯，去「习惯」页加一个";

        StatFocus.Text = s.FocusTotal > 0 ? FormatMinutes(s.FocusTotal) : "—";
        StatFocusHint.Text = s.FocusSessions > 0
            ? $"今天 {s.FocusToday} 分 · 本周 {s.FocusWeek} 分 · 共 {s.FocusSessions} 次"
            : "完成一次专注后会记在这里";

        StatBestStreak.Text = $"{s.BestStreak} 天";
        StatBestHint.Text = "历史上最长的一段连续写作";

        HeatMetaText.Text = $"有记录的 {s.TotalDays} 天都在这张图里";
        RenderHeat(s);
        RenderBars(WeekdayChart, s.Weekdays, 66);
        RenderBars(MonthChart, s.Months, 112);
    }

    private void RenderHeat(StatsSnapshot s)
    {
        var accent = AccentColor;
        var emptyBrush = BrushOf("SurfaceQuietBrush",
            Color.FromArgb(0xFF, 0xF1, 0xF2, 0xF6), Color.FromArgb(0xFF, 0x23, 0x25, 0x2B));
        var quiet = new SolidColorBrush(Colors.Transparent);
        int goal = s.Goal > 0 ? s.Goal : 300;

        HeatGrid.Children.Clear();
        HeatGrid.ColumnDefinitions.Clear();
        HeatGrid.RowDefinitions.Clear();
        for (int c = 0; c < 53; c++) HeatGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int r = 0; r < 7; r++) HeatGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int i = 0; i < s.Heat.Count; i++)
        {
            var cell = s.Heat[i];
            Brush bg;
            if (cell.Future) bg = quiet;
            else if (cell.Words <= 0) bg = emptyBrush;
            else
            {
                double ratio = cell.Words / (double)goal;
                byte alpha = ratio <= 0.34 ? (byte)0x55 : ratio <= 0.67 ? (byte)0x8C : ratio <= 1.0 ? (byte)0xC0 : (byte)0xEE;
                bg = new SolidColorBrush(Color.FromArgb(alpha, accent.R, accent.G, accent.B));
            }
            var border = new Border
            {
                Width = 11,
                Height = 11,
                CornerRadius = new CornerRadius(2.5),
                Margin = new Thickness(0, 0, 3, 3),
                Background = bg
            };
            ToolTipService.SetToolTip(border, $"{cell.Date:M月d日} {WeekText(cell.Date)} · " + (cell.Future ? "还没到" : cell.Words > 0 ? $"{cell.Words:N0} 字" : "没有写"));
            Grid.SetColumn(border, i / 7);
            Grid.SetRow(border, i % 7);
            HeatGrid.Children.Add(border);
        }

        byte[] alphas = { 0x55, 0x8C, 0xC0, 0xEE };
        var legends = new[] { Legend1, Legend2, Legend3, Legend4 };
        for (int i = 0; i < legends.Length; i++)
        {
            legends[i].Background = new SolidColorBrush(Color.FromArgb(alphas[i], accent.R, accent.G, accent.B));
        }
    }

    private void RenderBars(StackPanel host, IReadOnlyList<BarStat> data, double hintWidth)
    {
        var accent = BrushOf("AccentBrush", Color.FromArgb(255, 0x4A, 0x56, 0xD6), Color.FromArgb(255, 0x9A, 0xA4, 0xFF));
        var track = BrushOf("SurfaceQuietBrush", Color.FromArgb(0xFF, 0xF1, 0xF2, 0xF6), Color.FromArgb(0xFF, 0x23, 0x25, 0x2B));
        var ink = BrushOf("TextPrimaryBrush", Color.FromArgb(0xE4, 0, 0, 0), Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
        var soft = BrushOf("TextSecondaryBrush", Color.FromArgb(0x9E, 0, 0, 0), Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF));

        host.Children.Clear();
        int max = Math.Max(1, data.Count == 0 ? 1 : data.Max(d => d.Value));
        foreach (var item in data)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(hintWidth) });

            row.Children.Add(new TextBlock
            {
                Text = item.Label,
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontSize = 12,
                Foreground = ink,
                VerticalAlignment = VerticalAlignment.Center
            });

            var barGrid = new Grid { Height = 8, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(4), Background = track };
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, item.Value), GridUnitType.Star) });
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, max - item.Value), GridUnitType.Star) });
            if (item.Value > 0)
            {
                var fill = new Border { Background = accent, CornerRadius = new CornerRadius(4), Height = 8 };
                Grid.SetColumn(fill, 0);
                barGrid.Children.Add(fill);
            }
            Grid.SetColumn(barGrid, 1);
            row.Children.Add(barGrid);

            var hint = new TextBlock
            {
                Text = item.Hint,
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontSize = 11.5,
                Foreground = soft,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(hint, 2);
            row.Children.Add(hint);
            host.Children.Add(row);
        }
    }

    private void OnExportReport(object sender, RoutedEventArgs e)
    {
        if (_stats == null) return;
        try
        {
            var snap = _stats.Build();
            _snap = snap;
            var dir = Path.Combine(App.Current.SettingsService.Folder, "export");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"方寸便签-数据小结-{DateTime.Now:yyyyMMdd-HHmm}.md");
            File.WriteAllText(path, StatsService.BuildMarkdown(snap, AppInfo.VersionText), new UTF8Encoding(false));
            StatsStatusText.Text = "已导出到：" + path;
            StatsStatusText.Visibility = Visibility.Visible;
            Notified?.Invoke("数据小结已导出", Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            Log.Error("stats export", ex);
            Notified?.Invoke("导出失败", ex.Message);
        }
    }
}
