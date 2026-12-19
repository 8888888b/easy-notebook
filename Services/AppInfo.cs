using System;
using System.Reflection;

namespace EasyNotebook.Services;

/// <summary>应用身份与版本信息：版本号只从程序集读，界面、更新检查共用一处。</summary>
public static class AppInfo
{
    public const string RepoOwner = "8888888b";
    public const string RepoName = "easy-notebook";
    public const string RepoUrl = "https://github.com/" + RepoOwner + "/" + RepoName;

    public static Version Version { get; } = ResolveVersion();

    /// <summary>形如 2.0.5 的三段版本号。</summary>
    public static string VersionText => $"{Version.Major}.{Version.Minor}.{Math.Max(0, Version.Build)}";

    /// <summary>形如 v2.0.5，用于界面与日志。</summary>
    public static string DisplayVersion => "v" + VersionText;

    private static Version ResolveVersion()
    {
        try
        {
            var asm = typeof(AppInfo).Assembly;
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                // SDK 会自动追加 +提交哈希，比较版本时只取前面的数字段
                var plus = info.IndexOf('+');
                if (plus >= 0) info = info[..plus];
                if (Version.TryParse(info.Trim(), out var parsed)) return Normalize(parsed);
            }

            var name = asm.GetName().Version;
            if (name != null) return Normalize(name);
        }
        catch { /* ignore */ }

        return new Version(1, 0, 0);
    }

    private static Version Normalize(Version v)
        => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>把 GitHub 上的标签（v2.0.5 / 2.0.5 / 2.0.5-beta）解析成可比较的版本。</summary>
    public static bool TryParseTag(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        var text = (tag ?? string.Empty).Trim();
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase)) text = text[1..];
        var dash = text.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) text = text[..dash];
        if (!Version.TryParse(text, out var parsed)) return false;
        version = Normalize(parsed);
        return true;
    }
}
