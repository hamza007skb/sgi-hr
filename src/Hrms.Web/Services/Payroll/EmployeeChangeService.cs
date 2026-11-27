using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Payroll;

/// <summary>A change as the Salary changes form sends it. Amount is the increment or decrement; NewGross is for a revised salary.</summary>
public record EmployeeChangeInput(int EmployeeId, EmployeeChangeType Type, DateOnly EffectiveDate, string? Title, string? Description,
    decimal? Amount = null, decimal? NewGross = null, int? DesignationId = null, int? BranchId = null, int? DepartmentId = null);

/// <summary>
/// Increments, decrements, promotions, demotions, revised salaries, designation changes and
/// transfers. The salary part goes through <see cref="SalaryService"/> as a dated revision, so payroll
/// picks it up in the month it starts. The new designation, branch or department is put on the
/// employee once the effective date has come: at once when it has, otherwise by
/// <see cref="EmployeeChangeJob"/> on the day.
/// </summary>
public class EmployeeChangeService(HrmsDbContext db, SalaryService salaries)
{
    public static string Label(EmployeeChangeType type) => type switch
    {
        EmployeeChangeType.Increment => "Salary Increment",
        EmployeeChangeType.Decrement => "Salary Decrement",
        EmployeeChangeType.Promotion => "Promotion",
        EmployeeChangeType.Demotion => "Demotion",
        EmployeeChangeType.Revision => "Salary Revision",
        EmployeeChangeType.DesignationChange => "Designation Change",
        EmployeeChangeType.Transfer => "Transfer",
        _ => type.ToString()
    };

    /// <summary>The types that can change the salary (for promotions and demotions, only if an amount is given).</summary>
    public static bool ChangesPay(EmployeeChangeType type) => type is EmployeeChangeType.Increment or EmployeeChangeType.Decrement
        or EmployeeChangeType.Promotion or EmployeeChangeType.Demotion or EmployeeChangeType.Revision;

    public static bool ChangesDesignation(EmployeeChangeType type) =>
        type is EmployeeChangeType.Promotion or EmployeeChangeType.Demotion or EmployeeChangeType.DesignationChange;

    /// <summary>Checks and saves a change. Returns it, or why it was refused.</summary>
    public async Task<(EmployeeChange? Change, string? Error)> SaveAsync(EmployeeChangeInput input, DateOnly today, string by)
    {
        var e = await db.Employees.Include(x => x.Designation).Include(x => x.Branch).Include(x => x.Department).FirstOrDefaultAsync(x => x.Id == input.EmployeeId);
        if (e is null || !e.IsCurrent) return (null, "Choose a current employee.");
        if (!Enum.IsDefined(input.Type)) return (null, "Choose the type of change.");
        var title = input.Title?.Trim() ?? "";
        if (title.Length == 0) return (null, "Give the change a title.");
        if (title.Length > 150) return (null, "Keep the title to 150 characters.");
        var description = input.Description?.Trim() ?? "";
        if (description.Length == 0) return (null, "Describe the change.");
        if (description.Length > 1000) return (null, "Keep the description to 1,000 characters.");
        if (input.EffectiveDate < e.DateOfJoining) return (null, $"The change can't be dated before {e.FirstName} joined on {e.DateOfJoining:dd MMM yyyy}.");
        if (await db.EmployeeChanges.Where(c => c.EmployeeId == e.Id && c.AppliedOn == null && (c.NewDesignationId != null || c.NewBranchId != null || c.NewDepartmentId != null))
                .OrderBy(c => c.EffectiveDate).FirstOrDefaultAsync() is { } waiting)
            return (null, $"{e.FullName} already has a change waiting for {waiting.EffectiveDate:dd MMM yyyy} ({waiting.Title}). Undo it, or record this one after it has taken effect.");

        var change = new EmployeeChange { EmployeeId = e.Id, Employee = e, Type = input.Type, EffectiveDate = input.EffectiveDate, Title = title, Description = description, RecordedBy = by };

        // Position first, so a refused designation or transfer doesn't leave a salary revision behind.
        if (ChangesDesignation(input.Type))
        {
            var designation = input.DesignationId is { } did ? await db.Designations.FirstOrDefaultAsync(d => d.Id == did && d.IsActive) : null;
            if (designation is null) return (null, "Choose the new designation.");
            if (designation.Id == e.DesignationId) return (null, $"{e.FirstName} is already {designation.Title}.");
            (change.OldDesignationId, change.OldDesignation, change.NewDesignationId, change.NewDesignation) = (e.DesignationId, e.Designation, designation.Id, designation);
        }
        if (input.Type == EmployeeChangeType.Transfer)
        {
            var branch = input.BranchId is { } bid ? await db.Branches.FirstOrDefaultAsync(b => b.Id == bid && b.IsActive) : null;
            var department = input.DepartmentId is { } depId ? await db.Departments.FirstOrDefaultAsync(d => d.Id == depId && d.IsActive) : null;
            if (input.BranchId is not null && branch is null) return (null, "Choose an active branch.");
            if (input.DepartmentId is not null && department is null) return (null, "Choose an active department.");
            if (branch is not null && branch.Id != e.BranchId) (change.OldBranchId, change.OldBranch, change.NewBranchId, change.NewBranch) = (e.BranchId, e.Branch, branch.Id, branch);
            if (department is not null && department.Id != e.DepartmentId) (change.OldDepartmentId, change.OldDepartment, change.NewDepartmentId, change.NewDepartment) = (e.DepartmentId, e.Department, department.Id, department);
            if (!change.MovesPosition) return (null, $"Choose the branch or department {e.FirstName} is moving to; both are the ones they're in now.");
        }

        if (ChangesPay(input.Type))
        {
            var (newGross, oldGross, error) = await NewGrossAsync(e, input);
            if (error is not null) return (null, error);
            if (newGross is { } gross)
            {
                if (await salaries.ReviseAsync(e, new SalaryChange(input.EffectiveDate, SalarySystem.Individual, gross, null, null, title), null, by, logEvent: false) is { } refused)
                    return (null, refused);
                (change.OldGross, change.NewGross) = (oldGross, gross);
                change.EmployeeSalary = db.EmployeeSalaries.Local.Single(s => s.EmployeeId == e.Id && s.EffectiveFrom == input.EffectiveDate);
            }
        }

        if (change.MovesPosition && input.EffectiveDate <= today) Apply(change, today);
        if (!change.IsPending) change.EmployeeEvent = Event(change);
        db.EmployeeChanges.Add(change);
        await db.SaveChangesAsync();
        return (change, null);
    }

    /// <summary>
    /// The new monthly gross for a change that may alter pay, and the gross it replaces. Null new
    /// gross = the salary stays (a promotion or demotion with no amount).
    /// </summary>
    private async Task<(decimal? New, decimal? Old, string? Error)> NewGrossAsync(Employee e, EmployeeChangeInput input)
    {
        var amount = input.Amount ?? 0;
        var optional = input.Type is EmployeeChangeType.Promotion or EmployeeChangeType.Demotion;
        if (input.Type == EmployeeChangeType.Revision ? input.NewGross is not > 0 : amount < 0 || (amount == 0 && !optional))
            return (null, null, input.Type switch
            {
                EmployeeChangeType.Revision => "Enter the new monthly gross salary.",
                EmployeeChangeType.Decrement => "Enter the amount the salary goes down by.",
                _ => "Enter the amount the salary goes up by."
            });
        if (input.Type != EmployeeChangeType.Revision && amount == 0) return (null, null, null);

        if (await db.EmployeeSalaries.Where(s => s.EmployeeId == e.Id && s.EffectiveFrom >= input.EffectiveDate).OrderBy(s => s.EffectiveFrom).FirstOrDefaultAsync() is { } later)
            return (null, null, $"{e.FirstName}'s salary already has a revision from {later.EffectiveFrom:dd MMM yyyy}. Date this change after it, or remove that revision on Payroll → Salaries first.");
        var current = await salaries.CurrentAsync(e.Id, input.EffectiveDate);
        if (current is null) return (null, null, $"{e.FullName} has no salary on {input.EffectiveDate:dd MMM yyyy} to change. Set it on Payroll → Salaries first.");
        if (current.Basis == SalarySystem.PayScale)
            return (null, null, $"{e.FullName} is paid on the {current.Grade?.Name} pay scale. Change their grade and stage on Payroll → Salaries.");

        var old = current.GrossSalary;
        var gross = input.Type switch
        {
            EmployeeChangeType.Revision => input.NewGross!.Value,
            EmployeeChangeType.Decrement or EmployeeChangeType.Demotion => old - amount,
            _ => old + amount
        };
        if (gross <= 0) return (null, null, $"That takes the salary to {gross:N0}. The current gross is {old:N0}.");
        if (gross == old) return (null, null, $"The new gross is the same as the current one ({old:N0}).");
        if (gross > 1_000_000_000) return (null, null, "That salary is too large.");
        return (gross, old, null);
    }

    /// <summary>Puts the new designation, branch or department on the employee.</summary>
    private static void Apply(EmployeeChange c, DateOnly today)
    {
        var e = c.Employee!;
        if (c.NewDesignationId is { } designation) e.DesignationId = designation;
        if (c.NewBranchId is { } branch) e.BranchId = branch;
        if (c.NewDepartmentId is { } department) e.DepartmentId = department;
        c.AppliedOn = today;
    }

    /// <summary>
    /// Changes whose date has come: their designation, branch and department go on the employee, and
    /// the change goes into the service history. Run by <see cref="EmployeeChangeJob"/>.
    /// </summary>
    public async Task<int> ApplyDueAsync(DateOnly today, CancellationToken ct = default)
    {
        var due = await db.EmployeeChanges.IgnoreQueryFilters([HrmsDbContext.ScopeFilter])
            .Include(c => c.Employee).Include(c => c.OldDesignation).Include(c => c.NewDesignation).Include(c => c.OldBranch).Include(c => c.NewBranch)
            .Include(c => c.OldDepartment).Include(c => c.NewDepartment)
            .Where(c => c.AppliedOn == null && c.EffectiveDate <= today && (c.NewDesignationId != null || c.NewBranchId != null || c.NewDepartmentId != null))
            .OrderBy(c => c.EffectiveDate).ThenBy(c => c.Id).ToListAsync(ct);
        foreach (var c in due)
        {
            Apply(c, today);
            c.EmployeeEvent = Event(c);
        }
        await db.SaveChangesAsync(ct);
        return due.Count;
    }

    /// <summary>
    /// Takes back the employee's latest change: its salary revision is removed and their old
    /// designation, branch and department come back (each only if still the one the change gave).
    /// Not once payroll has been approved on the new salary.
    /// </summary>
    public async Task<string?> UndoAsync(int id)
    {
        var c = await db.EmployeeChanges.Include(x => x.Employee).Include(x => x.EmployeeSalary).Include(x => x.EmployeeEvent).FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return "That change no longer exists.";
        var e = c.Employee!;
        if (await db.EmployeeChanges.Where(x => x.EmployeeId == c.EmployeeId).MaxAsync(x => x.Id) != c.Id)
            return $"Only {e.FirstName}'s latest change can be undone. Undo the later ones first.";
        if (c.EmployeeSalary is { } revision)
        {
            if (await PayrollService.PayLockedAsync(db, c.EmployeeId, revision.EffectiveFrom))
                return "Payroll has been approved on this salary, so it can't be undone. Record a new change instead.";
            if (await db.EmployeeSalaries.AnyAsync(s => s.EmployeeId == c.EmployeeId && s.EffectiveFrom > revision.EffectiveFrom))
                return $"{e.FirstName}'s salary has a later revision on Payroll → Salaries. Remove that first.";
            db.EmployeeSalaries.Remove(revision);
        }
        if (c.AppliedOn is not null)
        {
            if (c.NewDesignationId is not null && e.DesignationId == c.NewDesignationId) e.DesignationId = c.OldDesignationId;
            if (c.NewBranchId is not null && e.BranchId == c.NewBranchId) e.BranchId = c.OldBranchId;
            if (c.NewDepartmentId is not null && e.DepartmentId == c.NewDepartmentId) e.DepartmentId = c.OldDepartmentId;
        }
        if (c.EmployeeEvent is { } evt) db.EmployeeEvents.Remove(evt);
        db.EmployeeChanges.Remove(c);
        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>The service-history entry for a change: its title, then what moved.</summary>
    private static EmployeeEvent Event(EmployeeChange c)
    {
        var summary = $"{c.Title}: {Describe(c)}";
        return new EmployeeEvent
        {
            EmployeeId = c.EmployeeId,
            Type = c.Type switch
            {
                EmployeeChangeType.Promotion => EmployeeEventType.Promotion,
                EmployeeChangeType.Demotion => EmployeeEventType.Demotion,
                EmployeeChangeType.DesignationChange => EmployeeEventType.DesignationChange,
                EmployeeChangeType.Transfer => EmployeeEventType.Transfer,
                _ => c.Difference < 0 ? EmployeeEventType.Decrement : EmployeeEventType.Increment
            },
            EffectiveDate = c.EffectiveDate, Summary = summary.Length > 300 ? summary[..300] : summary, Details = c.Description, RecordedBy = c.RecordedBy
        };
    }

    /// <summary>"Officer → Senior Officer; salary 100,000 → 120,000", from the change's loaded names.</summary>
    public static string Describe(EmployeeChange c, bool salary = true)
    {
        var parts = new List<string>();
        if (c.NewDesignationId is not null) parts.Add($"{c.OldDesignation?.Title ?? "no designation"} → {c.NewDesignation?.Title}");
        if (c.NewBranchId is not null) parts.Add($"{c.OldBranch?.Name ?? "no branch"} → {c.NewBranch?.Name}");
        if (c.NewDepartmentId is not null) parts.Add($"{c.OldDepartment?.Name ?? "no department"} → {c.NewDepartment?.Name}");
        if (salary && c.NewGross is { } gross) parts.Add($"salary {c.OldGross:N0} → {gross:N0}");
        return parts.Count == 0 ? Label(c.Type) : string.Join("; ", parts);
    }
}
