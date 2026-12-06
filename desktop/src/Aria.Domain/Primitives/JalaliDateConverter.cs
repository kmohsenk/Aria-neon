using System.Globalization;

namespace Aria.Domain.Primitives;

public static class JalaliDateConverter
{
    private static readonly PersianCalendar Calendar = new();
    private static readonly TimeZoneInfo TehranTimeZone = ResolveTehranTimeZone();

    public static TimeZoneInfo Tehran => TehranTimeZone;

    public static DateTimeOffset ToTehranTime(DateTimeOffset utcTime) =>
        TimeZoneInfo.ConvertTime(utcTime, TehranTimeZone);

    public static string FormatJalaliDate(DateOnly gregorianDate, bool persianDigits = true)
    {
        var dt = gregorianDate.ToDateTime(TimeOnly.MinValue);
        var formatted = $"{Calendar.GetYear(dt):0000}/{Calendar.GetMonth(dt):00}/{Calendar.GetDayOfMonth(dt):00}";
        return persianDigits ? PersianNumberNormalizer.ToPersianDigits(formatted) : formatted;
    }

    public static string FormatJalaliDateTime(DateTimeOffset utcTime, bool persianDigits = true)
    {
        var tehran = ToTehranTime(utcTime);
        var dt = tehran.DateTime;
        var formatted =
            $"{Calendar.GetYear(dt):0000}/{Calendar.GetMonth(dt):00}/{Calendar.GetDayOfMonth(dt):00} {dt:HH:mm}";
        return persianDigits ? PersianNumberNormalizer.ToPersianDigits(formatted) : formatted;
    }

    public static DateOnly ParseJalaliDate(string jalali)
    {
        var normalized = PersianNumberNormalizer.ToLatinDigits(jalali).Trim();
        var parts = normalized.Split(['/', '-'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], out var year) ||
            !int.TryParse(parts[1], out var month) ||
            !int.TryParse(parts[2], out var day))
        {
            throw new FormatException("فرمت تاریخ شمسی نامعتبر است. فرمت صحیح: YYYY/MM/DD");
        }

        var dt = Calendar.ToDateTime(year, month, day, 0, 0, 0, 0);
        return DateOnly.FromDateTime(dt);
    }

    private static TimeZoneInfo ResolveTehranTimeZone()
    {
        foreach (var id in new[] { "Asia/Tehran", "Iran Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone("Asia/Tehran", TimeSpan.FromHours(3.5), "Iran Standard Time", "IRST");
    }
}
