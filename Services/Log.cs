using System;
using System.IO;

namespace EasyNotebook.Services;

/// <summary>轻量日志：仅用于排查启动/运行异常。</summary>
internal static class Log
{
    private static readonly object Gate = new();

    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EasyNotebook");

    public static string FilePath => Path.Combine(Folder, "debug.log");

    public static void Trace(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(FilePath, $"[{DateTime.Now:HH:mm:ss.fff}] {message}\r\n");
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
                Directory.CreateDirectory(Folder);
                File.AppendAllText(FilePath, $"[{DateTime.Now:HH:mm:ss.fff}] FAIL {stage}: {ex}\r\n");
            }
        }
        catch { /* ignore */ }
    }
}
