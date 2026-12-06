namespace Aria.Domain.Primitives;

public interface IBusinessClock
{
    DateTimeOffset UtcNow { get; }
    DateTimeOffset TehranNow { get; }
    DateOnly GetBusinessDate(DateTimeOffset utcTime, int cutoffHour = 5);
    DateOnly GetCurrentBusinessDate(int cutoffHour = 5);
}

public sealed class SystemBusinessClock : IBusinessClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    public DateTimeOffset TehranNow => JalaliDateConverter.ToTehranTime(UtcNow);

    public DateOnly GetBusinessDate(DateTimeOffset utcTime, int cutoffHour = 5)
    {
        if (cutoffHour is < 0 or > 23)
            throw new ArgumentOutOfRangeException(nameof(cutoffHour), "ساعت تغییر روز کاری باید بین ۰ تا ۲۳ باشد.");

        var tehran = JalaliDateConverter.ToTehranTime(utcTime);
        var date = DateOnly.FromDateTime(tehran.DateTime);
        return tehran.Hour < cutoffHour ? date.AddDays(-1) : date;
    }

    public DateOnly GetCurrentBusinessDate(int cutoffHour = 5) => GetBusinessDate(UtcNow, cutoffHour);
}
