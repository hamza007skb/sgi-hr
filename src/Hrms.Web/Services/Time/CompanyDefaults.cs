using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Time;

/// <summary>
/// The starter set every company gets: one default shift and the common leave types. Only fills
/// what is missing, so it is safe at company creation and at every startup (which is how
/// companies created before attendance existed receive them).
/// </summary>
public static class CompanyDefaults
{
    public static async Task EnsureAsync(HrmsDbContext db, CancellationToken ct = default)
    {
        if (!await db.Shifts.AnyAsync(ct))
            db.Shifts.Add(new Shift { Name = "General (09:00–18:00)", IsDefault = true });

        if (!await db.LeaveTypes.AnyAsync(ct))
            db.LeaveTypes.AddRange(
                new LeaveType { Name = "Annual leave", Code = "AL", AnnualDays = 14, Accrual = LeaveAccrual.Monthly, MaxCarryForwardDays = 7, MinServiceMonths = 3, Color = "#4f46e5", IsOptional = true },
                new LeaveType { Name = "Casual leave", Code = "CL", AnnualDays = 10, Accrual = LeaveAccrual.Upfront, Color = "#0891b2" },
                new LeaveType { Name = "Sick leave", Code = "SL", AnnualDays = 8, Accrual = LeaveAccrual.Upfront, Color = "#e11d48" },
                new LeaveType { Name = "Unpaid leave", Code = "UL", AnnualDays = 0, Accrual = LeaveAccrual.None, IsPaid = false, AllowNegativeBalance = true, Color = "#64748b", IsOptional = true });

        // A common split of gross pay. Every figure is editable; nothing here is a legal rule.
        // There is deliberately no tax table: tax law is per country and must be entered by the
        // company, and until it is, payroll warns that no tax was deducted.
        if (!await db.PayComponents.AnyAsync(ct))
            db.PayComponents.AddRange(
                new PayComponent { Code = "BASIC", Name = "Basic salary", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 60, BaseCode = "GROSS", DisplayOrder = 10 },
                new PayComponent { Code = "HOUSE_RENT", Name = "House rent allowance", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 50, BaseCode = "BASIC", DisplayOrder = 20 },
                new PayComponent { Code = "UTILITIES", Name = "Utilities allowance", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.Formula, FormulaText = "GROSS - BASIC - HOUSE_RENT", DisplayOrder = 30 },
                new PayComponent { Code = "OVERTIME", Name = "Overtime", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.Formula, FormulaText = "ROUND(OT_HOURS * GROSS / 240 * 1.5)", ProrateByAttendance = false, IsActive = false, DisplayOrder = 40 },
                new PayComponent { Code = "INCOME_TAX", Name = "Income tax", Kind = ComponentKind.Deduction, Calculation = ComponentCalculation.IncomeTax, IsTaxable = false, ProrateByAttendance = false, DisplayOrder = 100 });

        // The expenses staff commonly get a limit for. Renamed, added to or switched off under Payroll → Expense heads.
        if (!await db.ExpenseHeads.AnyAsync(ct))
            db.ExpenseHeads.AddRange(
                new ExpenseHead { Name = "Fuel", Unit = ExpenseUnit.Litres, DisplayOrder = 10 },
                new ExpenseHead { Name = "Fuel amount", DisplayOrder = 15 },
                new ExpenseHead { Name = "Other", DisplayOrder = 20 },
                new ExpenseHead { Name = "Entertainment", DisplayOrder = 30 },
                new ExpenseHead { Name = "Travelling", DisplayOrder = 40 },
                new ExpenseHead { Name = "Conveyance", DisplayOrder = 50 },
                new ExpenseHead { Name = "Grocery", DisplayOrder = 60 },
                new ExpenseHead { Name = "Mobile", DisplayOrder = 70 },
                new ExpenseHead { Name = "Internet", DisplayOrder = 80 },
                // One month's gross salary a financial year, and never more.
                new ExpenseHead { Name = "Medical", LimitPeriod = ExpenseLimitPeriod.Year, LimitIsGrossSalary = true, StrictLimit = true, DisplayOrder = 90 });

        // Starter loan types, no limits. Renamed, added to or switched off under Payroll → Loan types.
        if (!await db.LoanTypes.AnyAsync(ct))
            db.LoanTypes.AddRange(
                new LoanType { Name = "Loan", PayslipText = "Loan instalment", DisplayOrder = 10 },
                new LoanType { Name = "Salary advance", PayslipText = "Salary advance recovery", DisplayOrder = 20 });

        await db.SaveChangesAsync(ct);
    }
}
