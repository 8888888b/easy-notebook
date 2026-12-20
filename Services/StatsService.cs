using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace EasyNotebook.Services;

public sealed class HeatCell
{
    public HeatCell(DateTime date, int words, bool future)
    {
        Date = date;
        Words = words;
        Future = future;
    }

    public DateTime Date { get; }
    public int Words { get; }
    public bool Future { get; }
}

public sealed class BarStat
{
    public BarStat(string label, int value, string? hint = null)
    {
        Label = label;
        Value = value;
        Hint = hint ?? value.ToString("N0");
    }

    public string Label { get; }
    public int Value { get; }
    public string Hint { get; }
}

/// <summary>统计页一次计算出来的全部数字。</summary>
public sealed class StatsSnapshot
{
    public DateTime GeneratedAt { get; set; } = DateTime.Now;

    public int TotalWords { get; set; }
    public int TotalDays { get; set; }
    public int TodayWords { get; set; }
    public int WeekWords { get; set; }
    public int MonthWords { get; set; }
    public int WritingDaysThisMonth { get; set; }
    public int Goal { get; set; }
    public int CurrentStreak { get; set; }
    public int BestStreak { get; set; }
    public double AvgActiveWords { get; set; }

    public DateTime HeatStart { get; set; }
    public DateTime HeatEnd { get; set; }
    public List<HeatCell> Heat { get; set; } = new();

    public List<BarStat> Weekdays { get; set; } = new();
    public List<BarStat> Months { get; set; } = new();

    public int TodoTotal { get; set; }
    public int TodoDone { get; set; }
    public int TodoDays { get; set; }
    public int TodoTodayTotal { get; set; }
    public int TodoTodayDone { get; set; }
    public double TodoRate => TodoTotal > 0 ? (double)TodoDone / TodoTotal : 0;

    public int HabitCount { get; set; }
    public int HabitTodayDone { get; set; }
    public int HabitTotalCheckIns { get; set; }
    public int HabitBestStreak { get; set; }

    public int FocusToday { get; set; }
    public int FocusWeek { get; set; }
    public int FocusTotal { get; set; }
    public int FocusSessions { get; set; }
}

/// <summary>把便签、待办、习惯、专注四类数据汇总成统计页与日报需要的数字。</summary>
public sealed class StatsService
{
    private readonly NoteStore _notes;
    private readonly TodoStore _todos;
    private readonly HabitStore _habits;
    private readonly FocusStore _focus;
    private readonly SettingsService _settings;

    public StatsService(NoteStore notes, TodoStore todos, HabitStore habits, FocusStore focus, SettingsService settings)
    {
        _notes = notes;
        _todos = todos;
        _habits = habits;
        _focus = focus;
        _settings = settings;
    }

    public StatsSnapshot Build()
    {
        var today = DateTime.Today;
        var snap = new StatsSnapshot { Goal = Math.Max(0, _settings.Current.DailyWordGoal), GeneratedAt = DateTime.Now };

        var noteList = _notes.Enumerate();
        var wordsByDay = new Dictionary<DateTime, int>();
        foreach (var n in noteList)
        {
            if (n.WordCount > 0) wordsByDay[n.Date.Date] = n.WordCount;
        }

        var dates = wordsByDay.Keys.OrderBy(d => d).ToList();
        snap.TotalDays = dates.Count;
        snap.TotalWords = dates.Sum(d => wordsByDay[d]);
        snap.TodayWords = wordsByDay.TryGetValue(today, out var tw) ? tw : 0;
        snap.AvgActiveWords = snap.TotalDays > 0 ? (double)snap.TotalWords / snap.TotalDays : 0;

        // 本周（周一起）
        int offset = ((int)today.DayOfWeek + 6) % 7;
        var weekStart = today.AddDays(-offset);
        for (int i = 0; i <= offset; i++)
        {
            if (wordsByDay.TryGetValue(weekStart.AddDays(i), out var w)) snap.WeekWords += w;
        }

        // 本月
        var monthStart = new DateTime(today.Year, today.Month, 1);
        foreach (var kv in wordsByDay)
        {
            if (kv.Key >= monthStart && kv.Key <= today)
            {
                snap.MonthWords += kv.Value;
                snap.WritingDaysThisMonth++;
            }
        }

        // 连续天数
        int current = 0;
        var cursor = wordsByDay.ContainsKey(today) ? today : today.AddDays(-1);
        while (wordsByDay.ContainsKey(cursor))
        {
            current++;
            cursor = cursor.AddDays(-1);
        }
        snap.CurrentStreak = current;

        int best = 0, run = 0;
        DateTime? prev = null;
        foreach (var d in dates)
        {
            run = prev.HasValue && d == prev.Value.AddDays(1) ? run + 1 : 1;
            if (run > best) best = run;
            prev = d;
        }
        snap.BestStreak = best;

        // 热力图：53 周 × 7 天，从周一对齐，最后一天是本周周日
        var weekMonday = today.AddDays(-offset);
        var heatStart = weekMonday.AddDays(-52 * 7);
        var heatEnd = weekMonday.AddDays(6);
        snap.HeatStart = heatStart;
        snap.HeatEnd = heatEnd;
        for (int i = 0; i < 53 * 7; i++)
        {
            var d = heatStart.AddDays(i);
            if (d > today)
            {
                snap.Heat.Add(new HeatCell(d, 0, true));
                continue;
            }
            wordsByDay.TryGetValue(d, out var w);
            snap.Heat.Add(new HeatCell(d, w, false));
        }

        // 近 12 周每天写多少：按星期几汇总
        var recentStart = today.AddDays(-83);
        var weekdayTotals = new int[7];
        foreach (var kv in wordsByDay)
        {
            if (kv.Key < recentStart || kv.Key > today) continue;
            int idx = ((int)kv.Key.DayOfWeek + 6) % 7;
            weekdayTotals[idx] += kv.Value;
        }
        string[] dayNames = { "一", "二", "三", "四", "五", "六", "日" };
        for (int i = 0; i < 7; i++) snap.Weekdays.Add(new BarStat("周" + dayNames[i], weekdayTotals[i]));

        // 近 6 个月
        for (int i = 5; i >= 0; i--)
        {
            var first = new DateTime(today.Year, today.Month, 1).AddMonths(-i);
            var next = first.AddMonths(1);
            int words = 0, days = 0;
            foreach (var kv in wordsByDay)
            {
                if (kv.Key >= first && kv.Key < next)
                {
                    words += kv.Value;
                    days++;
                }
            }
            snap.Months.Add(new BarStat($"{first.Month}月", words, $"{words:N0} 字 · {days} 天"));
        }

        // 待办
        var allTodos = _todos.LoadAllDays(180);
        snap.TodoTotal = allTodos.Sum(d => d.Items.Count);
        snap.TodoDone = allTodos.Sum(d => d.Items.Count(i => i.Done));
        snap.TodoDays = allTodos.Count;
        snap.TodoTodayTotal = _todos.Total;
        snap.TodoTodayDone = _todos.DoneCount;

        // 习惯
        var active = _habits.Active;
        snap.HabitCount = active.Count;
        snap.HabitTodayDone = _habits.TodayProgress.Done;
        snap.HabitTotalCheckIns = _habits.TotalCheckIns;
        snap.HabitBestStreak = _habits.BestActiveStreak;

        // 专注
        snap.FocusToday = _focus.TodayMinutes;
        snap.FocusWeek = _focus.WeekMinutes;
        snap.FocusTotal = _focus.TotalMinutes;
        snap.FocusSessions = _focus.TotalSessions;

        return snap;
    }

    /// <summary>把一次统计快照写成一段可读的 Markdown 回顾。</summary>
    public static string BuildMarkdown(StatsSnapshot s, string version)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# 方寸便签 · 数据小结（{s.GeneratedAt:yyyy-MM-dd}）");
        sb.AppendLine();
        sb.AppendLine($"统计时间：{s.GeneratedAt:yyyy-MM-dd HH:mm} · 方寸便签 {version}");
        sb.AppendLine();
        sb.AppendLine("## 写作");
        sb.AppendLine($"- 累计写下 **{s.TotalWords:N0}** 字，共 **{s.TotalDays}** 天有记录；");
        sb.AppendLine($"- 当前连续 **{s.CurrentStreak}** 天，最长连续 **{s.BestStreak}** 天；");
        sb.AppendLine($"- 今天 {s.TodayWords:N0} 字，本周 {s.WeekWords:N0} 字，本月 {s.MonthWords:N0} 字（本月写了 {s.WritingDaysThisMonth} 天）；");
        sb.AppendLine($"- 有记录的日子平均每天 {s.AvgActiveWords:0} 字。" + (s.Goal > 0 ? $"每日目标 {s.Goal} 字。" : string.Empty));
        sb.AppendLine();
        sb.AppendLine("## 近 6 个月");
        sb.AppendLine("| 月份 | 字数 |");
        sb.AppendLine("| --- | ---: |");
        foreach (var m in s.Months) sb.AppendLine($"| {m.Label} | {m.Value:N0} |");
        sb.AppendLine();
        sb.AppendLine("## 待办");
        sb.AppendLine($"- 近半年记录 {s.TodoTotal} 项，完成 {s.TodoDone} 项，完成率 {(s.TodoRate * 100):0}%；");
        sb.AppendLine($"- 今天 {s.TodoTodayDone}/{s.TodoTodayTotal} 项已完成。");
        sb.AppendLine();
        sb.AppendLine("## 习惯与专注");
        sb.AppendLine($"- 进行中的习惯 {s.HabitCount} 个，今日打卡 {s.HabitTodayDone} 个，最长连续 {s.HabitBestStreak} 天，累计打卡 {s.HabitTotalCheckIns} 次；");
        sb.AppendLine($"- 专注 {s.FocusSessions} 次，共 {s.FocusTotal} 分钟（今天 {s.FocusToday} 分钟，本周 {s.FocusWeek} 分钟）。");
        return sb.ToString();
    }
}
