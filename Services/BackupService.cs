using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace EasyNotebook.Services;

/// <summary>
/// 把笔记导出成 Markdown。默认写到 %APPDATA%\EasyNotebook\export，
/// 不碰原始数据，导出失败也不会影响便签本身。
/// </summary>
public sealed class ExportService
{
    public string Folder { get; }

    public ExportService(string rootFolder)
    {
        Folder = Path.Combine(rootFolder, "export");
        Directory.CreateDirectory(Folder);
    }

    /// <summary>导出今天的笔记，返回文件路径。</summary>
    public string ExportToday(string text)
    {
        var date = DateTime.Today;
        var path = Path.Combine(Folder, $"方寸便签-{date:yyyy-MM-dd}.md");
        var sb = new StringBuilder();
        sb.AppendLine($"# {date:yyyy 年 M 月 d 日} {WeekText(date)}");
        sb.AppendLine();
        sb.AppendLine(string.IsNullOrWhiteSpace(text) ? "_（这一天没有写东西）_" : NoteStore.ToCrLf(text).Trim());
        sb.AppendLine();
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        return path;
    }

    /// <summary>把所有历史笔记合并成一个 Markdown，返回文件路径。</summary>
    public string ExportAll(IReadOnlyList<NoteDigest> history)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm");
        var path = Path.Combine(Folder, $"方寸便签-全部-{stamp}.md");

        var sb = new StringBuilder();
        sb.AppendLine("# 方寸便签 · 全部笔记");
        sb.AppendLine();
        sb.AppendLine($"> 导出于 {DateTime.Now:yyyy-MM-dd HH:mm}，共 {history.Count} 天，{history.Sum(h => h.WordCount):N0} 字。");
        sb.AppendLine();

        foreach (var digest in history.OrderBy(h => h.Date))
        {
            sb.AppendLine($"## {digest.Date:yyyy-MM-dd} {digest.DayText} · {digest.CountText}".TrimEnd(' ', '·'));
            sb.AppendLine();
            sb.AppendLine(string.IsNullOrWhiteSpace(digest.Text) ? "_（空）_" : NoteStore.ToCrLf(digest.Text).Trim());
            sb.AppendLine();
        }

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        return path;
    }

    private static string WeekText(DateTime date) => date.DayOfWeek switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日"
    };
}

/// <summary>一份备份文件。</summary>
public sealed class BackupEntry
{
    public string Path { get; init; } = string.Empty;
    public DateTime Time { get; init; }
    public long Size { get; init; }

    public string Name => System.IO.Path.GetFileName(Path);
    public string TimeText => Time.ToString("MM-dd HH:mm");
    public string SizeText => Size >= 1024 * 1024
        ? $"{Size / 1048576.0:0.0} MB"
        : $"{Math.Max(1, Size / 1024)} KB";
    public string Line => $"{TimeText} · {SizeText} · {Name}";
}

/// <summary>
/// 备份与恢复：把 notes / todos / settings 等打成 zip 放在 backup 目录，
/// 默认保留最近 10 份。恢复前由调用方确认，恢复后建议重启。
/// </summary>
public sealed class BackupService
{
    private const int KeepCount = 10;
    private const int KeepAutoCount = 7;

    private static readonly string[] Included =
    {
        "notes", "todos", "settings.json", "habits.json", "focus.json", "templates.json",
        "ai-brief.json", "ai-chat.json", "weather-cache.json"
    };

    public string Folder { get; }

    public BackupService(string rootFolder)
    {
        Folder = Path.Combine(rootFolder, "backup");
        Directory.CreateDirectory(Folder);
    }

    public IReadOnlyList<BackupEntry> List()
    {
        try
        {
            return Directory.EnumerateFiles(Folder, "*.zip")
                .Select(p =>
                {
                    var info = new FileInfo(p);
                    return new BackupEntry { Path = p, Time = info.LastWriteTime, Size = info.Length };
                })
                .OrderByDescending(e => e.Time)
                .ToList();
        }
        catch (Exception ex)
        {
            Log.Error("backup list", ex);
            return Array.Empty<BackupEntry>();
        }
    }

    /// <summary>手动立即备份一份，保留最近 10 份手动备份。</summary>
    public string Create(string rootFolder) => CreateCore(rootFolder, "easy-notebook-", KeepCount);

    /// <summary>每日自动备份一份（auto- 前缀），单独保留最近 7 份，不挤掉手动备份。</summary>
    public string CreateAuto(string rootFolder) => CreateCore(rootFolder, "auto-", KeepAutoCount);

    private string CreateCore(string rootFolder, string prefix, int keep)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var target = Path.Combine(Folder, $"{prefix}{stamp}.zip");

        using (var zip = ZipFile.Open(target, ZipArchiveMode.Create))
        {
            foreach (var name in Included)
            {
                var full = Path.Combine(rootFolder, name);
                if (Directory.Exists(full))
                {
                    foreach (var file in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories))
                    {
                        var entryName = Path.Combine(name, Path.GetRelativePath(full, file)).Replace('\\', '/');
                        zip.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
                    }
                }
                else if (File.Exists(full))
                {
                    zip.CreateEntryFromFile(full, name, CompressionLevel.Optimal);
                }
            }
        }

        Prune(prefix, keep);
        return target;
    }

    /// <summary>
    /// 把一份备份解回数据目录，覆盖同名文件。
    /// 只接受 Included 里列出的目录/文件，并校验解压路径仍在数据目录内（防 zip 路径穿越）。
    /// </summary>
    public void Restore(string backupPath)
    {
        var root = Path.GetFullPath(Path.GetDirectoryName(Folder) ?? Folder);
        var rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(backupPath);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;

            var name = entry.FullName.Replace('\\', '/');
            if (name.StartsWith("backup/", StringComparison.OrdinalIgnoreCase)) continue;

            var first = name.Split('/')[0];
            if (!Included.Contains(first, StringComparer.OrdinalIgnoreCase)) continue;

            var destination = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(destination, root, StringComparison.OrdinalIgnoreCase)) continue;

            Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? root);
            entry.ExtractToFile(destination, true);
        }
    }

    private void Prune(string prefix, int keep)
    {
        try
        {
            var files = Directory.EnumerateFiles(Folder, prefix + "*.zip")
                .Select(p => new FileInfo(p))
                .OrderByDescending(f => f.LastWriteTime)
                .Skip(keep);

            foreach (var file in files)
            {
                file.Delete();
            }
        }
        catch (Exception ex)
        {
            Log.Error("backup prune", ex);
        }
    }

    public void OpenFolder()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Error("backup open folder", ex);
        }
    }
}
