using System;
using System.Collections.Generic;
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

public sealed class AiException : Exception
{
    public AiException(string message) : base(message) { }
    public AiException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// AI 建议：内置一个免费的 OpenAI 兼容接口（Pollinations，匿名可用、无需密钥），
/// 也支持用户填写自己的 base url / key / model。断网或接口异常时退回到本地规则，
/// 保证卡片里的提醒框永远有内容。
/// </summary>
public sealed class AiService
{
    /// <summary>Pollinations 的 OpenAI 兼容端点，直接 POST 即可，不需要 key。</summary>
    public const string BuiltinEndpoint = "https://text.pollinations.ai/openai";
    public const string BuiltinModel = "openai";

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

    public string ProviderLabel
    {
        get
        {
            var s = _settings.Current;
            if (string.Equals(s.AiProvider, "custom", StringComparison.OrdinalIgnoreCase))
            {
                var model = string.IsNullOrWhiteSpace(s.AiModel) ? "默认模型" : s.AiModel.Trim();
                return "自定义接口 · " + model;
            }

            return "内置免费接口";
        }
    }

    // ---------------- 建议 ----------------

    /// <summary>
    /// 取今日综合建议。指纹（日期 / 笔记 / 待办 / 天气小时）没变时直接用缓存，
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
                    SourceText = ProviderLabel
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

    /// <summary>测试接口是否可用，返回模型的回话或错误说明。</summary>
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
            var items = todos.Select(t => (t.Done ? "已完成：" : "未完成：") + t.Text);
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
        return $"{DateTime.Today:yyyyMMdd}|{hash}|{todos.Count}/{todos.Count(t => t.Done)}|{weather}|{_settings.Current.AiProvider}|{_settings.Current.AiModel}";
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
        else parts.Add($"还剩 {remaining} 项待办，先挑「{Shorten(todos.First(t => !t.Done).Text, 14)}」做完");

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

    private async Task<string> RequestAsync(IReadOnlyList<AiMessage> messages, double temperature, CancellationToken ct)
    {
        var (url, key, model) = ResolveEndpoint();

        var payload = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["messages"] = messages.Select(m => new Dictionary<string, string>
            {
                ["role"] = m.Role,
                ["content"] = m.Content
            }).ToArray(),
            ["temperature"] = temperature,
            ["stream"] = false
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrEmpty(key))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));

        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AiException("接口 45 秒内没有响应，稍后再试。");
        }
        catch (HttpRequestException ex)
        {
            throw new AiException("连不上接口：" + ex.Message, ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(timeout.Token);

            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                var custom = string.Equals(_settings.Current.AiProvider, "custom", StringComparison.OrdinalIgnoreCase);
                var limited = status is 402 or 429
                              || body.Contains("FREE_LIMIT", StringComparison.OrdinalIgnoreCase)
                              || body.Contains("rate limit", StringComparison.OrdinalIgnoreCase);

                if (limited)
                {
                    throw new AiException(custom
                        ? $"接口提示请求过于频繁或额度用尽（HTTP {status}），稍后再试或检查账户额度。"
                        : "内置免费接口当前排队较多（约每 45 秒一次），稍后再试，或换成自己的接口。");
                }

                var preview = Shorten(body, 180).Replace("\r", " ").Replace("\n", " ");
                throw new AiException($"接口返回 {status}：{preview}");
            }

            return ParseReply(body);
        }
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

            throw new AiException("接口返回的内容里没有可读的文字。");
        }
        catch (JsonException ex)
        {
            throw new AiException("接口返回的不是 JSON：" + Shorten(body, 120), ex);
        }
    }

    private (string Url, string Key, string Model) ResolveEndpoint()
    {
        var s = _settings.Current;
        if (!string.Equals(s.AiProvider, "custom", StringComparison.OrdinalIgnoreCase))
        {
            return (BuiltinEndpoint, string.Empty, BuiltinModel);
        }

        var raw = (s.AiBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        if (raw.Length == 0)
        {
            throw new AiException("还没有填写接口地址，可参考「模型」卡片里的示例。");
        }

        string url;
        if (raw.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            url = raw;
        }
        else if (Regex.IsMatch(raw, @"/v\d+(?:beta)?$", RegexOptions.IgnoreCase))
        {
            url = raw + "/chat/completions";
        }
        else
        {
            url = raw + "/v1/chat/completions";
        }

        var model = string.IsNullOrWhiteSpace(s.AiModel) ? "gpt-4o-mini" : s.AiModel.Trim();
        return (url, (s.AiApiKey ?? string.Empty).Trim(), model);
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("EasyNotebook/1.4");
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
