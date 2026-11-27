using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.SelfService;

/// <summary>Someone celebrating today: their birthday, or <see cref="Years"/> with the company.</summary>
public sealed record Celebration(Employee Employee, CelebrationKind Kind, int Years);

/// <summary>The banners on a dashboard (Views/Shared/_Celebrations): who, the company's name, and the viewer's employee record.</summary>
public sealed record CelebrationBanners(IReadOnlyList<Celebration> Items, string Company, int? Me, DateOnly Today)
{
    /// <summary>The people of one kind for the wording, the viewer first when it's their day.</summary>
    public List<CelebrationPerson> People(CelebrationKind kind) => Items.Where(c => c.Kind == kind)
        .Select(c => new CelebrationPerson(c.Employee.FullName, c.Employee.FirstName.Trim(), c.Years, c.Employee.Id == Me)).ToList();
}

/// <summary>
/// Today's birthdays and work anniversaries across the company, shown to everyone on the
/// dashboards and in the app, whatever their data access. Only names, jobs and photos are shared;
/// a birthday never shows the year (so no ages).
/// </summary>
public class CelebrationService(HrmsDbContext db)
{
    /// <summary>
    /// Current employees whose birthday or joining day is <paramref name="today"/> (in the company's
    /// time). Someone born on 29 February celebrates on the 28th in other years; an anniversary
    /// needs at least a full year.
    /// </summary>
    public async Task<List<Celebration>> TodayAsync(DateOnly today, CancellationToken ct = default)
    {
        var (month, day) = (today.Month, today.Day);
        var leapDay = month == 2 && day == 28 && !DateTime.IsLeapYear(today.Year);
        var people = await db.AllEmployees.Include(e => e.Designation).Include(e => e.Department)
            .Where(e => e.Status != EmployeeStatus.Separated)
            .Where(e => (e.DateOfBirth != null && ((e.DateOfBirth.Value.Month == month && e.DateOfBirth.Value.Day == day)
                                                    || (leapDay && e.DateOfBirth.Value.Month == 2 && e.DateOfBirth.Value.Day == 29)))
                        || (e.DateOfJoining.Year < today.Year && ((e.DateOfJoining.Month == month && e.DateOfJoining.Day == day)
                                                    || (leapDay && e.DateOfJoining.Month == 2 && e.DateOfJoining.Day == 29))))
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName).ToListAsync(ct);

        static bool Matches(DateOnly date, int month, int day, bool leapDay) =>
            (date.Month == month && date.Day == day) || (leapDay && date.Month == 2 && date.Day == 29);
        var result = new List<Celebration>();
        foreach (var e in people)
        {
            if (e.DateOfBirth is { } born && Matches(born, month, day, leapDay)) result.Add(new(e, CelebrationKind.Birthday, 0));
            if (e.DateOfJoining.Year < today.Year && Matches(e.DateOfJoining, month, day, leapDay))
                result.Add(new(e, CelebrationKind.WorkAnniversary, today.Year - e.DateOfJoining.Year));
        }
        return result;
    }

    public static CelebrationDto ToDto(Celebration c, int? me) =>
        new(c.Employee.Id, c.Employee.FullName, c.Employee.Designation?.Title, c.Kind, c.Years, c.Employee.Id == me);
}
