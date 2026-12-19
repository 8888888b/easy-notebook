using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EasyNotebook.Services;

/// <summary>一条对话消息（OpenAI 兼容格式）。</summary>
public sealed class AiMessage
{
    public string Role { get; set; } = "user";
    public string Content { get; set; } = string.Empty;
}

/// <summary>今日综合建议：可能来自 AI，也可能是本地规则兜底。</summary>
public sealed class AiBrief
{
    public string Text { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    /// <summary>生成时的上下文指纹，指纹不变就不重复请求。</summary>
    public string Signature { get; set; } = string.Empty;
    /// <summary>true 表示接口不可用时按本地规则拼出来的。</summary>
    public bool FromLocal { get; set; }
    /// <summary>AI 建议开关是否为开。</summary>
    public bool Enabled { get; set; } = true;
    public string SourceText { get; set; } = string.Empty;
}

/// <summary>一条可用的线路。</summary>
public sealed class AiRoute
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public string Key { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    /// <summary>纯文本通道：POST JSON，返回 text/plain，不走 choices[0].message。</summary>
    public bool PlainText { get; init; }
    public int TimeoutSeconds { get; init; } = 20;
    public string Kind => PlainText ? "内置" : "接口";
}

/// <summary>一次线路探测结果，界面用来显示「哪条通、多快」。</summary>
public sealed class AiProbe
{
    public string RouteName { get; init; } = string.Empty;
    public bool Ok { get; init; }
    public int Milliseconds { get; init; }
    public string Message { get; init; } = string.Empty;
    public bool IsCurrent { get; init; }

    public string Line => Ok
        ? $"{RouteName} · {Milliseconds} ms"
        : $"{RouteName} · 不通：{Message}";
}

/// <summary>免 key 之外的「免费额度」服务商预设：只填 key 就能用。</summary>
public sealed class AiPreset
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string KeyHint { get; init; } = string.Empty;
    public string ApplyUrl { get; init; } = string.Empty;
}

public sealed class AiException : Exception
{
    public AiException(string message) : base(message) { }
    public AiException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// AI 建议：内置两条免密钥的匿名线路（OpenAI 兼容 + 纯文本），再叠上用户自己的
/// 免费额度接口或自定义接口。请求按顺序尝试，一条不通就换下一条，并把这次能用的
/// 线路记下来，下次优先走它；全都失败才退回本地规则文案。
/// </summary>
public sealed class AiService
{
    /// <summary>Pollinations 的 OpenAI 兼容端点，直接 POST 即可，不需要 key。</summary>
    public const string BuiltinEndpoint = "https://text.pollinations.ai/openai";
    public const string BuiltinTextEndpoint = "https://text.pollinations.ai/";
    public const string BuiltinModel = "openai-fast";
    /// <summary>上游换别名时的兜底模型名（实测一直可用）。</summary>
    public const string BuiltinFallbackModel = "openai";

    /// <summary>免费额度服务商预设（都是 OpenAI 兼容，注册后可免费拿到 key）。</summary>
    public static readonly IReadOnlyList<AiPreset> Presets = new[]
    {
        new AiPreset
        {
            Id = "groq", Name = "Groq（免费额度，速度快）",
            Url = "https://api.groq.com/openai/v1/chat/completions",
            Model = "llama-3.3-70b-versatile",
            KeyHint = "gsk_…", ApplyUrl = "console.groq.com/keys"
        },
        new AiPreset
        {
            Id = "gemini", Name = "Google Gemini（免费额度）",
            Url = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions",
            Model = "gemini-2.0-flash",
            KeyHint = "AIza…", ApplyUrl = "aistudio.google.com/apikey"
        },
        new AiPreset
        {
            Id = "cerebras", Name = "Cerebras（免费额度，极快）",
            Url = "https://api.cerebras.ai/v1/chat/completions",
            Model = "llama3.1-8b",
            KeyHint = "csk-…", ApplyUrl = "cloud.cerebras.ai"
        },
        new AiPreset
        {
            Id = "openrouter", Name = "OpenRouter（:free 模型）",
            Url = "https://openrouter.ai/api/v1/chat/completions",
            Model = "deepseek/deepseek-r1:free",
            KeyHint = "sk-or-v1-…", ApplyUrl = "openrouter.ai/keys"
        },
        new AiPreset
        {
            Id = "mistral", Name = "Mistral（免费 tier）",
            Url = "https://api.mistral.ai/v1/chat/completions",
            Model = "mistral-small-latest",
            KeyHint = "…", ApplyUrl = "console.mistral.ai/api-keys"
        },
        new AiPreset
        {
            Id = "siliconflow", Name = "硅基流动（免费模型）",
            Url = "https://api.siliconflow.cn/v1/chat/completions",
            Model = "Qwen/Qwen2.5-7B-Instruct",
            KeyHint = "sk-…", ApplyUrl = "cloud.siliconflow.cn/account/ak"
        },
        new AiPreset
        {
            Id = "github", Name = "GitHub Models（免费）",
            Url = "https://models.inference.ai.azure.com/chat/completions",
            Model = "gpt-4o-mini",
            KeyHint = "ghp_… / PAT", ApplyUrl = "github.com/settings/tokens"
        },
    };

    private const string BriefPrompt =
        "请基于上面这些今天的信息，用 2~3 句中文给出一条今天真正用得上的提醒。要求：具体、可执行，结合天气与待办，" +
        "不要罗列数据，不要说「根据天气数据」这类元话语，不要使用 Markdown，总字数不超过 90 字。";

    private const string BriefSystem =
        "你是桌面便签「方寸便签」里的私人助理，说话自然、简短、体贴，只输出提醒正文。";

    private const string ChatSystem =
        "你是桌面便签「方寸便签」里的私人助理。语气自然、具体、不打官腔；回答用中文普通话，" +
        "一般不超过 3 句话，不要使用 Markdown 列表或标题。可以引用下面用户今天的信息，但不要逐条复述。";

    private static readonly HttpClient Http = CreateHttpClient();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    private readonly SettingsService _settings;
    private readonly NoteStore _notes;
    private readonly TodoStore _todos;
    private readonly WeatherService _weather;
    private readonly DailyInfoService _dailyInfo = new();
    private readonly string _cachePath;
    private readonly SemaphoreSlim _briefGate = new(1, 1);

    public AiService(SettingsService settings, NoteStore notes, TodoStore todos, WeatherService weather)
    {
        _settings = settings;
        _notes = notes;
        _todos = todos;
        _weather = weather;
        _cachePath = Path.Combine(settings.Folder, "ai-brief.json");
    }

    public bool Enabled => _settings.Current.AiEnabled;

    /// <summary>最近一次失败原因，界面用来提示「已退回本地提醒」。</summary>
    public string? LastError { get; private set; }

    /// <summary>最近一次成功的线路（跨请求记住，下次优先走它）。</summary>
    public string? LastGoodRouteName { get; private set; }

    /// <summary>最近一次请求的线路尝试记录，界面用来说明「切到哪条了」。</summary>
    public IReadOnlyList<AiProbe> LastAttempts { get; private set; } = Array.Empty<AiProbe>();

    public static AiPreset? PresetById(string? id)
        => Presets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    public string ProviderLabel
    {
        get
        {
            var s = _settings.Current;
            switch ((s.AiProvider ?? "builtin").ToLowerInvariant())
            {
                case "preset":
                    var preset = PresetById(s.AiPreset);
                    var model = string.IsNullOrWhiteSpace(s.AiPresetModel) ? preset?.Model ?? "默认模型" : s.AiPresetModel.Trim();
                    return (preset?.Name.Split('（')[0] ?? "免费接口") + " · " + model;
                case "custom":
                    var custom = string.IsNullOrWhiteSpace(s.AiModel) ? "默认模型" : s.AiModel.Trim();
                    return "自定义接口 · " + custom;
                default:
                    return "内置免费线路";
            }
        }
    }

    // ---------------- 线路 ----------------

    /// <summary>
    /// 当前设置下的候选线路：先用户自己的（若有），再两条匿名免费线路。
    /// 上次成功的线路排在最前，避免每次都先撞一遍坏线路。
    /// </summary>
    public IReadOnlyList<AiRoute> BuildRoutes()
    {
        var list = new List<AiRoute>();
        var s = _settings.Current;
        var provider = (s.AiProvider ?? "builtin").ToLowerInvariant();

        if (provider == "custom")
        {
            var url = NormalizeChatUrl(s.AiBaseUrl);
            if (url.Length > 0)
            {
                list.Add(new AiRoute
                {
                    Id = "custom",
                    Name = "我的接口",
                    Url = url,
                    Key = (s.AiApiKey ?? string.Empty).Trim(),
                    Model = string.IsNullOrWhiteSpace(s.AiModel) ? "gpt-4o-mini" : s.AiModel.Trim(),
                    TimeoutSeconds = 40
                });
            }
        }
        else if (provider == "preset")
        {
            var preset = PresetById(s.AiPreset);
            var key = (s.AiPresetKey ?? string.Empty).Trim();
            if (preset is not null && key.Length > 0)
            {
                list.Add(new AiRoute
                {
                    Id = "preset:" + preset.Id,
                    Name = preset.Name.Split('（')[0],
                    Url = preset.Url,
                    Key = key,
                    Model = string.IsNullOrWhiteSpace(s.AiPresetModel) ? preset.Model : s.AiPresetModel.Trim(),
                    TimeoutSeconds = 40
                });
            }
        }

        // 匿名线路永远垫底：用户自己的接口挂了也能拿到提醒
        list.Add(new AiRoute
        {
            Id = "builtin-openai",
            Name = "内置 · OpenAI 兼容",
            Url = BuiltinEndpoint,
            Model = BuiltinModel,
            TimeoutSeconds = 20
        });
        list.Add(new AiRoute
        {
            Id = "builtin-text",
            Name = "内置 · 纯文本通道",
            Url = BuiltinTextEndpoint,
            Model = BuiltinModel,
            PlainText = true,
            TimeoutSeconds = 24
        });

        var last = LastGoodRouteName;
        if (last is null) return list;

        var index = list.FindIndex(r => r.Name == last);
        if (index <= 0) return list;

        var preferred = list[index];
        list.RemoveAt(index);
        list.Insert(0, preferred);
        return list;
    }

    /// <summary>界面上的线路一览（含是否启用），给「AI 设置」画状态用。</summary>
    public string RouteSummary
    {
        get
        {
            var routes = BuildRoutes();
            var names = routes.Select(r => r.Name);
            var active = LastGoodRouteName is { } good && routes.Any(r => r.Name == good) ? good : routes[0].Name;
            var summary = $"共 {routes.Count} 条线路，当前走「{active}」：{string.Join(" → ", names)}";

            var s = _settings.Current;
            var provider = (s.AiProvider ?? "builtin").ToLowerInvariant();
            if (provider == "preset" && string.IsNullOrWhiteSpace(s.AiPresetKey))
            {
                summary += "（填上 key 后，你的服务商会排在最前）";
            }
            else if (provider == "custom" && NormalizeChatUrl(s.AiBaseUrl).Length == 0)
            {
                summary += "（填上接口地址后，你的接口会排在最前）";
            }

            return summary;
        }
    }

    // ---------------- 建议 ----------------

    /// <summary>
    /// 取今日综合建议。指纹（日期 / 笔记 / 待办 / 天气）没变时直接用缓存，
    /// force = true 时强制重新生成。
    /// </summary>
    public async Task<AiBrief> GetBriefAsync(bool force, CancellationToken ct = default)
    {
        if (!Enabled)
        {
            return new AiBrief { Text = string.Empty, Enabled = false, SourceText = "AI 建议已关闭" };
        }

        var signature = CurrentSignature();
        if (!force && TryCachedBrief(signature) is { } hit) return hit;

        // 卡片和主窗口可能同时要建议：排队，第二个进来时直接吃刚生成的结果，不重复请求
        await _briefGate.WaitAsync(ct);
        try
        {
            if (!force && TryCachedBrief(signature) is { } ready) return ready;

            var info = BuildDailyInfo();
            try
            {
                var text = await RequestAsync(BriefSystem, BuildContext(info), BriefPrompt, 0.8, ct);
                LastError = null;
                var brief = new AiBrief
                {
                    Text = Shorten(text, 320),
                    CreatedAt = DateTime.Now,
                    Signature = signature,
                    FromLocal = false,
                    Enabled = true,
                    SourceText = SourceLabel()
                };
                SaveCache(brief);
                return brief;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.Error("ai brief", ex);
                LastError = ex.Message;
                var brief = new AiBrief
                {
                    Text = LocalBrief(info),
                    CreatedAt = DateTime.Now,
                    Signature = signature,
                    FromLocal = true,
                    Enabled = true,
                    SourceText = "本地提醒 · 接口暂不可用"
                };

                // 已经有今天的 AI 建议时，不要用本地兜底把它覆盖掉
                var existing = LoadCache();
                if (existing is null || existing.FromLocal || existing.CreatedAt.Date != DateTime.Today)
                {
                    SaveCache(brief);
                }

                return brief;
            }
        }
        finally
        {
            _briefGate.Release();
        }
    }

    private string SourceLabel()
    {
        var route = LastGoodRouteName ?? ProviderLabel;
        return LastError is null && LastAttempts.Count <= 1
            ? route
            : $"{route} · 已自动切换";
    }

    /// <summary>缓存可用（同指纹、未过期）时返回，否则 null。</summary>
    private AiBrief? TryCachedBrief(string signature)
    {
        var cached = LoadCache();
        if (cached is null || !cached.Enabled || cached.Signature != signature || string.IsNullOrWhiteSpace(cached.Text))
        {
            return null;
        }

        var age = DateTime.Now - cached.CreatedAt;
        if (age >= TimeSpan.FromHours(6)) return null;
        if (cached.FromLocal && age > TimeSpan.FromMinutes(20)) return null;
        return cached;
    }

    // ---------------- 对话 ----------------

    /// <summary>带今日上下文的对话，history 末尾应为用户最新一句话。</summary>
    public async Task<string> ChatAsync(IReadOnlyList<AiMessage> history, CancellationToken ct = default)
    {
        var context = BuildContext(BuildDailyInfo());
        var messages = new List<AiMessage>
        {
            new() { Role = "system", Content = ChatSystem + "\n\n" + context }
        };

        // 只带最近 12 轮，避免上下文过长
        messages.AddRange(history.TakeLast(12));
        return Shorten(await RequestAsync(messages, 0.7, ct), 1200);
    }

    /// <summary>按线路顺序逐条测试，返回每条的结果。</summary>
    public async Task<IReadOnlyList<AiProbe>> ProbeAllAsync(CancellationToken ct = default)
    {
        var routes = BuildRoutes();
        var results = new List<AiProbe>();

        foreach (var route in routes)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                await RequestAsync(
                    new[]
                    {
                        new AiMessage { Role = "system", Content = "你是连通性检查助手。" },
                        new AiMessage { Role = "user", Content = "只回复两个字：正常" }
                    },
                    0.1,
                    ct,
                    new[] { route });

                results.Add(new AiProbe
                {
                    RouteName = route.Name,
                    Ok = true,
                    Milliseconds = (int)watch.ElapsedMilliseconds,
                    Message = "正常",
                    IsCurrent = route.Name == LastGoodRouteName
                });
            }
            catch (Exception ex)
            {
                results.Add(new AiProbe
                {
                    RouteName = route.Name,
                    Ok = false,
                    Milliseconds = (int)watch.ElapsedMilliseconds,
                    Message = Shorten(ex.Message, 60),
                    IsCurrent = false
                });
            }
        }

        LastAttempts = results;
        var good = results.FirstOrDefault(r => r.Ok);
        if (good is not null) LastGoodRouteName = good.RouteName;
        return results;
    }

    /// <summary>
    /// 通用补全：给一段 system 与一条 user 提示，返回模型原文。
    /// 整理便签、排今日计划、写周复盘、检索历史、拆解任务都走这里。
    /// </summary>
    public async Task<string> CompleteAsync(string system, string prompt, double temperature = 0.5, CancellationToken ct = default)
    {
        var messages = new List<AiMessage>
        {
            new() { Role = "system", Content = system },
            new() { Role = "user", Content = prompt }
        };
        return await RequestAsync(messages, temperature, ct);
    }

    /// <summary>当前实际走通的线路名，界面用来标注「这条是谁给的」。</summary>
    public string ActiveRouteLabel => LastGoodRouteName ?? ProviderLabel;

    /// <summary>测试接口是否可用，返回模型的回话或错误说明（自动跳过不通的线路）。</summary>
    public async Task<(bool Ok, string Message)> TestAsync(CancellationToken ct = default)
    {
        try
        {
            var reply = await RequestAsync(
                "你是一个连通性检查助手。",
                "只回复两个字：正常。",
                "ping",
                0.1,
                ct);
            return (true, string.IsNullOrWhiteSpace(reply) ? "接口有响应，但没有返回文字。" : reply.Trim());
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return (false, ex.Message);
        }
    }

    // ---------------- 上下文 ----------------

    private DailyInfo BuildDailyInfo()
    {
        var now = DateTime.Now;
        var zodiac = string.IsNullOrEmpty(_settings.Current.Zodiac) || _settings.Current.Zodiac == SettingsService.AutoZodiac
            ? SettingsService.ZodiacForDate(now)
            : _settings.Current.Zodiac;
        return _dailyInfo.Build(now, zodiac, _weather.Current);
    }

    /// <summary>把天气、星座、黄历、待办、笔记拼成给模型的今日资料。</summary>
    private string BuildContext(DailyInfo info)
    {
        var now = DateTime.Now;
        var sb = new StringBuilder();
        sb.AppendLine($"时间：{now:yyyy 年 M 月 d 日 dddd HH:mm}");
        sb.AppendLine($"农历：{info.Almanac.Lunar.FullText}");

        var w = info.Weather;
        var weatherText = string.IsNullOrEmpty(w.City)
            ? $"{w.Condition}，{w.Temperature}°，{w.Low}°~{w.High}°，湿度 {w.Humidity}%，{w.Wind}"
            : $"{w.City}，{w.Condition}，{w.Temperature}°（体感 {w.Apparent}°），{w.Low}°~{w.High}°，湿度 {w.Humidity}%，{w.Wind}";
        if (!string.IsNullOrEmpty(w.AirQuality)) weatherText += $"，空气 {w.AirQuality}";
        if (!w.Online) weatherText += "（未联网，本地推算）";
        sb.AppendLine("天气：" + weatherText);

        sb.AppendLine($"星座：{info.Horoscope.Zodiac}，{info.Horoscope.Stars} 星，{info.Horoscope.Comment}；{info.Horoscope.LuckyLine}");
        sb.AppendLine($"黄历：{info.Almanac.YiLine}；{info.Almanac.JiLine}");

        var todos = _todos.Today;
        if (todos.Count == 0)
        {
            sb.AppendLine("今日待办：还没有添加。");
        }
        else
        {
            var items = todos.Select(t => (t.Done ? "已完成：" : t.Priority > 0 ? "重要：" : "未完成：") + t.Text);
            sb.AppendLine($"今日待办（{todos.Count} 项，未完成 {todos.Count(t => !t.Done)} 项）：{string.Join("；", items)}");
        }

        var note = _notes.LoadToday().Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (note.Length == 0)
        {
            sb.AppendLine("今日笔记：还是空的。");
        }
        else
        {
            sb.AppendLine("今日笔记（节选）：");
            sb.AppendLine(Shorten(note, 600));
        }

        return sb.ToString();
    }

    private string CurrentSignature()
    {
        var note = _notes.LoadToday();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(note)))[..10];
        var todos = _todos.Today;
        // 天气只区分「有没有拿到」：拿到了会再生成一次，之后不再因为 10 分钟刷新反复请求
        var weather = _weather.Current is null ? "0" : "1";
        return $"{DateTime.Today:yyyyMMdd}|{hash}|{todos.Count}/{todos.Count(t => t.Done)}|{weather}|{_settings.Current.AiProvider}|{_settings.Current.AiPreset}|{_settings.Current.AiPresetModel}|{_settings.Current.AiModel}";
    }

    /// <summary>接口不可用时的兜底：按天气 / 待办 / 笔记 / 星座拼一条可读的提醒。</summary>
    private string LocalBrief(DailyInfo info)
    {
        var parts = new List<string>();
        var w = info.Weather;
        var cond = w.Condition ?? string.Empty;

        if (cond.Contains("雨")) parts.Add("今天有雨，出门带伞");
        else if (cond.Contains("雪")) parts.Add("有雪，路面滑，走路慢一点");
        else if (cond == "晴") parts.Add($"晴天 {w.Low}°~{w.High}°，中午晒，出门可以戴顶帽子");
        else if (w.High >= 30) parts.Add($"最高 {w.High}°，注意补水和防晒");
        else if (w.Low <= 5) parts.Add($"最低 {w.Low}°，出门多穿一件");

        if (w.Humidity >= 82) parts.Add("湿度偏高，屋里记得开窗通风");
        else if (w.Humidity <= 35) parts.Add("空气偏干，桌上放杯水");
        if (!string.IsNullOrEmpty(w.AirQuality) && w.AirQuality != "优") parts.Add($"空气{w.AirQuality}，户外别待太久");

        var todos = _todos.Today;
        var remaining = todos.Count(t => !t.Done);
        if (todos.Count == 0) parts.Add("今天还没有待办，先写下一件最想完成的事");
        else if (remaining == 0) parts.Add($"待办 {todos.Count} 项已全部完成，可以早点收工");
        else
        {
            var urgent = todos.FirstOrDefault(t => !t.Done && t.Priority >= 2)
                         ?? todos.First(t => !t.Done);
            parts.Add($"还剩 {remaining} 项待办，先挑「{Shorten(urgent.Text, 14)}」做完");
        }

        var note = _notes.LoadToday();
        if (string.IsNullOrWhiteSpace(note)) parts.Add("便签还空着，写一行今天的打算");
        else if (note.Length > 40) parts.Add("笔记里已经写了不少，晚点回来补一条进展");

        if (!string.IsNullOrEmpty(info.Horoscope.Comment)) parts.Add($"{info.Horoscope.Zodiac}今日：{info.Horoscope.Comment}");

        return string.Join("。", parts.Take(4)) + "。";
    }

    // ---------------- HTTP ----------------

    private async Task<string> RequestAsync(string system, string context, string prompt, double temperature, CancellationToken ct)
    {
        var messages = new List<AiMessage>
        {
            new() { Role = "system", Content = system + "\n\n" + context },
            new() { Role = "user", Content = prompt }
        };
        return await RequestAsync(messages, temperature, ct);
    }

    /// <summary>
    /// 按顺序试线路：一条不通就换下一条，全部失败才抛出汇总错误。
    /// routeOverride 为空时走 BuildRoutes()（用户线路 + 两条匿名线路）。
    /// </summary>
    private async Task<string> RequestAsync(
        IReadOnlyList<AiMessage> messages,
        double temperature,
        CancellationToken ct,
        IReadOnlyList<AiRoute>? routeOverride = null)
    {
        // 开关关掉就一个请求都不发；调用方会退回本地兜底
        if (!Enabled) throw new AiException("AI 建议已关闭");

        var routes = routeOverride ?? BuildRoutes();
        var attempts = new List<AiProbe>();
        var errors = new List<string>();

        foreach (var route in routes)
        {
            ct.ThrowIfCancellationRequested();
            var watch = Stopwatch.StartNew();
            try
            {
                var text = await SendAsync(route, messages, temperature, ct);
                attempts.Add(new AiProbe
                {
                    RouteName = route.Name,
                    Ok = true,
                    Milliseconds = (int)watch.ElapsedMilliseconds,
                    Message = "正常",
                    IsCurrent = true
                });

                LastAttempts = attempts;
                LastGoodRouteName = route.Name;
                return text;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                attempts.Add(new AiProbe
                {
                    RouteName = route.Name,
                    Ok = false,
                    Milliseconds = (int)watch.ElapsedMilliseconds,
                    Message = Shorten(ex.Message, 70)
                });
                errors.Add($"{route.Name}：{ex.Message}");
                Log.Error("ai route " + route.Id, ex);
            }
        }

        LastAttempts = attempts;
        throw new AiException(errors.Count == 0
            ? "没有可用的线路。"
            : "所有线路都没通（" + string.Join("；", errors.Select(e => Shorten(e, 46))) + "）");
    }

    private async Task<string> SendAsync(AiRoute route, IReadOnlyList<AiMessage> messages, double temperature, CancellationToken ct)
    {
        if (route.PlainText)
        {
            return await SendPlainAsync(route, messages, temperature, ct);
        }

        var payload = new Dictionary<string, object?>
        {
            ["model"] = route.Model,
            ["messages"] = messages.Select(m => new Dictionary<string, string>
            {
                ["role"] = m.Role,
                ["content"] = m.Content
            }).ToArray(),
            ["temperature"] = temperature,
            ["stream"] = false
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, route.Url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrEmpty(route.Key))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", route.Key);
        }
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(route.TimeoutSeconds));

        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AiException($"{route.TimeoutSeconds} 秒内没有响应");
        }
        catch (HttpRequestException ex)
        {
            throw new AiException("连不上：" + ex.Message, ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(timeout.Token);

            if (!response.IsSuccessStatusCode)
            {
                // 免费通道会不定时改模型别名（实测 openai-fast 一度指到不存在的模型名）；
                // 内置线路碰到「Invalid model or alias」就换成通用别名再试一次，别直接整条线路作废。
                if (response.StatusCode == System.Net.HttpStatusCode.BadRequest
                    && route.Id.StartsWith("builtin", StringComparison.Ordinal)
                    && route.Model != BuiltinFallbackModel
                    && body.Contains("Invalid model or alias", StringComparison.OrdinalIgnoreCase))
                {
                    var retry = new AiRoute
                    {
                        Id = route.Id,
                        Name = route.Name,
                        Url = route.Url,
                        Key = route.Key,
                        Model = BuiltinFallbackModel,
                        PlainText = route.PlainText,
                        TimeoutSeconds = route.TimeoutSeconds
                    };
                    return await SendAsync(retry, messages, temperature, ct);
                }

                throw new AiException(DescribeHttpError((int)response.StatusCode, body, route));
            }

            return ParseReply(body);
        }
    }

    /// <summary>纯文本通道：POST 同样的 JSON，但返回的是 README 式纯文本。</summary>
    private async Task<string> SendPlainAsync(AiRoute route, IReadOnlyList<AiMessage> messages, double temperature, CancellationToken ct)
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = route.Model,
            ["messages"] = messages.Select(m => new Dictionary<string, string>
            {
                ["role"] = m.Role,
                ["content"] = m.Content
            }).ToArray(),
            ["temperature"] = temperature,
            ["referrer"] = "easy-notebook"
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, route.Url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/plain"));
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(route.TimeoutSeconds));

        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AiException($"{route.TimeoutSeconds} 秒内没有响应");
        }
        catch (HttpRequestException ex)
        {
            throw new AiException("连不上：" + ex.Message, ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw new AiException(DescribeHttpError((int)response.StatusCode, body, route));
            }

            var text = (body ?? string.Empty).Trim();
            if (text.Length == 0) throw new AiException("返回了空内容");
            return text;
        }
    }

    private string DescribeHttpError(int status, string body, AiRoute route)
    {
        var limited = status is 402 or 429
                      || body.Contains("FREE_LIMIT", StringComparison.OrdinalIgnoreCase)
                      || body.Contains("rate limit", StringComparison.OrdinalIgnoreCase)
                      || body.Contains("quota", StringComparison.OrdinalIgnoreCase);

        if (limited)
        {
            return route.Key.Length > 0
                ? $"请求过于频繁或额度用尽（HTTP {status}）"
                : "免费通道排队中（约每 45 秒一次）";
        }

        if (status == 401 || status == 403)
        {
            return $"密钥无效或没有权限（HTTP {status}）";
        }

        if (status == 404)
        {
            return $"接口地址或模型名不对（HTTP 404）";
        }

        var preview = Shorten(body, 90).Replace("\r", " ").Replace("\n", " ");
        return $"返回 {status}：{preview}";
    }

    private static string ParseReply(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.TryGetProperty("message", out var message)
                    && message.TryGetProperty("content", out var content)
                    && content.ValueKind == JsonValueKind.String)
                {
                    var text = content.GetString();
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }

                if (first.TryGetProperty("text", out var textNode) && textNode.ValueKind == JsonValueKind.String)
                {
                    var text = textNode.GetString();
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }
            }

            // 有些简易兼容层直接把回复放在顶层
            foreach (var name in new[] { "response", "content", "text" })
            {
                if (root.TryGetProperty(name, out var node) && node.ValueKind == JsonValueKind.String)
                {
                    var text = node.GetString();
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }
            }

            throw new AiException("返回内容里没有可读文字");
        }
        catch (JsonException ex)
        {
            throw new AiException("返回的不是 JSON：" + Shorten(body, 80), ex);
        }
    }

    /// <summary>把用户填的地址补成完整的 /chat/completions。</summary>
    public static string NormalizeChatUrl(string? raw)
    {
        var value = (raw ?? string.Empty).Trim().TrimEnd('/');
        if (value.Length == 0) return string.Empty;

        if (value.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) return value;
        if (value.EndsWith("/openai", StringComparison.OrdinalIgnoreCase)) return value + "/chat/completions";
        if (Regex.IsMatch(value, @"/v\d+(?:beta)?$", RegexOptions.IgnoreCase)) return value + "/chat/completions";
        return value + "/v1/chat/completions";
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("EasyNotebook/2.0");
        return client;
    }

    private static string Shorten(string text, int max)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var clean = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        return clean.Length <= max ? clean : clean[..max] + "…";
    }

    // ---------------- 缓存 ----------------

    /// <summary>读一次缓存（不触发网络），界面启动时可先把上次的建议显示出来。</summary>
    public AiBrief? PeekCache()
    {
        var cached = LoadCache();
        return cached is not null && cached.CreatedAt.Date == DateTime.Today ? cached : null;
    }

    private AiBrief? LoadCache()
    {
        try
        {
            if (!File.Exists(_cachePath)) return null;
            return JsonSerializer.Deserialize<AiBrief>(File.ReadAllText(_cachePath), JsonOptions);
        }
        catch (Exception ex)
        {
            Log.Error("ai cache load", ex);
            return null;
        }
    }

    private void SaveCache(AiBrief brief)
    {
        try
        {
            var tmp = _cachePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(brief, JsonOptions), new UTF8Encoding(false));
            File.Move(tmp, _cachePath, true);
        }
        catch (Exception ex)
        {
            Log.Error("ai cache save", ex);
        }
    }
}
