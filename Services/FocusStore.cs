using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace EasyNotebook.Services;

/// <summary>一次完成的专注计时。</summary>
public sealed class FocusSession
{
    public DateTime EndedAt { get; set; } = DateTime.Now;
    public int Minutes { get; set; }
}

/// <summary>专注时长的历史记录：focus.json，用来给统计页出报表。</summary>
public sealed class FocusStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _path;
    private readonly object _gate = new();
    private List<FocusSession> _sessions = new();

    public event EventHandler? Changed;

    public FocusStore(string rootFolder)
    {
        _path = Path.Combine(rootFolder, "focus.json");
        lock (_gate) LoadLocked();
    }

    private void LoadLocked()
    {
        try
        {
            if (File.Exists(_path))
            {
                var list = JsonSerializer.Deserialize<List<FocusSession>>(File.ReadAllText(_path), JsonOptions);
                if (list != null) _sessions = list.Where(s => s != null && s.Minutes > 0).ToList();
            }
        }
        catch (Exception ex)
        {
            Log.Error("focus load", ex);
        }
    }

    private void SaveLocked()
    {
        try
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_sessions, JsonOptions));
            File.Move(tmp, _path, true);
        }
        catch (Exception ex)
        {
            Log.Error("focus save", ex);
        }
    }

    public IReadOnlyList<FocusSession> Sessions
    {
        get { lock (_gate) return _sessions.ToList(); }
    }

    public int TotalSessions { get { lock (_gate) return _sessions.Count; } }

    public int TotalMinutes { get { lock (_gate) return _sessions.Sum(s => s.Minutes); } }

    public void Record(int minutes, DateTime? endedAt = null)
    {
        minutes = Math.Clamp(minutes, 1, 600);
        lock (_gate)
        {
            _sessions.Add(new FocusSession { EndedAt = endedAt ?? DateTime.Now, Minutes = minutes });
            if (_sessions.Count > 5000) _sessions = _sessions.OrderByDescending(s => s.EndedAt).Take(4000).OrderBy(s => s.EndedAt).ToList();
            SaveLocked();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public int MinutesIn(DateTime from, DateTime to)
    {
        var a = from.Date;
        var b = to.Date.AddDays(1);
        lock (_gate) return _sessions.Where(s => s.EndedAt >= a && s.EndedAt < b).Sum(s => s.Minutes);
    }

    public int TodayMinutes => MinutesIn(DateTime.Today, DateTime.Today);

    public int WeekMinutes
    {
        get
        {
            var today = DateTime.Today;
            int offset = ((int)today.DayOfWeek + 6) % 7; // 周一为 0
            return MinutesIn(today.AddDays(-offset), today);
        }
    }

    public void Reload()
    {
        lock (_gate) LoadLocked();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
