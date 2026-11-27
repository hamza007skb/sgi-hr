using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Services.Time;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Data;

/// <summary>
/// Development-only payroll setup for the Acme demo: salaries, a sample tax table, provident fund,
/// a loan, and last month's payroll already paid. The tax brackets are illustrative sample data
/// in the shape of Pakistan's salaried slabs; they are not tax advice and must be checked
/// against current law before any real use.
/// </summary>
public static class DemoPayrollData
{
    public static async Task<bool> SeedAsync(HrmsDbContext db, TimeProvider time)
    {
        if (await db.EmployeeSalaries.AnyAsync()) return false;
        var company = await db.Companies.SingleAsync(c => c.Id == db.CurrentCompanyId);
        company.LatesPerDayDeducted = 3;
        var clock = new CompanyClock(company, time);
        var today = clock.Today;

        db.TaxTables.Add(new TaxTable
        {
            Name = "Salaried individuals (sample)", EffectiveFrom = new DateOnly(2025, 7, 1),
            Notes = "Illustrative sample data. Verify every bracket against current tax law before relying on it.",
            Brackets =
            [
                new() { From = 0, To = 600_000, RatePercent = 0 },
                new() { From = 600_000, To = 1_200_000, RatePercent = 1 },
                new() { From = 1_200_000, To = 2_200_000, FixedAmount = 6_000, RatePercent = 11 },
                new() { From = 2_200_000, To = 3_200_000, FixedAmount = 116_000, RatePercent = 23 },
                new() { From = 3_200_000, To = 4_100_000, FixedAmount = 346_000, RatePercent = 30 },
                new() { From = 4_100_000, FixedAmount = 616_000, RatePercent = 35 },
            ]
        });

        var overtime = await db.PayComponents.SingleAsync(c => c.Code == "OVERTIME");
        overtime.IsActive = true;
        overtime.FormulaText = "IF(GRADE_LEVEL <= 3, ROUND(OT_HOURS * GROSS / 240 * 1.5), 0)"; // staff grades only
        var fuel = new PayComponent { Code = "FUEL", Name = "Fuel allowance", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.Fixed, ProrateByAttendance = false, IsTaxable = false, DisplayOrder = 35 };
        db.PayComponents.AddRange(
            fuel,
            new PayComponent { Code = "PF", Name = "Provident fund", Kind = ComponentKind.Deduction, Calculation = ComponentCalculation.Formula, FormulaText = "ROUND(BASIC_EARNED * 0.0833)", ProrateByAttendance = false, IsTaxable = false, DisplayOrder = 110, AppliesTo = ComponentAppliesTo.ProvidentFundMembers },
            new PayComponent { Code = "EOBI", Name = "EOBI (employee)", Kind = ComponentKind.Deduction, Calculation = ComponentCalculation.Fixed, DefaultAmount = 370, ProrateByAttendance = false, IsTaxable = false, DisplayOrder = 120, AppliesTo = ComponentAppliesTo.EobiMembers },
            new PayComponent { Code = "PF_EMPLOYER", Name = "Provident fund (employer)", Kind = ComponentKind.EmployerContribution, Calculation = ComponentCalculation.Formula, FormulaText = "PF", ProrateByAttendance = false, IsTaxable = false, DisplayOrder = 200, AppliesTo = ComponentAppliesTo.ProvidentFundMembers },
            new PayComponent { Code = "EOBI_EMPLOYER", Name = "EOBI (employer)", Kind = ComponentKind.EmployerContribution, Calculation = ComponentCalculation.Fixed, DefaultAmount = 1_850, ProrateByAttendance = false, IsTaxable = false, DisplayOrder = 210, AppliesTo = ComponentAppliesTo.EobiMembers });
        await db.SaveChangesAsync();

        var rng = new Random(11);
        var employees = await db.Employees.Include(e => e.Grade).ToListAsync();
        foreach (var e in employees)
        {
            var g = e.Grade;
            var min = g?.MinSalary ?? 50_000;
            var max = g?.MaxSalary ?? 90_000;
            var gross = Math.Round((min + (decimal)rng.NextDouble() * (max - min)) / 1000) * 1000;
            var joined = e.DateOfJoining;
            var start = joined > today.AddYears(-1) ? joined : new DateOnly(today.Year - 1, 7, 1);
            var salary = new EmployeeSalary { EmployeeId = e.Id, EffectiveFrom = start, GrossSalary = Math.Round(gross * 0.92m / 1000) * 1000, RecordedBy = "System", Notes = "Opening salary" };
            db.EmployeeSalaries.Add(salary);
            if (start < new DateOnly(today.Year, 7, 1) && joined < new DateOnly(today.Year, 1, 1))
            {
                // Annual increment in July, recorded as a second revision.
                db.EmployeeSalaries.Add(new EmployeeSalary { EmployeeId = e.Id, EffectiveFrom = new DateOnly(today.Year, 7, 1), GrossSalary = gross, RecordedBy = "System", Notes = "Annual increment",
                    Lines = (g?.Level ?? 0) >= 5 ? [new EmployeeSalaryLine { PayComponentId = fuel.Id, Amount = 15_000 }] : [] });
                db.EmployeeEvents.Add(new EmployeeEvent { EmployeeId = e.Id, Type = EmployeeEventType.Increment, EffectiveDate = new DateOnly(today.Year, 7, 1), Summary = $"Salary revised to {gross:N0}", RecordedBy = "System" });
            }
        }

        var borrower = employees.First(e => e.Status != EmployeeStatus.Separated && e.Grade?.Level <= 3);
        var lastMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        var loanType = await db.LoanTypes.OrderBy(t => t.DisplayOrder).FirstAsync();
        db.Loans.Add(new Loan { EmployeeId = borrower.Id, LoanTypeId = loanType.Id, Amount = 60_000, InstallmentAmount = 10_000, StartMonth = lastMonth, Reason = "Medical emergency", RecordedBy = "System" });
        db.PayrollAdjustments.Add(new PayrollAdjustment { EmployeeId = employees[2].Id, Year = lastMonth.Year, Month = lastMonth.Month, Kind = ComponentKind.Earning, Description = "Performance bonus", Amount = 25_000, RecordedBy = "System" });
        await db.SaveChangesAsync();

        // Last month: calculated, approved and paid, so payslips and loan recovery have history.
        var payroll = new PayrollService(db, new AttendanceProcessor(db, time), time);
        var (run, error) = await payroll.CreateRunAsync(lastMonth.Year, lastMonth.Month);
        if (run is null) throw new InvalidOperationException(error);
        if (await payroll.CalculateAsync(run.Id, "System") is { } calcError) throw new InvalidOperationException(calcError);
        // Anyone the demo left in error (e.g. no salary) is held rather than blocking approval.
        foreach (var slip in await db.Payslips.Where(p => p.PayrollRunId == run.Id && p.Status == PayslipStatus.Error).ToListAsync())
            slip.Status = PayslipStatus.OnHold;
        await db.SaveChangesAsync();
        if (await payroll.ApproveAsync(run.Id, "Acme Administrator") is { } approveError) throw new InvalidOperationException(approveError);
        await payroll.MarkPaidAsync(run.Id, run.PeriodEnd);

        // This month: started, not yet calculated.
        await payroll.CreateRunAsync(today.Year, today.Month);
        return true;
    }
}
