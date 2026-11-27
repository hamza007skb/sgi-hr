using Hrms.Core.Entities;

namespace Hrms.Web.Services.Time;

/// <summary>Converts between UTC (how punches are stored) and the company's local time (how days are cut).</summary>
public sealed class CompanyClock
{
    private readonly TimeZoneInfo _zone;
    private readonly TimeProvider _time;

    public CompanyClock(Company company, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        try { _zone = TimeZoneInfo.FindSystemTimeZoneById(company.TimeZoneId); }
        catch (TimeZoneNotFoundException) { _zone = TimeZoneInfo.Utc; }
    }

    public DateTime NowLocal => ToLocal(_time.GetUtcNow().UtcDateTime);
    public DateOnly Today => DateOnly.FromDateTime(NowLocal);

    public DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _zone);

    public DateTime ToUtc(DateTime local) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), _zone);
}
