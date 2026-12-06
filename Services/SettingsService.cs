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

    /// <summary>builtin —— 内置免费接口；custom —— 用户自填 OpenAI 兼容接口。</summary>
    public string AiProvider { get; set; } = "builtin";

    /// <summary>自定义接口地址，例如 https://api.deepseek.com/v1 。</summary>
    public string AiBaseUrl { get; set; } = string.Empty;

    /// <summary>自定义接口密钥（明文存放在本机 settings.json）。</summary>
    public string AiApiKey { get; set; } = string.Empty;

    /// <summary>自定义模型名，例如 deepseek-chat；留空则按接口默认。</summary>
    public string AiModel { get; set; } = string.Empty;

    /// <summary>毛玻璃强度：0.55 最透，1.0 完全不透明。</summary>
    public double GlassOpacity { get; set; } = 0.74;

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

    public bool Collapsed { get; set; } = false;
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
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
        }
        catch (Exception ex)
        {
            // 配置损坏时退回默认值，不影响启动
            Log.Error("settings load", ex);
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, JsonOptions));
            File.Move(tmp, FilePath, true);
        }
        catch
        {
            // 忽略磁盘写入异常
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Update(Action<AppSettings> mutate)
    {
        mutate(Current);
        Save();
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
