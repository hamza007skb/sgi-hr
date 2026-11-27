using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Expenses;

public record ImprestInput(int BranchId, int EmployeeId, DateOnly Date, decimal Amount, string? Remarks);

/// <summary>Branch imprests: cash given to someone at a branch for its running costs.</summary>
public class ImprestService(HrmsDbContext db)
{
    /// <summary>Records a new imprest, or saves changes to <paramref name="existing"/>.</summary>
    public async Task<(Imprest? Imprest, string? Error)> SaveAsync(Imprest? existing, ImprestInput input, string by)
    {
        var branch = await db.Branches.FirstOrDefaultAsync(b => b.Id == input.BranchId);
        if (branch is null) return (null, "Choose the branch.");
        if (!branch.IsActive && existing?.BranchId != branch.Id) return (null, $"{branch.Name} is inactive.");
        var employee = await db.Employees.FirstOrDefaultAsync(e => e.Id == input.EmployeeId);
        if (employee is null) return (null, "Choose the employee.");
        // Kept as it was on a saved imprest: the person may have moved branch or left since.
        var unchanged = existing is not null && existing.EmployeeId == employee.Id && existing.BranchId == branch.Id;
        if (!unchanged)
        {
            if (employee.Status == EmployeeStatus.Separated) return (null, $"{employee.FullName} has left.");
            if (employee.BranchId != branch.Id) return (null, $"{employee.FullName} isn't at {branch.Name}.");
        }
        if (input.Amount <= 0) return (null, "Enter the amount.");
        var remarks = input.Remarks?.Trim();
        if (string.IsNullOrEmpty(remarks)) return (null, "Enter the remarks.");

        var x = existing ?? new Imprest { RecordedBy = by };
        (x.BranchId, x.EmployeeId, x.Date, x.Amount, x.Remarks) = (branch.Id, employee.Id, input.Date, Math.Round(input.Amount, 2), remarks);
        if (existing is null) db.Imprests.Add(x);
        await db.SaveChangesAsync();
        return (x, null);
    }
}
