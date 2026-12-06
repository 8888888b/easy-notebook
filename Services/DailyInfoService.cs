using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyNotebook.Services;

/// <summary>
/// 每日信息（天气 / 湿度 / 星座运势 / 黄历）。
/// 采用「按日期播种」的本地随机算法：同一天内数值稳定，换天自动更新，不需要网络。
/// </summary>
public sealed class DailyInfoService
{
    private static readonly string[] Conditions =
        { "晴", "多云", "阴", "小雨", "阵雨", "雷阵雨", "小雪" };

    private static readonly Dictionary<string, string> ConditionSymbols = new()
    {
        ["晴"] = "☀",
        ["多云"] = "⛅",
        ["阴"] = "☁",
        ["小雨"] = "☂",
        ["阵雨"] = "☔",
        ["雷阵雨"] = "⚡",
        ["小雪"] = "❄"
    };

    private static readonly string[] Winds =
        { "东南风", "西北风", "东北风", "西南风", "东风", "南风", "北风" };

    private static readonly string[] AirQuality =
        { "优", "优", "良", "良", "良", "轻度污染" };

    // 月均最高气温基准（温带城市观感）
    private static readonly int[] MonthHigh = { 8, 11, 17, 23, 28, 32, 35, 34, 29, 23, 16, 10 };

    private static readonly string[] Comments =
    {
        "宜表达，别把想法憋着",
        "稳中有进，耐心是今天的运气",
        "小惊喜藏在细节里",
        "适合收尾，不适合开新坑",
        "沟通顺畅，一句话顶十句",
        "情绪起伏，先深呼吸再决定",
        "专注一小时，收获翻倍",
        "旧事重提，会有新答案",
        "适合整理，也适合放下",
        "贵人在侧，主动开口就好",
        "慢一点，反而更快",
        "今天的好运来自一杯热饮",
        "灵感涌现，记得随手记下",
        "做减法的一天，删掉多余的事"
    };

    private static readonly string[] LuckyColors =
        { "雾蓝", "杏色", "苔绿", "暖白", "暮紫", "砖红", "米金", "墨黑", "湖蓝", "焦糖" };

    private static readonly string[] YiPool =
    {
        "会友", "出行", "祈福", "纳财", "开市", "交易", "沐浴", "扫舍",
        "栽种", "求医", "修造", "安床", "裁衣", "立券", "宴饮", "读书", "静思"
    };

    private static readonly string[] JiPool =
    {
        "动土", "远行", "开仓", "诉讼", "熬夜", "破土", "安葬",
        "掘井", "伐木", "上梁", "挪床", "久坐", "争吵", "冲动消费"
    };

    public DailyInfo Build(DateTime date, string zodiacName, WeatherSnapshot? live = null)
    {
        var daySeed = date.Year * 10000 + date.Month * 100 + date.Day;
        var almanacRng = new Random(daySeed ^ 0x2C6B);
        // 不能用 string.GetHashCode()：.NET 每次进程启动都会换种子，同一天重启会变成另一条运势
        var horoscopeRng = new Random(daySeed ^ StableHash(zodiacName));

        var weather = live != null ? FromSnapshot(live) : BuildWeather(date, new Random(daySeed ^ 0x5A17));
        var horoscope = BuildHoroscope(zodiacName, horoscopeRng);
        var almanac = BuildAlmanac(date, almanacRng);

        return new DailyInfo
        {
            Date = date,
            Weather = weather,
            Horoscope = horoscope,
            Almanac = almanac
        };
    }

    /// <summary>把联网快照转成界面用的天气信息。</summary>
    private static WeatherInfo FromSnapshot(WeatherSnapshot snapshot) => new()
    {
        Condition = snapshot.Condition,
        Symbol = snapshot.Symbol,
        Temperature = (int)Math.Round(snapshot.Temperature),
        Apparent = (int)Math.Round(snapshot.Apparent),
        High = snapshot.High,
        Low = snapshot.Low,
        Humidity = snapshot.Humidity,
        Wind = snapshot.WindText,
        AirQuality = snapshot.AirQuality,
        City = snapshot.City,
        Online = snapshot.Online,
        SourceText = snapshot.SourceText
    };

    private static WeatherInfo BuildWeather(DateTime date, Random rng)
    {
        int month = date.Month;
        bool winter = month is 12 or 1 or 2;
        bool summer = month is 6 or 7 or 8;

        var pool = new List<string> { "晴", "晴", "多云", "多云", "阴" };
        if (winter) pool.AddRange(new[] { "小雪", "阴", "多云" });
        else if (summer) pool.AddRange(new[] { "阵雨", "雷阵雨", "多云" });
        else pool.AddRange(new[] { "小雨", "阵雨", "多云" });

        var condition = pool[rng.Next(pool.Count)];

        int baseHigh = MonthHigh[month - 1] + rng.Next(-3, 4);
        int low = baseHigh - rng.Next(5, 10);
        int current = low + rng.Next(0, Math.Max(1, baseHigh - low + 1));

        int humidity = 45 + rng.Next(0, 32);
        if (condition is "小雨" or "阵雨" or "雷阵雨" or "小雪") humidity += 18;
        if (condition == "晴") humidity -= 10;
        humidity = Math.Clamp(humidity, 26, 94);

        var wind = Winds[rng.Next(Winds.Length)];
        int level = rng.Next(1, 5);

        return new WeatherInfo
        {
            Condition = condition,
            Symbol = ConditionSymbols.TryGetValue(condition, out var s) ? s : "☁",
            Temperature = current,
            Apparent = current,
            High = baseHigh,
            Low = low,
            Humidity = humidity,
            Wind = $"{wind} {level} 级",
            AirQuality = AirQuality[rng.Next(AirQuality.Length)],
            Online = false,
            SourceText = "未联网 · 本地推算"
        };
    }

    private static HoroscopeInfo BuildHoroscope(string zodiacName, Random rng)
    {
        int[] starPool = { 2, 3, 3, 4, 4, 5, 3, 4 };
        int stars = starPool[rng.Next(starPool.Length)];

        return new HoroscopeInfo
        {
            Zodiac = zodiacName,
            Symbol = SymbolOf(zodiacName),
            Stars = stars,
            StarText = new string('★', stars) + new string('☆', 5 - stars),
            Comment = Comments[rng.Next(Comments.Length)],
            LuckyColor = LuckyColors[rng.Next(LuckyColors.Length)],
            LuckyNumber = rng.Next(1, 10)
        };
    }

    private static AlmanacInfo BuildAlmanac(DateTime date, Random rng)
    {
        var lunar = LunarCalendar.Get(date);
        var yi = YiPool.OrderBy(_ => rng.Next()).Take(rng.Next(2, 4)).ToArray();
        var ji = JiPool.OrderBy(_ => rng.Next()).Take(rng.Next(1, 3)).ToArray();

        return new AlmanacInfo
        {
            Lunar = lunar,
            Yi = yi,
            Ji = ji,
            YiText = string.Join(" · ", yi),
            JiText = string.Join(" · ", ji)
        };
    }

    /// <summary>
    /// 跨进程稳定的字符串哈希（FNV-1a）。
    /// string.GetHashCode() 在 .NET 里每次进程启动都会换随机种子，
    /// 直接用它播种会让同一天的运势在重启后变另一条。
    /// </summary>
    private static int StableHash(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text)
        {
            hash ^= c;
            hash *= 16777619u;
        }
        return (int)(hash & 0x7FFFFFFF);
    }

    public static string SymbolOf(string zodiac) => zodiac switch
    {
        "白羊座" => "♈",
        "金牛座" => "♉",
        "双子座" => "♊",
        "巨蟹座" => "♋",
        "狮子座" => "♌",
        "处女座" => "♍",
        "天秤座" => "♎",
        "天蝎座" => "♏",
        "射手座" => "♐",
        "摩羯座" => "♑",
        "水瓶座" => "♒",
        "双鱼座" => "♓",
        _ => "✦"
    };
}

public sealed class DailyInfo
{
    public DateTime Date { get; set; }
    public WeatherInfo Weather { get; set; } = new();
    public HoroscopeInfo Horoscope { get; set; } = new();
    public AlmanacInfo Almanac { get; set; } = new();
}

public sealed class WeatherInfo
{
    public string Condition { get; set; } = "多云";
    public string Symbol { get; set; } = "⛅";
    public int Temperature { get; set; }
    public int Apparent { get; set; }
    public int High { get; set; }
    public int Low { get; set; }
    public int Humidity { get; set; }
    public string Wind { get; set; } = string.Empty;
    public string AirQuality { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    /// <summary>是否来自联网实时数据。</summary>
    public bool Online { get; set; }
    public string SourceText { get; set; } = string.Empty;

    public string TempText => $"{Temperature}°";
    public string RangeText => $"{Low}° / {High}°";
    public string WeatherLine => $"{Condition} {Temperature}° · {Low}°~{High}°";
    public string HumidityLine => $"{Humidity}% · {Wind}";

    /// <summary>「南通 · 更新于 13:32」这类来源说明。</summary>
    public string CityLine => string.IsNullOrEmpty(City) ? SourceText : $"{City} · {SourceText}";
}

public sealed class AlmanacInfo
{
    public LunarDate Lunar { get; set; } = new();
    public string[] Yi { get; set; } = Array.Empty<string>();
    public string[] Ji { get; set; } = Array.Empty<string>();
    public string YiText { get; set; } = string.Empty;
    public string JiText { get; set; } = string.Empty;

    public string YiLine => "宜 " + YiText;
    public string JiLine => "忌 " + JiText;
}

public sealed class HoroscopeInfo
{
    public string Zodiac { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public int Stars { get; set; } = 3;
    public string StarText { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public string LuckyColor { get; set; } = string.Empty;
    public int LuckyNumber { get; set; }

    public string ZodiacLine => $"{Zodiac} · {StarText}";
    public string LuckyLine => $"幸运色 {LuckyColor} · 幸运数 {LuckyNumber}";
}
