using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;
using Hrms.Web.Data;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

/// <summary>Own figures for the earnings that share out the gross (basic, house rent, a balancing allowance).</summary>
public sealed class SalarySplitTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company, _employee;
    private readonly PayComponent _basic, _house, _utilities, _fuel, _overtime, _pf;

    // SGICL's set: two percentages of the gross and a balancing rule; fuel on top; overtime from attendance.
    private static List<PayComponent> Components() =>
    [
        new() { Code = "BASIC", Name = "Basic", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 66.667m, BaseCode = "GROSS" },
        new() { Code = "HOUSE_RENT", Name = "House rent", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 26.666m, BaseCode = "GROSS" },
        new() { Code = "UTILITIES", Name = "Utilities", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.Formula, FormulaText = "GROSS - BASIC - HOUSE_RENT" },
        new() { Code = "FUEL", Name = "Fuel", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.Fixed },
        new() { Code = "OVERTIME", Name = "Overtime", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.Formula, FormulaText = "ROUND(OT_HOURS * GROSS / 240 * 1.5)" },
        new() { Code = "PF", Name = "Provident fund", Kind = ComponentKind.Deduction, Calculation = ComponentCalculation.Formula, FormulaText = "UTILITIES_EARNED" },
    ];

    public SalarySplitTests()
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
        var components = Components();
        db.PayComponents.AddRange(components);
        var e = new Employee { EmployeeCode = "E1", FirstName = "Maooz", DateOfJoining = new DateOnly(2020, 1, 1) };
        db.Employees.Add(e);
        db.SaveChanges();
        _employee = e.Id;
        (_basic, _house, _utilities, _fuel, _overtime, _pf) = (components[0], components[1], components[2], components[3], components[4], components[5]);
    }

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(_company));

    [Fact]
    public void The_split_is_what_is_worked_out_from_the_gross()
    {
        var split = PayrollEngine.GrossSplit([_basic, _house, _utilities, _fuel, _overtime, _pf]);
        // Fuel is on top of the gross, overtime follows attendance, and the provident fund is a deduction.
        Assert.Equal(new[] { _basic.Id, _house.Id, _utilities.Id }.Order(), split.Order());
    }

    [Fact]
    public void A_split_through_another_earning_counts_too()
    {
        // House rent as half of basic, basic a share of the gross: both share it out.
        var basic = new PayComponent { Id = 1, Code = "BASIC", Name = "Basic", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 60, BaseCode = "GROSS" };
        var house = new PayComponent { Id = 2, Code = "HOUSE_RENT", Name = "House rent", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 50, BaseCode = "BASIC" };
        var special = new PayComponent { Id = 3, Code = "SPECIAL", Name = "Special", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.Fixed, DefaultAmount = 500 };
        Assert.Equal([1, 2], PayrollEngine.GrossSplit([basic, house, special]).Order());
    }

    [Fact]
    public async Task An_increment_moves_an_own_split_in_proportion_and_keeps_other_own_figures()
    {
        await using var db = Db();
        var salaries = new SalaryService(db);
        var e = await db.Employees.SingleAsync();
        // Set by hand on the Salary tab: basic 100,000, house rent 35,999, utilities 9,001 (gross 145,000), fuel 20,000 on top.
        Assert.Null(await salaries.ReviseAsync(e, new SalaryChange(new DateOnly(2025, 1, 1), SalarySystem.Individual, 145_000, null, null),
            [Line(_basic, 100_000), Line(_house, 35_999), Line(_utilities, 9_001), Line(_fuel, 20_000)], "HR"));
        await db.SaveChangesAsync();

        // A 10% raise from an appraisal carries the figures forward.
        Assert.Null(await salaries.ReviseAsync(e, new SalaryChange(new DateOnly(2026, 1, 1), SalarySystem.Individual, 159_500, null, null), null, "HR"));
        await db.SaveChangesAsync();
        var raised = (await salaries.CurrentAsync(_employee, new DateOnly(2026, 1, 1)))!.Lines.ToDictionary(l => l.PayComponentId, l => l.Amount);
        Assert.Equal((110_000m, 39_599m, 9_901m, 20_000m), (raised[_basic.Id], raised[_house.Id], raised[_utilities.Id], raised[_fuel.Id]));
        Assert.Equal(159_500m, raised[_basic.Id] + raised[_house.Id] + raised[_utilities.Id]);
    }

    [Fact]
    public async Task A_partial_own_split_is_left_for_the_rules()
    {
        await using var db = Db();
        var salaries = new SalaryService(db);
        var e = await db.Employees.SingleAsync();
        // Only basic set by hand: the rules work the rest out, so the raise reaches them anyway.
        Assert.Null(await salaries.ReviseAsync(e, new SalaryChange(new DateOnly(2025, 1, 1), SalarySystem.Individual, 135_000, null, null), [Line(_basic, 95_000)], "HR"));
        await db.SaveChangesAsync();
        Assert.Null(await salaries.ReviseAsync(e, new SalaryChange(new DateOnly(2026, 1, 1), SalarySystem.Individual, 148_500, null, null), null, "HR"));
        await db.SaveChangesAsync();
        Assert.Equal(95_000m, (await salaries.CurrentAsync(_employee, new DateOnly(2026, 1, 1)))!.Lines.Single().Amount);
    }

    private static EmployeeSalaryLine Line(PayComponent c, decimal amount) => new() { PayComponentId = c.Id, Amount = amount };

    public void Dispose() => _connection.Dispose();
}
