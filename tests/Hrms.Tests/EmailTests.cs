using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Email;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hrms.Tests;

public class EmailContentTests
{
    [Fact]
    public void Every_value_is_html_encoded()
    {
        var (html, text) = new EmailContent().Greeting("<script>alert(1)</script>").Details(("Name", "Tom & \"Jerry\""))
            .Quote("<img src=x onerror=alert(1)>").Button("Go", "https://x.test/?a=1&b=<2>").Render("Acme <Ltd>", "Hi", "footer");
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("<img src=x", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("Tom &amp; &quot;Jerry&quot;", html);
        Assert.Contains("Acme &lt;Ltd&gt;", html);
        Assert.Contains("<script>alert(1)</script>", text); // plain text is not HTML and stays readable
    }

    [Fact]
    public void Calendar_invite_is_valid_icalendar()
    {
        var ics = CalendarInvite.Build("interview-7@hrms", 0, false, new DateTime(2026, 10, 20, 6, 0, 0, DateTimeKind.Utc), new DateTime(2026, 10, 20, 6, 45, 0, DateTimeKind.Utc),
            "Interview: Ali, Khan; senior", "Board room, HO", "Line one\nLine two", "noreply@hrms.local", "Acme", [("ali@example.com", "Ali Khan")]);
        var lines = ics.Split("\r\n");
        Assert.Equal("BEGIN:VCALENDAR", lines[0]);
        Assert.Contains("METHOD:REQUEST", lines);
        Assert.Contains("DTSTART:20261020T060000Z", lines);
        Assert.Contains("DTEND:20261020T064500Z", lines);
        Assert.Contains(@"SUMMARY:Interview: Ali\, Khan\; senior", lines);
        Assert.Contains(@"DESCRIPTION:Line one\nLine two", lines);
        Assert.All(lines, l => Assert.True(System.Text.Encoding.UTF8.GetByteCount(l) <= 75, $"Line too long: {l}"));
        Assert.EndsWith("END:VCALENDAR\r\n", ics);

        var cancel = CalendarInvite.Build("interview-7@hrms", 1, true, DateTime.UtcNow, DateTime.UtcNow.AddHours(1), "x", null, "x", "a@b.c", "Acme", []);
        Assert.Contains("METHOD:CANCEL", cancel);
        Assert.Contains("STATUS:CANCELLED", cancel);
    }

    [Fact]
    public void Long_lines_are_folded_not_truncated()
    {
        var longSummary = new string('x', 200);
        var ics = CalendarInvite.Build("u", 0, false, DateTime.UtcNow, DateTime.UtcNow, longSummary, null, "d", "a@b.c", "A", []);
        var unfolded = ics.Replace("\r\n ", "");
        Assert.Contains("SUMMARY:" + longSummary, unfolded);
    }
}

public sealed class NotifierTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company, _staff, _managerless;

    public NotifierTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<HrmsDbContext>().UseSqlite(_connection).Options;
        using (var platform = new HrmsDbContext(_options, new FixedTenantContext(null)))
        {
            platform.Database.EnsureCreated();
            var c = new Company { Name = "Acme", Code = "acme", TimeZoneId = "UTC", Email = "hr@acme.test" };
            platform.Companies.Add(c);
            platform.SaveChanges();
            _company = c.Id;
            platform.Users.Add(new ApplicationUser { Id = "u-hr", UserName = "hr@acme.test", Email = "hr@acme.test", FullName = "Hana HR", CompanyId = c.Id });
            platform.SaveChanges();
        }
        using var db = Db();
        // Hana approves leave through a company role, like any HR manager.
        var hr = new AccessRole { Name = "HR manager", Permissions = Permissions.LeaveApprove };
        db.AccessRoles.Add(hr);
        db.SaveChanges();
        db.UserAccessRoles.Add(new UserAccessRole { UserId = "u-hr", AccessRoleId = hr.Id });
        db.SaveChanges();
        var manager = new Employee { EmployeeCode = "M", FirstName = "Maya", WorkEmail = "maya@acme.test", DateOfJoining = new DateOnly(2020, 1, 1) };
        db.Employees.Add(manager);
        db.SaveChanges();
        var staff = new Employee { EmployeeCode = "S", FirstName = "Sam", WorkEmail = "sam@acme.test", ReportsToId = manager.Id, DateOfJoining = new DateOnly(2020, 1, 1) };
        var alone = new Employee { EmployeeCode = "A", FirstName = "Ali", WorkEmail = "ali@acme.test", DateOfJoining = new DateOnly(2020, 1, 1) };
        db.Employees.AddRange(staff, alone);
        db.LeaveTypes.Add(new LeaveType { Name = "Casual", Code = "CL", AnnualDays = 10 });
        db.SaveChanges();
        (_staff, _managerless) = (staff.Id, alone.Id);
    }

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(_company));

    private static Notifier NotifierFor(HrmsDbContext db) => new(db, new FixedEmail(),
        new Monitor<AppOptions>(new AppOptions { BaseUrl = "https://hr.test" }), new HttpContextAccessor(), new EmailSignal(), TimeProvider.System, NullLogger<Notifier>.Instance);

    private async Task<LeaveRequest> RequestFor(HrmsDbContext db, int employeeId)
    {
        var r = new LeaveRequest { EmployeeId = employeeId, LeaveTypeId = (await db.LeaveTypes.SingleAsync()).Id, FromDate = new DateOnly(2026, 11, 2), ToDate = new DateOnly(2026, 11, 3), Days = 2, Reason = "Wedding" };
        db.LeaveRequests.Add(r);
        await db.SaveChangesAsync();
        return r;
    }

    [Fact]
    public async Task Leave_request_goes_to_the_line_manager_with_a_link()
    {
        await using var db = Db();
        await NotifierFor(db).LeaveRequestedAsync(await RequestFor(db, _staff));
        var m = await db.EmailMessages.SingleAsync();
        Assert.Equal("maya@acme.test", m.ToAddress);
        Assert.Equal(EmailCategory.LeaveRequests, m.Category);
        Assert.Contains("https://hr.test/approvals", m.HtmlBody);
        Assert.Equal("Acme HR", m.FromName); // the company's own sender name
        Assert.Equal("hr@acme.test", m.ReplyTo);
        Assert.Equal(EmailStatus.Pending, m.Status);
    }

    [Fact]
    public async Task Without_a_manager_the_request_goes_to_HR()
    {
        await using var db = Db();
        await NotifierFor(db).LeaveRequestedAsync(await RequestFor(db, _managerless));
        Assert.Equal("hr@acme.test", (await db.EmailMessages.SingleAsync()).ToAddress);
    }

    [Fact]
    public async Task A_category_the_company_switched_off_is_not_sent()
    {
        await using (var platform = new HrmsDbContext(_options, new FixedTenantContext(null)))
        {
            var c = await platform.Companies.SingleAsync();
            c.DisabledEmails = EmailCategory.LeaveRequests;
            await platform.SaveChangesAsync();
        }
        await using var db = Db();
        await NotifierFor(db).LeaveRequestedAsync(await RequestFor(db, _staff));
        Assert.Empty(await db.EmailMessages.ToListAsync());
    }

    [Fact]
    public async Task Sign_in_details_carry_the_portal_email_and_password_even_with_emails_switched_off()
    {
        await using (var platform = new HrmsDbContext(_options, new FixedTenantContext(null)))
        {
            (await platform.Companies.SingleAsync()).DisabledEmails = (EmailCategory)~0 & ~EmailCategory.Accounts;
            await platform.SaveChangesAsync();
        }
        await using var db = Db();
        var user = new ApplicationUser { Email = "new@acme.test", FullName = "Nadia New", CompanyId = _company, EmployeeId = _staff };
        await NotifierFor(db).SignInDetailsAsync(user, "Kp7m-Xq3r-Tz9w", isNew: true);
        var m = await db.EmailMessages.SingleAsync();
        Assert.Equal(("new@acme.test", EmailCategory.Accounts, "Your Acme account"), (m.ToAddress, m.Category, m.Subject));
        foreach (var part in new[] { "https://hr.test/account/login", "https://hr.test/", "new@acme.test", "Kp7m-Xq3r-Tz9w", "mobile app" })
            Assert.Contains(part, m.HtmlBody);
        Assert.Contains("Kp7m-Xq3r-Tz9w", m.TextBody);
    }

    [Fact]
    public void Temporary_passwords_meet_the_password_rules_and_differ()
    {
        var made = Enumerable.Range(0, 50).Select(_ => AccountLinks.TemporaryPassword()).ToList();
        Assert.All(made, p =>
        {
            Assert.Matches("^[A-Za-z0-9]{4}-[A-Za-z0-9]{4}-[A-Za-z0-9]{4}$", p);
            Assert.True(p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit), p);
        });
        Assert.Equal(made.Count, made.Distinct().Count());
    }

    [Fact]
    public async Task Phones_get_the_same_news_as_short_notifications_that_open_the_right_screen()
    {
        await using var db = Db();
        // Ali (no manager) has the app: give him a login.
        db.Users.Add(new ApplicationUser { Id = "u-ali", UserName = "ali@acme.test", Email = "ali@acme.test", FullName = "Ali", CompanyId = _company, EmployeeId = _managerless });
        await db.SaveChangesAsync();
        (await db.Employees.SingleAsync(e => e.Id == _managerless)).UserId = "u-ali";
        await db.SaveChangesAsync();

        var queue = new Hrms.Web.Services.Push.PushQueue();
        var notifier = new Notifier(db, new FixedEmail(), new Monitor<AppOptions>(new AppOptions { BaseUrl = "https://hr.test" }),
            new HttpContextAccessor(), new EmailSignal(), TimeProvider.System, NullLogger<Notifier>.Instance, queue);

        var request = await RequestFor(db, _managerless);
        await notifier.LeaveRequestedAsync(request);
        Assert.True(queue.TryDequeue(out var toApprover));
        Assert.Equal(["u-hr"], toApprover!.UserIds);
        Assert.Equal(_company, toApprover.CompanyId); // sent with the company's own Firebase key
        Assert.Equal(("Leave request from Ali", "approvals"), (toApprover.Title, toApprover.Route));
        Assert.Contains("2 days", toApprover.Body);

        (request.Status, request.DecidedBy) = (RequestStatus.Approved, "Hana HR");
        await notifier.LeaveDecidedAsync(request);
        Assert.True(queue.TryDequeue(out var toEmployee));
        Assert.Equal(["u-ali"], toEmployee!.UserIds);
        Assert.Equal(_company, toEmployee.CompanyId);
        Assert.Equal(("Your leave is approved", "leave"), (toEmployee.Title, toEmployee.Route));
        Assert.False(queue.TryDequeue(out _));
    }

    [Theory]
    [InlineData("""{ "type": "service_account", "project_id": "sgi-hrms", "client_email": "x@sgi-hrms.iam.gserviceaccount.com", "private_key": "-----BEGIN PRIVATE KEY-----" }""", null)]
    [InlineData("""{ "project_info": { "project_id": "sgi-hrms" }, "client": [] }""", "google-services.json")] // the app's file, uploaded by mistake
    [InlineData("not json", "isn't valid JSON")]
    public void Only_a_service_account_key_is_accepted_for_push(string json, string? error)
    {
        var (projectId, _, problem) = Hrms.Web.Services.Push.PushSender.Describe(json);
        if (error is null) Assert.Equal(("sgi-hrms", null), (projectId, problem));
        else Assert.Contains(error, problem);
    }

    public void Dispose() => _connection.Dispose();

    /// <summary>Every company sends through the same test settings.</summary>
    private sealed class FixedEmail : IEmailSettings
    {
        public EmailOptions For(int? companyId) => new() { FromName = companyId is null ? "HRMS" : "Acme HR" };
    }

    private sealed class Monitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
