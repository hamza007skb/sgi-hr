using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.SelfService;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

public sealed class CelebrationTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company;

    public CelebrationTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<HrmsDbContext>().UseSqlite(_connection).Options;
        using (var platform = new HrmsDbContext(_options, new FixedTenantContext(null)))
        {
            platform.Database.EnsureCreated();
            var c = new Company { Name = "SGI", Code = "sgi" };
            platform.Companies.Add(c);
            platform.SaveChanges();
            _company = c.Id;
        }
        using var db = Db();
        db.Employees.AddRange(
            new Employee { EmployeeCode = "1", FirstName = "Ali", LastName = "Khan", DateOfBirth = new DateOnly(1990, 11, 16), DateOfJoining = new DateOnly(2020, 3, 1) },
            new Employee { EmployeeCode = "2", FirstName = "Sara", LastName = "Malik", DateOfBirth = new DateOnly(1992, 5, 2), DateOfJoining = new DateOnly(2021, 11, 16) },
            new Employee { EmployeeCode = "3", FirstName = "Omar", DateOfBirth = new DateOnly(1988, 11, 16), DateOfJoining = new DateOnly(2015, 1, 1), Status = EmployeeStatus.Separated },
            new Employee { EmployeeCode = "4", FirstName = "Nida", DateOfJoining = new DateOnly(2026, 11, 16) }, // joined today: no anniversary yet
            new Employee { EmployeeCode = "5", FirstName = "Bilal", DateOfBirth = new DateOnly(1996, 2, 29), DateOfJoining = new DateOnly(2024, 2, 29) });
        db.SaveChanges();
    }

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(_company));

    [Fact]
    public async Task Todays_birthdays_and_anniversaries_of_current_staff()
    {
        await using var db = Db();
        var today = await new CelebrationService(db).TodayAsync(new DateOnly(2026, 11, 16));
        Assert.Equal(["Ali Birthday 0", "Sara WorkAnniversary 5"], today.Select(c => $"{c.Employee.FirstName} {c.Kind} {c.Years}"));
    }

    [Fact]
    public async Task Someone_born_on_29_February_celebrates_on_the_28th_in_other_years()
    {
        await using var db = Db();
        var service = new CelebrationService(db);
        Assert.Equal(["Bilal Birthday 0", "Bilal WorkAnniversary 3"], (await service.TodayAsync(new DateOnly(2027, 2, 28))).Select(c => $"{c.Employee.FirstName} {c.Kind} {c.Years}"));
        Assert.Empty(await service.TodayAsync(new DateOnly(2028, 2, 28))); // a leap year has its own 29th
        Assert.Equal(2, (await service.TodayAsync(new DateOnly(2028, 2, 29))).Count);
    }

    [Fact]
    public void The_wording_speaks_to_the_person_whose_day_it_is()
    {
        var ali = new CelebrationPerson("Ali Khan", "Ali", 0, IsMe: false);
        var sara = new CelebrationPerson("Sara Malik", "Sara", 0, IsMe: true);
        var mine = CelebrationText.Birthday([ali, sara], "SGI");
        Assert.Equal(("It's your birthday!", "Happy Birthday, Sara and Ali!"), (mine.Kicker, mine.Title));
        Assert.StartsWith("Wishing you and Ali a wonderful year ahead", mine.Message);
        var theirs = CelebrationText.Birthday([ali], "SGI");
        Assert.Equal(("Birthday today", "Happy Birthday, Ali!"), (theirs.Kicker, theirs.Title));

        var five = CelebrationText.Anniversary([new CelebrationPerson("Sara Malik", "Sara", 5, false)], "SGI");
        Assert.StartsWith("Congratulations to Sara Malik on 5 years with SGI!", five.Message);
        var one = CelebrationText.Anniversary([new CelebrationPerson("Sara Malik", "Sara", 1, true)], "SGI");
        Assert.StartsWith("Congratulations on 1 year with SGI!", one.Message);
        Assert.Equal("Ali, Sara and Omar", CelebrationText.Names(["Ali", "Sara", "Omar"]));
    }

    public void Dispose() => _connection.Dispose();
}
