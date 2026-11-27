using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Services.Email;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hrms.Tests;

/// <summary>Each company's emails go through its own mail server, never another company's or the platform's.</summary>
public sealed class EmailSettingsTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly ServiceProvider _services;
    private readonly int _own, _none;

    public EmailSettingsTests()
    {
        _connection.Open();
        _services = new ServiceCollection().AddDbContext<HrmsDbContext>(o => o.UseSqlite(_connection)).AddSingleton<ITenantContext>(new FixedTenantContext(null)).BuildServiceProvider();
        using var db = new HrmsDbContext(_services.GetRequiredService<DbContextOptions<HrmsDbContext>>(), new FixedTenantContext(null));
        db.Database.EnsureCreated();
        var own = new Company { Name = "Acme", Code = "acme", TimeZoneId = "UTC" };
        var none = new Company { Name = "Globex", Code = "globex", TimeZoneId = "UTC" };
        db.Companies.AddRange(own, none);
        db.SaveChanges();
        (_own, _none) = (own.Id, none.Id);
        db.EmailSettings.AddRange(
            new EmailSettingsRecord { CompanyId = null, Mode = EmailMode.Smtp, Host = "smtp.platform.test", FromAddress = "noreply@platform.test", FromName = "HRMS" },
            new EmailSettingsRecord { CompanyId = own.Id, Mode = EmailMode.Smtp, Host = "smtp.acme.test", Port = 465, FromAddress = "hr@acme.test", FromName = "Acme HR" });
        db.SaveChanges();
    }

    private readonly EphemeralDataProtectionProvider _protection = new();

    // As a test server's file might say: off, with every email redirected.
    private EmailSettingsStore Store(EmailMode fileMode = EmailMode.Disabled) => new(_services.GetRequiredService<IServiceScopeFactory>(), _protection,
        new Fixed(new EmailOptions { Mode = fileMode, FromName = "From file", RedirectAllTo = "dev@test.local", MaxAttempts = 3 }),
        TimeProvider.System, NullLogger<EmailSettingsStore>.Instance);

    private HrmsDbContext Db() => new(_services.GetRequiredService<DbContextOptions<HrmsDbContext>>(), new FixedTenantContext(null));

    [Fact]
    public void A_company_uses_its_own_mail_server()
    {
        var o = Store().For(_own);
        Assert.Equal(("smtp.acme.test", 465, "hr@acme.test", "Acme HR", EmailMode.Smtp, false), (o.Host, o.Port, o.FromAddress, o.FromName, o.Mode, o.NotSetUp));
        // What only the server's file should decide is left alone.
        Assert.Equal(("dev@test.local", 3), (o.RedirectAllTo, o.MaxAttempts));
    }

    [Fact]
    public async Task A_company_password_is_stored_encrypted_and_used_for_that_company_only()
    {
        var store = Store();
        await using (var db = Db())
        {
            var acme = await db.EmailSettings.SingleAsync(s => s.CompanyId == _own);
            (acme.Username, acme.ProtectedPassword) = ("hr@acme.test", store.Protector.Protect("s3cret!"));
            await db.SaveChangesAsync();
            Assert.DoesNotContain("s3cret", (await db.EmailSettings.SingleAsync(s => s.CompanyId == _own)).ProtectedPassword);
        }
        store.Changed();
        Assert.Equal(("hr@acme.test", "s3cret!"), (store.For(_own).Username, store.For(_own).Password));
        Assert.Equal("", store.For(null).Password);
        Assert.Equal("", store.For(_none).Password);
    }

    [Fact]
    public async Task Until_the_platform_row_is_saved_platform_emails_follow_the_configuration_file()
    {
        await using (var db = Db())
        {
            db.EmailSettings.Remove(await db.EmailSettings.SingleAsync(s => s.CompanyId == null));
            await db.SaveChangesAsync();
        }
        var o = Store().For(null);
        Assert.Equal((EmailMode.Disabled, "From file", false), (o.Mode, o.FromName, o.NotSetUp));
        Assert.Equal("smtp.acme.test", Store().For(_own).Host); // companies are unaffected
    }

    [Fact]
    public void A_password_that_can_no_longer_be_decrypted_reads_as_none() => Assert.Null(Store().Unprotect("not-a-protected-value"));

    [Fact]
    public void A_company_without_its_own_never_borrows_the_platforms()
    {
        var o = Store().For(_none);
        Assert.True(o.NotSetUp);
        Assert.Equal(EmailMode.Disabled, o.Mode);
        Assert.NotEqual("smtp.platform.test", o.Host);
    }

    [Fact]
    public void Platform_emails_use_the_platform_row()
    {
        var o = Store().For(null);
        Assert.Equal(("smtp.platform.test", "noreply@platform.test", false), (o.Host, o.FromAddress, o.NotSetUp));
    }

    [Fact]
    public void A_development_server_writing_to_a_folder_needs_no_setup()
    {
        var o = Store(EmailMode.Pickup).For(_none);
        Assert.Equal((EmailMode.Pickup, false), (o.Mode, o.NotSetUp));
    }

    [Fact]
    public async Task Saving_takes_effect_at_once()
    {
        var store = Store();
        Assert.True(store.For(_none).NotSetUp);
        await using (var db = new HrmsDbContext(_services.GetRequiredService<DbContextOptions<HrmsDbContext>>(), new FixedTenantContext(null)))
        {
            db.EmailSettings.Add(new EmailSettingsRecord { CompanyId = _none, Mode = EmailMode.Smtp, Host = "smtp.globex.test", FromAddress = "hr@globex.test", FromName = "Globex" });
            await db.SaveChangesAsync();
        }
        store.Changed();
        Assert.Equal("smtp.globex.test", store.For(_none).Host);
        Assert.Equal("smtp.acme.test", store.For(_own).Host);
    }

    [Fact]
    public async Task An_email_for_a_company_without_a_mail_server_says_so()
    {
        var sender = new EmailSender(Store());
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendAsync(new EmailMessage { CompanyId = _none, ToAddress = "a@b.test" }));
        Assert.Contains("isn't set up", ex.Message);
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    private sealed class Fixed(EmailOptions value) : IOptionsMonitor<EmailOptions>
    {
        public EmailOptions CurrentValue => value;
        public EmailOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<EmailOptions, string?> listener) => null;
    }
}
