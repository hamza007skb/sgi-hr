using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Expenses;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

/// <summary>Expenses → Branch imprest: given to someone at the chosen branch.</summary>
public sealed class ImprestTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company, _sialkot, _lahore, _sabar, _left;
    private static readonly DateOnly Day = new(2025, 12, 15);

    public ImprestTests()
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
        var (sialkot, lahore) = (new Branch { Name = "Sialkot" }, new Branch { Name = "Lahore" });
        db.AddRange(sialkot, lahore);
        db.SaveChanges();
        var sabar = new Employee { EmployeeCode = "16001", FirstName = "Sabar", LastName = "Salam", DateOfJoining = new DateOnly(2009, 7, 1), BranchId = sialkot.Id };
        var left = new Employee { EmployeeCode = "16002", FirstName = "Gone", DateOfJoining = new DateOnly(2010, 1, 1), BranchId = sialkot.Id, Status = EmployeeStatus.Separated };
        db.Employees.AddRange(sabar, left);
        db.SaveChanges();
        (_sialkot, _lahore, _sabar, _left) = (sialkot.Id, lahore.Id, sabar.Id, left.Id);
    }

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(_company));

    [Fact]
    public async Task An_imprest_is_kept_against_the_branch_it_was_given_at()
    {
        await using (var db = Db())
        {
            var (x, error) = await new ImprestService(db).SaveAsync(null, new ImprestInput(_sialkot, _sabar, Day, 65_000, " Imprest "), "HR");
            Assert.Null(error);
            Assert.Equal(("Imprest", "HR"), (x!.Remarks, x.RecordedBy));
        }
        await using (var db = Db())
        {
            // A later transfer doesn't move it, and it can still be edited where it was given.
            (await db.Employees.SingleAsync(e => e.Id == _sabar)).BranchId = _lahore;
            await db.SaveChangesAsync();
            var x = await db.Imprests.SingleAsync();
            var (_, error) = await new ImprestService(db).SaveAsync(x, new ImprestInput(_sialkot, _sabar, Day, 70_000, "Imprest"), "HR");
            Assert.Null(error);
        }
        await using (var check = Db())
            Assert.Equal((_sialkot, 70_000m), await check.Imprests.Select(x => ValueTuple.Create(x.BranchId, x.Amount)).SingleAsync());
    }

    [Fact]
    public async Task Imprests_that_do_not_fit_are_refused()
    {
        await using var db = Db();
        var service = new ImprestService(db);
        async Task<string?> Refused(ImprestInput input) => (await service.SaveAsync(null, input, "HR")).Error;

        Assert.Contains("isn't at Lahore", await Refused(new(_lahore, _sabar, Day, 1_000, "x")));
        Assert.Contains("has left", await Refused(new(_sialkot, _left, Day, 1_000, "x")));
        Assert.Contains("amount", await Refused(new(_sialkot, _sabar, Day, 0, "x")));
        Assert.Contains("remarks", await Refused(new(_sialkot, _sabar, Day, 1_000, "  ")));
        Assert.Contains("branch", await Refused(new(0, _sabar, Day, 1_000, "x")));
        Assert.Empty(await db.Imprests.ToListAsync());
    }

    public void Dispose() => _connection.Dispose();
}
