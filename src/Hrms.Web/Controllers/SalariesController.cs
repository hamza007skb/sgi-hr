using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Payroll;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

[Permission(Permissions.SalariesView)]
[Route("payroll/salaries/{action=Index}/{id?}")]
public class SalariesController(HrmsDbContext db, PayrollService payroll, SalaryService salaries) : AppController
{
    public record Row(Employee Employee, EmployeeSalary? Current, EmployeeSalary? Next = null);

    /// <summary>A grade as the salary form needs it: its scale (if any) and its standard allowances.</summary>
    public record GradeOption(int Id, string Name, int Level, decimal? Minimum, decimal? Increment, decimal? Maximum, int Stages, Dictionary<int, decimal> Allowances);

    public async Task<IActionResult> Index(string? q, int? departmentId, bool missing = false)
    {
        var query = db.Employees.Include(e => e.Department).Include(e => e.Designation).Include(e => e.Grade).Where(e => e.Status != EmployeeStatus.Separated);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(e => (e.FirstName + " " + e.LastName).Contains(q) || e.EmployeeCode.Contains(q));
        if (departmentId is { } d) query = query.Where(e => e.DepartmentId == d);
        var employees = await query.OrderBy(e => e.FirstName).ToListAsync();
        var ids = employees.Select(e => e.Id).ToList();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var current = (await db.EmployeeSalaries.Include(s => s.Grade).Where(s => ids.Contains(s.EmployeeId) && s.EffectiveFrom <= today).ToListAsync())
            .GroupBy(s => s.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.EffectiveFrom).First());
        var next = (await db.EmployeeSalaries.Include(s => s.Grade).Where(s => ids.Contains(s.EmployeeId) && s.EffectiveFrom > today).ToListAsync())
            .GroupBy(s => s.EmployeeId).ToDictionary(g => g.Key, g => g.OrderBy(s => s.EffectiveFrom).First());
        var rows = employees.Select(e => new Row(e, current.GetValueOrDefault(e.Id), next.GetValueOrDefault(e.Id))).Where(r => !missing || r.Current is null).ToList();
        ViewBag.Q = q;
        ViewBag.Missing = missing;
        ViewBag.Departments = new SelectList(await db.Departments.OrderBy(x => x.Name).ToListAsync(), "Id", "Name", departmentId);
        ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        return View(rows);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var e = await db.Employees.Include(x => x.Grade).Include(x => x.Designation).FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();
        var history = await db.EmployeeSalaries.Include(s => s.Lines).ThenInclude(l => l.PayComponent).Include(s => s.Grade)
            .Where(s => s.EmployeeId == id).OrderByDescending(s => s.EffectiveFrom).ToListAsync();
        ViewBag.History = history;
        ViewBag.FixedComponents = await OwnAmountComponentsAsync(db);
        ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        ViewBag.Grades = await GradeOptionsAsync(db);
        var latest = history.FirstOrDefault();
        if (latest is not null)
        {
            var (preview, error) = await payroll.PreviewAsync(latest, e.GradeId, e.AllowEobi, e.AllowProvidentFund);
            (ViewBag.Preview, ViewBag.PreviewError) = (preview, error);
        }
        return View(e);
    }

    /// <summary>The earnings and deductions an employee can have their own figure for, in payslip order.</summary>
    public static async Task<List<PayComponent>> OwnAmountComponentsAsync(HrmsDbContext db) =>
        (await db.PayComponents.Where(c => c.IsActive && c.Kind != ComponentKind.EmployerContribution)
            .OrderBy(c => c.Kind).ThenBy(c => c.DisplayOrder).ThenBy(c => c.Code).ToListAsync())
        .Where(PayrollEngine.IsSetPerEmployee).ToList();

    /// <summary>The employee's own figures from a form, keeping only components that can have one.</summary>
    public static async Task<List<EmployeeSalaryLine>> OwnAmountLinesAsync(HrmsDbContext db, Dictionary<int, decimal?>? amounts)
    {
        var allowed = (await OwnAmountComponentsAsync(db)).Select(c => c.Id).ToHashSet();
        return (amounts ?? []).Where(kv => kv.Value is >= 0 && allowed.Contains(kv.Key))
            .Select(kv => new EmployeeSalaryLine { PayComponentId = kv.Key, Amount = kv.Value!.Value }).OrderBy(l => l.PayComponentId).ToList();
    }

    public static async Task<List<GradeOption>> GradeOptionsAsync(HrmsDbContext db) =>
        (await db.Grades.Include(g => g.Allowances).Where(g => g.IsActive).OrderBy(g => g.Level).ThenBy(g => g.Name).ToListAsync())
        .Select(g => PayScale.Of(g) is { } s
            ? new GradeOption(g.Id, g.Name, g.Level, s.Minimum, s.Increment, s.Maximum, s.Stages, g.Allowances.ToDictionary(a => a.PayComponentId, a => a.Amount))
            : new GradeOption(g.Id, g.Name, g.Level, g.MinSalary, null, g.MaxSalary, 0, []))
        .ToList();

    /// <summary>
    /// Adds a revision rather than changing the old one: past payslips stay explainable, and a
    /// future-dated revision takes effect by itself in the month it starts.
    /// </summary>
    [HttpPost, Permission(Permissions.SalariesManage)]
    public async Task<IActionResult> Revise(int id, DateOnly effectiveFrom, SalarySystem? basis, decimal? grossSalary, int? gradeId, int? stage,
        string? notes, Dictionary<int, decimal?>? fixedAmounts)
    {
        var e = await db.Employees.FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();
        var lines = await OwnAmountLinesAsync(db, fixedAmounts);
        var change = new SalaryChange(effectiveFrom, basis ?? SalarySystem.Individual, grossSalary, gradeId, stage, notes);
        if (await salaries.ReviseAsync(e, change, lines, CurrentUserName) is { } error)
        {
            Error(error);
            return RedirectToAction(nameof(Edit), new { id });
        }
        // A promotion on the pay scale moves the employee to that grade too.
        if (change.Basis == SalarySystem.PayScale && gradeId != e.GradeId && effectiveFrom <= DateOnly.FromDateTime(DateTime.Today)) e.GradeId = gradeId;
        await db.SaveChangesAsync();
        Success($"Salary saved, effective {Ui.Date(effectiveFrom)}.");
        return RedirectToAction(nameof(Edit), new { id });
    }

    /// <summary>Live breakdown while the form is being filled in.</summary>
    /// <remarks>The employee form sends its EOBI and provident fund switches as they stand on screen; otherwise the saved ones apply.</remarks>
    [HttpPost]
    public async Task<IActionResult> Preview(int id, SalarySystem? basis, decimal? grossSalary, int? gradeId, int? stage, Dictionary<int, decimal?>? fixedAmounts,
        bool? eobiMember = null, bool? providentFundMember = null)
    {
        var who = await db.Employees.Where(e => e.Id == id).Select(e => new { e.GradeId, e.AllowEobi, e.AllowProvidentFund }).FirstOrDefaultAsync();
        var draft = new EmployeeSalary
        {
            Basis = basis ?? SalarySystem.Individual, GrossSalary = grossSalary ?? 0, GradeId = gradeId, Stage = stage,
            Lines = await OwnAmountLinesAsync(db, fixedAmounts)
        };
        var (r, error) = await payroll.PreviewAsync(draft, who?.GradeId ?? gradeId,
            eobiMember ?? who?.AllowEobi ?? true, providentFundMember ?? who?.AllowProvidentFund ?? true);
        if (r is null) return BadRequest(new { error });
        return Json(new
        {
            lines = r.Lines.Select(l => new { l.ComponentId, l.Name, kind = l.Kind.ToString(), l.Amount }),
            r.TotalEarnings, r.TotalDeductions, r.NetPay, r.IncomeTax, r.TaxableIncome, r.AnnualTax, r.EmployerContributions, r.Warnings
        });
    }

    [HttpPost, Permission(Permissions.SalariesManage)]
    public async Task<IActionResult> DeleteRevision(int id)
    {
        var s = await db.EmployeeSalaries.FirstOrDefaultAsync(x => x.Id == id);
        if (s is null) return NotFound();
        if (await PayrollService.PayLockedAsync(db, s.EmployeeId, s.EffectiveFrom))
            Error("This revision has been paid on. It can't be deleted; add a new revision instead.");
        else
        {
            db.EmployeeSalaries.Remove(s);
            await db.SaveChangesAsync();
            Success("Revision deleted.");
        }
        return RedirectToAction(nameof(Edit), new { id = s.EmployeeId });
    }

    /// <summary>Everyone on a pay scale moves up one stage, e.g. the government increment on 1 December.</summary>
    [HttpPost, Permission(Permissions.SalariesManage), AllEmployees]
    public async Task<IActionResult> AnnualIncrement(DateOnly effectiveFrom)
    {
        var (granted, atMax, problems) = await salaries.GrantAnnualIncrementAsync(effectiveFrom, CurrentUserName);
        var message = $"Annual increment from {Ui.Date(effectiveFrom)}: {granted} employee{(granted == 1 ? "" : "s")} moved up one stage"
                      + (atMax > 0 ? $"; {atMax} already at the top of their scale" : "") + ".";
        if (problems.Count > 0) Error(message + " Not done: " + string.Join(" ", problems.Take(5)) + (problems.Count > 5 ? $" …and {problems.Count - 5} more." : ""));
        else Success(message);
        return RedirectToAction(nameof(Index));
    }
}

[Permission(Permissions.LoansView)]
[Route("payroll/loans/{action=Index}/{id?}")]
public class LoansController(HrmsDbContext db, ProvidentFundService fund) : AppController
{
    /// <param name="fromHistory">A provident fund loan line from imported history: the new-loan form is filled in for its instalment plan.</param>
    public async Task<IActionResult> Index(LoanStatus? status, string? search, int? fromHistory)
    {
        // PF loans in imported history that payroll isn't recovering yet: each needs an instalment plan.
        var historyLoans = await fund.HistoryLoansWithoutPlanAsync();
        ViewBag.HistoryLoans = historyLoans;
        ViewBag.FromHistory = historyLoans.FirstOrDefault(h => h.Entry.Id == fromHistory);
        var q = db.Loans.Include(l => l.Employee).Include(l => l.LoanType).Include(l => l.Repayments).AsQueryable();
        q = status is { } s ? q.Where(l => l.Status == s) : q.Where(l => l.Status == LoanStatus.Active);
        ViewBag.Total = await q.CountAsync();
        // One person's loans in a long list: by name, employee code or department.
        if ((search = search?.Trim()) is { Length: > 0 } term)
            q = q.Where(l => (l.Employee!.FirstName + " " + l.Employee.LastName).Contains(term) || l.Employee.EmployeeCode.Contains(term)
                || (l.Employee.Department != null && l.Employee.Department.Name.Contains(term)));
        ViewBag.Search = search;
        ViewBag.Status = status;
        ViewBag.LoanTypes = await db.LoanTypes.Where(t => t.IsActive).OrderBy(t => t.DisplayOrder).ThenBy(t => t.Name).ToListAsync();
        ViewBag.Employees = new SelectList(await db.Employees.Where(e => e.Status != EmployeeStatus.Separated).OrderBy(e => e.FirstName)
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")" }).ToListAsync(), "Id", "Name",
            (ViewBag.FromHistory as HistoryLoan)?.Employee.Id);
        ViewBag.Currency = (await db.Companies.SingleAsync(c => c.Id == CompanyId)).CurrencyCode;
        return View(await q.OrderByDescending(l => l.StartMonth).ToListAsync());
    }

    /// <param name="providentFundEntryId">
    /// An instalment plan for a provident fund loan from imported history: that line already took the
    /// money out of the fund, and the loan was given under the old rules, so the type's limits don't apply.
    /// </param>
    [HttpPost, Permission(Permissions.LoansManage)]
    public async Task<IActionResult> Create(int employeeId, int loanTypeId, decimal amount, decimal installmentAmount, DateOnly startMonth, string? reason, DateOnly? disbursedOn,
        int? providentFundEntryId)
    {
        var employee = await db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId && e.Status != EmployeeStatus.Separated);
        var type = await db.LoanTypes.FirstOrDefaultAsync(t => t.Id == loanTypeId && t.IsActive);
        var line = providentFundEntryId is { } entryId ? await db.ProvidentFundEntries.FirstOrDefaultAsync(x => x.Id == entryId) : null;
        var back = providentFundEntryId is null ? RedirectToAction(nameof(Index)) : RedirectToAction(nameof(Index), new { fromHistory = providentFundEntryId });
        if (employee is null) Error("Choose a current employee.");
        else if (type is null) Error("Choose the type of loan.");
        else if (amount <= 0 || installmentAmount <= 0 || installmentAmount > amount) Error("The amount and instalment must be positive, and the instalment no more than the amount.");
        else if (string.IsNullOrWhiteSpace(reason)) Error("Give a reason.");
        else if (providentFundEntryId is not null && HistoryLineProblem(line, employeeId, type) is { } wrong) Error(wrong);
        else if (providentFundEntryId is not null && await db.Loans.AnyAsync(l => l.ProvidentFundEntryId == providentFundEntryId && l.Status != LoanStatus.Cancelled))
            Error("This loan from the history already has an instalment plan.");
        else if (line is null && type.CheckLimits(amount, installmentAmount, employee.DateOfJoining, DateOnly.FromDateTime(DateTime.Today)) is { } limit) Error(limit);
        else
        {
            var start = new DateOnly(startMonth.Year, startMonth.Month, 1);
            if (await PayrollService.PayLockedAsync(db, employeeId, start))
            { Error($"Payroll for {start:MMMM yyyy} is already approved; start recovery the month after."); return back; }
            db.Loans.Add(new Loan { EmployeeId = employeeId, LoanTypeId = type.Id, Amount = amount, InstallmentAmount = installmentAmount, StartMonth = start, Reason = reason.Trim(), RecordedBy = CurrentUserName,
                DisbursedOn = line?.Date ?? disbursedOn ?? DateOnly.FromDateTime(DateTime.Today), ProvidentFundEntryId = line?.Id });
            await db.SaveChangesAsync();
            Success($"{type.Name} recorded: {Math.Ceiling(amount / installmentAmount)} monthly instalment(s) from {start:MMMM yyyy}."
                + (line is null ? "" : " It's tied to the imported history line, so the PF ledger counts the loan once."));
            return RedirectToAction(nameof(Index));
        }
        return back;
    }

    /// <summary>
    /// Ties a provident fund loan already recorded here by hand to its line in imported history, so
    /// the PF ledger stops taking the loan out of the fund twice.
    /// </summary>
    [HttpPost, Permission(Permissions.LoansManage)]
    public async Task<IActionResult> LinkHistory(int id, int providentFundEntryId)
    {
        var loan = await db.Loans.Include(l => l.LoanType).FirstOrDefaultAsync(l => l.Id == id);
        if (loan is null) return NotFound();
        var line = await db.ProvidentFundEntries.FirstOrDefaultAsync(x => x.Id == providentFundEntryId);
        if (loan.Status != LoanStatus.Active) Error("Only an active loan can be tied to the history.");
        else if (loan.ProvidentFundEntryId is not null) Error("This loan is already tied to a history line.");
        else if (HistoryLineProblem(line, loan.EmployeeId, loan.LoanType) is { } wrong) Error(wrong);
        else if (await db.Loans.AnyAsync(l => l.ProvidentFundEntryId == providentFundEntryId && l.Status != LoanStatus.Cancelled))
            Error("This loan from the history already has an instalment plan.");
        else
        {
            loan.ProvidentFundEntryId = line!.Id;
            await db.SaveChangesAsync();
            Success($"{loan.LoanType!.Name} of {Ui.Money(loan.Amount)} tied to the imported loan of {line.Date:dd/MM/yyyy}; the PF ledger now counts it once.");
        }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Why this imported line can't take an instalment plan for this employee and type, or null.</summary>
    private static string? HistoryLineProblem(ProvidentFundEntry? line, int employeeId, LoanType? type) =>
        line is null || line.Kind != ProvidentFundEntryKind.History || line.Loan <= 0 ? "That loan isn't in the imported provident fund history."
        : line.EmployeeId != employeeId ? "That loan from the history belongs to another employee."
        : type is not { FromProvidentFund: true } ? "Choose a loan type that is lent from the provident fund."
        : null;

    /// <summary>One loan: its terms, and instalment by instalment what was recovered and what is still to come.</summary>
    public async Task<IActionResult> Details(int id)
    {
        var loan = await db.Loans.Include(l => l.Employee).Include(l => l.LoanType).Include(l => l.Repayments).FirstOrDefaultAsync(l => l.Id == id);
        if (loan is null) return NotFound();
        var types = await db.LoanTypes.Where(t => t.IsActive || t.Id == loan.LoanTypeId).OrderBy(t => t.DisplayOrder).ThenBy(t => t.Name).ToListAsync();
        // Types the loan can still change to: once instalments are recovered, only ones lent from the same place
        // (a provident fund loan's repayments are in the employee's PF ledger).
        ViewBag.LoanTypes = loan.Repayments.Count == 0 ? types : types.Where(t => t.FromProvidentFund == loan.LoanType!.FromProvidentFund).ToList();
        ViewBag.Currency = (await db.Companies.SingleAsync(c => c.Id == CompanyId)).CurrencyCode;
        ViewBag.Ledger = Models.LoanLedger.Build(loan, loan.Repayments);
        return View(loan);
    }

    /// <summary>
    /// Corrects a loan's terms. The employee stays the same (cancel and record a new loan for that).
    /// Instalments already recovered stay as they are: the amount can't drop below them, and the
    /// first deduction month is fixed once one has been taken.
    /// </summary>
    [HttpPost, Permission(Permissions.LoansManage)]
    public async Task<IActionResult> Edit(int id, int loanTypeId, decimal amount, decimal installmentAmount, DateOnly startMonth, DateOnly? disbursedOn, string? reason)
    {
        var loan = await db.Loans.Include(l => l.Employee).Include(l => l.LoanType).Include(l => l.Repayments).FirstOrDefaultAsync(l => l.Id == id);
        if (loan is null) return NotFound();
        var type = loanTypeId == loan.LoanTypeId ? loan.LoanType : await db.LoanTypes.FirstOrDefaultAsync(t => t.Id == loanTypeId && t.IsActive);
        var start = new DateOnly(startMonth.Year, startMonth.Month, 1);

        var problem = CheckEdit(loan, type, amount, installmentAmount, start, reason);
        if (problem is null && type!.CheckLimits(amount, installmentAmount, loan.Employee!.DateOfJoining, loan.DisbursedOn ?? DateOnly.FromDateTime(DateTime.Today)) is { } limit
            && (amount != loan.Amount || installmentAmount != loan.InstallmentAmount || type.Id != loan.LoanTypeId))
            problem = limit;
        if (problem is null && start != loan.StartMonth && await PayrollService.PayLockedAsync(db, loan.EmployeeId, start))
            problem = $"Payroll for {start:MMMM yyyy} is already approved; start recovery the month after.";
        if (problem is not null) { Error(problem); return RedirectToAction(nameof(Details), new { id }); }

        var earliest = start < loan.StartMonth ? start : loan.StartMonth;
        loan.LoanTypeId = type!.Id;
        loan.Amount = amount;
        loan.InstallmentAmount = installmentAmount;
        loan.StartMonth = start;
        loan.DisbursedOn = disbursedOn ?? loan.DisbursedOn;
        loan.Reason = reason!.Trim();
        // Recovered in full by what was already taken: nothing more to deduct.
        if (loan.Balance <= 0) loan.Status = LoanStatus.Closed;
        await db.SaveChangesAsync();

        // A payroll already calculated with this employee used the old terms.
        Success((loan.Status == LoanStatus.Closed ? "Loan updated; what was already recovered covers it, so it is now closed." : "Loan updated.")
            + await StalePayrollNoteAsync(loan.EmployeeId, earliest));
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Why the new terms can't be saved, or null. Limits of the loan type and approved payrolls are checked separately.</summary>
    public static string? CheckEdit(Loan loan, LoanType? type, decimal amount, decimal installmentAmount, DateOnly start, string? reason)
    {
        if (loan.Status != LoanStatus.Active) return "Only an active loan can be changed.";
        if (type is null) return "Choose the type of loan.";
        if (amount <= 0 || installmentAmount <= 0 || installmentAmount > amount) return "The amount and instalment must be positive, and the instalment no more than the amount.";
        if (string.IsNullOrWhiteSpace(reason)) return "Give a reason.";
        if (amount < loan.RecoveredAmount) return $"{loan.RecoveredAmount:#,0.##} has already been recovered, so the amount can't be less than that.";
        if (loan.Repayments.Count > 0)
        {
            if (start != loan.StartMonth) return "Instalments have already been recovered, so the first deduction month can't change.";
            if (type.Id != loan.LoanTypeId && type.FromProvidentFund != loan.LoanType?.FromProvidentFund)
                return "Instalments have already been recovered, so a provident fund loan can't become another kind of loan, or the other way round.";
        }
        return null;
    }

    /// <summary>
    /// Money paid back outside payroll (cash, cheque, bank deposit) against a receipt. The whole
    /// balance settles the loan and nothing more is deducted; less is taken off the balance, and the
    /// rest is recovered as before, the monthly instalment at a time, so fewer instalments remain.
    /// </summary>
    [HttpPost, Permission(Permissions.LoansManage)]
    public async Task<IActionResult> Settle(int id, DateOnly? receiptDate, string? receiptNumber, decimal amount)
    {
        var loan = await db.Loans.Include(l => l.Repayments).FirstOrDefaultAsync(l => l.Id == id);
        if (loan is null) return NotFound();
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (CheckSettlement(loan, receiptDate, receiptNumber, amount, today) is { } problem) { Error(problem); return RedirectToAction(nameof(Details), new { id }); }

        var repayment = ApplySettlement(loan, receiptDate!.Value, receiptNumber!, amount, CurrentUserName);
        db.LoanRepayments.Add(repayment);
        await db.SaveChangesAsync();

        // A payroll already calculated for the employee still deducts the instalment worked out before.
        var stale = await StalePayrollNoteAsync(loan.EmployeeId, new DateOnly(receiptDate.Value.Year, receiptDate.Value.Month, 1));
        if (loan.Status == LoanStatus.Closed)
            Success($"{Ui.Money(amount)} received on receipt {repayment.ReceiptNumber}: the loan is settled and closed, and nothing more will be deducted from payroll." + stale);
        else
        {
            var pending = Models.LoanLedger.Build(loan, loan.Repayments).Where(r => r.Status == Models.LoanLedger.RowStatus.Pending).ToList();
            Success($"{Ui.Money(amount)} received on receipt {repayment.ReceiptNumber}. {Ui.Money(loan.Balance)} is left: {pending.Count} monthly instalment(s) from {pending[0].Date:MMMM yyyy}." + stale);
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Why this receipt can't be recorded against the loan, or null.</summary>
    public static string? CheckSettlement(Loan loan, DateOnly? receiptDate, string? receiptNumber, decimal amount, DateOnly today)
    {
        if (loan.Status != LoanStatus.Active) return "This loan is already closed.";
        if (receiptDate is not { } date) return "Enter the receipt date.";
        if (date > today) return "The receipt date can't be in the future.";
        if (loan.DisbursedOn is { } paidOut && date < paidOut) return $"The receipt date can't be before the loan was paid out ({paidOut:dd MMM yyyy}).";
        if (string.IsNullOrWhiteSpace(receiptNumber)) return "Enter the receipt number.";
        if (receiptNumber.Trim().Length > 50) return "The receipt number can be at most 50 characters.";
        if (amount <= 0) return "Enter the amount received.";
        if (amount > loan.Balance) return $"Only {loan.Balance:#,0.##} is still owed; the amount can't be more than that.";
        return null;
    }

    /// <summary>Takes the receipt off the balance, closing the loan if it clears it. The caller saves the repayment.</summary>
    public static LoanRepayment ApplySettlement(Loan loan, DateOnly receiptDate, string receiptNumber, decimal amount, string? by)
    {
        var settles = amount >= loan.Balance;
        var repayment = new LoanRepayment
        {
            LoanId = loan.Id, Loan = loan, Date = receiptDate, Amount = amount, ReceiptNumber = receiptNumber.Trim(),
            Note = $"{(settles ? "Settled" : "Paid")} outside payroll, receipt {receiptNumber.Trim()}" + (by is null ? "" : $" (recorded by {by})"),
        };
        loan.Repayments.Add(repayment);
        loan.RecoveredAmount += amount;
        if (loan.Balance <= 0) loan.Status = LoanStatus.Closed;
        return repayment;
    }

    /// <summary>Cancel a loan nothing has been recovered on (given by mistake, or never paid out).</summary>
    [HttpPost, Permission(Permissions.LoansManage)]
    public async Task<IActionResult> Close(int id, bool fromDetails = false)
    {
        var loan = await db.Loans.Include(l => l.Repayments).FirstOrDefaultAsync(l => l.Id == id);
        if (loan is null) return NotFound();
        IActionResult Back() => fromDetails ? RedirectToAction(nameof(Details), new { id }) : RedirectToAction(nameof(Index));
        if (loan.Status != LoanStatus.Active) { Error("This loan is already closed."); return Back(); }
        if (loan.Repayments.Count > 0) { Error("Instalments have been recovered on this loan, so it can't be cancelled. Settle it instead."); return Back(); }
        loan.Status = LoanStatus.Cancelled;
        await db.SaveChangesAsync();
        Success("Loan cancelled.");
        return Back();
    }

    /// <summary>" Recalculate the … payroll …" when a calculated, unapproved payroll from <paramref name="from"/> on includes the employee.</summary>
    private async Task<string> StalePayrollNoteAsync(int employeeId, DateOnly from)
    {
        var stale = await db.PayrollRuns.Where(r => r.Status == PayrollRunStatus.Calculated && r.PeriodEnd >= from && r.Payslips.Any(p => p.EmployeeId == employeeId))
            .OrderBy(r => r.PeriodStart).Select(r => r.PeriodStart).ToListAsync();
        return stale.Count == 0 ? "" : $" Recalculate the {string.Join(", ", stale.Select(d => d.ToString("MMMM yyyy")))} payroll so it picks up this change.";
    }
}
