using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using EasyNotebook.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace EasyNotebook.Views;

/// <summary>习惯打卡页：新建习惯、当天打卡、看连续天数与最近 7 天。</summary>
public sealed partial class HabitsPage : UserControl
{
    private HabitStore? _store;
    private static readonly string[] WeekLetters = { "一", "二", "三", "四", "五", "六", "日" };

    /// <summary>需要主窗口弹一条轻提示时触发。</summary>
    public event Action<string, string>? Notified;

    public HabitsPage()
    {
        InitializeComponent();
    }

    public void Init(HabitStore store)
    {
        _store = store;
    }

    public void Show()
    {
        Render();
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

    private Brush AccentBrush => BrushOf("AccentBrush",
        Color.FromArgb(255, 0x4A, 0x56, 0xD6), Color.FromArgb(255, 0x9A, 0xA4, 0xFF));

    private void Render()
    {
        if (_store == null) return;
        var today = DateTime.Today;
        var active = _store.Active;

        var (done, total) = _store.TodayProgress;
        HabitTodayText.Text = total == 0 ? "—" : $"{done} / {total}";

        int best = 0;
        double rateSum = 0;
        foreach (var h in active)
        {
            best = Math.Max(best, _store.CurrentStreak(h, today));
            rateSum += _store.RateInRange(h, today.AddDays(-29), today);
        }
        HabitBestText.Text = active.Count == 0 ? "—" : $"{best} 天";
        HabitRateText.Text = active.Count == 0 ? "—" : $"{rateSum / active.Count * 100:0}%";
        HabitTotalText.Text = _store.TotalCheckIns.ToString("N0");

        while (HabitListPanel.Children.Count > 1) HabitListPanel.Children.RemoveAt(1);
        HabitEmptyCard.Visibility = active.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var h in active) HabitListPanel.Children.Add(BuildCard(h, today));
    }

    private Border BuildCard(Habit habit, DateTime today)
    {
        var store = _store!;
        var ink = BrushOf("TextPrimaryBrush", Color.FromArgb(0xFF, 0x16, 0x18, 0x1D), Color.FromArgb(0xFF, 0xF3, 0xF4, 0xF7));
        var inkSoft = BrushOf("TextSecondaryBrush", Color.FromArgb(0x9E, 0x16, 0x18, 0x1D), Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF));
        var inkFaint = BrushOf("TextTertiaryBrush", Color.FromArgb(0x72, 0x16, 0x18, 0x1D), Color.FromArgb(0x87, 0xFF, 0xFF, 0xFF));
        var chip = BrushOf("ChipBrush", Color.FromArgb(0x1A, 0x16, 0x18, 0x1D), Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
        var hair = BrushOf("SettingsCardStrokeBrush", Color.FromArgb(0x14, 0x00, 0x00, 0x00), Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
        var accent = AccentBrush;

        var card = new Border
        {
            Padding = new Thickness(14, 12, 12, 12),
            CornerRadius = new CornerRadius(8),
            Background = BrushOf("SettingsCardBgBrush", Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
            BorderBrush = BrushOf("SettingsCardStrokeBrush", Color.FromArgb(0x0B, 0x00, 0x00, 0x00), Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1)
        };

        var grid = new Grid { ColumnSpacing = 12 };
        for (int i = 0; i < 5; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });

        // 图标
        var badge = new Border
        {
            Width = 42, Height = 42,
            CornerRadius = new CornerRadius(12),
            Background = chip,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = habit.Emoji,
                FontSize = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        grid.Children.Add(badge);

        // 名称与说明
        var streak = store.CurrentStreak(habit, today);
        var bestStreak = store.BestStreak(habit);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        info.Children.Add(new TextBlock
        {
            Text = habit.Name,
            FontFamily = new FontFamily("Segoe UI Variable Text"),
            FontSize = 14.5,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = ink,
            TextWrapping = TextWrapping.Wrap
        });
        info.Children.Add(new TextBlock
        {
            Text = $"{(habit.WeeklyTarget >= 7 ? "每天" : $"每周 {habit.WeeklyTarget} 次")} · 连续 {streak} 天 · 最佳 {bestStreak} 天 · 累计 {habit.CheckIns.Count} 次",
            FontFamily = new FontFamily("Segoe UI Variable Text"),
            FontSize = 12,
            Foreground = inkSoft
        });
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        // 最近 7 天
        var week = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 6; i >= 0; i--)
        {
            var d = today.AddDays(-i);
            bool on = HabitStore.IsCheckedOn(habit, d);
            var col = new StackPanel { Spacing = 2 };
            var circle = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11),
                Background = on ? accent : new SolidColorBrush(Colors.Transparent),
                BorderBrush = on ? accent : hair,
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = on ? "✓" : string.Empty,
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            col.Children.Add(circle);
            col.Children.Add(new TextBlock
            {
                Text = i == 0 ? "今" : WeekLetters[((int)d.DayOfWeek + 6) % 7],
                FontSize = 9.5,
                Foreground = inkFaint,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            if (i > 0 && d >= habit.CreatedAt.Date)
            {
                // 最近 7 天里已经过去的日子：点圆点可以补卡 / 取消补卡
                var dayButton = new Button
                {
                    Padding = new Thickness(0),
                    MinWidth = 0,
                    MinHeight = 0,
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    UseSystemFocusVisuals = false,
                    Content = col,
                    Tag = $"{habit.Id}|{d:yyyy-MM-dd}"
                };
                ToolTipService.SetToolTip(dayButton, on ? $"取消 {d:M月d日} 的打卡" : $"补卡：{d:M月d日}");
                dayButton.Click += OnToggleDay;
                week.Children.Add(dayButton);
            }
            else
            {
                week.Children.Add(col);
            }
        }
        Grid.SetColumn(week, 2);
        grid.Children.Add(week);

        // 今日打卡
        bool doneToday = HabitStore.IsCheckedOn(habit, today);
        var toggle = new Button
        {
            Content = doneToday ? "✓ 已打卡" : "打卡",
            Tag = habit.Id,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(12, 5, 12, 6),
            CornerRadius = new CornerRadius(4),
            FontFamily = new FontFamily("Segoe UI Variable Text"),
            FontSize = 13
        };
        if (doneToday)
        {
            toggle.Style = (Style)Application.Current.Resources["SettingButton"];
        }
        else
        {
            toggle.Background = accent;
            toggle.Foreground = new SolidColorBrush(Colors.White);
            toggle.BorderThickness = new Thickness(0);
        }
        toggle.Click += OnToggleToday;
        Grid.SetColumn(toggle, 3);
        grid.Children.Add(toggle);

        // 编辑 / 删除
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var edit = new Button
        {
            Width = 30, Height = 30, Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0),
            FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 12,
            Foreground = inkFaint, Content = "\uE70F", Tag = habit.Id
        };
        ToolTipService.SetToolTip(edit, "编辑");
        edit.Click += OnEditHabit;
        var del = new Button
        {
            Width = 30, Height = 30, Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0),
            FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 12,
            Foreground = inkFaint, Content = "\uE74D", Tag = habit.Id
        };
        ToolTipService.SetToolTip(del, "删除");
        del.Click += OnDeleteHabit;
        actions.Children.Add(edit);
        actions.Children.Add(del);
        Grid.SetColumn(actions, 4);
        grid.Children.Add(actions);

        card.Child = grid;
        return card;
    }

    private void OnToggleToday(object sender, RoutedEventArgs e)
    {
        if (_store == null || sender is not Button { Tag: string id }) return;
        var habit = _store.Active.FirstOrDefault(h => h.Id == id);
        if (habit == null) return;
        bool now = _store.Toggle(id, DateTime.Today);
        Render();
        if (now)
        {
            int streak = _store.CurrentStreak(habit, DateTime.Today);
            Notified?.Invoke("已打卡", $"{habit.Emoji} {habit.Name} · 连续 {streak} 天");
        }
    }

    private void OnToggleDay(object sender, RoutedEventArgs e)
    {
        if (_store == null || sender is not Button { Tag: string tag }) return;
        var parts = tag.Split('|');
        if (parts.Length != 2 || !DateTime.TryParseExact(parts[1], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)) return;
        var habit = _store.Active.FirstOrDefault(h => h.Id == parts[0]);
        if (habit == null) return;
        if (date.Date >= DateTime.Today) return;
        bool now = _store.Toggle(habit.Id, date);
        Render();
        if (now)
        {
            int streak = _store.CurrentStreak(habit, DateTime.Today);
            Notified?.Invoke("已补卡", $"{habit.Emoji} {habit.Name} · {date:M月d日} · 连续 {streak} 天");
        }
        else
        {
            Notified?.Invoke("已取消补卡", $"{habit.Emoji} {habit.Name} · {date:M月d日}");
        }
    }

    private async void OnNewHabit(object sender, RoutedEventArgs e) => await ShowEditorAsync(null);

    private async void OnEditHabit(object sender, RoutedEventArgs e)
    {
        if (_store == null || sender is not Button { Tag: string id }) return;
        var habit = _store.Active.FirstOrDefault(h => h.Id == id);
        if (habit != null) await ShowEditorAsync(habit);
    }

    private async Task ShowEditorAsync(Habit? habit)
    {
        if (_store == null || XamlRoot == null) return;

        var nameBox = new TextBox
        {
            PlaceholderText = "例如：喝够 8 杯水",
            MaxLength = 24,
            Text = habit?.Name ?? string.Empty
        };

        var emojiCombo = new ComboBox { MinWidth = 120 };
        foreach (var emoji in HabitStore.EmojiChoices) emojiCombo.Items.Add(emoji);
        emojiCombo.SelectedItem = habit != null && HabitStore.EmojiChoices.Contains(habit.Emoji) ? habit.Emoji : "✨";

        var targetCombo = new ComboBox { MinWidth = 140 };
        for (int i = 1; i <= 7; i++)
        {
            targetCombo.Items.Add(i == 7 ? "每天（7 次）" : $"每周 {i} 次");
        }
        targetCombo.SelectedIndex = Math.Clamp((habit?.WeeklyTarget ?? 7) - 1, 0, 6);

        var panel = new StackPanel { Spacing = 8, MinWidth = 300 };
        panel.Children.Add(new TextBlock { Text = "名称", Style = (Style)Application.Current.Resources["SettingTitle"] });
        panel.Children.Add(nameBox);
        panel.Children.Add(new TextBlock { Text = "图标", Style = (Style)Application.Current.Resources["SettingDesc"], Margin = new Thickness(0, 6, 0, 0) });
        panel.Children.Add(emojiCombo);
        panel.Children.Add(new TextBlock { Text = "每周目标", Style = (Style)Application.Current.Resources["SettingDesc"], Margin = new Thickness(0, 6, 0, 0) });
        panel.Children.Add(targetCombo);

        var dialog = new ContentDialog
        {
            Title = habit == null ? "新建习惯" : "编辑习惯",
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;

        var name = (nameBox.Text ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            Notified?.Invoke("还没写名称", "给习惯起个名字再保存。");
            return;
        }
        var emojiValue = emojiCombo.SelectedItem as string ?? "✨";
        var target = targetCombo.SelectedIndex + 1;
        if (habit == null)
        {
            _store.Add(name, emojiValue, target);
            Notified?.Invoke("习惯已创建", $"{emojiValue} {name}，今天就可以开始打卡。");
        }
        else
        {
            _store.Update(habit.Id, name, emojiValue, target);
        }
        Render();
    }

    private async void OnDeleteHabit(object sender, RoutedEventArgs e)
    {
        if (_store == null || XamlRoot == null || sender is not Button { Tag: string id }) return;
        var habit = _store.Active.FirstOrDefault(h => h.Id == id);
        if (habit == null) return;

        var dialog = new ContentDialog
        {
            Title = $"删除「{habit.Name}」？",
            Content = new TextBlock { Text = $"它的 {habit.CheckIns.Count} 次打卡记录会一起删除，无法恢复。", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;
        _store.Remove(id);
        Render();
        Notified?.Invoke("已删除习惯", habit.Name);
    }
}
