using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;
using Hrms.Web.Data;
using Hrms.Web.Services.Time;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Payroll;

/// <summary>
/// The payroll run lifecycle: Draft → Calculated (recalculate freely) → Approved (loan repayments
/// posted, payslips visible to staff) → Paid. An approved run can be reopened until it is paid.
/// </summary>
public class PayrollService(HrmsDbContext db, AttendanceProcessor attendance, TimeProvider time, Email.Notifier? notify = null)
{
    private const string SalaryStoppedNote = "Salary is stopped on the employee's record.";
    // As a field: a query that checks other runs can't build the list inline.
    private static readonly string[] AllScopes = [HrmsDbContext.ScopeFilter];

    /// <summary>
    /// Who a run pays, e.g. "all employees", "Lahore", "Contract employees",
    /// "Permanent and Probation employees in Lahore".
    /// </summary>
    public static string Scope(PayrollRun run) => Scope(run.Branch?.Name, run.Types);

    public static string Scope(string? branch, EmploymentType? type) => Scope(branch, type is { } t ? [t] : null);

    public static string Scope(string? branch, IReadOnlyCollection<EmploymentType>? types) =>
        (branch, types is null ? null : Employees(types)) switch
        {
            (null, null) => "all employees",
            (null, { } who) => who,
            ({ } b, null) => b,
            ({ } b, { } who) => $"{who} in {b}",
        };

    /// <summary>"Contract employees", "Permanent and Probation employees", "Permanent, Probation and Intern employees".</summary>
    public static string Employees(IReadOnlyCollection<EmploymentType> types)
    {
        var names = types.Select(t => Infrastructure.Ui.Humanize(t)).ToList();
        return (names.Count > 1 ? $"{string.Join(", ", names[..^1])} and {names[^1]}" : names.FirstOrDefault()) + " employees";
    }

    /// <summary>Whether a run pays this employee: their branch and employment type are within its scope.</summary>
    public static bool Covers(PayrollRun run, int? branchId, EmploymentType type) =>
        (run.BranchId == null || run.BranchId == branchId) && run.Pays(type);

    /// <summary>
    /// Whether this employee's pay is approved (or paid) for a month ending on or after
    /// <paramref name="date"/>: their salary, one-off amounts and loans for it are fixed. Their own
    /// payslips decide it, so approving one branch's payroll doesn't freeze another's. An approved
    /// final settlement fixes everything up to the last day the same way.
    /// </summary>
    public static async Task<bool> PayLockedAsync(HrmsDbContext db, int employeeId, DateOnly date, CancellationToken ct = default) =>
        await db.Payslips.IgnoreQueryFilters([HrmsDbContext.ScopeFilter])
            .AnyAsync(p => p.EmployeeId == employeeId && (p.PayrollRun!.Status == PayrollRunStatus.Approved || p.PayrollRun.Status == PayrollRunStatus.Paid) && p.PayrollRun.PeriodEnd >= date, ct)
        || await db.FinalSettlements.IgnoreQueryFilters([HrmsDbContext.ScopeFilter])
            .AnyAsync(s => s.EmployeeId == employeeId && s.Status != PayoutStatus.Draft && s.LeftOn >= date, ct);

    public Task<(PayrollRun? Run, string? Error)> CreateRunAsync(int year, int month, int? branchId, EmploymentType type, CancellationToken ct = default) =>
        CreateRunAsync(year, month, branchId, [type], ct);

    /// <summary>
    /// Starts a month's payroll for the whole company, or only one branch (<paramref name="branchId"/>)
    /// and/or some employment types (<paramref name="types"/>; none means all), so that, say,
    /// permanent and probation staff are paid in one run and contract staff in another. Runs in a
    /// month never cover the same people: a company-wide run takes no others, and a Permanent +
    /// Probation run can sit beside a Contract one but not an all-types or a Probation one.
    /// </summary>
    public async Task<(PayrollRun? Run, string? Error)> CreateRunAsync(int year, int month, int? branchId = null, IReadOnlyCollection<EmploymentType>? types = null, CancellationToken ct = default)
    {
        if (month is < 1 or > 12 || year is < 2000 or > 2100) return (null, "Choose a valid month.");
        var start = new DateOnly(year, month, 1);
        Branch? branch = null;
        if (branchId is not null && (branch = await db.Branches.FirstOrDefaultAsync(b => b.Id == branchId && b.IsActive, ct)) is null) return (null, "Choose the branch.");
        if (types is not null && types.Any(t => !Enum.IsDefined(t))) return (null, "Choose the employment type.");
        var mask = PayrollRun.Mask(types);
        var existing = await db.PayrollRuns.Include(r => r.Branch).Where(r => r.Year == year && r.Month == month).ToListAsync(ct);
        // Two runs share people unless they differ in a branch, or have no type in common.
        var clashes = existing.Where(r => (r.BranchId == null || branch == null || r.BranchId == branch.Id)
                                       && (r.EmploymentTypes == null || mask == null || (r.EmploymentTypes & mask) != 0)).ToList();
        var scope = Scope(branch?.Name, new PayrollRun { EmploymentTypes = mask }.Types);
        if (clashes.FirstOrDefault(r => r.BranchId == branch?.Id && r.EmploymentTypes == mask) is { } same)
            return (null, $"There is already a payroll for {Scope(same)} for {start:MMMM yyyy}.");
        // The new run would take in runs already started for smaller groups.
        if (clashes.Count > 0 && clashes.All(r => (branch == null || r.BranchId == branch.Id) && (mask == null || r.EmploymentTypes is { } theirs && (theirs & ~mask) == 0)))
            return (null, $"{start:MMMM yyyy} is already being run in parts ({string.Join(", ", clashes.Select(Scope))}), so there can't also be one for {scope}. Start a payroll for each remaining group instead.");
        if (clashes.Count > 0)
            return (null, $"There is already a payroll for {Scope(clashes[0])} for {start:MMMM yyyy}; one for {scope} would pay some of the same people.");
        if (start > (await ClockAsync(ct)).Today.AddMonths(1)) return (null, "Payroll can be started at most one month ahead.");
        var run = new PayrollRun { Year = year, Month = month, BranchId = branch?.Id, Branch = branch, EmploymentTypes = mask, PeriodStart = start, PeriodEnd = start.AddMonths(1).AddDays(-1) };
        db.PayrollRuns.Add(run);
        await db.SaveChangesAsync(ct);
        return (run, null);
    }

    public async Task<string?> CalculateAsync(int runId, string by, CancellationToken ct = default)
    {
        var run = await db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Payroll run not found.";
        if (run.IsLocked) return "This payroll is approved. Reopen it before recalculating.";

        var company = await db.Companies.SingleAsync(c => c.Id == run.CompanyId, ct);
        var clock = new CompanyClock(company, time);
        var plan = PayrollEngine.Plan(await db.PayComponents.ToListAsync(ct));
        if (!plan.IsValid) return "Fix the pay components first: " + string.Join(" ", plan.Errors);
        var taxTable = await TaxTableForAsync(run.PeriodEnd, ct);

        await ProcessAttendanceAsync(run, clock, ct);

        // Holds put on by hand carry over. A hold that came from Stop Salary doesn't: the employee's
        // record decides that afresh below, so lifting the stop releases the pay.
        var held = await db.Payslips.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Where(p => p.PayrollRunId == runId && p.Status == PayslipStatus.OnHold && (p.Message == null || !p.Message.StartsWith(SalaryStoppedNote)))
            .Select(p => p.EmployeeId).ToListAsync(ct);
        await db.Payslips.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Where(p => p.PayrollRunId == runId).ExecuteDeleteAsync(ct);

        var (employees, salaries, grades, days) = await LoadRunAsync(run, ct);
        var ids = employees.Select(e => e.Id).ToList();
        var chosen = await ChosenDeductionsAsync(runId, ct);
        var adjustments = (await db.PayrollAdjustments.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Where(a => a.Year == run.Year && a.Month == run.Month).ToListAsync(ct))
            .GroupBy(a => a.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());
        // Same order as ApproveAsync posts repayments in: oldest loan first.
        var loans = (await db.Loans.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Include(l => l.LoanType).Where(l => l.Status == LoanStatus.Active && l.StartMonth <= run.PeriodStart && ids.Contains(l.EmployeeId))
                .OrderBy(l => l.StartMonth).ThenBy(l => l.Id).ToListAsync(ct))
            .GroupBy(l => l.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());

        foreach (var e in employees)
        {
            var slip = Snapshot(new Payslip { PayrollRunId = run.Id, EmployeeId = e.Id }, e);
            var (pay, payError) = salaries.TryGetValue(e.Id, out var salary)
                ? SalaryResolution.Resolve(salary, GradeFor(salary, e, grades))
                : (null, "No salary is set for this employee.");
            if (pay is null)
            {
                (slip.Status, slip.Message) = (PayslipStatus.Error, payError);
            }
            else
            {
                // Days chosen by hand win over attendance's; with deduction switched off, nobody loses pay for attendance.
                var a = Summarise(company, run, e, days.GetValueOrDefault(e.Id) ?? []) with
                {
                    DeductDays = !run.DeductAttendance ? 0 : chosen.TryGetValue(e.Id, out var d) ? d : null
                };
                (slip.GrossSalary, slip.DaysInPeriod, slip.PayableDays, slip.DeductedDays) = (pay.Gross, a.DaysInPeriod, a.PayableDays, a.UnpaidDays);
                (slip.AbsentDays, slip.UnpaidLeaveDays, slip.LatePenaltyDays, slip.OvertimeHours) = (a.AbsentDays, a.UnpaidLeaveDays, a.LatePenaltyDays, a.OvertimeHours);
                var input = new PayInput(pay.Gross, pay.FixedAmounts, a,
                    YearsOfService(e.DateOfJoining, run.PeriodEnd), pay.GradeLevel,
                    (adjustments.GetValueOrDefault(e.Id) ?? []).Select(x => new PayAdjustment(x.Description, x.Kind, x.Amount, x.IsTaxable)).ToList(),
                    (loans.GetValueOrDefault(e.Id) ?? []).Select(l => new PayLoanDeduction(l.Id, string.IsNullOrWhiteSpace(l.LoanType?.PayslipText) ? "Loan instalment" : l.LoanType.PayslipText,
                        Math.Min(l.InstallmentAmount, l.Balance))).Where(l => l.Amount > 0).ToList(),
                    company.PayrollDecimals, pay.Scale, pay.Stage, e.AllowEobi, e.AllowProvidentFund);
                try
                {
                    var r = PayrollEngine.Calculate(plan, taxTable, input);
                    (slip.TotalEarnings, slip.TotalDeductions, slip.NetPay) = (r.TotalEarnings, r.TotalDeductions, r.NetPay);
                    (slip.EmployerContributions, slip.TaxableIncome, slip.IncomeTax) = (r.EmployerContributions, r.TaxableIncome, r.IncomeTax);
                    slip.Lines = r.Lines.Select(l => new PayslipLine
                    {
                        PayComponentId = l.ComponentId, Code = l.Code, Name = l.Name, Kind = l.Kind, Amount = l.Amount,
                        FullAmount = l.FullAmount, IsTaxable = l.IsTaxable, DisplayOrder = l.DisplayOrder
                    }).ToList();
                    var notes = r.Warnings.ToList();
                    if (e.PaymentMode == PaymentMode.BankTransfer && string.IsNullOrWhiteSpace(e.BankAccountNo) && string.IsNullOrWhiteSpace(e.Iban))
                        notes.Add("Paid by bank transfer, but no account number or IBAN is on file.");
                    if (r.NetPay < 0) slip.Status = PayslipStatus.Error;
                    slip.Message = notes.Count == 0 ? null : string.Join(" ", notes);
                }
                catch (PayrollException ex) { (slip.Status, slip.Message) = (PayslipStatus.Error, ex.Message); }
            }
            if (e.StopSalary && slip.Status == PayslipStatus.Ok)
            {
                // Worked out so the amount owed is known, but not paid until the stop is lifted.
                slip.Status = PayslipStatus.OnHold;
                slip.Message = string.Join(" ", new[] { SalaryStoppedNote, slip.Message }.Where(m => m is not null));
            }
            else if (held.Contains(e.Id) && slip.Status == PayslipStatus.Ok) slip.Status = PayslipStatus.OnHold;
            db.Payslips.Add(slip);
        }

        run.Status = PayrollRunStatus.Calculated;
        (run.CalculatedAtUtc, run.CalculatedBy) = (time.GetUtcNow().UtcDateTime, by);
        run.Notes = run.PeriodEnd > clock.Today
            ? $"Calculated before the month ended ({clock.Today:dd MMM}); absences after that date are not counted yet. Recalculate after month end."
            : null;
        await db.SaveChangesAsync(ct);
        await RefreshTotalsAsync(run, ct);
        return null;
    }

    public async Task<string?> ApproveAsync(int runId, string by, CancellationToken ct = default)
    {
        var run = await db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Payroll run not found.";
        if (run.Status != PayrollRunStatus.Calculated) return "Only a calculated payroll can be approved.";
        var errors = await db.Payslips.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).CountAsync(p => p.PayrollRunId == runId && p.Status == PayslipStatus.Error, ct);
        if (errors > 0) return $"{errors} payslip(s) have errors. Fix them or put them on hold, then recalculate.";
        // A final settlement made after this run was worked out pays the leaver's month itself.
        var settled = await db.Payslips.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Where(p => p.PayrollRunId == runId)
            .Where(p => db.FinalSettlements.IgnoreQueryFilters(AllScopes).Any(s => s.EmployeeId == p.EmployeeId && !s.SalaryPaidInPayroll && s.LeftOn >= run.PeriodStart && s.LeftOn <= run.PeriodEnd))
            .Select(p => p.EmployeeName).ToListAsync(ct);
        if (settled.Count > 0)
            return $"{string.Join(", ", settled)} {(settled.Count == 1 ? "is" : "are")} paid this month's salary in a final settlement. Recalculate, so the payroll leaves them out.";

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var today = (await ClockAsync(ct)).Today;
        var loanLines = await db.PayslipLines.Where(l => l.Code == "LOAN" && l.Payslip!.PayrollRunId == runId && l.Payslip.Status == PayslipStatus.Ok)
            .Select(l => new { l.Payslip!.EmployeeId, l.Amount }).ToListAsync(ct);
        // Instalments are recovered oldest loan first, matching the order they were deducted in.
        var loans = await db.Loans.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Where(l => l.Status == LoanStatus.Active).OrderBy(l => l.StartMonth).ThenBy(l => l.Id).ToListAsync(ct);
        foreach (var group in loanLines.GroupBy(l => l.EmployeeId))
        {
            var remaining = group.Sum(l => l.Amount);
            foreach (var loan in loans.Where(l => l.EmployeeId == group.Key && l.StartMonth <= run.PeriodStart))
            {
                if (remaining <= 0) break;
                var take = Math.Min(remaining, Math.Min(loan.InstallmentAmount, loan.Balance));
                if (take <= 0) continue;
                db.LoanRepayments.Add(new LoanRepayment { LoanId = loan.Id, PayrollRunId = run.Id, Date = run.PeriodEnd, Amount = take, Note = $"Payroll {run.PeriodStart:MMM yyyy}" });
                loan.RecoveredAmount += take;
                if (loan.Balance <= 0) loan.Status = LoanStatus.Closed;
                remaining -= take;
            }
        }
        run.Status = PayrollRunStatus.Approved;
        (run.ApprovedAtUtc, run.ApprovedBy) = (time.GetUtcNow().UtcDateTime, by);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (notify is not null) await notify.PayslipsReadyAsync(run);
        return null;
    }

    /// <summary>Back to Calculated: loan repayments from this run are reversed, payslips hidden from staff again.</summary>
    public async Task<string?> ReopenAsync(int runId, CancellationToken ct = default)
    {
        var run = await db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Payroll run not found.";
        if (run.Status == PayrollRunStatus.Paid) return "A paid payroll cannot be reopened. Correct it with adjustments in next month's payroll.";
        if (run.Status != PayrollRunStatus.Approved) return "Only an approved payroll can be reopened.";

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var repayments = await db.LoanRepayments.Include(r => r.Loan).Where(r => r.PayrollRunId == runId).ToListAsync(ct);
        foreach (var r in repayments)
        {
            r.Loan!.RecoveredAmount -= r.Amount;
            if (r.Loan.Status == LoanStatus.Closed && r.Loan.Balance > 0) r.Loan.Status = LoanStatus.Active;
            db.LoanRepayments.Remove(r);
        }
        run.Status = PayrollRunStatus.Calculated;
        (run.ApprovedAtUtc, run.ApprovedBy) = (null, null);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return null;
    }

    public async Task<string?> MarkPaidAsync(int runId, DateOnly paidOn, CancellationToken ct = default)
    {
        var run = await db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Payroll run not found.";
        if (run.Status != PayrollRunStatus.Approved) return "Approve the payroll before marking it paid.";
        (run.Status, run.PaidOn) = (PayrollRunStatus.Paid, paidOn);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> DeleteRunAsync(int runId, CancellationToken ct = default)
    {
        var run = await db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Payroll run not found.";
        if (run.IsLocked) return "An approved payroll cannot be deleted. Reopen it first.";
        db.PayrollRuns.Remove(run);
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Held payslips stay out of totals, the bank file and staff view until released.</summary>
    public async Task<string?> SetHoldAsync(int payslipId, bool hold, CancellationToken ct = default)
    {
        var slip = await db.Payslips.Include(p => p.PayrollRun).FirstOrDefaultAsync(p => p.Id == payslipId, ct);
        if (slip is null) return "Payslip not found.";
        if (slip.PayrollRun!.IsLocked) return "The payroll is approved. Reopen it to change holds.";
        if (!hold && await db.Employees.AnyAsync(e => e.Id == slip.EmployeeId && e.StopSalary, ct))
            return $"{slip.EmployeeName}'s salary is stopped on their record. Untick Stop salary there, then recalculate.";
        if (hold) slip.Status = PayslipStatus.OnHold;
        else if (slip.Status == PayslipStatus.OnHold) slip.Status = PayslipStatus.Ok;
        await db.SaveChangesAsync(ct);
        await RefreshTotalsAsync(slip.PayrollRun, ct);
        return null;
    }

    /// <summary>
    /// What a salary comes to in a full month with nothing unpaid. Shown while setting pay.
    /// <paramref name="salary"/> may be unsaved: the figures typed into a form.
    /// </summary>
    public async Task<(PayResult? Result, string? Error)> PreviewAsync(EmployeeSalary salary, int? employeeGradeId, bool eobiMember = true, bool providentFundMember = true,
        IReadOnlyList<PayLoanDeduction>? loans = null, CancellationToken ct = default)
    {
        var gradeIds = new[] { salary.GradeId, employeeGradeId }.OfType<int>().ToList();
        var grades = await db.Grades.Include(g => g.Allowances).Where(g => gradeIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, ct);
        var (pay, error) = SalaryResolution.Resolve(salary, GradeFor(salary, employeeGradeId, grades));
        if (pay is null) return (null, error);

        var company = await db.Companies.SingleAsync(c => c.Id == db.CurrentCompanyId, ct);
        var plan = PayrollEngine.Plan(await db.PayComponents.ToListAsync(ct));
        if (!plan.IsValid) return (null, string.Join(" ", plan.Errors));
        var today = new CompanyClock(company, time).Today;
        var days = company.PayrollDaysBasis == PayrollDaysBasis.Fixed30 ? 30 : DateTime.DaysInMonth(today.Year, today.Month);
        try
        {
            return (PayrollEngine.Calculate(plan, await TaxTableForAsync(today, ct),
                new PayInput(pay.Gross, pay.FixedAmounts, PayAttendance.FullMonth(days), GradeLevel: pay.GradeLevel, Decimals: company.PayrollDecimals,
                    Scale: pay.Scale, Stage: pay.Stage, EobiMember: eobiMember, ProvidentFundMember: providentFundMember, Loans: loans)), null);
        }
        catch (PayrollException ex) { return (null, ex.Message); }
    }

    /// <summary>
    /// Each employee's total salary for a full month with nothing unpaid, on a date: what the Salary
    /// tab shows as Total Salary. Employees with no salary by then, or whose pay can't be worked out,
    /// are left out.
    /// </summary>
    public async Task<Dictionary<int, decimal>> TotalSalariesAsync(IReadOnlyCollection<int> employeeIds, DateOnly on, CancellationToken ct = default) =>
        (await FullMonthPayAsync(employeeIds, on, ct)).ToDictionary(x => x.Key, x => x.Value.TotalEarnings);

    /// <summary>Each employee's pay for a full month with nothing unpaid, on a date, component by component. Left out as in <see cref="TotalSalariesAsync"/>.</summary>
    public async Task<Dictionary<int, PayResult>> FullMonthPayAsync(IReadOnlyCollection<int> employeeIds, DateOnly on, CancellationToken ct = default)
    {
        var totals = new Dictionary<int, PayResult>();
        var ids = employeeIds.Distinct().ToList();
        if (ids.Count == 0) return totals;
        var salaries = (await db.EmployeeSalaries.Include(s => s.Lines).Where(s => ids.Contains(s.EmployeeId) && s.EffectiveFrom <= on).ToListAsync(ct))
            .GroupBy(s => s.EmployeeId).Select(g => g.MaxBy(s => s.EffectiveFrom)!).ToList();
        if (salaries.Count == 0) return totals;
        var employees = await db.Employees.Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var grades = await db.Grades.Include(g => g.Allowances).ToDictionaryAsync(g => g.Id, ct);
        var company = await db.Companies.SingleAsync(c => c.Id == db.CurrentCompanyId, ct);
        var plan = PayrollEngine.Plan(await db.PayComponents.ToListAsync(ct));
        if (!plan.IsValid) return totals;
        var table = await TaxTableForAsync(on, ct);
        var days = company.PayrollDaysBasis == PayrollDaysBasis.Fixed30 ? 30 : DateTime.DaysInMonth(on.Year, on.Month);
        foreach (var s in salaries)
        {
            if (!employees.TryGetValue(s.EmployeeId, out var e)) continue;
            var (pay, _) = SalaryResolution.Resolve(s, GradeFor(s, e, grades));
            if (pay is null) continue;
            try
            {
                totals[e.Id] = PayrollEngine.Calculate(plan, table, new PayInput(pay.Gross, pay.FixedAmounts, PayAttendance.FullMonth(days), GradeLevel: pay.GradeLevel,
                    Decimals: company.PayrollDecimals, Scale: pay.Scale, Stage: pay.Stage, EobiMember: e.AllowEobi, ProvidentFundMember: e.AllowProvidentFund));
            }
            catch (PayrollException) { }
        }
        return totals;
    }

    /// <summary>
    /// A leaver's pay for the month of their last day, worked out as that month's payroll would: the
    /// salary in force, attendance to the last day (or <paramref name="unpaidDays"/> chosen by hand)
    /// and the month's one-off amounts. Loans are left out: the final settlement recovers them in full.
    /// </summary>
    public async Task<(PayResult? Result, PayAttendance? Attendance, string? Error)> LastMonthPayAsync(Employee e, decimal? unpaidDays, CancellationToken ct = default)
    {
        if (e.DateOfLeaving is not { } left) return (null, null, "The employee has no last working day.");
        var start = new DateOnly(left.Year, left.Month, 1);
        // Never saved: it only gives the month to the same helpers a payroll run uses.
        var run = new PayrollRun { CompanyId = e.CompanyId, Year = left.Year, Month = left.Month, PeriodStart = start, PeriodEnd = start.AddMonths(1).AddDays(-1) };
        var company = await db.Companies.SingleAsync(c => c.Id == e.CompanyId, ct);
        var plan = PayrollEngine.Plan(await db.PayComponents.ToListAsync(ct));
        if (!plan.IsValid) return (null, null, "Fix the pay components first: " + string.Join(" ", plan.Errors));
        var clock = new CompanyClock(company, time);
        var processedTo = left < clock.Today ? left : clock.Today;
        if (processedTo >= start) await attendance.ProcessAsync(start, processedTo, [e.Id], ct);

        var salary = await db.EmployeeSalaries.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Include(s => s.Lines)
            .Where(s => s.EmployeeId == e.Id && s.EffectiveFrom <= run.PeriodEnd).OrderByDescending(s => s.EffectiveFrom).FirstOrDefaultAsync(ct);
        if (salary is null) return (null, null, "No salary is set for this employee.");
        var grades = await db.Grades.Include(g => g.Allowances).ToDictionaryAsync(g => g.Id, ct);
        var (pay, payError) = SalaryResolution.Resolve(salary, GradeFor(salary, e, grades));
        if (pay is null) return (null, null, payError);

        var days = await db.AttendanceDays.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Include(d => d.LeaveType)
            .Where(d => d.EmployeeId == e.Id && d.Date >= start && d.Date <= run.PeriodEnd).ToListAsync(ct);
        var a = Summarise(company, run, e, days) with { DeductDays = unpaidDays };
        var adjustments = await db.PayrollAdjustments.IgnoreQueryFilters([HrmsDbContext.ScopeFilter])
            .Where(x => x.EmployeeId == e.Id && x.Year == run.Year && x.Month == run.Month).ToListAsync(ct);
        var input = new PayInput(pay.Gross, pay.FixedAmounts, a, YearsOfService(e.DateOfJoining, run.PeriodEnd), pay.GradeLevel,
            adjustments.Select(x => new PayAdjustment(x.Description, x.Kind, x.Amount, x.IsTaxable)).ToList(), [],
            company.PayrollDecimals, pay.Scale, pay.Stage, e.AllowEobi, e.AllowProvidentFund);
        try { return (PayrollEngine.Calculate(plan, await TaxTableForAsync(run.PeriodEnd, ct), input), a, null); }
        catch (PayrollException ex) { return (null, a, ex.Message); }
    }

    /// <summary>A pay-scale salary is paid on its own grade; otherwise the employee's grade only feeds GRADE_LEVEL.</summary>
    private static Grade? GradeFor(EmployeeSalary salary, Employee e, IReadOnlyDictionary<int, Grade> grades) =>
        GradeFor(salary, e.GradeId, grades);

    private static Grade? GradeFor(EmployeeSalary salary, int? employeeGradeId, IReadOnlyDictionary<int, Grade> grades) =>
        (salary.Basis == SalarySystem.PayScale ? salary.GradeId : employeeGradeId) is { } id ? grades.GetValueOrDefault(id) : null;

    public Task<TaxTable?> TaxTableForAsync(DateOnly date, CancellationToken ct = default) =>
        db.TaxTables.Include(t => t.Brackets).Where(t => t.EffectiveFrom <= date).OrderByDescending(t => t.EffectiveFrom).FirstOrDefaultAsync(ct);

    // ---- helpers -----------------------------------------------------------------------------

    /// <summary>One employee's line on the "deduct for attendance?" step before calculating.</summary>
    public record DeductionRow(Employee Employee, decimal? Gross, PayAttendance Attendance, decimal? Chosen)
    {
        /// <summary>Roughly what one day costs: monthly gross over the days in the month.</summary>
        public decimal? PerDay => Gross is { } g && Attendance.DaysInPeriod > 0 ? g / Attendance.DaysInPeriod : null;
    }

    /// <summary>
    /// What attendance says each employee in the run should lose pay for, and any figure payroll
    /// staff chose instead. Attendance is brought up to date first, as calculating does.
    /// </summary>
    public async Task<(PayrollRun? Run, List<DeductionRow> Rows, string? Error)> DeductionsAsync(int runId, CancellationToken ct = default)
    {
        var run = await db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return (null, [], "Payroll run not found.");
        if (run.IsLocked) return (run, [], "This payroll is approved. Reopen it before recalculating.");
        var company = await db.Companies.SingleAsync(c => c.Id == run.CompanyId, ct);
        await ProcessAttendanceAsync(run, new CompanyClock(company, time), ct);
        var (employees, salaries, grades, days) = await LoadRunAsync(run, ct);
        var chosen = await ChosenDeductionsAsync(runId, ct);
        var rows = employees.Select(e =>
        {
            var gross = salaries.TryGetValue(e.Id, out var salary) ? SalaryResolution.Resolve(salary, GradeFor(salary, e, grades)).Salary?.Gross : null;
            return new DeductionRow(e, gross, Summarise(company, run, e, days.GetValueOrDefault(e.Id) ?? []), chosen.TryGetValue(e.Id, out var d) ? d : null);
        }).ToList();
        return (run, rows, null);
    }

    /// <summary>
    /// Records whether this run cuts pay for attendance and, for the employees posted, how many
    /// days. A figure equal to attendance's is not stored, so it keeps following attendance.
    /// </summary>
    public async Task<string?> SetDeductionsAsync(int runId, bool deduct, IReadOnlyDictionary<int, decimal?> days, string by, CancellationToken ct = default)
    {
        var (run, rows, error) = await DeductionsAsync(runId, ct);
        if (error is not null) return error;
        foreach (var row in rows)
            if (days.GetValueOrDefault(row.Employee.Id) is { } value && (value < 0 || value > row.Attendance.EmployedDays))
                return $"Days to deduct for {row.Employee.FullName} must be between 0 and {row.Attendance.EmployedDays:0.#}.";

        run!.DeductAttendance = deduct;
        var stored = await db.PayrollAttendanceDeductions.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Where(x => x.PayrollRunId == runId).ToListAsync(ct);
        foreach (var row in rows)
        {
            if (!days.TryGetValue(row.Employee.Id, out var value)) continue; // not on the page: keep what was decided before
            var existing = stored.FirstOrDefault(x => x.EmployeeId == row.Employee.Id);
            if (value is null || value == row.Attendance.AttendanceUnpaidDays)
            {
                if (existing is not null) db.PayrollAttendanceDeductions.Remove(existing);
            }
            else if (existing is null)
                db.PayrollAttendanceDeductions.Add(new PayrollAttendanceDeduction { PayrollRunId = runId, EmployeeId = row.Employee.Id, Days = value.Value, DecidedBy = by });
            else if (existing.Days != value)
                (existing.Days, existing.DecidedBy) = (value.Value, by);
        }
        await db.SaveChangesAsync(ct);
        return null;
    }

    private Task<Dictionary<int, decimal>> ChosenDeductionsAsync(int runId, CancellationToken ct) =>
        db.PayrollAttendanceDeductions.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Where(x => x.PayrollRunId == runId).ToDictionaryAsync(x => x.EmployeeId, x => x.Days, ct);

    /// <summary>Attendance must be current before pay is worked out from it.</summary>
    private async Task ProcessAttendanceAsync(PayrollRun run, CompanyClock clock, CancellationToken ct)
    {
        var processedTo = run.PeriodEnd < clock.Today ? run.PeriodEnd : clock.Today;
        if (processedTo >= run.PeriodStart) await attendance.ProcessAsync(run.PeriodStart, processedTo, null, ct);
    }

    /// <summary>
    /// Everyone employed during the run's month (in its branch, for a branch run), with the salary in
    /// force and the month's attendance. Someone already paid in another of the month's runs (moved
    /// branch after their old branch was run) is left out, so no one is paid twice, and so is a
    /// leaver whose last month their final settlement pays. Ignores data access: pay covers everyone.
    /// </summary>
    private async Task<(List<Employee> Employees, Dictionary<int, EmployeeSalary> Salaries, Dictionary<int, Grade> Grades, Dictionary<int, List<AttendanceDay>> Days)> LoadRunAsync(PayrollRun run, CancellationToken ct)
    {
        var allTypes = run.EmploymentTypes == null;
        var types = run.Types ?? [];
        var employees = await db.Employees.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Include(e => e.Department).Include(e => e.Designation).Include(e => e.Branch).Include(e => e.Grade)
            .Where(e => e.DateOfJoining <= run.PeriodEnd && (e.DateOfLeaving == null || e.DateOfLeaving >= run.PeriodStart))
            .Where(e => run.BranchId == null || e.BranchId == run.BranchId)
            .Where(e => allTypes || types.Contains(e.EmploymentType))
            .Where(e => !db.Payslips.IgnoreQueryFilters(AllScopes)
                .Any(p => p.EmployeeId == e.Id && p.PayrollRunId != run.Id && p.PayrollRun!.Year == run.Year && p.PayrollRun.Month == run.Month))
            .Where(e => !db.FinalSettlements.IgnoreQueryFilters(AllScopes)
                .Any(s => s.EmployeeId == e.Id && !s.SalaryPaidInPayroll && s.LeftOn >= run.PeriodStart && s.LeftOn <= run.PeriodEnd))
            .OrderBy(e => e.EmployeeCode).ToListAsync(ct);
        var ids = employees.Select(e => e.Id).ToList();
        var salaries = (await db.EmployeeSalaries.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Include(s => s.Lines)
                .Where(s => ids.Contains(s.EmployeeId) && s.EffectiveFrom <= run.PeriodEnd).ToListAsync(ct))
            .GroupBy(s => s.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.EffectiveFrom).First());
        var grades = await db.Grades.Include(g => g.Allowances).ToDictionaryAsync(g => g.Id, ct);
        var days = (await db.AttendanceDays.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Include(d => d.LeaveType)
                .Where(d => ids.Contains(d.EmployeeId) && d.Date >= run.PeriodStart && d.Date <= run.PeriodEnd).ToListAsync(ct))
            .GroupBy(d => d.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());
        return (employees, salaries, grades, days);
    }

    /// <summary>Turns a month of processed attendance into the figures payroll needs, applying the company's pay policy.</summary>
    public static PayAttendance Summarise(Company company, PayrollRun run, Employee e, IReadOnlyCollection<AttendanceDay> days)
    {
        var from = e.DateOfJoining > run.PeriodStart ? e.DateOfJoining : run.PeriodStart;
        var to = e.DateOfLeaving is { } left && left < run.PeriodEnd ? left : run.PeriodEnd;
        var calendarDays = run.PeriodEnd.Day;
        var employedCalendar = Math.Max(0, to.DayNumber - from.DayNumber + 1);

        decimal daysInPeriod = company.PayrollDaysBasis == PayrollDaysBasis.Fixed30 ? 30 : calendarDays;
        decimal employed = company.PayrollDaysBasis == PayrollDaysBasis.Fixed30
            ? (employedCalendar == calendarDays ? 30 : Math.Min(30, employedCalendar))
            : employedCalendar;

        var absent = days.Sum(d => d.AbsentDays);
        if (company.MissingPunchIsUnpaid) absent += days.Count(d => d.Status == AttendanceStatus.MissingPunch);
        var lates = days.Count(d => d.LateMinutes > 0);
        return new PayAttendance(
            daysInPeriod, employed,
            AbsentDays: absent,
            UnpaidLeaveDays: days.Where(d => d.LeaveType is { IsPaid: false }).Sum(d => d.LeaveDays),
            PaidLeaveDays: days.Where(d => d.LeaveType is not { IsPaid: false }).Sum(d => d.LeaveDays),
            LateDays: lates,
            LatePenaltyDays: company.LatesPerDayDeducted > 0 ? lates / company.LatesPerDayDeducted : 0,
            OvertimeHours: Math.Round(days.Sum(d => d.OvertimeMinutes) / 60m, 2),
            WorkedHours: Math.Round(days.Sum(d => d.WorkedMinutes) / 60m, 2));
    }

    private static decimal YearsOfService(DateOnly joined, DateOnly at) => Math.Max(0, Math.Round((at.DayNumber - joined.DayNumber) / 365.25m, 2));

    private static Payslip Snapshot(Payslip slip, Employee e)
    {
        (slip.EmployeeCode, slip.EmployeeName) = (e.EmployeeCode, e.FullName);
        (slip.Department, slip.Designation, slip.Branch) = (e.Department?.Name, e.Designation?.Title, e.Branch?.Name);
        (slip.PaymentMode, slip.BankName, slip.BankAccountTitle, slip.BankAccountNo, slip.Iban) = (e.PaymentMode, e.BankName, e.BankAccountTitle, e.BankAccountNo, e.Iban);
        return slip;
    }

    /// <summary>The run's totals are company-wide, so they count every payslip whatever the user's data access.</summary>
    private async Task RefreshTotalsAsync(PayrollRun run, CancellationToken ct)
    {
        var ok = db.Payslips.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Where(p => p.PayrollRunId == run.Id && p.Status == PayslipStatus.Ok);
        run.EmployeeCount = await ok.CountAsync(ct);
        run.TotalGross = await ok.SumAsync(p => p.TotalEarnings, ct);
        run.TotalDeductions = await ok.SumAsync(p => p.TotalDeductions, ct);
        run.TotalNet = await ok.SumAsync(p => p.NetPay, ct);
        run.TotalEmployerCost = run.TotalGross + await ok.SumAsync(p => p.EmployerContributions, ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task<CompanyClock> ClockAsync(CancellationToken ct) =>
        new(await db.Companies.SingleAsync(c => c.Id == db.CurrentCompanyId, ct), time);
}
