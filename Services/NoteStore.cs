using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace EasyNotebook.Services;

/// <summary>
/// 每日一页的纯文本笔记：notes\yyyy-MM-dd.md。
/// 悬浮窗与速记小窗共享同一份内容，任一处保存都会通知另一处刷新。
/// </summary>
public sealed class NoteStore
{
    public string NotesFolder { get; }

    public event EventHandler<NoteChangedEventArgs>? NoteChanged;

    public DateTime LastSavedTime { get; private set; } = DateTime.MinValue;

    /// <summary>
    /// 统一换行：WinUI 的 TextBox.Text 用 "\r" 作换行，而外部编辑器习惯 "\r\n"。
    /// 落盘前转成 "\r\n"，读回时转成 "\r"，两边都不会把整篇挤成一行。
    /// </summary>
    public static string ToCrLf(string? text)
        => (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");

    public static string ToCr(string? text)
        => (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r");

    /// <summary>兼容 CR、LF、CRLF 三种换行的按行拆分。</summary>
    public static string[] SplitLines(string? text)
        => (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    public NoteStore(string rootFolder)
    {
        NotesFolder = Path.Combine(rootFolder, "notes");
        Directory.CreateDirectory(NotesFolder);
    }

    public string TodayPath => PathFor(DateTime.Today);

    public string PathFor(DateTime date) => Path.Combine(NotesFolder, date.ToString("yyyy-MM-dd") + ".md");

    public bool ExistsFor(DateTime date) => File.Exists(PathFor(date));

    public string LoadToday() => Load(DateTime.Today);

    public string Load(DateTime date)
    {
        try
        {
            var path = PathFor(date);
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path, Encoding.UTF8);
                try
                {
                    LastSavedTime = File.GetLastWriteTime(path);
                }
                catch { /* ignore */ }
                return ToCr(text);
            }
        }
        catch { /* ignore */ }
        return string.Empty;
    }

    public void SaveToday(string text, object? source = null) => SaveFor(DateTime.Today, text, source);

    /// <summary>
    /// 保存到指定日期。编辑器会记住自己正在编辑哪一天，跨过午夜后延迟保存仍写回前一天，
    /// 不会把昨天的内容写进今天的文件。
    /// </summary>
    public void SaveFor(DateTime date, string text, object? source = null)
    {
        try
        {
            var path = PathFor(date.Date);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, ToCrLf(text), new UTF8Encoding(false));
            File.Move(tmp, path, true);
            LastSavedTime = DateTime.Now;
            NoteChanged?.Invoke(this, new NoteChangedEventArgs(text ?? string.Empty, source, date.Date));
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// 外部（同步 / 导入）改写了某天的文件后广播一次，让正在显示这一天的窗口重新读盘。
    /// </summary>
    public void PublishExternal(DateTime date)
    {
        try
        {
            var d = date.Date;
            if (!File.Exists(PathFor(d))) return;
            var text = ToCr(File.ReadAllText(PathFor(d), Encoding.UTF8));
            NoteChanged?.Invoke(this, new NoteChangedEventArgs(text, this, d));
        }
        catch { /* ignore */ }
    }

    public string TitleFor(DateTime date)
        => $"{date.Month}月{date.Day}日 · 今日";

    /// <summary>历史笔记摘要，供「历史」页列出。</summary>
    public IReadOnlyList<NoteDigest> Enumerate(DateTime? from = null, DateTime? to = null)
    {
        var list = new List<NoteDigest>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(NotesFolder, "*.md"))
            {
                if (!DateTime.TryParseExact(
                        Path.GetFileNameWithoutExtension(file),
                        "yyyy-MM-dd",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var date))
                {
                    continue;
                }

                if (from.HasValue && date < from.Value.Date) continue;
                if (to.HasValue && date > to.Value.Date) continue;

                string text;
                try { text = File.ReadAllText(file, Encoding.UTF8); }
                catch { continue; }

                list.Add(new NoteDigest(date, text));
            }
        }
        catch (Exception ex)
        {
            Log.Error("notes enumerate", ex);
        }

        list.Sort((a, b) => b.Date.CompareTo(a.Date));
        return list;
    }
}

/// <summary>一天笔记的摘要信息。</summary>
public sealed class NoteDigest
{
    public NoteDigest(DateTime date, string text)
    {
        Date = date;
        Text = text;

        var firstLine = NoteStore.SplitLines(text)
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.Length > 0);
        Preview = string.IsNullOrEmpty(firstLine) ? "（空）" : firstLine;

        WordCount = text.Count(c => !char.IsWhiteSpace(c));
    }

    public DateTime Date { get; }
    public string Text { get; }
    public string Preview { get; }
    public int WordCount { get; }

    public string DateText => $"{Date.Year} 年 {Date.Month} 月 {Date.Day} 日";
    public string DayText => Date.DayOfWeek switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日"
    };
    public string CountText => WordCount == 0 ? string.Empty : $"{WordCount} 字";
}

public sealed class NoteChangedEventArgs : EventArgs
{
    public NoteChangedEventArgs(string text, object? source, DateTime date)
    {
        Text = text;
        Source = source;
        Date = date.Date;
    }

    public string Text { get; }
    public object? Source { get; }
    /// <summary>写入的是哪一天的文件；跨窗口编辑往日便签时靠它区分，别把别的日期内容塞进今天。</summary>
    public DateTime Date { get; }
}
