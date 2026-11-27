using Hrms.Web.Data;
using Hrms.Web.Services;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

/// <summary>The refresh tokens that keep the mobile app signed in.</summary>
public sealed class AppSessionTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly MovableClock _time = new(new DateTime(2026, 10, 22, 9, 0, 0, DateTimeKind.Utc));
    private readonly string _userId;

    public AppSessionTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<HrmsDbContext>().UseSqlite(_connection).Options;
        using var db = Db();
        db.Database.EnsureCreated();
        var user = new ApplicationUser { UserName = "sam@acme.test", Email = "sam@acme.test", SecurityStamp = "stamp-1" };
        db.Users.Add(user);
        db.SaveChanges();
        _userId = user.Id;
    }

    public void Dispose() => _connection.Dispose();

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(null)) { AuditEnabled = false };

    private async Task<string> IssueAsync()
    {
        await using var db = Db();
        return await new AppSessions(db, _time).IssueAsync(await db.Users.SingleAsync(), "Pixel 6");
    }

    private async Task<ApplicationUser?> UseAsync(string token)
    {
        await using var db = Db();
        return await new AppSessions(db, _time).UseAsync(token);
    }

    [Fact]
    public async Task A_phone_stays_signed_in_while_it_keeps_being_used()
    {
        var token = await IssueAsync();
        await using (var db = Db()) Assert.DoesNotContain(token, (await db.AppSessions.SingleAsync()).TokenHash); // only the hash is kept

        // Used every 60 days: each use slides the 90-day window on.
        for (var i = 0; i < 4; i++)
        {
            _time.Advance(TimeSpan.FromDays(60));
            Assert.Equal(_userId, (await UseAsync(token))?.Id);
        }
        Assert.Null(await UseAsync("not-a-token"));
    }

    [Fact]
    public async Task An_unused_phone_has_to_sign_in_again_after_90_days()
    {
        var token = await IssueAsync();
        _time.Advance(AppSessions.Lifetime + TimeSpan.FromMinutes(1));
        Assert.Null(await UseAsync(token));
    }

    [Fact]
    public async Task A_new_password_a_switched_off_login_or_signing_out_ends_it()
    {
        var changed = await IssueAsync();
        await using (var db = Db())
        {
            (await db.Users.SingleAsync()).SecurityStamp = "stamp-2"; // what a password change or reset does
            await db.SaveChangesAsync();
        }
        Assert.Null(await UseAsync(changed));

        var off = await IssueAsync();
        await using (var db = Db())
        {
            (await db.Users.SingleAsync()).IsActive = false;
            await db.SaveChangesAsync();
        }
        Assert.Null(await UseAsync(off));

        await using (var db = Db())
        {
            (await db.Users.SingleAsync()).IsActive = true;
            await db.SaveChangesAsync();
        }
        var signedOut = await IssueAsync();
        await using (var db = Db()) await new AppSessions(db, _time).RevokeAsync(signedOut);
        Assert.Null(await UseAsync(signedOut));
    }

    private sealed class MovableClock(DateTime start) : TimeProvider
    {
        private DateTime _now = start;
        public void Advance(TimeSpan by) => _now += by;
        public override DateTimeOffset GetUtcNow() => new(_now, TimeSpan.Zero);
    }
}
