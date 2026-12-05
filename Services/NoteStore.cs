using System;
using System.IO;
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

    public NoteStore(string rootFolder)
    {
        NotesFolder = Path.Combine(rootFolder, "notes");
        Directory.CreateDirectory(NotesFolder);
    }

    public string TodayPath => PathFor(DateTime.Today);

    private string PathFor(DateTime date) => Path.Combine(NotesFolder, date.ToString("yyyy-MM-dd") + ".md");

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
                return text;
            }
        }
        catch { /* ignore */ }
        return string.Empty;
    }

    public void SaveToday(string text, object? source = null)
    {
        try
        {
            var path = TodayPath;
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, text ?? string.Empty, new UTF8Encoding(false));
            File.Move(tmp, path, true);
            LastSavedTime = DateTime.Now;
            NoteChanged?.Invoke(this, new NoteChangedEventArgs(text ?? string.Empty, source));
        }
        catch { /* ignore */ }
    }

    public string TitleFor(DateTime date)
        => $"{date.Month}月{date.Day}日 · 今日";
}

public sealed class NoteChangedEventArgs : EventArgs
{
    public NoteChangedEventArgs(string text, object? source)
    {
        Text = text;
        Source = source;
    }

    public string Text { get; }
    public object? Source { get; }
}
