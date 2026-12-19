using System;
using System.Collections.Generic;
using System.IO;

namespace EasyNotebook.Services;

/// <summary>
/// 轻量日志：仅用于排查启动/运行异常。文件有上限（超过 256KB 折半保留），
/// 同一阶段 15 秒内的重复失败只记一次，免得断网时日志被刷到几 MB。
/// </summary>
internal static class Log
{
    private const long MaxBytes = 256 * 1024;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, DateTime> Recent = new();

    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EasyNotebook");

    public static string FilePath => Path.Combine(Folder, "debug.log");

    public static void Trace(string message)
    {
        try
        {
            lock (Gate)
            {
                Append($"[{DateTime.Now:HH:mm:ss.fff}] {message}\r\n");
            }
        }
        catch { /* ignore */ }
    }

    public static void Error(string stage, Exception? ex)
    {
        try
        {
            lock (Gate)
            {
                var now = DateTime.Now;
                if (Recent.TryGetValue(stage, out var last) && (now - last).TotalSeconds < 15)
                {
                    return;
                }

                Recent[stage] = now;
                if (Recent.Count > 64) Recent.Clear();

                var text = ex?.ToString() ?? "(null)";
                if (text.Length > 1800) text = text[..1800] + "…";
                Append($"[{now:HH:mm:ss.fff}] FAIL {stage}: {text}\r\n");
            }
        }
        catch { /* ignore */ }
    }

    private static void Append(string line)
    {
        Directory.CreateDirectory(Folder);
        var info = new FileInfo(FilePath);
        if (info.Exists && info.Length > MaxBytes)
        {
            // 折半保留：只留后半段，避免日志无限增长
            var text = File.ReadAllText(FilePath);
            var keep = text.Length / 2;
            var cut = text.IndexOf('\n', keep);
            File.WriteAllText(FilePath, cut >= 0 ? text[(cut + 1)..] : text);
        }

        File.AppendAllText(FilePath, line);
    }
}
