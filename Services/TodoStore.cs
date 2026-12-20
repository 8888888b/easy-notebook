using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace EasyNotebook.Services;

/// <summary>待办里拆出来的一小步。</summary>
public sealed class SubTask
{
    public string Text { get; set; } = string.Empty;
    public bool Done { get; set; }
}

/// <summary>一条待办。</summary>
public sealed class TodoItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Text { get; set; } = string.Empty;
    public bool Done { get; set; }
    /// <summary>0 普通 / 1 重要（!） / 2 紧急（!!）。</summary>
    public int Priority { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    /// <summary>截止时间；null 表示没有。</summary>
    public DateTime? DueAt { get; set; }
    /// <summary>false 表示只定了哪一天（全天），DueAt 存的是当天 23:59。</summary>
    public bool DueHasTime { get; set; } = true;
    public List<string> Tags { get; set; } = new();
    public List<SubTask> SubTasks { get; set; } = new();
    /// <summary>到期提醒是否已经响过。</summary>
    public bool Reminded { get; set; }

    /// <summary>列表左上角的高优先标记，空串表示普通。</summary>
    [JsonIgnore]
    public string PriorityMark => Priority switch
    {
        >= 2 => "!!",
        1 => "!",
        _ => string.Empty
    };

    [JsonIgnore] public bool HasPriority => Priority > 0;

    [JsonIgnore]
    public string PriorityText => Priority switch
    {
        >= 2 => "紧急",
        1 => "重要",
        _ => "普通"
    };

    [JsonIgnore] public bool HasDue => DueAt.HasValue;

    [JsonIgnore]
    public bool IsOverdue => DueAt.HasValue && !Done && DueAt.Value <= DateTime.Now;

    [JsonIgnore]
    public string DueText
    {
        get
        {
            if (!DueAt.HasValue) return string.Empty;
            var due = DueAt.Value;
            var now = DateTime.Now;
            string day;
            if (due.Date == now.Date) day = "今天";
            else if (due.Date == now.AddDays(1).Date) day = "明天";
            else if (due.Date == now.AddDays(2).Date) day = "后天";
            else if (due.Year == now.Year) day = $"{due.Month}月{due.Day}日";
            else day = $"{due.Year}年{due.Month}月{due.Day}日";
            string time = DueHasTime ? " " + due.ToString("HH:mm") : string.Empty;
            return (IsOverdue ? "已逾期 · " : string.Empty) + day + time;
        }
    }

    [JsonIgnore] public bool HasTags => Tags is { Count: > 0 };

    [JsonIgnore]
    public string TagsText => HasTags ? string.Join(" ", Tags.Select(t => "#" + t)) : string.Empty;

    [JsonIgnore] public bool HasSubTasks => SubTasks is { Count: > 0 };

    [JsonIgnore]
    public string SubTaskText => HasSubTasks ? $"步骤 {SubTasks.Count(s => s.Done)}/{SubTasks.Count}" : string.Empty;
}

/// <summary>某一天存档的待办。</summary>
public sealed class TodoDay
{
    public TodoDay(DateTime date, List<TodoItem> items)
    {
        Date = date;
        Items = items;
    }

    public DateTime Date { get; }
    public List<TodoItem> Items { get; }
}

/// <summary>
/// 按天存放的待办清单：todos\yyyy-MM-dd.json。
/// 一天一页；前一天没做完的会在换天时自动结转过来，不会因为过了午夜就悄悄消失。
/// </summary>
public sealed class TodoStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private static readonly Regex TagRegex = new(@"(?:^|\s)#([^\s#@,，。；;]+)", RegexOptions.Compiled);
    private static readonly Regex DueRegex = new(@"(?:^|\s)@([^\s@]+)", RegexOptions.Compiled);
    private static readonly Regex TimeRegex = new(@"^([01]?\d|2[0-3])[:：点时]([0-5]\d)?分?$", RegexOptions.Compiled);
    private static readonly Regex DateRegex = new(@"^(\d{1,2})[-/.月](\d{1,2})日?$", RegexOptions.Compiled);
    private static readonly Regex DayOnlyRegex = new(@"^(\d{1,2})[日号]$", RegexOptions.Compiled);

    private readonly string _folder;
    private readonly object _gate = new();
    private List<TodoItem> _today = new();
    private DateTime _day = DateTime.Today;

    public event EventHandler? Changed;

    public TodoStore(string rootFolder)
    {
        _folder = Path.Combine(rootFolder, "todos");
        Directory.CreateDirectory(_folder);
        lock (_gate)
        {
            _today = Load(_day);
            CarryOverLocked(persist: false);
        }
    }

    public string Folder => _folder;

    /// <summary>跨天自动切到新的一天：程序常驻托盘时不能一直抱着昨天的清单。</summary>
    private void EnsureDayLocked()
    {
        var today = DateTime.Today;
        if (today == _day) return;
        _day = today;
        _today = Load(_day);
        CarryOverLocked(persist: true);
    }

    /// <summary>把昨天没做完的待办带进今天（按 Id 去重）。</summary>
    private void CarryOverLocked(bool persist)
    {
        try
        {
            var previous = Load(_day.AddDays(-1));
            var pending = previous.Where(i => !i.Done && !string.IsNullOrWhiteSpace(i.Text)).ToList();
            if (pending.Count == 0) return;
            var existing = new HashSet<string>(_today.Select(i => i.Id), StringComparer.OrdinalIgnoreCase);
            var added = pending.Where(i => !existing.Contains(i.Id)).ToList();
            if (added.Count == 0) return;
            // 结转项排在最前，保持昨天的顺序
            _today.InsertRange(0, added);
            if (persist) SaveQuietLocked();
        }
        catch (Exception ex)
        {
            Log.Error("todos carry over", ex);
        }
    }

    public IReadOnlyList<TodoItem> Today
    {
        get { lock (_gate) { EnsureDayLocked(); return _today.ToList(); } }
    }

    public int Total
    {
        get { lock (_gate) { EnsureDayLocked(); return _today.Count; } }
    }

    public int Remaining
    {
        get { lock (_gate) { EnsureDayLocked(); return _today.Count(t => !t.Done); } }
    }

    public int DoneCount
    {
        get { lock (_gate) { EnsureDayLocked(); return _today.Count(t => t.Done); } }
    }

    private string PathFor(DateTime date)
        => Path.Combine(_folder, date.ToString("yyyy-MM-dd") + ".json");

    public List<TodoItem> Load(DateTime date)
    {
        try
        {
            var path = PathFor(date);
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var items = JsonSerializer.Deserialize<List<TodoItem>>(json, JsonOptions);
                if (items != null)
                {
                    foreach (var item in items)
                    {
                        item.Tags ??= new List<string>();
                        item.SubTasks ??= new List<SubTask>();
                    }
                    return items.Where(i => !string.IsNullOrWhiteSpace(i.Text)).ToList();
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("todos load", ex);
        }
        return new List<TodoItem>();
    }

    private void SaveQuietLocked()
    {
        try
        {
            var path = PathFor(_day);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_today, JsonOptions));
            File.Move(tmp, path, true);
        }
        catch (Exception ex)
        {
            Log.Error("todos save", ex);
        }
    }

    private void Persist()
    {
        SaveQuietLocked();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 解析并添加。除了旧的 ! / !! 优先级前缀，还支持：
    /// #标签、@今天/@明天/@后天/@周X/@12-25（可选再跟一个 @10:30 指定时间）。
    /// </summary>
    public TodoItem? Add(string text)
    {
        var value = (text ?? string.Empty).Trim();
        if (value.Length == 0) return null;

        // 开头写 ! 或 !! 表示重要 / 紧急，标记本身不进正文
        var priority = 0;
        while (priority < 2 && value.StartsWith("!", StringComparison.Ordinal))
        {
            priority++;
            value = value[1..].TrimStart();
        }

        var tags = new List<string>();
        var due = default(DateTime?);
        var dueHasTime = true;
        var now = DateTime.Now;

        // 标签
        value = TagRegex.Replace(value, m =>
        {
            var tag = m.Groups[1].Value.Trim();
            if (tag.Length > 0 && !tags.Contains(tag)) tags.Add(tag);
            return " ";
        }).Trim();

        // 到期时间：日期与时刻是两个独立的 @ 片段，顺序随意
        DateTime? dueDate = null;
        TimeSpan? dueTime = null;
        value = DueRegex.Replace(value, m =>
        {
            var token = m.Groups[1].Value.Trim();
            // 片段后面可能跟着标点（例如 @明天，），截掉
            token = token.TrimEnd('，', ',', '。', '.', '；', ';', '、');
            var tm = TimeRegex.Match(token);
            if (tm.Success)
            {
                int h = int.Parse(tm.Groups[1].Value, CultureInfo.InvariantCulture);
                int mi = tm.Groups[2].Success ? int.Parse(tm.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
                dueTime = new TimeSpan(h, Math.Clamp(mi, 0, 59), 0);
                return " ";
            }
            var parsed = ParseDateToken(token, now);
            if (parsed.HasValue)
            {
                dueDate = parsed.Value;
                return " ";
            }
            return m.Value;
        }).Trim();

        // 「@明天 10:00」「@12-25 9点半」：日期后面直接跟的时刻也认，不必再加一个 @
        if (dueDate.HasValue && !dueTime.HasValue)
        {
            var follow = Regex.Match(value, @"(?:^|\s)([01]?\d|2[0-3])[:：点时]([0-5]\d)?分?(?=\s|$)");
            if (follow.Success)
            {
                int h = int.Parse(follow.Groups[1].Value, CultureInfo.InvariantCulture);
                int mi = follow.Groups[2].Success ? int.Parse(follow.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
                dueTime = new TimeSpan(h, Math.Clamp(mi, 0, 59), 0);
                value = value.Remove(follow.Index, follow.Length);
            }
        }

        if (dueDate.HasValue || dueTime.HasValue)
        {
            var day = dueDate ?? now.Date;
            if (dueTime.HasValue)
            {
                due = day + dueTime.Value;
                dueHasTime = true;
            }
            else
            {
                due = day.AddHours(23).AddMinutes(59);
                dueHasTime = false;
            }
        }

        value = Regex.Replace(value, @"\s{2,}", " ").Trim();
        if (value.Length == 0) return null;

        var item = new TodoItem
        {
            Text = value,
            Priority = priority,
            DueAt = due,
            DueHasTime = dueHasTime,
            Tags = tags
        };
        lock (_gate)
        {
            EnsureDayLocked();
            _today.Add(item);
            Persist();
        }
        return item;
    }

    private static DateTime? ParseDateToken(string token, DateTime now)
    {
        switch (token)
        {
            case "今天":
            case "今日":
            case "今晚":
                return now.Date;
            case "明天":
            case "明日":
            case "明晚":
                return now.Date.AddDays(1);
            case "后天":
                return now.Date.AddDays(2);
            case "大后天":
                return now.Date.AddDays(3);
        }

        var m = DateRegex.Match(token);
        if (m.Success)
        {
            int month = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int day = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(now.Year, month))
            {
                var d = new DateTime(now.Year, month, day);
                if (d < now.Date) d = d.AddYears(1);
                return d;
            }
            return null;
        }

        m = DayOnlyRegex.Match(token);
        if (m.Success)
        {
            int day = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var d = new DateTime(now.Year, now.Month, 1).AddDays(day - 1);
            if (day >= 1 && day <= DateTime.DaysInMonth(now.Year, now.Month))
            {
                return d < now.Date ? d.AddMonths(1) : d;
            }
        }

        int weekday = -1;
        string rest = token;
        bool nextWeek = false;
        if (rest.StartsWith("下周", StringComparison.Ordinal)) { nextWeek = true; rest = rest[2..]; }
        else if (rest.StartsWith("下星期", StringComparison.Ordinal) || rest.StartsWith("下礼拜", StringComparison.Ordinal)) { nextWeek = true; rest = rest[3..]; }
        else if (rest.StartsWith("本周", StringComparison.Ordinal) || rest.StartsWith("这周", StringComparison.Ordinal)) { rest = rest[2..]; }
        else if (rest.StartsWith("周", StringComparison.Ordinal) || rest.StartsWith("星期", StringComparison.Ordinal) || rest.StartsWith("礼拜", StringComparison.Ordinal))
        {
            rest = rest.StartsWith("周", StringComparison.Ordinal) ? rest[1..] : rest[2..];
        }
        else return null;

        weekday = rest switch
        {
            "一" => 1, "二" => 2, "三" => 3, "四" => 4, "五" => 5, "六" => 6,
            "日" or "天" or "七" => 0,
            _ => -1
        };
        if (weekday < 0) return null;

        int todayDow = (int)now.DayOfWeek;
        int toThis = (weekday - todayDow + 7) % 7;
        return now.Date.AddDays(nextWeek ? toThis + 7 : toThis);
    }

    /// <summary>把一条待办在 普通 / 重要 / 紧急 之间切换。</summary>
    public void CyclePriority(string id)
    {
        lock (_gate)
        {
            EnsureDayLocked();
            var item = _today.FirstOrDefault(t => t.Id == id);
            if (item == null) return;
            item.Priority = (item.Priority + 1) % 3;
            Persist();
        }
    }

    /// <summary>修改一条待办；改了截止时间会重新允许提醒。</summary>
    public bool Update(string id, Action<TodoItem> mutate)
    {
        lock (_gate)
        {
            EnsureDayLocked();
            var item = _today.FirstOrDefault(t => t.Id == id);
            if (item == null) return false;
            var oldDue = item.DueAt;
            mutate(item);
            if (item.DueAt != oldDue) item.Reminded = false;
            if (item.Tags == null) item.Tags = new List<string>();
            item.SubTasks ??= new List<SubTask>();
            item.SubTasks = item.SubTasks.Where(s => !string.IsNullOrWhiteSpace(s.Text)).ToList();
            Persist();
            return true;
        }
    }

    /// <summary>未完成优先、有截止时间的优先、紧急优先，其次按添加顺序。</summary>
    public IReadOnlyList<TodoItem> Sorted
    {
        get
        {
            lock (_gate)
            {
                EnsureDayLocked();
                return _today
                    .OrderBy(t => t.Done)
                    .ThenBy(t => t.DueAt.HasValue ? 0 : 1)
                    .ThenBy(t => t.DueAt ?? DateTime.MaxValue)
                    .ThenByDescending(t => t.Priority)
                    .ThenBy(t => t.CreatedAt)
                    .ToList();
            }
        }
    }

    public int UrgentCount
    {
        get { lock (_gate) { EnsureDayLocked(); return _today.Count(t => !t.Done && t.Priority >= 1); } }
    }

    public void Toggle(string id)
    {
        lock (_gate)
        {
            EnsureDayLocked();
            var item = _today.FirstOrDefault(t => t.Id == id);
            if (item == null) return;
            item.Done = !item.Done;
            Persist();
        }
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            EnsureDayLocked();
            var item = _today.FirstOrDefault(t => t.Id == id);
            if (item == null) return;
            _today.Remove(item);
            Persist();
        }
    }

    public void ClearDone()
    {
        lock (_gate)
        {
            EnsureDayLocked();
            if (_today.RemoveAll(t => t.Done) == 0) return;
            Persist();
        }
    }

    /// <summary>跨天或外部改动后重新读取当天清单。</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _day = DateTime.Today;
            _today = Load(_day);
            CarryOverLocked(persist: true);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>取出此刻该响的到期提醒（每条只响一次）。</summary>
    public IReadOnlyList<TodoItem> TakeDueReminders(DateTime now)
    {
        var due = new List<TodoItem>();
        lock (_gate)
        {
            EnsureDayLocked();
            foreach (var item in _today)
            {
                if (item.Done || item.Reminded || !item.DueAt.HasValue || !item.DueHasTime) continue;
                if (item.DueAt.Value <= now)
                {
                    item.Reminded = true;
                    due.Add(item);
                }
            }
            if (due.Count > 0) SaveQuietLocked();
        }
        return due;
    }

    /// <summary>读取全部日期存档（统计用）。</summary>
    public IReadOnlyList<TodoDay> LoadAllDays(int maxDays = 400)
    {
        var list = new List<TodoDay>();
        try
        {
            var from = DateTime.Today.AddDays(-maxDays);
            foreach (var file in Directory.EnumerateFiles(_folder, "*.json"))
            {
                if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
                if (date < from || date > DateTime.Today) continue;
                var items = Load(date);
                if (items.Count > 0) list.Add(new TodoDay(date, items));
            }
        }
        catch (Exception ex)
        {
            Log.Error("todos load all", ex);
        }
        list.Sort((a, b) => a.Date.CompareTo(b.Date));
        return list;
    }
}
