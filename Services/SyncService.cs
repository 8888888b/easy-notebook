using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EasyNotebook.Services;

public sealed class SyncResult
{
    public bool Ok { get; set; }
    public string Message { get; set; } = string.Empty;
    public int Pushed { get; set; }
    public int Pulled { get; set; }
    public int Conflicts { get; set; }
    public int Unchanged { get; set; }
    public DateTime At { get; set; } = DateTime.Now;
    public int Changed => Pushed + Pulled;
}

public sealed class ImportResult
{
    public int Imported { get; set; }
    public int Merged { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// 「同步文件夹」同步：把便签、待办、习惯镜像到用户选定的目录（可以是 OneDrive / 坚果云 / iCloud 等同步盘的本地目录）。
/// 两边各自记录上次同步后的哈希做三方合并：只有一边改了就同步过去，两边都改了保留本地并把远处版本存进 conflicts。
/// 不联网、不需要账号，只需要一个会被网盘自动同步的普通文件夹。
/// </summary>
public sealed class SyncService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    private sealed class SyncState
    {
        public string Folder { get; set; } = string.Empty;
        public Dictionary<string, string> Files { get; set; } = new();
    }

    private readonly string _root;
    private readonly NoteStore _notes;
    private readonly TodoStore _todos;
    private readonly HabitStore _habits;
    private readonly SettingsService _settings;
    private readonly string _statePath;
    private readonly string _conflictDir;
    private readonly Action<Action>? _dispatch;
    private SyncState _state = new();
    private readonly object _gate = new();
    private bool _running;
    private CancellationTokenSource? _debounce;

    public event EventHandler<SyncResult>? Synced;

    public const string SyncFolderName = "EasyNotebookSync";

    public SyncService(string rootFolder, NoteStore notes, TodoStore todos, HabitStore habits,
        SettingsService settings, Action<Action>? dispatch = null)
    {
        _root = rootFolder;
        _notes = notes;
        _todos = todos;
        _habits = habits;
        _settings = settings;
        _dispatch = dispatch;
        _statePath = Path.Combine(rootFolder, "sync-state.json");
        _conflictDir = Path.Combine(rootFolder, "conflicts");
        LoadState();
    }

    private void RunOnUi(Action action)
    {
        if (_dispatch == null) action();
        else _dispatch(action);
    }

    private void LoadState()
    {
        try
        {
            if (File.Exists(_statePath))
            {
                var state = JsonSerializer.Deserialize<SyncState>(File.ReadAllText(_statePath), JsonOptions);
                if (state != null)
                {
                    state.Files ??= new Dictionary<string, string>();
                    _state = state;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("sync state load", ex);
        }
    }

    private void SaveState()
    {
        try
        {
            var tmp = _statePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_state, JsonOptions));
            File.Move(tmp, _statePath, true);
        }
        catch (Exception ex)
        {
            Log.Error("sync state save", ex);
        }
    }

    public bool IsRunning
    {
        get { lock (_gate) return _running; }
    }

    private string? Folder => _settings.Current.SyncFolder;

    public string SyncRoot
    {
        get
        {
            var folder = Folder;
            return string.IsNullOrWhiteSpace(folder) ? string.Empty : Path.Combine(folder, SyncFolderName);
        }
    }

    private static bool IsNoteFileName(string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        return name.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
               && DateTime.TryParseExact(stem, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    private static bool IsTodoFileName(string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        return name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
               && DateTime.TryParseExact(stem, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    private Dictionary<string, string> LocalFiles()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var f in Directory.EnumerateFiles(_notes.NotesFolder, "*.md"))
            {
                if (IsNoteFileName(Path.GetFileName(f))) map["notes/" + Path.GetFileName(f)] = f;
            }
            foreach (var f in Directory.EnumerateFiles(_todos.Folder, "*.json"))
            {
                if (IsTodoFileName(Path.GetFileName(f))) map["todos/" + Path.GetFileName(f)] = f;
            }
            if (File.Exists(_habits.FilePath)) map["habits.json"] = _habits.FilePath;
        }
        catch (Exception ex)
        {
            Log.Error("sync list local", ex);
        }
        return map;
    }

    private static Dictionary<string, string> RemoteFiles(string syncRoot)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var notesDir = Path.Combine(syncRoot, "notes");
        var todosDir = Path.Combine(syncRoot, "todos");
        try
        {
            if (Directory.Exists(notesDir))
            {
                foreach (var f in Directory.EnumerateFiles(notesDir, "*.md"))
                {
                    if (IsNoteFileName(Path.GetFileName(f))) map["notes/" + Path.GetFileName(f)] = f;
                }
            }
            if (Directory.Exists(todosDir))
            {
                foreach (var f in Directory.EnumerateFiles(todosDir, "*.json"))
                {
                    if (IsTodoFileName(Path.GetFileName(f))) map["todos/" + Path.GetFileName(f)] = f;
                }
            }
            var habits = Path.Combine(syncRoot, "habits.json");
            if (File.Exists(habits)) map["habits.json"] = habits;
        }
        catch (Exception ex)
        {
            Log.Error("sync list remote", ex);
        }
        return map;
    }

    private static string HashFile(string path)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(sha.ComputeHash(fs));
    }

    private static void CopyAtomic(string src, string dst)
    {
        var dir = Path.GetDirectoryName(dst);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = dst + ".tmp";
        File.Copy(src, tmp, true);
        try { File.SetLastWriteTimeUtc(tmp, File.GetLastWriteTimeUtc(src)); } catch { }
        File.Move(tmp, dst, true);
    }

    public void ScheduleAutoSync()
    {
        if (!_settings.Current.SyncEnabled || string.IsNullOrWhiteSpace(Folder)) return;
        lock (_gate)
        {
            if (_running) return;
            _debounce?.Cancel();
            _debounce = new CancellationTokenSource();
            var token = _debounce.Token;
            _ = Task.Run(async () =>
            {
                try { await Task.Delay(1800, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
                if (!token.IsCancellationRequested) SyncNow(false);
            });
        }
    }

    /// <summary>立即同步一次；manual=false 时安静执行（自动同步）。</summary>
    public SyncResult SyncNow(bool manual = true)
    {
        bool entered = false;
        lock (_gate)
        {
            if (!_running)
            {
                _running = true;
                entered = true;
            }
        }
        if (!entered) return new SyncResult { Ok = false, Message = "正在同步中，请稍候…" };

        SyncResult result;
        try
        {
            result = DoSync();
        }
        catch (Exception ex)
        {
            Log.Error("sync", ex);
            result = new SyncResult { Ok = false, Message = "同步失败：" + ex.Message };
        }
        finally
        {
            lock (_gate) _running = false;
        }

        try { Synced?.Invoke(this, result); } catch (Exception ex) { Log.Error("sync event", ex); }
        _ = manual;
        return result;
    }

    private SyncResult DoSync()
    {
        var folder = Folder;
        if (string.IsNullOrWhiteSpace(folder)) return new SyncResult { Ok = false, Message = "还没有选择同步文件夹。" };
        if (!Directory.Exists(folder)) return new SyncResult { Ok = false, Message = "同步文件夹不存在，可能被移动或删除了：" + folder };

        var syncRoot = Path.Combine(folder, SyncFolderName);
        Directory.CreateDirectory(Path.Combine(syncRoot, "notes"));
        Directory.CreateDirectory(Path.Combine(syncRoot, "todos"));

        // 换了同步文件夹：之前的基线作废，按文件时间重新对齐
        if (!string.Equals(_state.Folder, folder, StringComparison.OrdinalIgnoreCase))
        {
            _state = new SyncState { Folder = folder };
        }

        var local = LocalFiles();
        var remote = RemoteFiles(syncRoot);
        var result = new SyncResult { Ok = true };
        var pulledNotes = new List<DateTime>();
        bool pulledTodos = false, pulledHabits = false;
        var keys = new HashSet<string>(local.Keys, StringComparer.OrdinalIgnoreCase);
        keys.UnionWith(remote.Keys);
        var nextBaseline = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rel in keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            bool hasLocal = local.TryGetValue(rel, out var localPath);
            bool hasRemote = remote.TryGetValue(rel, out var remotePath);
            string? lh = hasLocal ? HashFile(localPath!) : null;
            string? rh = hasRemote ? HashFile(remotePath!) : null;
            _state.Files.TryGetValue(rel, out var baseline);

            if (hasLocal && hasRemote)
            {
                if (string.Equals(lh, rh, StringComparison.OrdinalIgnoreCase))
                {
                    nextBaseline[rel] = lh!;
                    result.Unchanged++;
                    continue;
                }

                if (!string.IsNullOrEmpty(baseline) && string.Equals(baseline, lh, StringComparison.OrdinalIgnoreCase))
                {
                    // 本地没动过，远处更新了
                    CopyAtomic(remotePath!, localPath!);
                    nextBaseline[rel] = rh!;
                    result.Pulled++;
                    MarkPulled(rel, pulledNotes, ref pulledTodos, ref pulledHabits);
                    continue;
                }

                if (!string.IsNullOrEmpty(baseline) && string.Equals(baseline, rh, StringComparison.OrdinalIgnoreCase))
                {
                    // 远处没动过，本地更新了
                    CopyAtomic(localPath!, remotePath!);
                    nextBaseline[rel] = lh!;
                    result.Pushed++;
                    continue;
                }

                if (string.IsNullOrEmpty(baseline))
                {
                    // 第一次连上这个文件夹：谁新听谁的，不算冲突
                    var lt = File.GetLastWriteTimeUtc(localPath!);
                    var rt = File.GetLastWriteTimeUtc(remotePath!);
                    if (lt >= rt)
                    {
                        CopyAtomic(localPath!, remotePath!);
                        nextBaseline[rel] = lh!;
                        result.Pushed++;
                    }
                    else
                    {
                        CopyAtomic(remotePath!, localPath!);
                        nextBaseline[rel] = rh!;
                        result.Pulled++;
                        MarkPulled(rel, pulledNotes, ref pulledTodos, ref pulledHabits);
                    }
                    continue;
                }

                // 两边都改过：保留本地为准，远处版本另存到 conflicts 后覆盖远处，两边都不丢
                try
                {
                    Directory.CreateDirectory(_conflictDir);
                    var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    var conflictPath = Path.Combine(_conflictDir, stamp + "_" + rel.Replace('/', '_'));
                    File.Copy(remotePath!, conflictPath, true);
                }
                catch (Exception ex) { Log.Error("sync conflict backup", ex); }
                CopyAtomic(localPath!, remotePath!);
                nextBaseline[rel] = lh!;
                result.Conflicts++;
            }
            else if (hasLocal)
            {
                CopyAtomic(localPath!, Path.Combine(syncRoot, rel));
                nextBaseline[rel] = lh!;
                result.Pushed++;
            }
            else if (hasRemote)
            {
                string target;
                if (rel == "habits.json") target = _habits.FilePath;
                else if (rel.StartsWith("notes/", StringComparison.OrdinalIgnoreCase))
                    target = Path.Combine(_notes.NotesFolder, Path.GetFileName(rel));
                else target = Path.Combine(_todos.Folder, Path.GetFileName(rel));
                CopyAtomic(remotePath!, target);
                nextBaseline[rel] = rh!;
                result.Pulled++;
                MarkPulled(rel, pulledNotes, ref pulledTodos, ref pulledHabits);
            }
        }

        _state.Folder = folder;
        _state.Files = new Dictionary<string, string>(nextBaseline, StringComparer.OrdinalIgnoreCase);
        SaveState();

        // 拉取过来的内容通知界面刷新（切回 UI 线程）
        if (pulledNotes.Count > 0 || pulledTodos || pulledHabits)
        {
            RunOnUi(() =>
            {
                foreach (var d in pulledNotes.Distinct()) _notes.PublishExternal(d);
                if (pulledTodos)
                {
                    try { _todos.Reload(); } catch (Exception ex) { Log.Error("sync todo reload", ex); }
                }
                if (pulledHabits)
                {
                    try { _habits.Reload(); } catch (Exception ex) { Log.Error("sync habit reload", ex); }
                }
            });
        }

        try
        {
            _settings.UpdateQuiet(s => s.SyncLastTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        }
        catch { }

        if (result.Changed == 0 && result.Conflicts == 0)
        {
            result.Message = "已是最新，没有需要同步的改动。";
        }
        else
        {
            var parts = new List<string>();
            if (result.Pushed > 0) parts.Add($"上传 {result.Pushed}");
            if (result.Pulled > 0) parts.Add($"拉取 {result.Pulled}");
            if (result.Conflicts > 0) parts.Add($"冲突 {result.Conflicts}");
            result.Message = "同步完成：" + string.Join(" · ", parts) +
                             (result.Conflicts > 0 ? "（远处版本已另存到 conflicts 文件夹）" : string.Empty);
        }
        Log.Trace("sync: " + result.Message);
        return result;
    }

    private void MarkPulled(string rel, List<DateTime> notes, ref bool todos, ref bool habits)
    {
        if (rel == "habits.json") { habits = true; return; }
        if (rel.StartsWith("todos/", StringComparison.OrdinalIgnoreCase)) { todos = true; return; }
        if (rel.StartsWith("notes/", StringComparison.OrdinalIgnoreCase))
        {
            var stem = Path.GetFileNameWithoutExtension(rel);
            if (DateTime.TryParseExact(stem, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                notes.Add(d);
        }
    }

    // ------------------------------------------------------------------ 导入 / 导出

    /// <summary>把一个装满 Markdown 的文件夹（任意命名）导进按天便签：能认出日期的归到对应日期，其余按修改日期归档。</summary>
    public ImportResult ImportMarkdownFolder(string folder)
    {
        var result = new ImportResult();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            result.Message = "文件夹不存在。";
            return result;
        }

        var files = new List<string>();
        try
        {
            files.AddRange(Directory.EnumerateFiles(folder, "*.md", SearchOption.AllDirectories)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            result.Message = "读取文件夹失败：" + ex.Message;
            return result;
        }

        foreach (var file in files)
        {
            try
            {
                var text = File.ReadAllText(file, Encoding.UTF8).Replace("\r\n", "\n").Replace('\r', '\n');
                var trimmed = text.Trim();
                if (trimmed.Length == 0) { result.Skipped++; continue; }

                if (!TryDateFromName(Path.GetFileNameWithoutExtension(file), out var date))
                {
                    date = File.GetLastWriteTime(file).Date;
                }
                if (date.Year < 2000 || date > DateTime.Today.AddDays(1)) { result.Skipped++; continue; }

                var existing = _notes.Load(date).Trim();
                if (existing.Length == 0)
                {
                    _notes.SaveFor(date, text, this);
                    result.Imported++;
                }
                else if (existing.Replace("\r", string.Empty).Contains(trimmed, StringComparison.Ordinal))
                {
                    result.Skipped++;
                }
                else
                {
                    _notes.SaveFor(date, existing.Replace("\r", string.Empty).TrimEnd() + "\n\n---\n\n" + text, this);
                    result.Merged++;
                }
            }
            catch (Exception ex)
            {
                Log.Error("import md " + file, ex);
                result.Failed++;
            }
        }

        result.Message = $"导入完成：新增 {result.Imported} 篇，合并进已有日期 {result.Merged} 篇，跳过 {result.Skipped} 个" +
                         (result.Failed > 0 ? $"，失败 {result.Failed} 个" : string.Empty) + "。";
        return result;
    }

    private static bool TryDateFromName(string stem, out DateTime date)
    {
        date = default;
        if (stem.Length < 10) return false;
        var head = stem[..10];
        return DateTime.TryParseExact(head, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    /// <summary>把全部个人数据（便签、待办、习惯、专注）复制到一个普通文件夹，方便迁移或归档。</summary>
    public int ExportAllToFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return 0;
        var dir = Path.Combine(folder, "方寸便签导出-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(Path.Combine(dir, "notes"));
        Directory.CreateDirectory(Path.Combine(dir, "todos"));
        int count = 0;
        foreach (var kv in LocalFiles())
        {
            var target = kv.Key == "habits.json"
                ? Path.Combine(dir, "habits.json")
                : Path.Combine(dir, kv.Key.Replace('/', Path.DirectorySeparatorChar));
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            File.Copy(kv.Value, target, true);
            count++;
        }
        var focusPath = Path.Combine(_root, "focus.json");
        if (File.Exists(focusPath))
        {
            File.Copy(focusPath, Path.Combine(dir, "focus.json"), true);
            count++;
        }
        File.WriteAllText(Path.Combine(dir, "说明.txt"),
            "方寸便签数据导出\r\n\r\nnotes\\       每日便签（Markdown，按 yyyy-MM-dd.md 命名）\r\n" +
            "todos\\       每日待办（JSON）\r\nhabits.json  习惯与打卡记录\r\nfocus.json   专注时长记录\r\n\r\n" +
            "恢复：把 notes 与 todos 复制回 %APPDATA%\\EasyNotebook\\ 即可；或用工具页「从备份恢复」。\r\n", new UTF8Encoding(false));
        return count;
    }

    public int ConflictCount
    {
        get
        {
            try { return Directory.Exists(_conflictDir) ? Directory.EnumerateFiles(_conflictDir).Count() : 0; }
            catch { return 0; }
        }
    }

    public string ConflictFolder => _conflictDir;
}
