using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EasyNotebook.Services;

/// <summary>一次联网取得的天气快照。</summary>
public sealed class WeatherSnapshot
{
    public string City { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }

    public double Temperature { get; set; }
    public double Apparent { get; set; }
    public int Humidity { get; set; }
    public int WmoCode { get; set; }
    public string Condition { get; set; } = string.Empty;
    public string Symbol { get; set; } = "☁";
    public int High { get; set; }
    public int Low { get; set; }

    public string WindDirection { get; set; } = string.Empty;
    public double WindSpeed { get; set; }
    public int WindLevel { get; set; }

    public string AirQuality { get; set; } = string.Empty;
    public double Pm25 { get; set; }
    public int Aqi { get; set; }

    /// <summary>当地日出 / 日落时刻（HH:mm），旧缓存里没有时为空。</summary>
    public string Sunrise { get; set; } = string.Empty;
    public string Sunset { get; set; } = string.Empty;
    /// <summary>今日最大降水概率（%）；-1 表示未知。</summary>
    public int PrecipProb { get; set; } = -1;
    /// <summary>今日最大紫外线指数；-1 表示未知。</summary>
    public double UvMax { get; set; } = -1;

    public DateTime UpdatedAt { get; set; }
    /// <summary>是否为本次成功联网取得；false 表示读的是本地缓存。</summary>
    public bool Online { get; set; }
    public string? Error { get; set; }

    public string WindText => string.IsNullOrEmpty(WindDirection)
        ? string.Empty
        : $"{WindDirection} {WindLevel} 级";

    public string RangeText => $"{Low}°~{High}°";
    public string AirText => string.IsNullOrEmpty(AirQuality) ? "空气—" : $"空气{AirQuality}";
    public string DensityText => $"湿度 {Humidity}%";

    public string SourceText => Online
        ? $"更新于 {UpdatedAt:HH:mm}"
        : $"离线缓存 · {UpdatedAt:HH:mm}";

    /// <summary>紫外线等级（0~11+ 五档），未知时为空。</summary>
    public string UvLevel => UvMax < 0
        ? string.Empty
        : UvMax < 3 ? "低" : UvMax < 6 ? "中等" : UvMax < 8 ? "高" : UvMax < 11 ? "很高" : "极高";
}

/// <summary>
/// 联网天气：Open-Meteo 提供实况、当日高低温与空气质量，IP 定位兜底取城市。
/// 失败时保留上次快照（本地缓存），界面上会显示「离线缓存」。
/// </summary>
public sealed class WeatherService : IDisposable
{
    private const string WeatherUrl = "https://api.open-meteo.com/v1/forecast";
    private const string AirUrl = "https://air-quality-api.open-meteo.com/v1/air-quality";
    private const string GeocodeUrl = "https://geocoding-api.open-meteo.com/v1/search";

    private static readonly HttpClient Http = CreateHttpClient();

    private readonly SettingsService _settings;
    private readonly string _cachePath;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    public WeatherService(SettingsService settings)
    {
        _settings = settings;
        _cachePath = Path.Combine(settings.Folder, "weather-cache.json");
        Current = LoadCache();
    }

    /// <summary>最近一次的快照（可能是缓存）。</summary>
    public WeatherSnapshot? Current { get; private set; }

    public bool IsRefreshing { get; private set; }

    /// <summary>数据更新完成（在线刷新成功或失败后都会触发，便于界面刷新状态）。</summary>
    public event EventHandler<WeatherSnapshot>? Updated;

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "EasyNotebook/1.1 (+winui3 desktop widget)");
        return client;
    }

    // ---------------- 刷新 ----------------

    /// <summary>联网刷新；force 为 false 时 60 秒内重复调用会直接返回。</summary>
    public async Task<WeatherSnapshot?> RefreshAsync(bool force = true)
    {
        if (!await _refreshGate.WaitAsync(0).ConfigureAwait(false))
        {
            return Current;
        }

        try
        {
            if (!force && Current != null && Current.Online &&
                (DateTime.Now - Current.UpdatedAt).TotalSeconds < 60)
            {
                return Current;
            }

            IsRefreshing = true;
            var snapshot = await FetchAsync().ConfigureAwait(false);
            if (snapshot != null)
            {
                Current = snapshot;
                SaveCache(snapshot);
            }
            else if (Current != null)
            {
                Current.Online = false;
                Current.Error = "网络不可用";
            }

            var result = Current;
            if (result != null)
            {
                Updated?.Invoke(this, result);
            }

            return result;
        }
        finally
        {
            IsRefreshing = false;
            _refreshGate.Release();
        }
    }

    private async Task<WeatherSnapshot?> FetchAsync()
    {
        try
        {
            var location = await ResolveLocationAsync().ConfigureAwait(false);
            if (location is not { } loc)
            {
                Log.Error("weather", new InvalidOperationException("定位失败：无法确定城市坐标"));
                return null;
            }

            var weatherTask = FetchWeatherAsync(loc);
            var airTask = FetchAirAsync(loc);
            await Task.WhenAll(weatherTask, airTask).ConfigureAwait(false);

            var snapshot = await weatherTask.ConfigureAwait(false);
            if (snapshot == null) return null;

            var air = await airTask.ConfigureAwait(false);
            if (air != null)
            {
                snapshot.Aqi = air.Value.Aqi;
                snapshot.Pm25 = air.Value.Pm25;
                snapshot.AirQuality = AqiText(air.Value.Aqi);
            }

            // 城市名取中文规范名
            snapshot.City = loc.City;
            snapshot.Latitude = loc.Latitude;
            snapshot.Longitude = loc.Longitude;
            return snapshot;
        }
        catch (Exception ex)
        {
            Log.Error("weather fetch", ex);
            return null;
        }
    }

    // ---------------- 定位 ----------------

    private DateTime _lastLocateAt = DateTime.MinValue;
    private bool _lastLocateOk;

    private async Task<GeoPoint?> ResolveLocationAsync()
    {
        var s = _settings.Current;
        var hasCoords = !string.IsNullOrWhiteSpace(s.WeatherCity) && !double.IsNaN(s.WeatherLat) && !double.IsNaN(s.WeatherLon);

        if (s.WeatherAutoLocate)
        {
            // 已经定过位且还在 3 小时内：直接用记住的坐标。
            // 原来每 10 分钟（以及每次打开主窗口）都打一遍 IP 定位，断网时三个接口依次超时要拖 36 秒。
            var elapsed = DateTime.Now - _lastLocateAt;
            var fresh = _lastLocateOk && hasCoords && elapsed.TotalHours < 3;
            var coolingDown = !_lastLocateOk && elapsed.TotalMinutes < 5;
            if (fresh || coolingDown)
            {
                return hasCoords ? new GeoPoint(s.WeatherCity, s.WeatherLat, s.WeatherLon) : null;
            }

            _lastLocateAt = DateTime.Now;
            var located = await LocateByIpAsync().ConfigureAwait(false);
            _lastLocateOk = located is not null;
            if (located is { } pt)
            {
                if (s.WeatherCity != pt.City || s.WeatherLat != pt.Latitude || s.WeatherLon != pt.Longitude)
                {
                    // 记住定位结果，设置界面与失败兜底都用得上
                    _settings.Update(x =>
                    {
                        x.WeatherCity = pt.City;
                        x.WeatherLat = pt.Latitude;
                        x.WeatherLon = pt.Longitude;
                    });
                }
                return located;
            }

            // 定位失败时退回上次记住的位置
            if (hasCoords)
            {
                return new GeoPoint(s.WeatherCity, s.WeatherLat, s.WeatherLon);
            }
            return null;
        }

        if (hasCoords)
        {
            _lastLocateOk = true;
            return new GeoPoint(s.WeatherCity, s.WeatherLat, s.WeatherLon);
        }

        return null;
    }

    private async Task<GeoPoint?> LocateByIpAsync()
    {
        // 1) vore.top：返回中文省市区，再交给 Open-Meteo 地理编码换成坐标
        try
        {
            using var doc = await GetJsonAsync("https://api.vore.top/api/IPdata").ConfigureAwait(false);
            if (doc != null &&
                doc.RootElement.TryGetProperty("ipdata", out var ipdata) &&
                ipdata.TryGetProperty("info2", out var cityNode))
            {
                var city = cityNode.GetString();
                if (!string.IsNullOrWhiteSpace(city))
                {
                    var geo = await GeocodeAsync(TrimCity(city)).ConfigureAwait(false);
                    if (geo != null) return geo;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("ip vore", ex);
        }

        // 2) ipwho.is：直接给经纬度与英文城市名，再用地理编码换中文名
        try
        {
            using var doc = await GetJsonAsync("https://ipwho.is/?fields=success,city,latitude,longitude").ConfigureAwait(false);
            if (doc != null && doc.RootElement.TryGetProperty("success", out var ok) && ok.GetBoolean())
            {
                var lat = doc.RootElement.GetProperty("latitude").GetDouble();
                var lon = doc.RootElement.GetProperty("longitude").GetDouble();
                var city = doc.RootElement.TryGetProperty("city", out var c) ? c.GetString() : null;
                var local = string.IsNullOrWhiteSpace(city) ? null : await GeocodeAsync(city!).ConfigureAwait(false);
                return local ?? new GeoPoint(string.IsNullOrWhiteSpace(city) ? "当前位置" : city!, lat, lon);
            }
        }
        catch (Exception ex)
        {
            Log.Error("ip ipwho", ex);
        }

        // 3) ip.sb：纯坐标兜底
        try
        {
            using var doc = await GetJsonAsync("https://api.ip.sb/geoip").ConfigureAwait(false);
            if (doc != null && doc.RootElement.TryGetProperty("latitude", out var latNode))
            {
                var lat = latNode.GetDouble();
                var lon = doc.RootElement.GetProperty("longitude").GetDouble();
                var city = doc.RootElement.TryGetProperty("city", out var c) ? c.GetString() : null;
                return new GeoPoint(string.IsNullOrWhiteSpace(city) ? "当前位置" : city!, lat, lon);
            }
        }
        catch (Exception ex)
        {
            Log.Error("ip ipsb", ex);
        }

        return null;
    }

    private static string TrimCity(string city)
    {
        foreach (var suffix in new[] { "市辖区", "特别行政区", "自治州", "地区", "盟", "市", "县", "区" })
        {
            if (city.EndsWith(suffix, StringComparison.Ordinal))
            {
                var trimmed = city[..^suffix.Length];
                if (trimmed.Length >= 2) return trimmed;
            }
        }
        return city;
    }

    /// <summary>城市名 → 坐标（中文规范名）。设置界面手动改城市时也用它。</summary>
    public static async Task<GeoPoint?> GeocodeAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;

        try
        {
            var url = $"{GeocodeUrl}?name={Uri.EscapeDataString(name)}&count=1&language=zh&format=json";
            using var doc = await GetJsonAsync(url).ConfigureAwait(false);
            if (doc == null) return null;
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
            {
                return null;
            }

            var first = results[0];
            var cityName = first.TryGetProperty("name", out var n) ? n.GetString() : name;
            var lat = first.GetProperty("latitude").GetDouble();
            var lon = first.GetProperty("longitude").GetDouble();

            var admin = first.TryGetProperty("admin1", out var a) ? a.GetString() : null;
            var display = string.IsNullOrWhiteSpace(admin) || admin == cityName ? cityName! : $"{admin} · {cityName}";

            return new GeoPoint(display ?? name, lat, lon);
        }
        catch (Exception ex)
        {
            Log.Error("geocode", ex);
            return null;
        }
    }

    // ---------------- Open-Meteo ----------------

    private static async Task<WeatherSnapshot?> FetchWeatherAsync(GeoPoint location)
    {
        var lat = location.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
        var lon = location.Longitude.ToString("0.####", CultureInfo.InvariantCulture);
        var url = $"{WeatherUrl}?latitude={lat}&longitude={lon}" +
                  "&current=temperature_2m,relative_humidity_2m,apparent_temperature,weather_code,wind_speed_10m,wind_direction_10m" +
                  "&daily=temperature_2m_max,temperature_2m_min,sunrise,sunset,precipitation_probability_max,uv_index_max" +
                  "&timezone=auto&forecast_days=1";

        using var doc = await GetJsonAsync(url).ConfigureAwait(false);
        if (doc == null) return null;

        var current = doc.RootElement.GetProperty("current");
        double temp = current.GetProperty("temperature_2m").GetDouble();
        double humidity = current.GetProperty("relative_humidity_2m").GetDouble();
        double apparent = current.GetProperty("apparent_temperature").GetDouble();
        int code = current.GetProperty("weather_code").GetInt32();
        double windSpeed = current.GetProperty("wind_speed_10m").GetDouble();
        double windDeg = current.GetProperty("wind_direction_10m").GetDouble();

        int high = (int)Math.Round(temp);
        int low = (int)Math.Round(temp);
        string sunrise = string.Empty, sunset = string.Empty;
        int precip = -1;
        double uvMax = -1;
        if (doc.RootElement.TryGetProperty("daily", out var daily) && daily.ValueKind == JsonValueKind.Object)
        {
            if (daily.TryGetProperty("temperature_2m_max", out var maxArr) && maxArr.ValueKind == JsonValueKind.Array && maxArr.GetArrayLength() > 0)
            {
                high = (int)Math.Round(maxArr[0].GetDouble());
                if (daily.TryGetProperty("temperature_2m_min", out var minArr) && minArr.GetArrayLength() > 0)
                    low = (int)Math.Round(minArr[0].GetDouble());
            }
            sunrise = DailyClock(daily, "sunrise");
            sunset = DailyClock(daily, "sunset");
            if (daily.TryGetProperty("precipitation_probability_max", out var pp) && pp.ValueKind == JsonValueKind.Array
                && pp.GetArrayLength() > 0 && pp[0].ValueKind == JsonValueKind.Number)
            {
                precip = (int)Math.Round(pp[0].GetDouble());
            }
            if (daily.TryGetProperty("uv_index_max", out var uvNode) && uvNode.ValueKind == JsonValueKind.Array
                && uvNode.GetArrayLength() > 0 && uvNode[0].ValueKind == JsonValueKind.Number)
            {
                uvMax = uvNode[0].GetDouble();
            }
        }

        var (condition, symbol) = DescribeWeather(code);

        return new WeatherSnapshot
        {
            City = location.City,
            Latitude = location.Latitude,
            Longitude = location.Longitude,
            Temperature = CleanZero(temp),
            Apparent = CleanZero(apparent),
            Humidity = (int)Math.Round(humidity),
            WmoCode = code,
            Condition = condition,
            Symbol = symbol,
            High = high,
            Low = low,
            WindDirection = WindText(windDeg),
            WindSpeed = windSpeed,
            WindLevel = BeaufortLevel(windSpeed),
            Sunrise = sunrise,
            Sunset = sunset,
            PrecipProb = precip,
            UvMax = uvMax,
            UpdatedAt = DateTime.Now,
            Online = true
        };
    }

    /// <summary>Open-Meteo 的 daily 时间形如 2026-12-20T07:12，界面只保留 HH:mm。</summary>
    private static string DailyClock(JsonElement daily, string name)
    {
        if (!daily.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0) return string.Empty;
        if (arr[0].ValueKind != JsonValueKind.String) return string.Empty;
        var raw = arr[0].GetString() ?? string.Empty;
        var t = raw.IndexOf('T');
        return t >= 0 && raw.Length >= t + 6 ? raw.Substring(t + 1, 5) : raw;
    }

    /// <summary>四舍五入到整数并消除 -0.0（否则界面上会出现「-0°」）。</summary>
    private static double CleanZero(double value)
    {
        var rounded = Math.Round(value);
        return rounded == 0 ? 0 : rounded;
    }

    private static async Task<(int Aqi, double Pm25)?> FetchAirAsync(GeoPoint location)
    {
        try
        {
            var lat = location.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
            var lon = location.Longitude.ToString("0.####", CultureInfo.InvariantCulture);
            var url = $"{AirUrl}?latitude={lat}&longitude={lon}&current=european_aqi,pm2_5";

            using var doc = await GetJsonAsync(url).ConfigureAwait(false);
            if (doc == null) return null;
            var current = doc.RootElement.GetProperty("current");
            if (!current.TryGetProperty("european_aqi", out var aqiNode)) return null;
            var aqi = (int)Math.Round(aqiNode.GetDouble());
            var pm25 = current.TryGetProperty("pm2_5", out var pm) ? pm.GetDouble() : 0;
            return (aqi, pm25);
        }
        catch (Exception ex)
        {
            Log.Error("air", ex);
            return null;
        }
    }

    private static async Task<JsonDocument?> GetJsonAsync(string url)
    {
        var text = await Http.GetStringAsync(url).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text)) return null;
        return JsonDocument.Parse(text);
    }

    // ---------------- 映射 ----------------

    public static (string Condition, string Symbol) DescribeWeather(int code) => code switch
    {
        0 => ("晴", "☀"),
        1 => ("晴间多云", "🌤"),
        2 => ("多云", "⛅"),
        3 => ("阴", "☁"),
        45 or 48 => ("雾", "🌫"),
        51 or 53 or 55 => ("毛毛雨", "🌦"),
        56 or 57 => ("冻雨", "🌧"),
        61 => ("小雨", "🌧"),
        63 => ("中雨", "🌧"),
        65 => ("大雨", "🌧"),
        66 or 67 => ("冻雨", "🌧"),
        71 => ("小雪", "🌨"),
        73 => ("中雪", "🌨"),
        75 => ("大雪", "❄"),
        77 => ("雪粒", "🌨"),
        80 => ("阵雨", "🌦"),
        81 => ("强阵雨", "🌧"),
        82 => ("暴雨", "⛈"),
        85 => ("阵雪", "🌨"),
        86 => ("强阵雪", "❄"),
        95 => ("雷阵雨", "⛈"),
        96 or 99 => ("雷暴冰雹", "⛈"),
        _ => ("多云", "⛅")
    };

    public static string WindText(double degrees)
    {
        string[] dirs = { "北风", "东北风", "东风", "东南风", "南风", "西南风", "西风", "西北风" };
        var index = (int)Math.Round(((degrees % 360) + 360) % 360 / 45.0) % 8;
        return dirs[index];
    }

    /// <summary>km/h → 蒲福风级。</summary>
    public static int BeaufortLevel(double kmh)
    {
        double[] limits = { 1, 5, 11, 19, 28, 38, 49, 61, 74, 88, 102, 117 };
        for (var i = 0; i < limits.Length; i++)
        {
            if (kmh <= limits[i]) return i;
        }
        return 12;
    }

    public static string AqiText(int aqi) => aqi switch
    {
        <= 20 => "优",
        <= 40 => "良",
        <= 60 => "中等",
        <= 80 => "较差",
        <= 100 => "很差",
        _ => "极差"
    };

    // ---------------- 缓存 ----------------

    private WeatherSnapshot? LoadCache()
    {
        try
        {
            if (!File.Exists(_cachePath)) return null;
            var snapshot = JsonSerializer.Deserialize<WeatherSnapshot>(File.ReadAllText(_cachePath));
            if (snapshot == null) return null;
            snapshot.Online = false;
            return snapshot;
        }
        catch
        {
            return null;
        }
    }

    private void SaveCache(WeatherSnapshot snapshot)
    {
        try
        {
            File.WriteAllText(_cachePath, JsonSerializer.Serialize(snapshot));
        }
        catch
        {
            // 忽略缓存写入失败
        }
    }

    public void Dispose()
    {
        _refreshGate.Dispose();
    }
}

public readonly record struct GeoPoint(string City, double Latitude, double Longitude);
