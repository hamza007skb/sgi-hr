using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

/// <summary>
/// One company must never see or change another's data. These tests pin down both halves of
/// that guarantee: the query filter (reads) and the SaveChanges guard (writes).
/// </summary>
public sealed class TenantIsolationTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _acme, _globex, _acmeEmployee, _globexEmployee;

    public TenantIsolationTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<HrmsDbContext>().UseSqlite(_connection).Options;

        using (var platform = Context(null))
        {
            platform.Database.EnsureCreated();
            var acme = new Company { Name = "Acme", Code = "acme" };
            var globex = new Company { Name = "Globex", Code = "globex" };
            platform.Companies.AddRange(acme, globex);
            platform.SaveChanges();
            (_acme, _globex) = (acme.Id, globex.Id);
        }
        _acmeEmployee = AddEmployee(_acme, "ACM-0001", "Alice");
        _globexEmployee = AddEmployee(_globex, "GLX-0001", "Gary");
    }

    private HrmsDbContext Context(int? companyId) => new(_options, new FixedTenantContext(companyId));

    private int AddEmployee(int companyId, string code, string name)
    {
        using var db = Context(companyId);
        var e = new Employee { EmployeeCode = code, FirstName = name, DateOfJoining = new DateOnly(2024, 1, 1) };
        db.Employees.Add(e);
        db.SaveChanges();
        return e.Id;
    }

    [Fact]
    public void Queries_only_return_the_current_companys_rows()
    {
        using var db = Context(_acme);
        var names = db.Employees.Select(e => e.FirstName).ToList();
        Assert.Equal(["Alice"], names);
    }

    [Fact]
    public async Task Find_by_id_cannot_reach_another_companys_row()
    {
        await using var db = Context(_acme);
        Assert.Null(await db.Employees.FindAsync(_globexEmployee));
        Assert.Null(await db.Employees.FirstOrDefaultAsync(e => e.Id == _globexEmployee));
    }

    [Fact]
    public void No_company_context_sees_nothing()
    {
        using var db = Context(null);
        Assert.Empty(db.Employees.ToList());
    }

    [Fact]
    public void Insert_is_stamped_with_the_current_company()
    {
        var id = AddEmployee(_globex, "GLX-0002", "Grace");
        using var db = Context(_globex);
        Assert.Equal(_globex, db.Employees.Single(e => e.Id == id).CompanyId);
    }

    [Fact]
    public void Insert_into_another_company_is_refused()
    {
        using var db = Context(_acme);
        db.Employees.Add(new Employee { CompanyId = _globex, EmployeeCode = "X", FirstName = "Mallory", DateOfJoining = new DateOnly(2024, 1, 1) });
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    [Fact]
    public void Insert_without_a_company_context_is_refused()
    {
        using var db = Context(null);
        db.Employees.Add(new Employee { EmployeeCode = "X", FirstName = "Nobody", DateOfJoining = new DateOnly(2024, 1, 1) });
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    [Fact]
    public void Updating_another_companys_row_is_refused_even_when_attached_directly()
    {
        using var db = Context(_acme);
        // Simulates a forged id slipping past a lookup: attach Globex's row and try to save it.
        var forged = new Employee { Id = _globexEmployee, CompanyId = _globex, EmployeeCode = "GLX-0001", FirstName = "Hacked", DateOfJoining = new DateOnly(2024, 1, 1) };
        db.Employees.Update(forged);
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());

        using var check = Context(_globex);
        Assert.Equal("Gary", check.Employees.Single(e => e.Id == _globexEmployee).FirstName);
    }

    [Fact]
    public void Moving_a_row_to_another_company_is_refused()
    {
        using var db = Context(_acme);
        var alice = db.Employees.Single(e => e.Id == _acmeEmployee);
        alice.CompanyId = _globex;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    [Fact]
    public void Bulk_updates_are_filtered_too()
    {
        using (var db = Context(_acme))
            db.Employees.ExecuteUpdate(s => s.SetProperty(e => e.FirstName, "Renamed"));

        using var check = Context(_globex);
        Assert.Equal("Gary", check.Employees.Single().FirstName);
    }

    public void Dispose() => _connection.Dispose();
}
