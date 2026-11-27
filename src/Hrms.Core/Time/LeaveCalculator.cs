using Hrms.Core.Entities;
using Hrms.Core.Enums;

namespace Hrms.Core.Time;

public static class LeaveCalculator
{
    /// <summary>
    /// Days earned in a calendar year under the type's accrual rule, before adjustments.
    /// Joiners are pro-rated by month (the joining month counts in full); results round down to half days.
    /// </summary>
    public static decimal Entitlement(LeaveType type, DateOnly joined, int year, DateOnly today)
    {
        if (type.Accrual == LeaveAccrual.None || type.AnnualDays <= 0) return 0;
        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);
        var eligibleFrom = joined.AddMonths(type.MinServiceMonths);
        if (eligibleFrom > yearEnd) return 0;
        var from = eligibleFrom > yearStart ? eligibleFrom : yearStart;

        int months;
        if (type.Accrual == LeaveAccrual.Upfront)
            months = 12 - (from.Month - 1);
        else
        {
            var until = today < yearEnd ? today : yearEnd;
            if (until < from) return 0;
            months = (until.Year - from.Year) * 12 + until.Month - from.Month + 1;
        }
        return FloorHalf(type.AnnualDays * months / 12m);
    }

    /// <summary>
    /// Chargeable days in a request. Weekly offs and holidays inside the period are free unless
    /// the type counts them (some policies charge a Friday-to-Monday leave as four days).
    /// </summary>
    public static decimal ChargeableDays(DateOnly from, DateOnly to, bool isHalfDay, bool countsNonWorkingDays, Func<DateOnly, bool> isNonWorking)
    {
        if (to < from) return 0;
        if (isHalfDay) return from == to && (countsNonWorkingDays || !isNonWorking(from)) ? 0.5m : 0;
        decimal days = 0;
        for (var d = from; d <= to; d = d.AddDays(1))
            if (countsNonWorkingDays || !isNonWorking(d)) days++;
        return days;
    }

    /// <summary>
    /// Leave earned by someone who leaves during the year, pro rata: the type's days × the days they
    /// worked in the year (from joining, or becoming eligible, to the last day) ÷ the days in the year,
    /// to two decimals. Also returns the days worked.
    /// </summary>
    public static (decimal Days, int DaysWorked) ProRata(LeaveType type, DateOnly joined, DateOnly left, int year)
    {
        if (type.Accrual == LeaveAccrual.None || type.AnnualDays <= 0) return (0, 0);
        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);
        var eligibleFrom = joined.AddMonths(type.MinServiceMonths);
        var from = eligibleFrom > yearStart ? eligibleFrom : yearStart;
        var to = left < yearEnd ? left : yearEnd;
        if (to < from) return (0, 0);
        var worked = to.DayNumber - from.DayNumber + 1;
        return (Math.Round(type.AnnualDays * worked / (yearEnd.DayNumber - yearStart.DayNumber + 1), 2, MidpointRounding.AwayFromZero), worked);
    }

    public static bool IsUnlimited(LeaveType type) => type.Accrual == LeaveAccrual.None && type.AllowNegativeBalance;

    private static decimal FloorHalf(decimal value) => Math.Floor(value * 2) / 2;
}

public static class Geo
{
    /// <summary>Great-circle distance in metres (haversine). Accurate to well under a metre at geofence scales.</summary>
    public static double DistanceMeters(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6_371_000;
        static double Rad(double deg) => deg * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLon = Rad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}
