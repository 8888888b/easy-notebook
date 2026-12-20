using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EasyNotebook.Services;

/// <summary>一个要每天（或每周几次）坚持的小习惯。</summary>
public sealed class Habit
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public string Emoji { get; set; } = "✨";
    /// <summary>1..7，每周想完成几次。</summary>
    public int WeeklyTarget { get; set; } = 7;
    public DateTime CreatedAt { get; set; } = DateTime.Today;
    /// <summary>已打卡日期，yyyy-MM-dd，升序。</summary>
    public List<string> CheckIns { get; set; } = new();
    public bool Archived { get; set; }
}

/// <summary>习惯打卡数据：%APPDATA%\EasyNotebook\habits.json。</summary>
public sealed class HabitStore
{
    public static readonly string[] EmojiChoices =
    {
        "✨", "💧", "📖", "🏃", "🧘", "🌙", "📝", "💪", "🥗", "🎯", "☀️", "🎸", "🧹", "💊"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _path;
    private readonly object _gate = new();
    private List<Habit> _habits = new();

    public event EventHandler? Changed;

    public HabitStore(string rootFolder)
    {
        _path = Path.Combine(rootFolder, "habits.json");
        lock (_gate) LoadLocked();
    }

    public string FilePath => _path;

    private void LoadLocked()
    {
        try
        {
            if (File.Exists(_path))
            {
                var loaded = JsonSerializer.Deserialize<List<Habit>>(File.ReadAllText(_path), JsonOptions);
                if (loaded != null)
                {
                    _habits = loaded.Where(h => h != null && !string.IsNullOrWhiteSpace(h.Name)).ToList();
                    foreach (var h in _habits)
                    {
                        h.CheckIns ??= new List<string>();
                        h.CheckIns = h.CheckIns.Where(k => k.Length == 10).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
                        h.WeeklyTarget = Math.Clamp(h.WeeklyTarget, 1, 7);
                        if (string.IsNullOrEmpty(h.Emoji)) h.Emoji = "✨";
                        if (h.CreatedAt == default) h.CreatedAt = DateTime.Today;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("habits load", ex);
        }
    }

    private void SaveLocked()
    {
        try
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_habits, JsonOptions));
            File.Move(tmp, _path, true);
        }
        catch (Exception ex)
        {
            Log.Error("habits save", ex);
        }
    }

    private static string Key(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public IReadOnlyList<Habit> Active
    {
        get { lock (_gate) return _habits.Where(h => !h.Archived).OrderBy(h => h.CreatedAt).ThenBy(h => h.Id).ToList(); }
    }

    public int ActiveCount
    {
        get { lock (_gate) return _habits.Count(h => !h.Archived); }
    }

    public Habit? Add(string name, string emoji = "✨", int weeklyTarget = 7)
    {
        var value = (name ?? string.Empty).Trim();
        if (value.Length == 0) return null;
        if (value.Length > 24) value = value[..24];
        var habit = new Habit
        {
            Name = value,
            Emoji = string.IsNullOrWhiteSpace(emoji) ? "✨" : emoji.Trim(),
            WeeklyTarget = Math.Clamp(weeklyTarget, 1, 7),
            CreatedAt = DateTime.Today
        };
        lock (_gate)
        {
            _habits.Add(habit);
            SaveLocked();
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return habit;
    }

    public void Update(string id, string name, string emoji, int weeklyTarget)
    {
        var value = (name ?? string.Empty).Trim();
        if (value.Length == 0) return;
        if (value.Length > 24) value = value[..24];
        lock (_gate)
        {
            var habit = _habits.FirstOrDefault(h => h.Id == id);
            if (habit == null) return;
            habit.Name = value;
            habit.Emoji = string.IsNullOrWhiteSpace(emoji) ? "✨" : emoji.Trim();
            habit.WeeklyTarget = Math.Clamp(weeklyTarget, 1, 7);
            SaveLocked();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            var habit = _habits.FirstOrDefault(h => h.Id == id);
            if (habit == null) return;
            _habits.Remove(habit);
            SaveLocked();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>切换某天的打卡状态，返回切换后是否已打卡。</summary>
    public bool Toggle(string id, DateTime date)
    {
        bool now;
        lock (_gate)
        {
            var habit = _habits.FirstOrDefault(h => h.Id == id);
            if (habit == null) return false;
            var key = Key(date.Date);
            if (habit.CheckIns.Contains(key))
            {
                habit.CheckIns.Remove(key);
                now = false;
            }
            else
            {
                habit.CheckIns.Add(key);
                habit.CheckIns.Sort(StringComparer.Ordinal);
                now = true;
            }
            SaveLocked();
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return now;
    }

    public bool IsChecked(string id, DateTime date)
    {
        lock (_gate)
        {
            var habit = _habits.FirstOrDefault(h => h.Id == id);
            return habit != null && habit.CheckIns.Contains(Key(date));
        }
    }

    public static bool IsCheckedOn(Habit habit, DateTime date)
        => habit.CheckIns.Contains(Key(date.Date));

    public int CheckedOn(DateTime date)
    {
        var key = Key(date.Date);
        lock (_gate) return _habits.Count(h => !h.Archived && h.CheckIns.Contains(key));
    }

    public int CheckedToday => CheckedOn(DateTime.Today);

    /// <summary>当前连续天数：今天没打就从前两天算起（还没到睡觉时间不算断）。</summary>
    public int CurrentStreak(Habit habit, DateTime? today = null)
    {
        lock (_gate)
        {
            if (habit.CheckIns.Count == 0) return 0;
            var set = new HashSet<string>(habit.CheckIns, StringComparer.Ordinal);
            var day = (today ?? DateTime.Today).Date;
            string todayKey = Key(day);
            if (!set.Contains(todayKey))
            {
                day = day.AddDays(-1);
                if (!set.Contains(Key(day))) return 0;
            }

            int streak = 0;
            var created = habit.CreatedAt.Date;
            while (day >= created && set.Contains(Key(day)))
            {
                streak++;
                day = day.AddDays(-1);
            }
            return streak;
        }
    }

    /// <summary>历史最长连续天数。</summary>
    public int BestStreak(Habit habit)
    {
        lock (_gate)
        {
            if (habit.CheckIns.Count == 0) return 0;
            int best = 0, run = 0;
            DateTime? prev = null;
            foreach (var key in habit.CheckIns.OrderBy(k => k, StringComparer.Ordinal))
            {
                if (!DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) continue;
                run = prev.HasValue && d == prev.Value.AddDays(1) ? run + 1 : 1;
                if (run > best) best = run;
                prev = d;
            }
            return best;
        }
    }

    /// <summary>区间内（含首尾）打卡次数。</summary>
    public int CountInRange(Habit habit, DateTime from, DateTime to)
    {
        var start = Key(from.Date);
        var end = Key(to.Date);
        lock (_gate) return habit.CheckIns.Count(k => string.CompareOrdinal(k, start) >= 0 && string.CompareOrdinal(k, end) <= 0);
    }

    /// <summary>区间内的打卡率（按天，0..1）；习惯创建之前的日子不计入分母。</summary>
    public double RateInRange(Habit habit, DateTime from, DateTime to)
    {
        var start = from.Date < habit.CreatedAt.Date ? habit.CreatedAt.Date : from.Date;
        var end = to.Date < start ? start : to.Date;
        var days = (end - start).Days + 1;
        if (days <= 0) return 0;
        return Math.Min(1.0, CountInRange(habit, start, end) / (double)days);
    }

    /// <summary>今天完成了几个 / 一共几个。</summary>
    public (int Done, int Total) TodayProgress
    {
        get
        {
            var today = DateTime.Today;
            lock (_gate)
            {
                var active = _habits.Where(h => !h.Archived).ToList();
                var key = Key(today);
                return (active.Count(h => h.CheckIns.Contains(key)), active.Count);
            }
        }
    }

    public int TotalCheckIns
    {
        get { lock (_gate) return _habits.Sum(h => h.CheckIns.Count); }
    }

    public int BestActiveStreak
    {
        get
        {
            int best = 0;
            foreach (var h in Active) best = Math.Max(best, CurrentStreak(h));
            return best;
        }
    }

    public void Reload()
    {
        lock (_gate) LoadLocked();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
