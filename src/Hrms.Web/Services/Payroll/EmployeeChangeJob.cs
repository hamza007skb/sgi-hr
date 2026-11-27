using Hrms.Web.Data;
using Hrms.Web.Services.Time;
using Hrms.Web.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Payroll;

/// <summary>
/// Puts future-dated promotions, designation changes and transfers on the employee when their date
/// comes, checking every company's own today once an hour.
/// </summary>
public class EmployeeChangeJob(IServiceScopeFactory scopes, ILogger<EmployeeChangeJob> log, TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); // let startup and migrations finish
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Applying scheduled employee changes failed."); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<HrmsDbContext>>();
        List<int> companies;
        await using (var platform = new HrmsDbContext(options, new FixedTenantContext(null)))
            companies = await platform.Companies.Where(c => c.IsActive).Select(c => c.Id).ToListAsync(ct);

        foreach (var id in companies)
        {
            // A fresh context per company: each must see only its own rows.
            await using var db = new HrmsDbContext(options, new FixedTenantContext(id));
            var company = await db.Companies.SingleAsync(c => c.Id == id, ct);
            try
            {
                var applied = await new EmployeeChangeService(db, new SalaryService(db)).ApplyDueAsync(new CompanyClock(company, time).Today, ct);
                if (applied > 0) log.LogInformation("Applied {Count} scheduled employee change(s) for company {CompanyId}.", applied, id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Applying scheduled employee changes failed for company {CompanyId}.", id); }
        }
    }
}
