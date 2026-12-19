using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EasyNotebook.Services;

/// <summary>一条待办。</summary>
public sealed class TodoItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Text { get; set; } = string.Empty;
    public bool Done { get; set; }
    /// <summary>0 普通 / 1 重要（!） / 2 紧急（!!）。</summary>
    public int Priority { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    /// <summary>列表左上角的高优先标记，空串表示普通。</summary>
    public string PriorityMark => Priority switch
    {
        >= 2 => "!!",
        1 => "!",
        _ => string.Empty
    };

    public bool HasPriority => Priority > 0;

    public string PriorityText => Priority switch
    {
        >= 2 => "紧急",
        1 => "重要",
        _ => "普通"
    };
}

/// <summary>
/// 按天存放的待办清单：todos\yyyy-MM-dd.json。
/// 与笔记一样一天一页，早上的清单不会滚到第二天。
/// </summary>
public sealed class TodoStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private readonly string _folder;
    private readonly object _gate = new();
    private List<TodoItem> _today = new();
    private DateTime _day = DateTime.Today;

    public event EventHandler? Changed;

    public TodoStore(string rootFolder)
    {
        _folder = Path.Combine(rootFolder, "todos");
        Directory.CreateDirectory(_folder);
        _today = Load(_day);
    }

    public string Folder => _folder;

    /// <summary>跨天自动切到新的一天：程序常驻托盘时不能一直抱着昨天的清单。</summary>
    private void EnsureDayLocked()
    {
        var today = DateTime.Today;
        if (today == _day) return;
        _day = today;
        _today = Load(_day);
    }

    public IReadOnlyList<TodoItem> Today
    {
        get { lock (_gate) { EnsureDayLocked(); return _today.ToList(); } }
    }

    public int Total
    {
        get { lock (_gate) { EnsureDayLocked(); return _today.Count; } }
    }

    public int Remaining
    {
        get { lock (_gate) { EnsureDayLocked(); return _today.Count(t => !t.Done); } }
    }

    public int DoneCount
    {
        get { lock (_gate) { EnsureDayLocked(); return _today.Count(t => t.Done); } }
    }

    private string PathFor(DateTime date)
        => Path.Combine(_folder, date.ToString("yyyy-MM-dd") + ".json");

    public List<TodoItem> Load(DateTime date)
    {
        try
        {
            var path = PathFor(date);
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var items = JsonSerializer.Deserialize<List<TodoItem>>(json, JsonOptions);
                if (items != null)
                {
                    return items.Where(i => !string.IsNullOrWhiteSpace(i.Text)).ToList();
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("todos load", ex);
        }
        return new List<TodoItem>();
    }

    private void Persist()
    {
        try
        {
            var path = PathFor(_day);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_today, JsonOptions));
            File.Move(tmp, path, true);
        }
        catch (Exception ex)
        {
            Log.Error("todos save", ex);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public TodoItem? Add(string text)
    {
        var value = (text ?? string.Empty).Trim();
        if (value.Length == 0) return null;

        // 开头写 ! 或 !! 表示重要 / 紧急，标记本身不进正文
        var priority = 0;
        while (priority < 2 && value.StartsWith("!", StringComparison.Ordinal))
        {
            priority++;
            value = value[1..].TrimStart();
        }
        if (value.Length == 0) return null;

        var item = new TodoItem { Text = value, Priority = priority };
        lock (_gate)
        {
            EnsureDayLocked();
            _today.Add(item);
            Persist();
        }
        return item;
    }

    /// <summary>把一条待办在 普通 / 重要 / 紧急 之间切换。</summary>
    public void CyclePriority(string id)
    {
        lock (_gate)
        {
            EnsureDayLocked();
            var item = _today.FirstOrDefault(t => t.Id == id);
            if (item == null) return;
            item.Priority = (item.Priority + 1) % 3;
            Persist();
        }
    }

    /// <summary>未完成优先、紧急优先，其次按添加顺序。</summary>
    public IReadOnlyList<TodoItem> Sorted
    {
        get
        {
            lock (_gate)
            {
                EnsureDayLocked();
                return _today
                    .OrderBy(t => t.Done)
                    .ThenByDescending(t => t.Priority)
                    .ThenBy(t => t.CreatedAt)
                    .ToList();
            }
        }
    }

    public int UrgentCount
    {
        get { lock (_gate) { EnsureDayLocked(); return _today.Count(t => !t.Done && t.Priority >= 1); } }
    }

    public void Toggle(string id)
    {
        lock (_gate)
        {
            EnsureDayLocked();
            var item = _today.FirstOrDefault(t => t.Id == id);
            if (item == null) return;
            item.Done = !item.Done;
            Persist();
        }
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            EnsureDayLocked();
            var item = _today.FirstOrDefault(t => t.Id == id);
            if (item == null) return;
            _today.Remove(item);
            Persist();
        }
    }

    public void ClearDone()
    {
        lock (_gate)
        {
            EnsureDayLocked();
            if (_today.RemoveAll(t => t.Done) == 0) return;
            Persist();
        }
    }

    /// <summary>跨天或外部改动后重新读取当天清单。</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _day = DateTime.Today;
            _today = Load(_day);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
