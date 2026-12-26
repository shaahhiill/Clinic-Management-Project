namespace Clinic.Domain;

/// <summary>Converts between the clinic's local time and the exact moments that are stored.</summary>
public static class ClinicTime
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    public static DateTime Local(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, Zone).DateTime;

    public static DateOnly Date(DateTimeOffset moment) => DateOnly.FromDateTime(Local(moment));

    /// <summary>Null for the hour that does not exist when the clocks go forward.</summary>
    public static DateTimeOffset? Moment(DateOnly date, TimeOnly time)
    {
        var local = date.ToDateTime(time);
        return Zone.IsInvalidTime(local) ? null : new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
    }

    /// <summary>Midnight at the start of the day. UK clocks never change at midnight.</summary>
    public static DateTimeOffset StartOf(DateOnly date) => Moment(date, TimeOnly.MinValue)!.Value;
}
