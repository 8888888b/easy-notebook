using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace EasyNotebook.Services;

/// <summary>线上最新版本的信息。</summary>
public sealed class UpdateInfo
{
    public Version Version { get; init; } = new(0, 0, 0);
    public string Tag { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Notes { get; init; } = string.Empty;
    public DateTime PublishedAt { get; init; }
    public string ReleaseUrl { get; init; } = string.Empty;
    public string AssetName { get; init; } = string.Empty;
    public string DownloadUrl { get; init; } = string.Empty;
    public long Size { get; init; }
    /// <summary>GitHub 提供的校验值，形如 sha256:xxxx；没有时为空。</summary>
    public string Digest { get; init; } = string.Empty;

    public string VersionText => $"{Version.Major}.{Version.Minor}.{Math.Max(0, Version.Build)}";
    public bool IsPortableAsset => AssetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
}

public enum UpdateStage
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Ready,
    Installing,
    Failed
}

/// <summary>
/// 自动更新：查 GitHub Releases → 选安装包（已安装）或便携包（便携版）→ 下载并校验 → 静默升级。
/// 所有 Changed 事件都会切回创建时的 UI 线程。
/// </summary>
public sealed class UpdateService
{
    private const string DefaultApiBase = "https://api.github.com";
    private static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(24);
    /// <summary>手动点击「检查更新」的最小间隔：连点不会重复打接口。</summary>
    private static readonly TimeSpan ManualMinInterval = TimeSpan.FromSeconds(8);

    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly Regex MdLink = new(@"\[([^\]]+)\]\([^)]+\)", RegexOptions.Compiled);
    private static readonly Regex MdInline = new(@"\*\*|__|`|<[^>]+>", RegexOptions.Compiled);

    private readonly SettingsService _settings;
    private readonly SynchronizationContext? _ui;
    private readonly string _updatesDir;
    private readonly string _cacheDir;
    private readonly string _appDir;
    private readonly string _installerLog = Path.Combine(Path.GetTempPath(), "EasyNotebookSetup.log");
    private readonly SemaphoreSlim _checkGate = new(1, 1);

    public UpdateService(SettingsService settings)
    {
        _settings = settings;
        _ui = SynchronizationContext.Current;
        _appDir = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
        var local = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EasyNotebook");
        _updatesDir = Path.Combine(local, "Updates");
        _cacheDir = Path.Combine(local, "UpdateCache");
        IsInstalled = DetectInstalled(_appDir);
        SkippedVersion = settings.Current.SkippedUpdateVersion ?? string.Empty;
    }

    /// <summary>当前版本。</summary>
    public static Version CurrentVersion => AppInfo.Version;

    /// <summary>当前运行的是安装版（注册表记录的安装目录就是自己）还是便携版。</summary>
    public bool IsInstalled { get; }

    public UpdateStage Stage { get; private set; } = UpdateStage.Idle;

    public UpdateInfo? Latest { get; private set; }

    /// <summary>给界面看的一句话状态。</summary>
    public string Message { get; private set; } = "启动后会自动检查新版本。";

    /// <summary>0~1 的下载进度。</summary>
    public double Progress { get; private set; }

    /// <summary>已下载好的更新文件路径（Stage == Ready 时有效）。</summary>
    public string ReadyPath { get; private set; } = string.Empty;

    /// <summary>用户点过「稍后」的版本。</summary>
    public string SkippedVersion { get; private set; }

    /// <summary>是否应该弹横幅提醒（新版本且用户还没点稍后）。</summary>
    public bool ShouldPrompt => Latest != null
                                && Stage is UpdateStage.Available or UpdateStage.Downloading or UpdateStage.Ready or UpdateStage.Installing
                                && !IsSkipped(Latest);

    public bool IsBusy => Stage is UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Installing;

    public bool IsSkipped(UpdateInfo info)
        => string.Equals(SkippedVersion, info.VersionText, StringComparison.OrdinalIgnoreCase);

    public event EventHandler? Changed;

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "EasyNotebook/" + AppInfo.VersionText);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }

    private static string ApiBase
    {
        get
        {
            // 测试用：允许通过环境变量把更新接口指向本地模拟服务（只在显式设置时生效）
            var custom = Environment.GetEnvironmentVariable("EASYNOTEBOOK_UPDATE_API");
            return string.IsNullOrWhiteSpace(custom) ? DefaultApiBase : custom.Trim().TrimEnd('/');
        }
    }

    private static bool DetectInstalled(string appDir)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\EasyNotebook");
            var dir = key?.GetValue("InstallDir") as string;
            if (string.IsNullOrWhiteSpace(dir)) return false;
            return string.Equals(
                Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar),
                appDir,
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private void SetStage(UpdateStage stage, string message)
    {
        Stage = stage;
        Message = message ?? string.Empty;
        Raise();
    }

    private void Raise()
    {
        if (_ui != null)
        {
            _ui.Post(_ => Changed?.Invoke(this, EventArgs.Empty), null);
        }
        else
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    // ------------------------------------------------------------------ 检查

    private static DateTime? ParseLocal(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return DateTime.TryParse(raw.Trim(), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeLocal, out var value)
            ? value
            : null;
    }

    private static string FormatLocal(DateTime value)
        => value.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>检查失败后的等待时间：2h → 4h → 8h → 16h → 24h，成功或到期限流后再清零。</summary>
    private static TimeSpan FailBackoff(int failCount)
    {
        if (failCount <= 0) return TimeSpan.Zero;
        var hours = Math.Min(24, 2 << Math.Min(4, failCount - 1));
        return TimeSpan.FromHours(hours);
    }

    /// <summary>下次允许自动检查的时间；null 表示自动检查已关闭。已经到点时会返回 ≤ 当前时间。</summary>
    public DateTime? NextAutoCheckAt
    {
        get
        {
            if (!_settings.Current.AutoCheckUpdate) return null;
            var now = DateTime.Now;
            DateTime next = DateTime.MinValue;
            var lastOk = ParseLocal(_settings.Current.LastUpdateCheck);
            var lastTry = ParseLocal(_settings.Current.LastUpdateAttempt);
            var blocked = ParseLocal(_settings.Current.UpdateBlockedUntil);

            // 时钟被往回调过（或时区变了）时忽略未来的时间戳，避免把自动检查锁死
            if (lastOk.HasValue && lastOk.Value <= now.AddMinutes(5))
                next = Max(next, lastOk.Value + AutoCheckInterval);
            if (lastTry.HasValue && lastTry.Value <= now.AddMinutes(5))
            {
                if (blocked.HasValue)
                {
                    // 限流解除后不再叠加失败退避，只保证同一次启动不会重复触发
                    next = Max(next, lastTry.Value + TimeSpan.FromSeconds(30));
                }
                else
                {
                    var wait = _settings.Current.UpdateFailCount > 0
                        ? FailBackoff(_settings.Current.UpdateFailCount)
                        : TimeSpan.FromSeconds(30);
                    next = Max(next, lastTry.Value + wait);
                }
            }
            if (blocked.HasValue) next = Max(next, blocked.Value);
            return next == DateTime.MinValue ? now : next;
        }
    }

    private static DateTime Max(DateTime a, DateTime b) => a >= b ? a : b;

    /// <summary>是否到自动检查的时间了：24 小时一次；失败按退避重试；限流期内一律不查。</summary>
    public bool IsAutoCheckDue()
    {
        var next = NextAutoCheckAt;
        return next.HasValue && DateTime.Now >= next.Value;
    }

    /// <summary>接口限流截止时间（没有限流时 null）。</summary>
    public DateTime? BlockedUntil
    {
        get
        {
            var until = ParseLocal(_settings.Current.UpdateBlockedUntil);
            return until.HasValue && until.Value > DateTime.Now ? until : null;
        }
    }

    public bool IsBlockedNow => BlockedUntil.HasValue;

    /// <summary>给「关于」页看的一行计划说明：上次何时查过、下次何时自动查、是否在限流。</summary>
    public string ScheduleText
    {
        get
        {
            var parts = new List<string>();
            var lastOk = ParseLocal(_settings.Current.LastUpdateCheck);
            var lastTry = ParseLocal(_settings.Current.LastUpdateAttempt);
            if (lastOk.HasValue) parts.Add($"上次检查 {lastOk.Value:MM-dd HH:mm}");
            else if (lastTry.HasValue) parts.Add($"上次尝试 {lastTry.Value:MM-dd HH:mm} 未成功");

            var blocked = BlockedUntil;
            if (!_settings.Current.AutoCheckUpdate)
            {
                parts.Add("自动检查已关闭");
            }
            else if (blocked.HasValue)
            {
                parts.Add($"GitHub 接口限流，{blocked.Value:HH:mm} 后再试");
            }
            else
            {
                var next = NextAutoCheckAt;
                if (next.HasValue)
                {
                    parts.Add(next.Value <= DateTime.Now.AddMinutes(1)
                        ? "下次自动检查：即将进行"
                        : $"下次自动检查 {next.Value:MM-dd HH:mm}");
                }
            }
            return string.Join(" · ", parts);
        }
    }

    /// <summary>启动后的自动检查：到点才查，有更新时自动静默下载。</summary>
    public async Task AutoCheckAsync(CancellationToken ct = default)
    {
        if (!IsAutoCheckDue()) return;
        var info = await CheckAsync(false, ct).ConfigureAwait(false);
        if (info == null || IsSkipped(info)) return;
        if (Stage is UpdateStage.Ready or UpdateStage.Downloading or UpdateStage.Installing) return;
        try
        {
            await DownloadAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 退出或超时，留着下次
        }
        catch (Exception ex)
        {
            Log.Error("update auto download", ex);
            SetStage(UpdateStage.Failed, "自动下载失败：" + ex.Message + "。可在「关于」页重试。");
        }
    }

    // ------------------------------------------------------------------ 缓存：ETag / 上次发布信息

    private string CacheJsonPath => Path.Combine(_cacheDir, "latest.json");
    private string CacheEtagPath => Path.Combine(_cacheDir, "latest.etag");

    private string? ReadCachedEtag()
    {
        try { return File.Exists(CacheEtagPath) ? File.ReadAllText(CacheEtagPath).Trim() : null; }
        catch { return null; }
    }

    private string? ReadCachedJson()
    {
        try { return File.Exists(CacheJsonPath) ? File.ReadAllText(CacheJsonPath) : null; }
        catch { return null; }
    }

    private void WriteCache(string? json, string? etag)
    {
        try
        {
            if (json == null)
            {
                TryDelete(CacheJsonPath);
                TryDelete(CacheEtagPath);
                return;
            }
            Directory.CreateDirectory(_cacheDir);
            File.WriteAllText(CacheJsonPath, json);
            if (string.IsNullOrWhiteSpace(etag)) TryDelete(CacheEtagPath);
            else File.WriteAllText(CacheEtagPath, etag!);
        }
        catch { /* 缓存写不进去不影响更新检查 */ }
    }

    /// <summary>
    /// 记录一次检查尝试（成功也记、失败也记）。成功时重置退避，失败时累加退避次数；
    /// 用 UpdateQuiet 只落盘不发设置变更广播，避免触发整轮界面刷新。
    /// </summary>
    private void RememberAttempt(bool success, DateTime? blockedUntil)
    {
        var now = DateTime.Now;
        try
        {
            _settings.UpdateQuiet(s =>
            {
                s.LastUpdateAttempt = FormatLocal(now);
                if (success)
                {
                    s.LastUpdateCheck = FormatLocal(now);
                    s.UpdateFailCount = 0;
                    s.UpdateBlockedUntil = string.Empty;
                }
                else
                {
                    s.UpdateFailCount = Math.Min(10, Math.Max(1, s.UpdateFailCount + 1));
                    s.UpdateBlockedUntil = blockedUntil.HasValue ? FormatLocal(blockedUntil.Value) : string.Empty;
                }
            });
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// 检查更新。同一时刻只发一个请求：并发调用会等前一次结束并复用结果；
    /// 手动点击有 8 秒防抖；限流期内直接提示剩余时间，不再打接口。
    /// </summary>
    public async Task<UpdateInfo?> CheckAsync(bool userInitiated, CancellationToken ct = default)
    {
        if (!await _checkGate.WaitAsync(0, ct).ConfigureAwait(false))
        {
            // 已有检查在跑：等它结束，直接返回它查到的结果
            await _checkGate.WaitAsync(ct).ConfigureAwait(false);
            _checkGate.Release();
            return Latest;
        }
        try
        {
            return await CheckCoreAsync(userInitiated, ct).ConfigureAwait(false);
        }
        finally
        {
            _checkGate.Release();
        }
    }

    private async Task<UpdateInfo?> CheckCoreAsync(bool userInitiated, CancellationToken ct)
    {
        if (Stage is UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Installing)
        {
            return Latest;
        }

        if (!userInitiated && !_settings.Current.AutoCheckUpdate) return null;

        // 限流期内一律不再打接口（自动检查到点判定里也包含这段时间，这里再兜底一次）
        var blocked = BlockedUntil;
        if (blocked.HasValue)
        {
            if (userInitiated)
            {
                SetStage(UpdateStage.Failed, $"GitHub 接口限流中，{blocked.Value:HH:mm} 之后才能再次检查。");
            }
            return Latest;
        }

        var now = DateTime.Now;
        if (userInitiated)
        {
            var lastTry = ParseLocal(_settings.Current.LastUpdateAttempt);
            if (lastTry.HasValue && lastTry.Value <= now.AddMinutes(5)
                && (now - lastTry.Value) < ManualMinInterval)
            {
                // 连续点击「检查更新」：复用刚才的结果，不重复请求
                return Latest;
            }
        }

        SetStage(UpdateStage.Checking, "正在检查更新…");
        try
        {
            var cachedEtag = ReadCachedEtag();
            using var request = new HttpRequestMessage(HttpMethod.Get, ApiBase + "/repos/" + AppInfo.RepoOwner + "/" + AppInfo.RepoName + "/releases/latest");
            // 带上次的 ETag：发布页没变时 GitHub 返回 304，既省流量也不消耗接口配额
            if (!string.IsNullOrWhiteSpace(cachedEtag))
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", cachedEtag);
            }
            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);

            if (response.StatusCode == System.Net.HttpStatusCode.NotModified)
            {
                RememberAttempt(true, null);
                var cachedJson = ReadCachedJson();
                if (!string.IsNullOrWhiteSpace(cachedJson))
                {
                    return await ApplyReleaseAsync(cachedJson!, ct).ConfigureAwait(false);
                }
                SetStage(UpdateStage.UpToDate, $"已是最新版本（{AppInfo.DisplayVersion}）。");
                return null;
            }

            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                WriteCache(null, null);
                RememberAttempt(true, null);
                SetStage(UpdateStage.UpToDate, "还没有正式发布的版本。");
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                var rateLimited = response.StatusCode == (System.Net.HttpStatusCode)429
                                  || (response.StatusCode == System.Net.HttpStatusCode.Forbidden
                                      && (IsRateLimitExhausted(response) || response.Headers.RetryAfter != null));
                DateTime? until = null;
                if (rateLimited)
                {
                    until = ComputeBlockedUntil(response);
                }
                RememberAttempt(false, until);
                Log.Trace($"update check http {(int)response.StatusCode} rateLimited={rateLimited} until={until:HH:mm}");
                if (rateLimited)
                {
                    SetStage(UpdateStage.Failed, $"GitHub 接口限流，已暂停自动检查到 {until:HH:mm}（届时可手动重试）。");
                }
                else
                {
                    var wait = FailBackoff(_settings.Current.UpdateFailCount);
                    SetStage(UpdateStage.Failed, $"GitHub 返回 HTTP {(int)response.StatusCode}，{WaitText(wait)}后再自动重试。");
                }
                return null;
            }

            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var etag = response.Headers.ETag?.Tag;
            WriteCache(json, etag);
            RememberAttempt(true, null);
            return await ApplyReleaseAsync(json, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            SetStage(Stage == UpdateStage.Checking ? UpdateStage.Idle : Stage, "已取消检查。");
            return null;
        }
        catch (Exception ex)
        {
            Log.Error("update check", ex);
            RememberAttempt(false, null);
            var wait = FailBackoff(_settings.Current.UpdateFailCount);
            SetStage(UpdateStage.Failed, "检查更新失败：" + Friendly(ex) + (wait > TimeSpan.Zero ? $"（{WaitText(wait)}后自动重试）" : string.Empty));
            return null;
        }
    }

    private static bool IsRateLimitExhausted(HttpResponseMessage response)
        => response.Headers.TryGetValues("X-RateLimit-Remaining", out var values)
           && string.Equals(values.FirstOrDefault(), "0", StringComparison.Ordinal);

    private static DateTime ComputeBlockedUntil(HttpResponseMessage response)
    {
        var now = DateTime.Now;
        DateTime? until = null;
        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var resetValues)
            && long.TryParse(resetValues.FirstOrDefault(), out var epoch))
        {
            try { until = DateTimeOffset.FromUnixTimeSeconds(epoch).LocalDateTime; } catch { /* ignore */ }
        }
        var retryAfter = response.Headers.RetryAfter?.Delta;
        if (!retryAfter.HasValue && response.Headers.RetryAfter?.Date is DateTimeOffset when)
        {
            retryAfter = when.LocalDateTime - now;
        }
        if (retryAfter.HasValue && retryAfter.Value > TimeSpan.Zero)
        {
            var retryUntil = now + retryAfter.Value;
            if (!until.HasValue || retryUntil > until.Value) until = retryUntil;
        }
        // 至少等 5 分钟、最多 24 小时，避免时钟偏差把自己锁死或反复撞限流
        var cap = now + TimeSpan.FromHours(24);
        if (!until.HasValue || until.Value < now + TimeSpan.FromMinutes(5)) until = now + TimeSpan.FromMinutes(5);
        if (until.Value > cap) until = cap;
        return until.Value;
    }

    private static string WaitText(TimeSpan wait)
    {
        if (wait <= TimeSpan.Zero) return "稍后";
        if (wait.TotalMinutes < 60) return $"{Math.Ceiling(wait.TotalMinutes):0} 分钟";
        return $"{wait.TotalHours:0.#} 小时";
    }

    /// <summary>拿到发布 JSON 后：有新版本就准备下载状态；已下载过的直接进入 Ready。</summary>
    private async Task<UpdateInfo?> ApplyReleaseAsync(string json, CancellationToken ct)
    {
        var info = ParseRelease(json, IsInstalled);

        if (info == null)
        {
            SetStage(UpdateStage.UpToDate, $"已是最新版本（{AppInfo.DisplayVersion}）。");
            return null;
        }

        Latest = info;
        SkippedVersion = _settings.Current.SkippedUpdateVersion ?? string.Empty;

        // 之前下载过同一个版本就直接算就绪，不用重新下
        var expected = ExpectedLocalPath(info);
        if (File.Exists(expected) && (info.Size <= 0 || new FileInfo(expected).Length == info.Size))
        {
            ReadyPath = expected;
            var ok = await VerifyDigestAsync(expected, info, ct).ConfigureAwait(false);
            if (ok)
            {
                Progress = 1;
                SetStage(UpdateStage.Ready, $"新版本 {info.Tag} 已下载好，点「立即更新」重启即可。");
                return info;
            }
            TryDelete(expected);
        }

        Progress = 0;
        ReadyPath = string.Empty;
        SetStage(UpdateStage.Available, $"发现新版本 {info.Tag}（当前 {AppInfo.DisplayVersion}）。");
        return info;
    }

    /// <summary>把 GitHub 发布说明的 Markdown 粗处理成适合 TextBlock 的纯文本：去标题井号、列表转圆点、去链接与强调符号。</summary>
    public static string FormatReleaseNotes(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes)) return string.Empty;
        var lines = notes.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var output = new List<string>();
        bool lastBlank = true;
        foreach (var raw in lines)
        {
            var t = raw.Trim();
            if (t.Length == 0)
            {
                if (output.Count > 0 && !lastBlank) { output.Add(string.Empty); lastBlank = true; }
                continue;
            }
            if (t.StartsWith("<!--") && t.EndsWith("-->")) continue;
            if (t.StartsWith("![") || t.StartsWith("<img", StringComparison.OrdinalIgnoreCase)) continue;
            if (t.StartsWith("```")) continue;

            int h = 0;
            while (h < t.Length && t[h] == '#') h++;
            if (h > 0 && h <= 6 && h < t.Length && t[h] == ' ') t = t.Substring(h + 1).Trim();
            if (t.Length >= 3 && (t.All(c => c == '-') || t.All(c => c == '*') || t.All(c => c == '_'))) continue;
            if (t.StartsWith("> ")) t = t.Substring(2);
            if (t.StartsWith("- ") || t.StartsWith("* ") || t.StartsWith("+ ")) t = "• " + t.Substring(2).Trim();

            t = MdLink.Replace(t, "$1");
            t = MdInline.Replace(t, string.Empty).Trim();
            if (t.Length == 0) continue;
            output.Add(t);
            lastBlank = false;
        }
        return string.Join("\n", output).Trim();
    }

    private static string Friendly(Exception ex)
    {
        if (ex is HttpRequestException) return "连不上 GitHub，请检查网络后再试。";
        if (ex is TaskCanceledException) return "请求超时，请稍后再试。";
        return ex.Message;
    }

    /// <summary>解析 /releases/latest 的 JSON：挑出适配当前安装方式的资产。</summary>
    internal static UpdateInfo? ParseRelease(string json, bool? installedOverride = null)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;

        var tag = root.TryGetProperty("tag_name", out var tagNode) ? tagNode.GetString() ?? string.Empty : string.Empty;
        if (!AppInfo.TryParseTag(tag, out var version)) return null;
        if (version <= AppInfo.Version) return null;

        var installed = installedOverride ?? GetInstalledFallback();
        string chosenName = string.Empty;
        JsonElement chosen = default;
        bool found = false;

        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
                bool isSetup = name.StartsWith("EasyNotebook-Setup-", StringComparison.OrdinalIgnoreCase)
                               && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                bool isZip = name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                             && name.IndexOf("win-x64", StringComparison.OrdinalIgnoreCase) >= 0;
                if (installed ? !isSetup : !isZip) continue;
                chosenName = name;
                chosen = asset;
                found = true;
                break;
            }
        }

        if (!found) return null;

        var url = chosen.TryGetProperty("browser_download_url", out var urlNode) ? urlNode.GetString() ?? string.Empty : string.Empty;
        if (url.Length == 0) return null;

        long size = 0;
        if (chosen.TryGetProperty("size", out var sizeNode) && sizeNode.ValueKind == JsonValueKind.Number)
        {
            sizeNode.TryGetInt64(out size);
        }

        var digest = chosen.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String
            ? d.GetString() ?? string.Empty
            : string.Empty;

        DateTime published = DateTime.MinValue;
        if (root.TryGetProperty("published_at", out var pub) && pub.ValueKind == JsonValueKind.String)
        {
            DateTime.TryParse(pub.GetString(), out published);
        }

        return new UpdateInfo
        {
            Version = version,
            Tag = tag.Length > 0 && tag.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? tag : "v" + version,
            Title = root.TryGetProperty("name", out var nameNode) ? nameNode.GetString() ?? string.Empty : tag,
            Notes = root.TryGetProperty("body", out var bodyNode) && bodyNode.ValueKind == JsonValueKind.String
                ? bodyNode.GetString() ?? string.Empty
                : string.Empty,
            PublishedAt = published,
            ReleaseUrl = root.TryGetProperty("html_url", out var html) ? html.GetString() ?? string.Empty : AppInfo.RepoUrl + "/releases",
            AssetName = chosenName,
            DownloadUrl = url,
            Size = size,
            Digest = digest
        };
    }

    private static bool GetInstalledFallback()
    {
        try
        {
            var appDir = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\EasyNotebook");
            var dir = key?.GetValue("InstallDir") as string;
            return !string.IsNullOrWhiteSpace(dir)
                   && string.Equals(Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar), appDir, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    // ------------------------------------------------------------------ 下载

    private string ExpectedLocalPath(UpdateInfo info)
        => Path.Combine(_updatesDir, info.AssetName);

    /// <summary>下载当前 Latest 对应的更新包，完成后 Stage = Ready。</summary>
    public async Task<string> DownloadAsync(CancellationToken ct = default)
    {
        var info = Latest ?? throw new InvalidOperationException("还没有检查到可下载的新版本。");
        if (Stage is UpdateStage.Downloading or UpdateStage.Installing) return ReadyPath;

        if (Stage == UpdateStage.Ready && File.Exists(ReadyPath)) return ReadyPath;

        Directory.CreateDirectory(_updatesDir);
        // 顺手清掉旧版本留下的安装包
        try
        {
            foreach (var old in Directory.EnumerateFiles(_updatesDir))
            {
                if (!string.Equals(Path.GetFileName(old), info.AssetName, StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(old);
                }
            }
        }
        catch { /* ignore */ }

        var target = ExpectedLocalPath(info);
        var part = target + ".part";
        Progress = 0;
        SetStage(UpdateStage.Downloading, DownloadMessage(info, 0, info.Size));

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, info.DownloadUrl);
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"下载地址返回 HTTP {(int)response.StatusCode}");
            }

            var total = response.Content.Headers.ContentLength ?? info.Size;
            long done = 0;
            var buffer = new byte[128 * 1024];
            var lastReport = DateTime.MinValue;

            using (var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, buffer.Length, useAsync: true))
            {
                int read;
                while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    done += read;
                    var now = DateTime.Now;
                    if ((now - lastReport).TotalMilliseconds >= 150 || (total > 0 && done >= total))
                    {
                        lastReport = now;
                        Progress = total > 0 ? Math.Clamp(done / (double)total, 0, 1) : 0;
                        Message = DownloadMessage(info, done, total);
                        Raise();
                    }
                }
            }

            if (info.Size > 0 && new FileInfo(part).Length != info.Size)
            {
                throw new InvalidOperationException("下载的文件大小与发布信息不一致，可能下载不完整。");
            }

            if (!await VerifyDigestAsync(part, info, ct).ConfigureAwait(false))
            {
                throw new InvalidOperationException("下载文件的校验值不匹配，已放弃安装。");
            }

            File.Move(part, target, true);
            ReadyPath = target;
            Progress = 1;
            SetStage(UpdateStage.Ready, $"新版本 {info.Tag} 已下载好，点「立即更新」重启即可。");
            return target;
        }
        catch (OperationCanceledException)
        {
            TryDelete(part);
            Progress = 0;
            SetStage(UpdateStage.Available, $"发现新版本 {info.Tag}（当前 {AppInfo.DisplayVersion}）。");
            throw;
        }
        catch (Exception ex)
        {
            TryDelete(part);
            Progress = 0;
            Log.Error("update download", ex);
            SetStage(UpdateStage.Failed, "下载失败：" + Friendly(ex));
            throw;
        }
    }

    private static string DownloadMessage(UpdateInfo info, long done, long total)
    {
        if (total <= 0) return $"正在下载 {info.Tag}…";
        return $"正在下载 {info.Tag}：{done / 1048576.0:0.0} MB / {total / 1048576.0:0.0} MB";
    }

    private static async Task<bool> VerifyDigestAsync(string path, UpdateInfo info, CancellationToken ct)
    {
        var raw = (info.Digest ?? string.Empty).Trim();
        if (raw.Length == 0) return true;
        var expected = raw.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? raw[7..] : raw;
        if (expected.Length != 64) return true;

        using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        var actual = Convert.ToHexString(hash);
        if (string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) return true;

        Log.Error("update digest", new InvalidOperationException($"mismatch: expected {expected}, got {actual}"));
        return false;
    }

    // ------------------------------------------------------------------ 应用

    /// <summary>「稍后」：记住这次不要提醒的版本，横幅隐藏，关于页仍可手动更新。</summary>
    public void SkipCurrent()
    {
        if (Latest == null) return;
        SkippedVersion = Latest.VersionText;
        try { _settings.UpdateQuiet(s => s.SkippedUpdateVersion = SkippedVersion); } catch { /* ignore */ }
        Raise();
    }

    /// <summary>把已下载的更新装上去并退出当前进程；返回 false 表示没有可用的更新包。</summary>
    public async Task<bool> ApplyAndExitAsync()
    {
        var info = Latest;
        if (info == null || Stage != UpdateStage.Ready || string.IsNullOrEmpty(ReadyPath) || !File.Exists(ReadyPath))
        {
            return false;
        }

        if (IsInstalled)
        {
            return ApplyInstalledUpdate(info, ReadyPath);
        }

        return await ApplyPortableUpdateAsync(info, ReadyPath).ConfigureAwait(false);
    }

    /// <summary>安装版：静默运行安装包，由它等待本进程退出、覆盖安装并重新拉起应用。</summary>
    private bool ApplyInstalledUpdate(UpdateInfo info, string installerPath)
    {
        try
        {
            SetStage(UpdateStage.Installing, $"正在启动安装程序升级到 {info.Tag}…");
            var args = $"/S --update --dir=\"{_appDir}\" --wait-pid={Environment.ProcessId}";
            var psi = new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = args,
                WorkingDirectory = Path.GetDirectoryName(installerPath) ?? Path.GetTempPath(),
                // 直接 CreateProcess，不经过 ShellExecute：参数传递更可控，也不会被外壳按未知程序处理
                UseShellExecute = false,
                CreateNoWindow = true
            };
            Log.Trace("update: start installer " + installerPath + " " + args);
            var proc = Process.Start(psi);
            Log.Trace("update: installer pid=" + (proc?.Id ?? 0));
            if (proc != null && proc.WaitForExit(1200))
            {
                Log.Error("update installer exited early", new InvalidOperationException("exit code=" + proc.ExitCode));
                SetStage(UpdateStage.Failed, "安装程序启动后立刻退出了（错误码 " + proc.ExitCode + "）。请到发布页下载安装包手动升级。");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("update apply installed", ex);
            SetStage(UpdateStage.Failed, "启动安装程序失败：" + ex.Message);
            return false;
        }
    }

    /// <summary>便携版：解压到临时目录，退出后由 cmd 脚本覆盖程序文件并重新启动。</summary>
    private async Task<bool> ApplyPortableUpdateAsync(UpdateInfo info, string zipPath)
    {
        try
        {
            // 程序目录必须可写，否则没法原地替换
            try
            {
                var probe = Path.Combine(_appDir, ".update-probe");
                File.WriteAllText(probe, "probe");
                File.Delete(probe);
            }
            catch
            {
                SetStage(UpdateStage.Failed, "当前程序目录不可写，无法自动覆盖。请到发布页下载安装包手工安装。");
                return false;
            }

            SetStage(UpdateStage.Installing, $"正在准备 {info.Tag} 的文件…");
            var extractDir = Path.Combine(_updatesDir, "stage-" + info.VersionText);
            TryDeleteDir(extractDir);
            Directory.CreateDirectory(extractDir);

            await Task.Run(() => ExtractZipSafely(zipPath, extractDir)).ConfigureAwait(false);

            if (!File.Exists(Path.Combine(extractDir, "EasyNotebook.exe")))
            {
                SetStage(UpdateStage.Failed, "更新包里没有找到 EasyNotebook.exe，已放弃更新。");
                return false;
            }

            var script = Path.Combine(Path.GetTempPath(), "EasyNotebook-update.cmd");
            var exePath = Path.Combine(_appDir, "EasyNotebook.exe");
            var lines = new[]
            {
                "@echo off",
                "chcp 65001 >nul",
                // 应用真正退出要几秒（关窗口、释放资源），多等一会儿再覆盖，避免文件占用反复重试
                "ping -n 5 127.0.0.1 >nul",
                $"robocopy \"{extractDir}\" \"{_appDir}\" /E /R:15 /W:1 /NFL /NDL /NJH /NJS /NP /XF \"EasyNotebook-update.cmd\" >nul",
                $"start \"\" \"{exePath}\"",
                $"rmdir /s /q \"{extractDir}\""
            };
            File.WriteAllLines(script, lines, new System.Text.UTF8Encoding(false));

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c \"" + script + "\"",
                WorkingDirectory = Path.GetTempPath(),
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
            SetStage(UpdateStage.Installing, $"将在退出后自动完成升级到 {info.Tag}…");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("update apply portable", ex);
            SetStage(UpdateStage.Failed, "准备便携版更新失败：" + ex.Message);
            return false;
        }
    }

    private static void ExtractZipSafely(string zipPath, string targetDir)
    {
        var root = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            var destination = Path.GetFullPath(Path.Combine(root, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? root);
            entry.ExtractToFile(destination, true);
        }
    }

    /// <summary>清理可能残留的旧版本临时文件（应用启动稳定后调用）。</summary>
    public void CleanupStaleFiles()
    {
        try
        {
            if (!Directory.Exists(_updatesDir)) return;
            var keep = Latest != null ? ExpectedLocalPath(Latest) : string.Empty;
            foreach (var entry in Directory.EnumerateFileSystemEntries(_updatesDir).ToList())
            {
                if (!string.IsNullOrEmpty(keep) && string.Equals(entry, keep, StringComparison.OrdinalIgnoreCase)) continue;
                if (Directory.Exists(entry))
                {
                    // stage-* 目录只在退出后脚本里用；这里只清理一天前的残留
                    if (Directory.GetLastWriteTime(entry) < DateTime.Now.AddDays(-1)) TryDeleteDir(entry);
                }
                else if (File.GetLastWriteTime(entry) < DateTime.Now.AddDays(-7))
                {
                    TryDelete(entry);
                }
            }
        }
        catch { /* ignore */ }
    }

    public string UpdatesFolder => _updatesDir;

    public string InstallerLogPath => _installerLog;

    // ------------------------------------------------------------------ helpers

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); } }
        catch { /* ignore */ }
    }

    private static void TryDeleteDir(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch { /* ignore */ }
    }
}
