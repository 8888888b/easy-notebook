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
    public DateTime CreatedAt { get; set; } = DateTime.Now;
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

    public event EventHandler? Changed;

    public TodoStore(string rootFolder)
    {
        _folder = Path.Combine(rootFolder, "todos");
        Directory.CreateDirectory(_folder);
        _today = Load(DateTime.Today);
    }

    public string Folder => _folder;

    public IReadOnlyList<TodoItem> Today => _today;

    public int Total
    {
        get { lock (_gate) return _today.Count; }
    }

    public int Remaining
    {
        get { lock (_gate) return _today.Count(t => !t.Done); }
    }

    public int DoneCount
    {
        get { lock (_gate) return _today.Count(t => t.Done); }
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
            var path = PathFor(DateTime.Today);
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

        var item = new TodoItem { Text = value };
        lock (_gate)
        {
            _today.Add(item);
            Persist();
        }
        return item;
    }

    public void Toggle(string id)
    {
        lock (_gate)
        {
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
            if (_today.RemoveAll(t => t.Done) == 0) return;
            Persist();
        }
    }

    /// <summary>跨天或外部改动后重新读取当天清单。</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _today = Load(DateTime.Today);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
