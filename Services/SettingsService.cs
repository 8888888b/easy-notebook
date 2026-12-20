using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EasyNotebook.Services;

/// <summary>用户可配置项，持久化到 %APPDATA%\EasyNotebook\settings.json。</summary>
public sealed class AppSettings
{
    public bool ShowWeather { get; set; } = true;
    public bool ShowHumidity { get; set; } = true;
    public bool ShowHoroscope { get; set; } = true;
    public bool ShowAlmanac { get; set; } = true;

    public string Zodiac { get; set; } = SettingsService.AutoZodiac;

    public bool AlwaysOnTop { get; set; } = true;
    public bool LaunchAtStartup { get; set; } = false;

    /// <summary>system / light / dark / liquid（毛玻璃）</summary>
    public string Theme { get; set; } = "system";

    /// <summary>AI 建议总开关；关闭后卡片与 AI 页都不再请求接口。</summary>
    public bool AiEnabled { get; set; } = true;

    /// <summary>builtin —— 内置免费线路（自动切换）；preset —— 免费额度服务商；custom —— 自填 OpenAI 兼容接口。</summary>
    public string AiProvider { get; set; } = "builtin";

    /// <summary>免费额度服务商 id，例如 groq / gemini / openrouter。</summary>
    public string AiPreset { get; set; } = "groq";

    /// <summary>免费额度服务商的 key（与自定义接口分开存，切来切去不用重填）。</summary>
    public string AiPresetKey { get; set; } = string.Empty;

    /// <summary>自定义接口地址，例如 https://api.deepseek.com/v1 。</summary>
    public string AiBaseUrl { get; set; } = string.Empty;

    /// <summary>自定义接口密钥（明文存放在本机 settings.json）。</summary>
    public string AiApiKey { get; set; } = string.Empty;

    /// <summary>自定义模型名，例如 deepseek-chat；留空则按接口默认。</summary>
    public string AiModel { get; set; } = string.Empty;

    /// <summary>免费额度服务商的模型名，与自定义接口的模型分开存，切来切去不互相覆盖。</summary>
    public string AiPresetModel { get; set; } = string.Empty;

    /// <summary>启动后每天自动检查一次新版本。</summary>
    public bool AutoCheckUpdate { get; set; } = true;

    /// <summary>最近一次检查更新的时间（yyyy-MM-dd HH:mm），空表示从未检查。</summary>
    public string LastUpdateCheck { get; set; } = string.Empty;

    /// <summary>用户点了「稍后」的版本号，本次运行内不再反复提示。</summary>
    public string SkippedUpdateVersion { get; set; } = string.Empty;

    /// <summary>毛玻璃强度：0.55 最透，1.0 完全不透明。</summary>
    public double GlassOpacity { get; set; } = 0.74;

    /// <summary>同步文件夹（OneDrive / 坚果云等同步盘的本地目录）；空表示未启用。</summary>
    public string SyncFolder { get; set; } = string.Empty;

    /// <summary>数据变动后自动同步到上面的文件夹。</summary>
    public bool SyncEnabled { get; set; } = false;

    /// <summary>最近一次同步成功的时间（yyyy-MM-dd HH:mm）。</summary>
    public string SyncLastTime { get; set; } = string.Empty;

    /// <summary>新手引导是否已经提示过日历 / 习惯 / 统计等新页面。</summary>
    public bool WhatsNewSeen { get; set; } = false;

    /// <summary>每日目标，0 表示不设目标。</summary>
    public int DailyWordGoal { get; set; } = 300;

    /// <summary>专注计时的分钟数（25 / 45 / 60）。</summary>
    public int FocusMinutes { get; set; } = 25;

    /// <summary>专注结束、备份完成等操作是否响一声。</summary>
    public bool SoundEnabled { get; set; } = true;

    public bool ShowOnStart { get; set; } = true;

    /// <summary>桌面常驻圆角卡片。</summary>
    public bool ShowDesktopWidget { get; set; } = true;

    /// <summary>任务栏上的小条。</summary>
    public bool ShowTaskbarBand { get; set; } = true;

    /// <summary>left / right —— 小条贴任务栏哪一端。</summary>
    public string TaskbarBandSide { get; set; } = "left";

    /// <summary>天气城市（中文名，空表示按 IP 自动定位）。</summary>
    public string WeatherCity { get; set; } = string.Empty;
    public double WeatherLat { get; set; } = double.NaN;
    public double WeatherLon { get; set; } = double.NaN;
    public bool WeatherAutoLocate { get; set; } = true;

    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;

    /// <summary>主窗口位置与大小（物理像素；NaN 表示首次打开、自动居中）。关闭主窗口时记住，下次原样打开。</summary>
    public double MainX { get; set; } = double.NaN;
    public double MainY { get; set; } = double.NaN;
    public double MainW { get; set; } = double.NaN;
    public double MainH { get; set; } = double.NaN;
    public bool MainMaximized { get; set; } = false;

    public bool Collapsed { get; set; } = false;

    /// <summary>首次运行引导是否已经走完。安装程序生成的初始设置里会写成 false，应用首次打开后置 true。</summary>
    public bool FirstRunDone { get; set; } = false;

    /// <summary>最近一次尝试检查更新的时间（yyyy-MM-dd HH:mm:ss，失败也记），用来做退避与防抖。</summary>
    public string LastUpdateAttempt { get; set; } = string.Empty;

    /// <summary>连续检查更新失败的次数（成功后清零）：2h → 4h → 8h → 16h → 24h 退避。</summary>
    public int UpdateFailCount { get; set; } = 0;

    /// <summary>GitHub 接口限流或失败退避的截止时间（yyyy-MM-dd HH:mm:ss），早于它不再自动检查。</summary>
    public string UpdateBlockedUntil { get; set; } = string.Empty;

    /// <summary>每天第一次打开时自动备份便签、待办、习惯、专注与设置。</summary>
    public bool AutoBackup { get; set; } = true;

    /// <summary>最近一次自动备份的日期（yyyy-MM-dd）。</summary>
    public string LastAutoBackup { get; set; } = string.Empty;
}

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        // 位置未确定时用 NaN 表示「未设置」，默认序列化会抛异常
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public string Folder { get; }
    public string FilePath { get; }
    public AppSettings Current { get; private set; }
    public bool IsFirstRun { get; private set; }
    public event EventHandler? Changed;

    public SettingsService()
    {
        Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EasyNotebook");
        Directory.CreateDirectory(Folder);
        FilePath = Path.Combine(Folder, "settings.json");
        IsFirstRun = !File.Exists(FilePath);
        Current = Load();
        IsFirstRun = IsFirstRun || !Current.FirstRunDone;
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
                // 旧版本没有 FirstRunDone 字段：老用户升级过来不算首次运行；
                // 只有安装程序新建的设置才会显式写出 false
                if (!HasJsonProperty(json, nameof(AppSettings.FirstRunDone)))
                {
                    loaded.FirstRunDone = true;
                }
                // 旧版本只有 AiModel 一个字段：预设模式升级上来时把上次填的模型接回 AiPresetModel
                if (string.IsNullOrEmpty(loaded.AiPresetModel)
                    && !string.IsNullOrEmpty(loaded.AiModel)
                    && string.Equals(loaded.AiProvider, "preset", StringComparison.OrdinalIgnoreCase))
                {
                    loaded.AiPresetModel = loaded.AiModel;
                    loaded.AiModel = string.Empty;
                }
                return loaded;
            }
        }
        catch (Exception ex)
        {
            // 配置损坏时退回默认值，不影响启动
            Log.Error("settings load", ex);
        }
        return new AppSettings();
    }

    private static bool HasJsonProperty(string json, string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch { /* ignore */ }
        return false;
    }

    public void Save()
    {
        WriteFile();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static readonly object WriteGate = new();

    private void WriteFile()
    {
        try
        {
            lock (WriteGate)
            {
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Current, JsonOptions));
                File.Move(tmp, FilePath, true);
            }
        }
        catch
        {
            // 忽略磁盘写入异常
        }
    }

    public void Update(Action<AppSettings> mutate)
    {
        mutate(Current);
        Save();
    }

    /// <summary>
    /// 只改内存与磁盘、不广播 Changed。窗口位置这类「自己看着用」的字段走这里，
    /// 免得关一次窗口触发整轮 SyncShell（重建控件、刷新卡片）。
    /// </summary>
    public void UpdateQuiet(Action<AppSettings> mutate)
    {
        mutate(Current);
        WriteFile();
    }

    /// <summary>
    /// 从磁盘重新读一遍（备份恢复后调用）。
    /// 注意要「原地覆盖」Current 而不是换对象：各窗口持有的是同一个 AppSettings 引用，
    /// 换对象会让它们继续读写旧数据。
    /// </summary>
    public void Reload()
    {
        var loaded = Load();
        foreach (var property in typeof(AppSettings).GetProperties())
        {
            if (property.CanRead && property.CanWrite && property.GetIndexParameters().Length == 0)
            {
                property.SetValue(Current, property.GetValue(loaded));
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>星座设置为该值时表示按当天日期自动推算。</summary>
    public const string AutoZodiac = "自动";

    public static IEnumerable<string> ZodiacNames => new[]
    {
        "白羊座", "金牛座", "双子座", "巨蟹座", "狮子座", "处女座",
        "天秤座", "天蝎座", "射手座", "摩羯座", "水瓶座", "双鱼座"
    };

    /// <summary>按日期推算星座（用于「自动」模式）。</summary>
    public static string ZodiacForDate(DateTime date)
    {
        var md = date.Month * 100 + date.Day;
        return md switch
        {
            < 120 => "摩羯座",
            < 219 => "水瓶座",
            < 321 => "双鱼座",
            < 420 => "白羊座",
            < 521 => "金牛座",
            < 622 => "双子座",
            < 723 => "巨蟹座",
            < 823 => "狮子座",
            < 923 => "处女座",
            < 1024 => "天秤座",
            < 1123 => "天蝎座",
            < 1222 => "射手座",
            _ => "摩羯座"
        };
    }
}
