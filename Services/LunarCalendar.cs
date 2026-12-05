using System;
using System.Globalization;

namespace EasyNotebook.Services;

/// <summary>农历 / 干支 / 生肖（基于 .NET 内置 ChineseLunisolarCalendar，1901-2100 有效）。</summary>
public static class LunarCalendar
{
    private static readonly string[] MonthNames =
        { "正", "二", "三", "四", "五", "六", "七", "八", "九", "十", "冬", "腊" };

    private static readonly string[] DayUnits =
        { "十", "一", "二", "三", "四", "五", "六", "七", "八", "九" };

    private static readonly string[] Gan =
        { "甲", "乙", "丙", "丁", "戊", "己", "庚", "辛", "壬", "癸" };

    private static readonly string[] Zhi =
        { "子", "丑", "寅", "卯", "辰", "巳", "午", "未", "申", "酉", "戌", "亥" };

    private static readonly string[] Animals =
        { "鼠", "牛", "虎", "兔", "龙", "蛇", "马", "羊", "猴", "鸡", "狗", "猪" };

    private static readonly ChineseLunisolarCalendar Calendar = new();

    public static LunarDate Get(DateTime date)
    {
        try
        {
            var d = date.Date;
            int lunarYear = Calendar.GetYear(d);
            int rawMonth = Calendar.GetMonth(d);
            int day = Calendar.GetDayOfMonth(d);

            int leapMonth = Calendar.GetLeapMonth(lunarYear);
            bool isLeap = leapMonth > 0 && rawMonth == leapMonth;
            int month = rawMonth;
            if (leapMonth > 0 && rawMonth >= leapMonth)
            {
                month = rawMonth - 1;
            }
            if (month < 1) month = 1;
            if (month > 12) month = 12;

            var monthName = (isLeap ? "闰" : string.Empty) + MonthNames[month - 1] + "月";
            var dayName = DayName(day);

            int g = (lunarYear - 4) % 10;
            int z = (lunarYear - 4) % 12;
            if (g < 0) g += 10;
            if (z < 0) z += 12;

            return new LunarDate
            {
                Year = lunarYear,
                Month = month,
                Day = day,
                IsLeapMonth = isLeap,
                MonthName = monthName,
                DayName = dayName,
                ShortText = monthName + dayName,
                FullText = $"{Gan[g]}{Zhi[z]}年 · {monthName}{dayName}",
                GanzhiYear = Gan[g] + Zhi[z] + "年",
                Zodiac = Animals[z] + "年"
            };
        }
        catch
        {
            return new LunarDate
            {
                ShortText = string.Empty,
                FullText = string.Empty,
                GanzhiYear = string.Empty,
                Zodiac = string.Empty
            };
        }
    }

    private static string DayName(int day)
    {
        if (day <= 0) return string.Empty;
        if (day == 10) return "初十";
        if (day == 20) return "二十";
        if (day == 30) return "三十";

        string prefix = day < 10 ? "初" : day < 20 ? "十" : "廿";
        int unit = day % 10;
        return unit == 0 ? prefix + "十" : prefix + DayUnits[unit];
    }
}

public sealed class LunarDate
{
    public int Year { get; set; }
    public int Month { get; set; }
    public int Day { get; set; }
    public bool IsLeapMonth { get; set; }
    public string MonthName { get; set; } = string.Empty;
    public string DayName { get; set; } = string.Empty;
    public string ShortText { get; set; } = string.Empty;
    public string FullText { get; set; } = string.Empty;
    public string GanzhiYear { get; set; } = string.Empty;
    public string Zodiac { get; set; } = string.Empty;
}
