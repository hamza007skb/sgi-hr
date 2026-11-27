using System.Text.RegularExpressions;
using Hrms.Core.Enums;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Hrms.Web.Infrastructure;

public static partial class Ui
{
    /// <summary>"BankTransfer" → "Bank transfer".</summary>
    public static string Humanize(this Enum? value) => value is null ? "" : Humanize(value.ToString());

    public static string Humanize(string pascal)
    {
        var spaced = PascalBoundary().Replace(pascal, " $1").Trim();
        return spaced.Length == 0 ? spaced : spaced[0] + spaced[1..].ToLowerInvariant();
    }

    public static List<SelectListItem> EnumOptions<T>(T? selected = null, bool includeBlank = false) where T : struct, Enum
    {
        var items = Enum.GetValues<T>().Select(v => new SelectListItem(Humanize(v), Convert.ToInt32(v).ToString(), selected.HasValue && selected.Value.Equals(v))).ToList();
        if (includeBlank) items.Insert(0, new SelectListItem("— Select —", ""));
        return items;
    }

    /// <summary>Thousands separators; decimals only when there are any (12,500 or 12,500.5).</summary>
    public static string Money(decimal? v) => v?.ToString("#,##0.##") ?? "—";

    public static string RunBadge(PayoutStatus s) => s switch
    {
        PayoutStatus.Draft => "text-bg-secondary",
        PayoutStatus.Approved => "text-bg-primary",
        PayoutStatus.Paid => "text-bg-success",
        _ => "text-bg-light"
    };

    public static string RunBadge(PayrollRunStatus s) => s switch
    {
        PayrollRunStatus.Draft => "text-bg-secondary",
        PayrollRunStatus.Calculated => "text-bg-warning",
        PayrollRunStatus.Approved => "text-bg-primary",
        PayrollRunStatus.Paid => "text-bg-success",
        _ => "text-bg-light"
    };

    public static string Date(DateOnly? d) => d?.ToString("dd MMM yyyy") ?? "—";
    public static string Date(DateTime? d) => d?.ToString("dd MMM yyyy") ?? "—";

    public static string StatusBadge(EmployeeStatus status) => status switch
    {
        EmployeeStatus.Active => "text-bg-success",
        EmployeeStatus.OnNotice => "text-bg-warning",
        EmployeeStatus.Suspended => "text-bg-secondary",
        EmployeeStatus.Separated => "text-bg-danger",
        _ => "text-bg-light"
    };

    public static string Initials(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "?";
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
    }

    /// <summary>A stable pastel for an avatar, so the same person always gets the same colour.</summary>
    /// <remarks>string.GetHashCode is randomised per process, so hash the characters ourselves.</remarks>
    public static int AvatarHue(string? key) => (int)((key ?? "").Aggregate(17u, (h, c) => unchecked(h * 31 + c)) % 360);

    public static string Tenure(DateOnly joined, DateOnly? until = null)
    {
        var end = until ?? DateOnly.FromDateTime(DateTime.Today);
        var months = (end.Year - joined.Year) * 12 + end.Month - joined.Month - (end.Day < joined.Day ? 1 : 0);
        if (months < 1) return "< 1 month";
        var (y, m) = (months / 12, months % 12);
        return (y, m) switch
        {
            (0, _) => $"{m} mo",
            (_, 0) => $"{y} yr",
            _ => $"{y} yr {m} mo"
        };
    }

    [GeneratedRegex("(?<=[a-z])([A-Z])")]
    private static partial Regex PascalBoundary();
}
