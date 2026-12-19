using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EasyNotebook.Services;

// ---------------- 模型 ----------------

/// <summary>归置出来的待办候选，带勾选状态，确认后才写进待办清单。</summary>
public sealed class OrganizeTodo
{
    public string Text { get; set; } = string.Empty;
    public int Priority { get; set; }
    public bool Checked { get; set; } = true;

    public string PriorityMark => Priority >= 2 ? "!!" : Priority == 1 ? "!" : string.Empty;
    public bool HasPriority => Priority > 0;
    public string DisplayText => PriorityMark.Length > 0 ? PriorityMark + " " + Text : Text;
}

/// <summary>一次「AI 归置」的结果：摘要 / 心情 / 要点 / 待办 / 灵感。</summary>
public sealed class OrganizeResult
{
    public string Summary { get; set; } = string.Empty;
    public string Mood { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public bool FromLocal { get; set; }
    public List<string> Points { get; set; } = new();
    public List<OrganizeTodo> Todos { get; set; } = new();
    public List<string> Sparks { get; set; } = new();

    public bool HasBody => Points.Count > 0 || Todos.Count > 0 || Sparks.Count > 0;
}

/// <summary>今日计划里的一个时间块。</summary>
public sealed class AgendaItem
{
    public string Time { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string Kind { get; set; } = "专注";
    public bool Done { get; set; }
}

/// <summary>今日计划。</summary>
public sealed class DayAgenda
{
    public string Date { get; set; } = string.Empty;
    public string Headline { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public bool FromLocal { get; set; }
    public List<AgendaItem> Items { get; set; } = new();
}

/// <summary>复盘页的一根柱子。</summary>
public sealed class WeekBar
{
    public string Label { get; set; } = string.Empty;
    public string WordsText { get; set; } = string.Empty;
    public double BarHeight { get; set; } = 4;
    public double BarOpacity { get; set; } = 0.9;
    public string Tooltip { get; set; } = string.Empty;
}

/// <summary>最近 7 天的量化画像。</summary>
public sealed class WeekStats
{
    public int WrittenDays { get; set; }
    public int TotalWords { get; set; }
    public int StreakDays { get; set; }
    public double DoneRate { get; set; }
    public int TodoDone { get; set; }
    public int TodoTotal { get; set; }
    public string TopWords { get; set; } = string.Empty;
    public List<WeekBar> Bars { get; set; } = new();
}

/// <summary>周复盘：量化画像 + AI 叙述。</summary>
public sealed class WeekReview
{
    public string Headline { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public bool FromLocal { get; set; }
    public WeekStats Stats { get; set; } = new();
}

/// <summary>历史检索命中的一天。</summary>
public sealed class SearchHit
{
    public DateTime Date { get; set; }
    public string Snippet { get; set; } = string.Empty;
    public string DateText => $"{Date.Month} 月 {Date.Day} 日";
}

/// <summary>历史检索的回答。</summary>
public sealed class SearchAnswer
{
    public string Answer { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public bool FromAi { get; set; }
    public List<SearchHit> Hits { get; set; } = new();
}

/// <summary>把一条待办拆成的小步骤。</summary>
public sealed class BreakdownStep
{
    public string Text { get; set; } = string.Empty;
    public bool Checked { get; set; } = true;
}

public sealed class BreakdownResult
{
    public string Task { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public bool FromLocal { get; set; }
    public List<BreakdownStep> Steps { get; set; } = new();
}

// ---------------- 服务 ----------------

/// <summary>
/// 把 AI 真正织进日常动作里：整理便签、排今日计划、写周复盘、检索历史、拆解待办。
/// 每个能力都有严格的逐行输出协议（弱模型也能照做），再加一套本地兜底，
/// 接口不通时页面依然给出可用的结果，只是标注「本地」。
/// </summary>
public sealed class AiInsightService
{
    private const string OrganizeSystem =
        "你是桌面便签的整理助手。你只按用户要求的格式逐行输出，不寒暄、不解释、不使用 Markdown 代码块。";

    private const string OrganizePrompt = """
        把下面这段随手写的便签整理成结构化内容。严格按这个格式逐行输出，不要输出任何其他文字：

        摘要：<一句话概括，20 字以内>
        心情：<从 平静 / 轻松 / 期待 / 焦虑 / 疲惫 / 低落 / 兴奋 里挑一个最贴近的>
        要点：
        - <信息要点，每条 24 字以内，最多 5 条>
        待办：
        - <要动手做的事，动词开头，最多 4 条；确实要紧的在开头加 [重要]>
        灵感：
        - <值得留下的想法，最多 3 条；没有就只写 无>

        便签原文：
        """;

    private const string AgendaSystem =
        "你是桌面便签里的日程助手。只按给定格式逐行输出时间块，不解释、不加标题。";

    private const string AgendaPrompt = """
        根据下面的信息，把今天剩下的时间排成几个时间块。严格按这个格式逐行输出，不要输出其他内容：

        主线：<今天最该推进的一件事，18 字以内>
        HH:mm-HH:mm | 专注 | <做什么>
        HH:mm-HH:mm | 休息 | <做什么>
        HH:mm-HH:mm | 处理 | <做什么>

        要求：3 到 6 个时间块；只排当前时间之后的时段；重要的待办放在精力最好的时段；
        每块 20 到 90 分钟；「专注 / 休息 / 处理 / 出门」四选一作为类型；不要写日期。

        今天的信息：
        """;

    private const string WeekSystem =
        "你是桌面便签里的复盘助手。说话自然、具体，不喊口号，不使用 Markdown 标题。";

    private const string WeekPrompt = """
        根据最近 7 天的笔记与待办，写一段本周复盘。严格按这个格式输出：

        标题：<10 字以内，概括这一周，例如「收尾多、开新坑少的一周」>
        本周：<2 到 3 句，说明推进了什么、到哪一步>
        卡点：<1 到 2 句，指出反复出现的阻力>
        下周：<3 条建议，每条一行，以 - 开头，每条 20 字以内>

        不要复述字数统计，不要用 Markdown 标题，不要客套。

        最近 7 天的材料：
        """;

    private const string SearchSystem =
        "你是桌面便签里的检索助手。只根据给出的笔记片段回答，找不到就说没找到，不要编造。";

    private const string SearchPrompt = """
        只根据下面的笔记片段回答用户的问题。回答用 2 到 3 句中文；
        引用到某一天时，在句子里带上（3月5日）这样的括注；如果没有相关信息，直接说「这几天没记到这件事」。

        笔记片段：
        {notes}

        用户的问题：{query}
        """;

    private const string BreakdownSystem =
        "你是任务拆解助手。只输出步骤列表，不解释、不寒暄。";

    private const string BreakdownPrompt = """
        把这条待办拆成 2 到 4 个具体步骤。每条一行，以 - 开头，动词开头，每条 18 字以内。
        不要编号，不要解释。

        待办：
        """;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    private readonly AiService _ai;
    private readonly NoteStore _notes;
    private readonly TodoStore _todos;
    private readonly string _organizePath;
    private readonly string _planPath;
    private readonly string _weekPath;

    public AiInsightService(AiService ai, NoteStore notes, TodoStore todos, SettingsService settings)
    {
        _ai = ai;
        _notes = notes;
        _todos = todos;
        _organizePath = Path.Combine(settings.Folder, "ai-organize.json");
        _planPath = Path.Combine(settings.Folder, "ai-plan.json");
        _weekPath = Path.Combine(settings.Folder, "ai-week.json");
    }

    public bool Enabled => _ai.Enabled;

    // ---------------- 1. 归置便签 ----------------

    public async Task<OrganizeResult> OrganizeAsync(string note, bool force = false, CancellationToken ct = default)
    {
        var text = (note ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return new OrganizeResult
            {
                Summary = "今天的便签还是空的，先写两行再归置。",
                Mood = "空白",
                Source = "本地",
                FromLocal = true
            };
        }

        var hash = StableHash(text);
        if (!force && Load<OrganizeCache>(_organizePath) is { } cache
            && cache.Date == TodayKey && cache.Hash == hash && cache.Result is { } ready)
        {
            return ready;
        }

        try
        {
            var raw = await _ai.CompleteAsync(OrganizeSystem, OrganizePrompt + Shorten(text, 1800), 0.4, ct);
            var result = ParseOrganize(raw, text);
            result.Source = _ai.ActiveRouteLabel;
            result.CreatedAt = DateTime.Now;
            result.FromLocal = false;
            Save(_organizePath, new OrganizeCache { Date = TodayKey, Hash = hash, Result = result });
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Error("ai organize", ex);
            var local = LocalOrganize(text);
            local.Source = "本地整理 · 接口暂不可用";
            return local;
        }
    }

    private OrganizeResult ParseOrganize(string raw, string original)
    {
        var result = new OrganizeResult();
        var section = string.Empty;

        foreach (var line in Lines(raw))
        {
            var text = line.Trim();
            if (text.Length == 0) continue;

            var header = Regex.Match(text, @"^(摘要|心情|要点|待办|灵感)\s*[：:]\s*(.*)$");
            if (header.Success)
            {
                section = header.Groups[1].Value;
                var rest = Clean(header.Groups[2].Value);
                if (rest.Length > 0) AddSection(result, section, rest);
                continue;
            }

            if (text is "无" or "（无）" or "没有") continue;
            AddSection(result, section, Clean(text));
        }

        if (string.IsNullOrWhiteSpace(result.Summary))
        {
            var first = Lines(original).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
            result.Summary = Shorten(first ?? string.Empty, 40);
        }

        if (string.IsNullOrWhiteSpace(result.Mood)) result.Mood = "平静";

        if (result.Points.Count == 0)
        {
            result.Points = Lines(original)
                .Select(l => Clean(l))
                .Where(l => l.Length >= 4 && !IsTodoLike(l))
                .Take(4)
                .ToList();
        }

        return result;
    }

    private static void AddSection(OrganizeResult result, string section, string text)
    {
        if (text.Length == 0) return;

        switch (section)
        {
            case "摘要":
                result.Summary = result.Summary.Length == 0 ? text : result.Summary + " " + text;
                break;
            case "心情":
                result.Mood = Shorten(text.Split(' ', '，', ',').FirstOrDefault() ?? text, 6);
                break;
            case "要点":
                if (result.Points.Count < 6) result.Points.Add(Shorten(text, 60));
                break;
            case "待办":
            {
                var priority = 0;
                var value = text;
                if (value.Contains("[重要]") || value.Contains("【重要】") || value.StartsWith("!")) priority = 1;
                if (value.Contains("[紧急]") || value.Contains("【紧急】")) priority = 2;
                value = Regex.Replace(value, @"^[\[【](重要|紧急)[\]】]\s*", string.Empty);
                value = Regex.Replace(value, @"^[!！]+\s*", string.Empty);
                value = Regex.Replace(value, @"^([0-9]+[.、)]|[-*·•])\s*", string.Empty).Trim();
                if (value.Length >= 2 && result.Todos.Count < 5)
                {
                    result.Todos.Add(new OrganizeTodo { Text = Shorten(value, 50), Priority = priority });
                }
                break;
            }
            case "灵感":
                if (result.Sparks.Count < 4) result.Sparks.Add(Shorten(text, 60));
                break;
        }
    }

    private static OrganizeResult LocalOrganize(string text)
    {
        var lines = Lines(text).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var result = new OrganizeResult
        {
            Summary = Shorten(lines.FirstOrDefault() ?? string.Empty, 40),
            Mood = GuessMood(text),
            FromLocal = true,
            Source = "本地整理"
        };

        foreach (var line in lines)
        {
            if (IsTodoLike(line) && result.Todos.Count < 4)
            {
                var priority = line.StartsWith("!!", StringComparison.Ordinal) ? 2
                    : line.StartsWith("!", StringComparison.Ordinal) ? 1 : 0;
                var value = Regex.Replace(line, @"^([-*·•]|\d+[.、)]|[!！]+)\s*", string.Empty).Trim();
                if (value.Length >= 2)
                {
                    result.Todos.Add(new OrganizeTodo { Text = Shorten(value, 50), Priority = priority });
                }
            }
            else if (line.Length >= 6 && result.Points.Count < 5)
            {
                result.Points.Add(Shorten(line, 60));
            }
        }

        return result;
    }

    private static string GuessMood(string text)
    {
        if (ContainsAny(text, "累", "困", "疲", "撑不住")) return "疲惫";
        if (ContainsAny(text, "烦", "焦虑", "急", "压力", "担心")) return "焦虑";
        if (ContainsAny(text, "开心", "高兴", "不错", "顺利", "喜欢")) return "轻松";
        if (ContainsAny(text, "期待", "盼", "等不及")) return "期待";
        return "平静";
    }

    // ---------------- 2. 今日计划 ----------------

    public async Task<DayAgenda> AgendaAsync(bool force = false, CancellationToken ct = default)
    {
        var signature = AgendaSignature();
        if (!force && Load<AgendaCache>(_planPath) is { } cache
            && cache.Date == TodayKey && cache.Agenda is { Items.Count: > 0 } cached
            && DateTime.Now - cached.CreatedAt < TimeSpan.FromHours(3))
        {
            // 待办没变就直接用；本地兜底只在 10 分钟内复用，之后值得再试一次 AI
            if (cache.Signature == signature)
            {
                return cached;
            }

            if (cached.FromLocal && DateTime.Now - cached.CreatedAt < TimeSpan.FromMinutes(10))
            {
                return cached;
            }
        }

        try
        {
            var context = BuildAgendaContext();
            var raw = await _ai.CompleteAsync(AgendaSystem, AgendaPrompt + context, 0.5, ct);
            var agenda = ParseAgenda(raw);
            if (agenda.Items.Count == 0) throw new AiException("没有解析出时间块");

            agenda.Source = _ai.ActiveRouteLabel;
            agenda.CreatedAt = DateTime.Now;
            agenda.FromLocal = false;
            CarryDone(agenda);
            Save(_planPath, new AgendaCache { Date = TodayKey, Signature = signature, Agenda = agenda });
            return agenda;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Error("ai agenda", ex);
            var agenda = LocalAgenda();
            agenda.Source = "本地排程 · 接口暂不可用";
            CarryDone(agenda);
            Save(_planPath, new AgendaCache { Date = TodayKey, Signature = signature, Agenda = agenda });
            return agenda;
        }
    }

    /// <summary>勾掉一个时间块后写回缓存，重启后仍然是勾上的。</summary>
    public void SaveAgendaState(DayAgenda agenda)
    {
        var cache = Load<AgendaCache>(_planPath);
        agenda.Date = TodayKey;
        Save(_planPath, new AgendaCache
        {
            Date = TodayKey,
            Signature = cache?.Signature ?? AgendaSignature(),
            Agenda = agenda
        });
    }

    private void CarryDone(DayAgenda agenda)    {
        var previous = Load<AgendaCache>(_planPath)?.Agenda;
        if (previous is null || previous.Date != agenda.Date) return;

        foreach (var item in agenda.Items)
        {
            var old = previous.Items.FirstOrDefault(i => i.Text == item.Text);
            if (old is not null) item.Done = old.Done;
        }
    }

    private string BuildAgendaContext()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"现在是 {DateTime.Now:HH:mm}，{DateTime.Now:dddd}。");

        var todos = _todos.Sorted;
        if (todos.Count == 0)
        {
            sb.AppendLine("待办：今天还没有待办。");
        }
        else
        {
            var text = todos.Select(t => (t.Done ? "[已完成]" : t.Priority switch { >= 2 => "[紧急]", 1 => "[重要]", _ => "" }) + t.Text);
            sb.AppendLine("待办：" + string.Join("；", text));
        }

        var note = _notes.LoadToday();
        if (!string.IsNullOrWhiteSpace(note)) sb.AppendLine("今天的笔记：" + Shorten(note, 500));
        return sb.ToString();
    }

    private DayAgenda ParseAgenda(string raw)
    {
        var agenda = new DayAgenda { Date = TodayKey };

        foreach (var line in Lines(raw))
        {
            var text = line.Trim();
            if (text.Length == 0) continue;

            var head = Regex.Match(text, @"^(主线|标题)\s*[：:]\s*(.+)$");
            if (head.Success)
            {
                agenda.Headline = Shorten(Clean(head.Groups[2].Value), 40);
                continue;
            }

            var block = Regex.Match(text,
                @"^(\d{1,2}[:：]\d{2})\s*[-–—~至]\s*(\d{1,2}[:：]\d{2})\s*[|｜/]\s*([^|｜/]+?)\s*[|｜/]\s*(.+)$");
            if (block.Success)
            {
                agenda.Items.Add(new AgendaItem
                {
                    Time = $"{block.Groups[1].Value.Replace('：', ':')}–{block.Groups[2].Value.Replace('：', ':')}",
                    Kind = Clean(block.Groups[3].Value),
                    Text = Clean(block.Groups[4].Value)
                });
            }
        }

        if (string.IsNullOrWhiteSpace(agenda.Headline))
        {
            agenda.Headline = agenda.Items.Count > 0 ? "按下面的节奏走完今天。" : "今天还没排。";
        }

        return agenda;
    }

    private DayAgenda LocalAgenda()
    {
        var agenda = new DayAgenda
        {
            Date = TodayKey,
            Headline = "先做最重要的一件，再补剩下的。",
            Source = "本地排程",
            FromLocal = true,
            CreatedAt = DateTime.Now
        };

        var start = NextHalfHour(DateTime.Now);
        var pending = _todos.Sorted.Where(t => !t.Done).Take(4).ToList();

        if (pending.Count == 0)
        {
            Add(LocalAgendaText("整理今天的笔记", "专注"));
            Add(LocalAgendaText("写下明天第一件事", "处理"));
            return agenda;
        }

        foreach (var todo in pending)
        {
            var kind = todo.Priority > 0 ? "专注" : "处理";
            Add(LocalAgendaText(todo.Text, kind));
            if (agenda.Items.Count == 2) Add(LocalAgendaText("起来走两分钟，喝口水", "休息"), 10);
        }

        if (_todos.Sorted.Count(t => !t.Done) > pending.Count)
        {
            Add(LocalAgendaText("处理剩下的零碎待办", "处理"));
        }

        return agenda;

        AgendaItem LocalAgendaText(string text, string kind) => new() { Text = text, Kind = kind };

        void Add(AgendaItem item, int minutes = 45)
        {
            item.Time = $"{start:HH:mm}–{start.AddMinutes(minutes):HH:mm}";
            agenda.Items.Add(item);
            start = start.AddMinutes(minutes + 5);
        }
    }

    private static DateTime NextHalfHour(DateTime now)
    {
        var value = now.AddMinutes(5);
        var minute = (value.Minute + 29) / 30 * 30;
        var result = new DateTime(value.Year, value.Month, value.Day, value.Hour, 0, 0).AddMinutes(minute);
        return result;
    }

    private string AgendaSignature()
    {
        var todos = _todos.Today;
        var note = _notes.LoadToday();
        return $"{TodayKey}|{todos.Count}/{todos.Count(t => t.Done)}|{StableHash(note)}|{DateTime.Now.Hour / 3}";
    }

    // ---------------- 3. 本周复盘 ----------------

    public async Task<WeekReview> WeeklyAsync(bool force = false, CancellationToken ct = default)
    {
        var stats = BuildWeekStats();

        if (!force && Load<WeekCache>(_weekPath) is { } cache
            && cache.Date == TodayKey && cache.Review is { } cached
            && DateTime.Now - cached.CreatedAt < TimeSpan.FromHours(3))
        {
            cached.Stats = stats;
            return cached;
        }

        try
        {
            var raw = await _ai.CompleteAsync(WeekSystem, WeekPrompt + BuildWeekContext(stats), 0.6, ct);
            var review = ParseWeek(raw);
            review.Stats = stats;
            review.Source = _ai.ActiveRouteLabel;
            review.CreatedAt = DateTime.Now;
            review.FromLocal = false;
            Save(_weekPath, new WeekCache { Date = TodayKey, Review = review });
            return review;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Error("ai week", ex);
            var review = LocalWeek(stats);
            review.Source = "本地复盘 · 接口暂不可用";
            Save(_weekPath, new WeekCache { Date = TodayKey, Review = review });
            return review;
        }
    }

    private WeekStats BuildWeekStats()
    {
        var today = DateTime.Today;
        var from = today.AddDays(-6);
        var digests = _notes.Enumerate(from, today);
        var words = digests.GroupBy(d => d.Date.Date).ToDictionary(g => g.Key, g => g.Sum(x => x.WordCount));

        var stats = new WeekStats();
        var max = 1;

        for (var i = 0; i < 7; i++)
        {
            var day = from.AddDays(i);
            var count = words.TryGetValue(day, out var value) ? value : 0;
            max = Math.Max(max, count);
            stats.Bars.Add(new WeekBar
            {
                Label = "日一二三四五六"[(int)day.DayOfWeek].ToString(),
                WordsText = count > 0 ? count.ToString() : "·",
                Tooltip = $"{day:M 月 d 日} · {count} 字",
                // 没写东西的那天留一条极淡的基底线，而不是醒目的蓝短条（容易被当成加载占位）
                BarOpacity = count == 0 ? 0.16 : i == 6 ? 1.0 : 0.55,
                BarHeight = count == 0 ? 3 : 8 + 52.0 * count / max
            });
        }

        stats.TotalWords = words.Values.Sum();
        stats.WrittenDays = words.Values.Count(v => v > 0);

        // 连续写作：今天没写就从昨天往前数，避免一早打开就显示 0。
        // 柱状图只取 7 天，但连续天数要看更长的历史（最多回看 60 天）。
        var streakWords = _notes.Enumerate(today.AddDays(-60), today)
            .GroupBy(d => d.Date.Date)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.WordCount));
        var cursor = streakWords.TryGetValue(today, out var todayWords) && todayWords > 0 ? today : today.AddDays(-1);
        for (var i = 0; i < 61; i++)
        {
            if (!streakWords.TryGetValue(cursor.AddDays(-i), out var v) || v == 0) break;
            stats.StreakDays++;
        }

        for (var i = 0; i < 7; i++)
        {
            var day = from.AddDays(i);
            var items = _todos.Load(day);
            stats.TodoTotal += items.Count;
            stats.TodoDone += items.Count(t => t.Done);
        }

        stats.DoneRate = stats.TodoTotal == 0 ? 0 : Math.Round(100.0 * stats.TodoDone / stats.TodoTotal);
        stats.TopWords = TopWords(digests, 4);
        return stats;
    }

    private static string TopWords(IReadOnlyList<NoteDigest> digests, int count)
    {
        var freq = new Dictionary<string, int>(StringComparer.Ordinal);
        var stop = new HashSet<string>
        {
            "今天", "明天", "昨天", "自己", "什么", "这个", "那个", "然后", "还是", "就是", "可以", "因为", "所以",
            "但是", "如果", "已经", "一下", "有点", "感觉", "现在", "时候", "东西", "事情", "我们", "他们"
        };

        foreach (var digest in digests)
        {
            foreach (var line in Lines(digest.Text))
            {
                var grams = Bigrams(line);
                foreach (var gram in grams)
                {
                    if (stop.Contains(gram)) continue;
                    freq[gram] = freq.TryGetValue(gram, out var value) ? value + 1 : 1;
                }
            }
        }

        return string.Join("、", freq
            .Where(p => p.Value >= 2)
            .OrderByDescending(p => p.Value)
            .Select(p => p.Key)
            .Take(count));
    }

    private string BuildWeekContext(WeekStats stats)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"统计：最近 7 天写了 {stats.WrittenDays} 天，共 {stats.TotalWords} 字，连续 {stats.StreakDays} 天；" +
                      $"待办 {stats.TodoDone}/{stats.TodoTotal} 完成（{stats.DoneRate:0}%）。");
        if (!string.IsNullOrEmpty(stats.TopWords)) sb.AppendLine("高频词：" + stats.TopWords);

        var today = DateTime.Today;
        for (var i = 6; i >= 0; i--)
        {
            var day = today.AddDays(-i);
            var note = _notes.Load(day);
            if (string.IsNullOrWhiteSpace(note)) continue;

            sb.AppendLine($"--- {day:M 月 d 日} ---");
            sb.AppendLine(Shorten(note.Replace("\r\n", "\n").Replace('\r', '\n'), 420));
        }

        return sb.ToString();
    }

    private static WeekReview ParseWeek(string raw)
    {
        var review = new WeekReview();
        var week = new List<string>();
        var stuck = new List<string>();
        var next = new List<string>();
        var section = string.Empty;

        foreach (var line in Lines(raw))
        {
            var text = line.Trim();
            if (text.Length == 0) continue;

            var head = Regex.Match(text, @"^(标题|本周|卡点|下周)\s*[：:]\s*(.*)$");
            if (head.Success)
            {
                section = head.Groups[1].Value;
                var rest = Clean(head.Groups[2].Value);
                if (rest.Length > 0) Append(section, rest);
                continue;
            }

            if (text is "无" or "（无）") continue;
            Append(section, Clean(text));
        }

        var sb = new StringBuilder();
        if (week.Count > 0) sb.AppendLine(string.Join("", week));
        if (stuck.Count > 0) sb.AppendLine("卡住的是：" + string.Join("", stuck));
        if (next.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("下周：");
            foreach (var item in next) sb.AppendLine("- " + item);
        }

        review.Text = sb.ToString().Trim();
        if (review.Text.Length == 0) review.Text = Shorten(raw, 500);
        if (string.IsNullOrWhiteSpace(review.Headline)) review.Headline = "这一周的样子";
        return review;

        void Append(string target, string value)
        {
            if (value.Length == 0) return;

            switch (target)
            {
                case "标题":
                    if (string.IsNullOrWhiteSpace(review.Headline)) review.Headline = Shorten(value, 24);
                    break;
                case "下周":
                    var clean = Regex.Replace(value, @"^([-*·•]|\d+[.、)])\s*", string.Empty).Trim();
                    if (clean.Length > 0 && next.Count < 5) next.Add(clean);
                    break;
                case "卡点":
                    if (stuck.Count < 3) stuck.Add(value);
                    break;
                default:
                    if (week.Count < 4) week.Add(value);
                    break;
            }
        }
    }

    private WeekReview LocalWeek(WeekStats stats)
    {
        var review = new WeekReview
        {
            Headline = stats.WrittenDays >= 5 ? "写得挺稳的一周" : stats.WrittenDays > 0 ? "断断续续的一周" : "这一周还没落笔",
            FromLocal = true,
            Source = "本地复盘",
            CreatedAt = DateTime.Now,
            Stats = stats
        };

        var sb = new StringBuilder();
        sb.AppendLine(stats.WrittenDays == 0
            ? "这七天笔记里还是空的，先写一行也算开始。"
            : $"这七天有 {stats.WrittenDays} 天写了字，一共 {stats.TotalWords} 字，连续写作 {stats.StreakDays} 天。");

        if (stats.TodoTotal > 0)
        {
            sb.AppendLine($"待办完成 {stats.TodoDone}/{stats.TodoTotal}，完成率 {stats.DoneRate:0}%。");
        }

        if (!string.IsNullOrEmpty(stats.TopWords))
        {
            sb.AppendLine($"反复出现的是「{stats.TopWords}」，大概就是这周的重心。");
        }

        sb.AppendLine();
        sb.AppendLine("下周：");
        sb.AppendLine(stats.WrittenDays < 4 ? "- 先固定一个写字的时段" : "- 保持每天写几行");
        sb.AppendLine(stats.DoneRate < 60 && stats.TodoTotal > 0 ? "- 每天只挑三件待办" : "- 每完成一件就勾掉");
        sb.AppendLine("- 留一段时间不安排事情");

        review.Text = sb.ToString().Trim();
        return review;
    }

    // ---------------- 4. 历史检索 ----------------

    public async Task<SearchAnswer> AskHistoryAsync(string query, CancellationToken ct = default)
    {
        var value = (query ?? string.Empty).Trim();
        if (value.Length == 0) return new SearchAnswer { Answer = "先输入一句话再检索。" };

        var history = _notes.Enumerate();
        var ranked = RankNotes(value, history, 6);
        var answer = new SearchAnswer();

        if (history.Count == 0 || history.All(h => h.WordCount == 0))
        {
            answer.Answer = "还没有历史笔记，先在便签页写几天。";
            answer.Source = "本地检索";
            return answer;
        }

        // 字面没命中时，退一步把最近几天交给模型做语义判断：
        // 「关于工作」这种说法和笔记里「周会 / 薪资」不会有共同的二元组。
        var usedFallbackNotes = false;
        if (ranked.Count == 0)
        {
            usedFallbackNotes = true;
            ranked = history.Where(h => h.WordCount > 0).Take(3).ToList();
        }

        foreach (var digest in ranked)
        {
            answer.Hits.Add(new SearchHit
            {
                Date = digest.Date,
                Snippet = SnippetAround(digest.Text, value, 46)
            });
        }

        try
        {
            var notes = string.Join("\n\n", ranked.Select(d =>
                $"{d.Date:M 月 d 日}：\n{Shorten(d.Text.Replace("\r\n", "\n").Replace('\r', '\n'), 420)}"));

            var raw = await _ai.CompleteAsync(
                SearchSystem,
                SearchPrompt.Replace("{notes}", notes).Replace("{query}", value),
                0.3,
                ct);

            answer.Answer = Shorten(raw.Trim(), 600);
            answer.Source = _ai.ActiveRouteLabel;
            answer.FromAi = true;
            MergeMentionedDates(answer, history);
            return answer;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Error("ai search", ex);
            answer.Answer = usedFallbackNotes
                ? "没有完全对上的记录，最近写过的是这几天：" + string.Join("、", answer.Hits.Select(h => h.DateText)) + "。"
                : $"在 {answer.Hits.Count} 天的笔记里找到相关内容：" +
                  string.Join("、", answer.Hits.Select(h => h.DateText)) + "。";
            answer.Source = "本地检索 · 接口暂不可用";
            return answer;
        }
    }

    private static void MergeMentionedDates(SearchAnswer answer, IReadOnlyList<NoteDigest> history)
    {
        foreach (Match match in Regex.Matches(answer.Answer, @"(\d{1,2})\s*月\s*(\d{1,2})\s*日"))
        {
            if (!int.TryParse(match.Groups[1].Value, out var month) ||
                !int.TryParse(match.Groups[2].Value, out var day)) continue;

            var hit = history.FirstOrDefault(d => d.Date.Month == month && d.Date.Day == day);
            if (hit is null || answer.Hits.Any(h => h.Date == hit.Date)) continue;

            answer.Hits.Add(new SearchHit
            {
                Date = hit.Date,
                Snippet = SnippetAround(hit.Text, string.Empty, 46)
            });
        }

        answer.Hits = answer.Hits.OrderByDescending(h => h.Date).ToList();
    }

    /// <summary>按字符二元组重合度粗排，够用且不依赖分词库。</summary>
    private static List<NoteDigest> RankNotes(string query, IReadOnlyList<NoteDigest> history, int top)
    {
        var grams = Bigrams(query).Distinct().ToList();
        if (grams.Count == 0)
        {
            var single = new string(query.Where(c => !char.IsWhiteSpace(c) && !char.IsPunctuation(c)).ToArray());
            if (single.Length > 0) grams.Add(single);
        }
        var scored = new List<(NoteDigest Digest, int Score)>();

        foreach (var digest in history)
        {
            if (digest.WordCount == 0) continue;
            var text = digest.Text;
            var score = grams.Sum(g => Math.Min(6, CountOf(text, g)));
            if (score > 0) scored.Add((digest, score));
        }

        return scored
            .OrderByDescending(p => p.Score)
            .ThenByDescending(p => p.Digest.Date)
            .Take(top)
            .Select(p => p.Digest)
            .ToList();
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        var index = 0;
        while (true)
        {
            var next = text.IndexOf(value, index, StringComparison.Ordinal);
            if (next < 0) return count;
            count++;
            index = next + value.Length;
        }
    }

    private static string SnippetAround(string text, string query, int width)
    {
        var clean = text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (clean.Length <= width) return clean;

        var grams = Bigrams(query).ToList();
        var index = grams.Count == 0 ? -1 : grams.Select(g => clean.IndexOf(g, StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(-1).Min();
        if (index < 0) return clean[..width] + "…";

        var start = Math.Max(0, index - width / 3);
        var length = Math.Min(width, clean.Length - start);
        return (start > 0 ? "…" : string.Empty) + clean.Substring(start, length) + (start + length < clean.Length ? "…" : string.Empty);
    }

    // ---------------- 5. 拆解待办 ----------------

    public async Task<BreakdownResult> BreakdownAsync(string task, CancellationToken ct = default)
    {
        var value = (task ?? string.Empty).Trim();
        var result = new BreakdownResult { Task = value };

        if (value.Length == 0)
        {
            result.Steps.Add(new BreakdownStep { Text = "先写清楚要做的事" });
            result.FromLocal = true;
            result.Source = "本地";
            return result;
        }

        try
        {
            var raw = await _ai.CompleteAsync(BreakdownSystem, BreakdownPrompt + value, 0.5, ct);
            foreach (var line in Lines(raw))
            {
                var text = Regex.Replace(line.Trim(), @"^([-*·•]|\d+[.、)])\s*", string.Empty).Trim();
                if (text.Length == 0 || text.Length > 60) continue;
                if (result.Steps.Count >= 5) break;
                result.Steps.Add(new BreakdownStep { Text = text });
            }

            if (result.Steps.Count == 0) throw new AiException("没有解析出步骤");
            result.Source = _ai.ActiveRouteLabel;
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Error("ai breakdown", ex);
            result.FromLocal = true;
            result.Source = "本地拆解 · 接口暂不可用";
            result.Steps.AddRange(new[]
            {
                new BreakdownStep { Text = $"想清楚「{Shorten(value, 16)}」完成的样子" },
                new BreakdownStep { Text = "找出第一步，先做 20 分钟" },
                new BreakdownStep { Text = "卡住的地方记下来，晚点再处理" },
                new BreakdownStep { Text = "做完回来把这条勾掉" }
            });
            return result;
        }
    }

    // ---------------- 工具 ----------------

    private static string TodayKey => DateTime.Today.ToString("yyyy-MM-dd");

    private static IEnumerable<string> Lines(string text)
        => (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    private static string Clean(string text)
    {
        var value = (text ?? string.Empty).Trim();
        value = Regex.Replace(value, @"^([-*·•]|\d+[.、)])\s*", string.Empty).Trim();
        value = value.Replace("**", string.Empty).Trim('`', '"', '“', '”', ' ');
        return value;
    }

    private static bool IsTodoLike(string line)
    {
        var value = (line ?? string.Empty).Trim();
        if (Regex.IsMatch(value, @"^[-*·•]\s*(\[[ xX]\]\s*)?")) return true;
        if (value.StartsWith("!", StringComparison.Ordinal)) return true;
        return ContainsAny(value, "记得", "别忘", "待办", "TODO", "todo", "要交", "要发", "要去", "得去", "回复", "发给", "约一下");
    }

    private static bool ContainsAny(string text, params string[] keys)
        => keys.Any(k => text.Contains(k, StringComparison.Ordinal));

    private static IEnumerable<string> Bigrams(string text)
    {
        var clean = new string(text.Where(c => !char.IsWhiteSpace(c) && !char.IsPunctuation(c) && !char.IsSymbol(c)).ToArray());
        for (var i = 0; i + 1 < clean.Length; i++) yield return clean.Substring(i, 2);
    }

    private static string Shorten(string text, int max)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var clean = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        return clean.Length <= max ? clean : clean[..max] + "…";
    }

    private static string StableHash(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text) { hash ^= c; hash *= 16777619u; }
        return (hash & 0x7FFFFFFF).ToString("x8");
    }

    private T? Load<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions);
        }
        catch (Exception ex)
        {
            Log.Error("ai insight load", ex);
            return null;
        }
    }

    private void Save<T>(string path, T value)
    {
        try
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, JsonOptions), new UTF8Encoding(false));
            File.Move(tmp, path, true);
        }
        catch (Exception ex)
        {
            Log.Error("ai insight save", ex);
        }
    }

    private sealed class OrganizeCache
    {
        public string Date { get; set; } = string.Empty;
        public string Hash { get; set; } = string.Empty;
        public OrganizeResult? Result { get; set; }
    }

    private sealed class AgendaCache
    {
        public string Date { get; set; } = string.Empty;
        public string Signature { get; set; } = string.Empty;
        public DayAgenda? Agenda { get; set; }
    }

    private sealed class WeekCache
    {
        public string Date { get; set; } = string.Empty;
        public WeekReview? Review { get; set; }
    }
}
