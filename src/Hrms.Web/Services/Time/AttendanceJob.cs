using Hrms.Web.Data;
using Hrms.Web.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Time;

/// <summary>
/// Processes yesterday and today for every active company on a timer. Punches trigger their own
/// processing; this is what turns a day nobody punched on into an absence once the shift is over.
/// </summary>
public class AttendanceJob(IServiceScopeFactory scopes, ILogger<AttendanceJob> log, TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken); // let startup and migrations finish
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Attendance processing run failed."); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<HrmsDbContext>>();
        List<(int Id, string Zone)> companies;
        await using (var platform = new HrmsDbContext(options, new FixedTenantContext(null)))
            companies = (await platform.Companies.Where(c => c.IsActive).Select(c => new { c.Id, c.TimeZoneId }).ToListAsync(ct))
                .Select(c => (c.Id, c.TimeZoneId)).ToList();

        foreach (var (id, _) in companies)
        {
            // A fresh context per company: each must see only its own rows.
            await using var db = new HrmsDbContext(options, new FixedTenantContext(id));
            var company = await db.Companies.SingleAsync(c => c.Id == id, ct);
            var today = new CompanyClock(company, time).Today;
            try { await new AttendanceProcessor(db, time).ProcessAsync(today.AddDays(-1), today, null, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Attendance processing failed for company {CompanyId}.", id); }
        }
    }
}
