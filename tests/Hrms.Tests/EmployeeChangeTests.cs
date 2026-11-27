using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

/// <summary>Payroll → Salary changes: increments, promotions, transfers and undoing them.</summary>
public sealed class EmployeeChangeTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company, _maooz, _officer, _senior, _karachi, _lahore, _it, _finance;
    private static readonly DateOnly Today = new(2026, 10, 29);

    public EmployeeChangeTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<HrmsDbContext>().UseSqlite(_connection).Options;
        using (var platform = new HrmsDbContext(_options, new FixedTenantContext(null)))
        {
            platform.Database.EnsureCreated();
            var c = new Company { Name = "A", Code = "a" };
            platform.Companies.Add(c);
            platform.SaveChanges();
            _company = c.Id;
        }
        using var db = Db();
        var (officer, senior) = (new Designation { Title = "Officer" }, new Designation { Title = "Senior Officer" });
        var (karachi, lahore) = (new Branch { Name = "Karachi" }, new Branch { Name = "Lahore" });
        var (it, finance) = (new Department { Name = "IT" }, new Department { Name = "Finance" });
        db.AddRange(officer, senior, karachi, lahore, it, finance);
        db.SaveChanges();
        var maooz = new Employee { EmployeeCode = "6004", FirstName = "Maooz", DateOfJoining = new DateOnly(2020, 1, 1), DesignationId = officer.Id, BranchId = karachi.Id, DepartmentId = it.Id };
        db.Employees.Add(maooz);
        db.SaveChanges();
        db.EmployeeSalaries.Add(new EmployeeSalary { EmployeeId = maooz.Id, EffectiveFrom = new DateOnly(2026, 6, 29), GrossSalary = 135_000 });
        db.SaveChanges();
        (_maooz, _officer, _senior, _karachi, _lahore, _it, _finance) = (maooz.Id, officer.Id, senior.Id, karachi.Id, lahore.Id, it.Id, finance.Id);
    }

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(_company));
    private static EmployeeChangeService Service(HrmsDbContext db) => new(db, new SalaryService(db));

    private async Task<decimal> GrossAsync(HrmsDbContext db, DateOnly on) => (await new SalaryService(db).CurrentAsync(_maooz, on))!.GrossSalary;

    [Fact]
    public async Task An_increment_is_a_dated_salary_revision_and_goes_in_the_service_history()
    {
        await using var db = Db();
        var (change, error) = await Service(db).SaveAsync(new EmployeeChangeInput(_maooz, EmployeeChangeType.Increment, new DateOnly(2026, 11, 1), "Annual increment", "Good year", Amount: 15_000), Today, "HR");
        Assert.Null(error);
        Assert.Equal((135_000m, 150_000m, 15_000m), (change!.OldGross!.Value, change.NewGross!.Value, change.Difference!.Value));

        await using var check = Db();
        Assert.Equal(135_000m, await GrossAsync(check, new DateOnly(2026, 10, 31)));
        Assert.Equal(150_000m, await GrossAsync(check, new DateOnly(2026, 11, 1)));
        var evt = await check.EmployeeEvents.SingleAsync();
        Assert.Equal((EmployeeEventType.Increment, "Annual increment: salary 135,000 → 150,000"), (evt.Type, evt.Summary));
    }

    [Fact]
    public async Task A_promotion_changes_the_designation_and_optionally_the_salary()
    {
        await using var db = Db();
        var (change, error) = await Service(db).SaveAsync(new EmployeeChangeInput(_maooz, EmployeeChangeType.Promotion, Today, "Promoted", "Team lead", Amount: 20_000, DesignationId: _senior), Today, "HR");
        Assert.Null(error);
        Assert.Equal(Today, change!.AppliedOn);

        await using var check = Db();
        var e = await check.Employees.SingleAsync();
        Assert.Equal(_senior, e.DesignationId);
        Assert.Equal(155_000m, await GrossAsync(check, Today));
        Assert.Equal(EmployeeEventType.Promotion, (await check.EmployeeEvents.SingleAsync()).Type);

        // A designation change alone leaves pay as it is.
        var (_, again) = await Service(check).SaveAsync(new EmployeeChangeInput(_maooz, EmployeeChangeType.DesignationChange, Today, "Retitled", "Back", DesignationId: _officer), Today, "HR");
        Assert.Null(again);
        Assert.Equal(2, await check.EmployeeSalaries.CountAsync());
    }

    [Fact]
    public async Task A_future_transfer_waits_for_its_date()
    {
        await using var db = Db();
        var service = Service(db);
        var (change, error) = await service.SaveAsync(new EmployeeChangeInput(_maooz, EmployeeChangeType.Transfer, new DateOnly(2026, 11, 1), "To Lahore", "New office",
            BranchId: _lahore, DepartmentId: _it), Today, "HR");
        Assert.Null(error);
        Assert.True(change!.IsPending);
        Assert.Null(change.NewDepartmentId); // the department isn't changing
        Assert.Equal(_karachi, (await db.Employees.SingleAsync()).BranchId);
        Assert.Empty(await db.EmployeeEvents.ToListAsync());

        // Nothing else can be recorded while it waits.
        var (_, waiting) = await service.SaveAsync(new EmployeeChangeInput(_maooz, EmployeeChangeType.Increment, Today, "Raise", "x", Amount: 1_000), Today, "HR");
        Assert.Contains("waiting", waiting);

        Assert.Equal(0, await service.ApplyDueAsync(new DateOnly(2026, 10, 31)));
        Assert.Equal(1, await service.ApplyDueAsync(new DateOnly(2026, 11, 1)));
        await using var check = Db();
        Assert.Equal(_lahore, (await check.Employees.SingleAsync()).BranchId);
        Assert.Equal("To Lahore: Karachi → Lahore", (await check.EmployeeEvents.SingleAsync()).Summary);
    }

    [Fact]
    public async Task Changes_that_cannot_apply_are_refused()
    {
        await using var db = Db();
        var service = Service(db);
        async Task<string?> Refused(EmployeeChangeInput input) => (await service.SaveAsync(input, Today, "HR")).Error;

        Assert.Contains("takes the salary to", await Refused(new(_maooz, EmployeeChangeType.Decrement, Today, "Cut", "x", Amount: 135_000)));
        Assert.Contains("amount", await Refused(new(_maooz, EmployeeChangeType.Increment, Today, "Raise", "x")));
        Assert.Contains("already Officer", await Refused(new(_maooz, EmployeeChangeType.DesignationChange, Today, "Same", "x", DesignationId: _officer)));
        Assert.Contains("both are the ones", await Refused(new(_maooz, EmployeeChangeType.Transfer, Today, "Stay", "x", BranchId: _karachi, DepartmentId: _it)));
        Assert.Contains("title", await Refused(new(_maooz, EmployeeChangeType.Increment, Today, " ", "x", Amount: 5)));
        // A revision already dated on or after the change.
        Assert.Contains("already has a revision", await Refused(new(_maooz, EmployeeChangeType.Increment, new DateOnly(2026, 6, 1), "Back-dated", "x", Amount: 5)));
        Assert.Empty(await db.EmployeeChanges.ToListAsync());
    }

    [Fact]
    public async Task Undo_takes_back_the_latest_change_unless_payroll_was_approved_on_it()
    {
        await using (var db = Db())
        {
            var (_, error) = await Service(db).SaveAsync(new EmployeeChangeInput(_maooz, EmployeeChangeType.Promotion, new DateOnly(2026, 10, 1), "Promoted", "x",
                Amount: 10_000, DesignationId: _senior), Today, "HR");
            Assert.Null(error);
        }
        await using (var db = Db())
        {
            var id = await db.EmployeeChanges.Select(c => c.Id).SingleAsync();
            Assert.Null(await Service(db).UndoAsync(id));
        }
        await using (var db = Db())
        {
            Assert.Equal(_officer, (await db.Employees.SingleAsync()).DesignationId);
            Assert.Equal(135_000m, await GrossAsync(db, Today));
            Assert.Empty(await db.EmployeeEvents.ToListAsync());
            Assert.Empty(await db.EmployeeChanges.ToListAsync());

            // Approved October payroll pays on the new salary: then it stays.
            var (change, _) = await Service(db).SaveAsync(new EmployeeChangeInput(_maooz, EmployeeChangeType.Increment, new DateOnly(2026, 10, 1), "Raise", "x", Amount: 5_000), Today, "HR");
            var run = new PayrollRun { Year = 2026, Month = 10, PeriodStart = new DateOnly(2026, 10, 1), PeriodEnd = new DateOnly(2026, 10, 31), Status = PayrollRunStatus.Approved };
            db.PayrollRuns.Add(run);
            await db.SaveChangesAsync();
            db.Payslips.Add(new Payslip { PayrollRunId = run.Id, EmployeeId = _maooz, EmployeeCode = "6004", EmployeeName = "Maooz", GrossSalary = 140_000 });
            await db.SaveChangesAsync();
            Assert.Contains("approved", await Service(db).UndoAsync(change!.Id));
        }
    }

    public void Dispose() => _connection.Dispose();
}
