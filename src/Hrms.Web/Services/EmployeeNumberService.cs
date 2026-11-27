using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services;

public class EmployeeNumberService(HrmsDbContext db)
{
    /// <summary>
    /// Reserves the next employee code for a company. A single UPDATE…OUTPUT takes the number
    /// and advances the counter atomically, so two HR users saving at once never get the same code.
    /// </summary>
    public async Task<string> NextCodeAsync(int companyId, CancellationToken ct = default)
    {
        var rows = await db.Database.SqlQuery<Reserved>($"""
            UPDATE Companies SET NextEmployeeNumber = NextEmployeeNumber + 1
            OUTPUT deleted.NextEmployeeNumber AS Number, deleted.EmployeeCodePrefix AS Prefix
            WHERE Id = {companyId}
            """).ToListAsync(ct);
        var r = rows.Single();
        return Format(r.Prefix, r.Number);
    }

    public static string Format(string prefix, int number) =>
        string.IsNullOrWhiteSpace(prefix) ? number.ToString("D4") : $"{prefix}-{number:D4}";

    private sealed record Reserved(int Number, string Prefix);
}
