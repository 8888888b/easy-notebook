using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace EasyNotebook.Services;

/// <summary>一条用户自定义的便签模板。</summary>
public sealed class NoteTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}

/// <summary>
/// 自定义便签模板：保存在 templates.json，最多 12 个。
/// 在便签页的「模板」菜单里可以直接插入，也能在工具页保存 / 删除。
/// </summary>
public sealed class TemplateStore
{
    public const int MaxCount = 12;

    private readonly string _path;
    private readonly object _gate = new();
    private List<NoteTemplate> _items = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    public event EventHandler? Changed;

    public string FilePath => _path;

    public TemplateStore(string rootFolder)
    {
        _path = Path.Combine(rootFolder, "templates.json");
        Load();
    }

    public IReadOnlyList<NoteTemplate> All => _items.ToList();

    private void Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                _items = JsonSerializer.Deserialize<List<NoteTemplate>>(File.ReadAllText(_path), JsonOptions)
                         ?? new List<NoteTemplate>();
            }
        }
        catch (Exception ex)
        {
            Log.Error("templates load", ex);
            _items = new List<NoteTemplate>();
        }
    }

    private void Save()
    {
        try
        {
            lock (_gate)
            {
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_items, JsonOptions));
                File.Move(tmp, _path, true);
            }
        }
        catch (Exception ex)
        {
            Log.Error("templates save", ex);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>保存一个模板；名称为空、内容为空或已满 12 个时返回 null。</summary>
    public NoteTemplate? Add(string name, string text)
    {
        var cleanName = (name ?? string.Empty).Trim();
        var cleanText = (text ?? string.Empty).Replace("\r\n", "\r").Replace('\n', '\r').Trim();
        if (cleanName.Length == 0 || cleanText.Length == 0) return null;
        if (_items.Count >= MaxCount) return null;
        if (cleanName.Length > 16) cleanName = cleanName[..16];

        var template = new NoteTemplate { Name = cleanName, Text = cleanText };
        _items.Add(template);
        Save();
        return template;
    }

    public void Remove(string id)
    {
        if (_items.RemoveAll(t => t.Id == id) > 0) Save();
    }

    public void Reload()
    {
        Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
