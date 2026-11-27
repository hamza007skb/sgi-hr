using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Services.Push;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hrms.Tests;

/// <summary>Each company's notifications go out with its own Firebase key, and only to its own people's phones.</summary>
public sealed class PushSettingsTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly ServiceProvider _services;
    private readonly int _acme, _globex;

    public PushSettingsTests()
    {
        _connection.Open();
        _services = new ServiceCollection().AddDbContext<HrmsDbContext>(o => o.UseSqlite(_connection)).AddHttpClient().BuildServiceProvider();
        using var db = Db();
        db.Database.EnsureCreated();
        var acme = new Company { Name = "Acme", Code = "acme", TimeZoneId = "UTC" };
        var globex = new Company { Name = "Globex", Code = "globex", TimeZoneId = "UTC" };
        db.Companies.AddRange(acme, globex);
        db.SaveChanges();
        (_acme, _globex) = (acme.Id, globex.Id);
        db.Users.AddRange(
            new ApplicationUser { Id = "u-acme", UserName = "a@acme.test", Email = "a@acme.test", FullName = "A", CompanyId = acme.Id, IsActive = true },
            new ApplicationUser { Id = "u-globex", UserName = "g@globex.test", Email = "g@globex.test", FullName = "G", CompanyId = globex.Id, IsActive = true });
        db.SaveChanges();
        db.PushDevices.AddRange(
            new PushDevice { UserId = "u-acme", Token = "token-acme" },
            new PushDevice { UserId = "u-globex", Token = "token-globex" });
        db.SaveChanges();
    }

    private HrmsDbContext Db() => new(_services.GetRequiredService<DbContextOptions<HrmsDbContext>>(), new FixedTenantContext(null));

    private PushSender Sender() => new(_services.GetRequiredService<IServiceScopeFactory>(), new EphemeralDataProtectionProvider(),
        _services.GetRequiredService<IHttpClientFactory>(), NullLogger<PushSender>.Instance);

    [Fact]
    public async Task A_company_without_its_own_key_sends_nothing()
    {
        var check = await Sender().CheckAsync(_globex);
        Assert.False(check.Ok);
        Assert.Contains("aren't set up for this company", check.Message);
        Assert.Empty(await Sender().SendAsync(_globex, ["token-globex"], "t", "b", PushRoutes.Leave));
    }

    [Fact]
    public async Task One_companys_settings_say_nothing_about_another()
    {
        await using (var db = Db())
        {
            db.PushSettings.Add(new PushSettingsRecord { CompanyId = _acme, Enabled = false, ProjectId = "acme-app" });
            await db.SaveChangesAsync();
        }
        var sender = Sender();
        Assert.Equal("No Firebase key has been saved yet.", (await sender.CheckAsync(_acme)).Message); // Acme's own row, read
        Assert.Contains("aren't set up for this company", (await sender.CheckAsync(_globex)).Message);
    }

    [Fact]
    public async Task A_notification_only_reaches_the_phones_of_its_own_company()
    {
        var dispatcher = new PushDispatcher(new PushQueue(), Sender(), _services.GetRequiredService<IServiceScopeFactory>(), NullLogger<PushDispatcher>.Instance);
        // Globex's login slipped into Acme's list: Acme's key must not be used on Globex's phone.
        Assert.Equal(1, await dispatcher.SendAsync(new PushNote(_acme, ["u-acme", "u-globex"], "t", "b", PushRoutes.Leave), default));
        Assert.Equal(1, await dispatcher.SendAsync(new PushNote(_globex, ["u-globex"], "t", "b", PushRoutes.Leave), default));
        Assert.Equal(0, await dispatcher.SendAsync(new PushNote(_globex, ["u-acme"], "t", "b", PushRoutes.Leave), default));
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }
}
