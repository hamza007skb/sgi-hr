using Hrms.Core.Common;
using Hrms.Core.Enums;

namespace Hrms.Core.Entities;

/// <summary>One line type on a payslip: an allowance, a deduction, tax, or an employer contribution.</summary>
public class PayComponent : TenantEntity
{
    public string Name { get; set; } = "";
    /// <summary>Upper-case identifier used in formulas, e.g. BASIC, HOUSE_RENT.</summary>
    public string Code { get; set; } = "";
    public ComponentKind Kind { get; set; }
    public ComponentCalculation Calculation { get; set; }
    /// <summary>For <see cref="ComponentCalculation.Fixed"/>: used when the employee's salary doesn't set its own figure.</summary>
    public decimal DefaultAmount { get; set; }
    /// <summary>For <see cref="ComponentCalculation.PercentOf"/>.</summary>
    public decimal Percentage { get; set; }
    /// <summary>For <see cref="ComponentCalculation.PercentOf"/>: GROSS or another component's code.</summary>
    public string? BaseCode { get; set; }
    public string? FormulaText { get; set; }
    /// <summary>Earning counts towards taxable income.</summary>
    public bool IsTaxable { get; set; } = true;
    /// <summary>Reduced in proportion to unpaid days (absence, unpaid leave). Off for things like overtime, already driven by attendance.</summary>
    public bool ProrateByAttendance { get; set; } = true;
    public int DisplayOrder { get; set; }
    /// <summary>EOBI and provident fund lines apply only to employees who are members.</summary>
    public ComponentAppliesTo AppliesTo { get; set; } = ComponentAppliesTo.Everyone;
    public bool IsActive { get; set; } = true;
}

/// <summary>Annual income-tax brackets. The table in force for a pay period is the latest one effective on or before its end.</summary>
public class TaxTable : TenantEntity
{
    public string Name { get; set; } = "";
    public DateOnly EffectiveFrom { get; set; }
    public string? Notes { get; set; }
    /// <summary>
    /// Months of pay in the tax year: a month's taxable pay × this is the annual income taxed. 12 for
    /// plain monthly pay; 16 where staff also get four bonuses of a month's pay each.
    /// </summary>
    public int IncomeMonths { get; set; } = 12;
    /// <summary>Salary months the year's tax is recovered over: each month deducts annual tax ÷ this.</summary>
    public int DeductionMonths { get; set; } = 12;
    public List<TaxBracket> Brackets { get; set; } = [];
}

/// <summary>Tax on annual income in [From, To): FixedAmount + Rate% of the part above From.</summary>
public class TaxBracket : TenantEntity
{
    public int TaxTableId { get; set; }
    public TaxTable? TaxTable { get; set; }
    public decimal From { get; set; }
    /// <summary>Null for the top bracket.</summary>
    public decimal? To { get; set; }
    public decimal FixedAmount { get; set; }
    public decimal RatePercent { get; set; }
}

/// <summary>A dated salary revision. The one in force for a period is the latest effective on or before its end.</summary>
public class EmployeeSalary : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public SalarySystem Basis { get; set; } = SalarySystem.Individual;
    /// <summary>
    /// Individual: the agreed monthly gross. Pay scale: the basic pay the scale gave when this was
    /// saved, for lists; payroll always works it out from the grade and stage.
    /// </summary>
    public decimal GrossSalary { get; set; }
    /// <summary>Pay scale only: the scale this revision is on. Kept here, not only on the employee, so a promotion is a dated change.</summary>
    public int? GradeId { get; set; }
    public Grade? Grade { get; set; }
    /// <summary>Pay scale only: increments earned on the scale (0 = the minimum).</summary>
    public int? Stage { get; set; }
    public string? Notes { get; set; }
    public string? RecordedBy { get; set; }
    /// <summary>The employee's own monthly amounts, each replacing its component's default or rule (see PayrollEngine.IsSetPerEmployee).</summary>
    public List<EmployeeSalaryLine> Lines { get; set; } = [];
}

public class EmployeeSalaryLine : TenantEntity
{
    public int EmployeeSalaryId { get; set; }
    public EmployeeSalary? EmployeeSalary { get; set; }
    public int PayComponentId { get; set; }
    public PayComponent? PayComponent { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>
/// A change to an employee's pay or position entered on Payroll → Salary changes: an increment,
/// decrement, promotion, demotion, revised salary, new designation or transfer. A salary part is
/// saved as a dated <see cref="EmployeeSalary"/> revision; the new designation, branch or department
/// is put on the employee on the effective date (straight away when that has come).
/// </summary>
public class EmployeeChange : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public EmployeeChangeType Type { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Monthly gross before and after; both null when the salary didn't change.</summary>
    public decimal? OldGross { get; set; }
    public decimal? NewGross { get; set; }
    /// <summary>The salary revision this change made, removed again if the change is undone.</summary>
    public int? EmployeeSalaryId { get; set; }
    public EmployeeSalary? EmployeeSalary { get; set; }
    public int? OldDesignationId { get; set; }
    public Designation? OldDesignation { get; set; }
    public int? NewDesignationId { get; set; }
    public Designation? NewDesignation { get; set; }
    public int? OldBranchId { get; set; }
    public Branch? OldBranch { get; set; }
    public int? NewBranchId { get; set; }
    public Branch? NewBranch { get; set; }
    public int? OldDepartmentId { get; set; }
    public Department? OldDepartment { get; set; }
    public int? NewDepartmentId { get; set; }
    public Department? NewDepartment { get; set; }
    /// <summary>When the new designation, branch or department went on the employee; null while it waits for its date.</summary>
    public DateOnly? AppliedOn { get; set; }
    /// <summary>The service-history entry written for it, removed again if the change is undone.</summary>
    public int? EmployeeEventId { get; set; }
    public EmployeeEvent? EmployeeEvent { get; set; }
    public string? RecordedBy { get; set; }

    public bool MovesPosition => NewDesignationId is not null || NewBranchId is not null || NewDepartmentId is not null;
    public bool IsPending => MovesPosition && AppliedOn is null;
    public decimal? Difference => NewGross - OldGross;
}

/// <summary>Something staff claim back, like fuel or mobile bills, and how its limit is counted.</summary>
public class ExpenseHead : TenantEntity
{
    public string Name { get; set; } = "";
    public ExpenseUnit Unit { get; set; } = ExpenseUnit.Amount;
    /// <summary>A limit per month, or per financial year (e.g. medical).</summary>
    public ExpenseLimitPeriod LimitPeriod { get; set; } = ExpenseLimitPeriod.Month;
    /// <summary>The limit is one month's gross salary, for everyone with a salary, instead of a figure set per employee.</summary>
    public bool LimitIsGrossSalary { get; set; }
    /// <summary>The limit can never be exceeded, not even with a reason.</summary>
    public bool StrictLimit { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>How much of an expense one employee may claim in its head's period (a month, or a financial year).</summary>
public class EmployeeExpenseLimit : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public int ExpenseHeadId { get; set; }
    public ExpenseHead? ExpenseHead { get; set; }
    /// <summary>Per month (or year, by the head), in the head's unit: money, or litres for fuel.</summary>
    public decimal MonthlyLimit { get; set; }
}

/// <summary>A kind of loan the company gives, such as a salary loan or a provident fund loan, with optional limits.</summary>
public class LoanType : TenantEntity
{
    public string Name { get; set; } = "";
    /// <summary>The payslip line for each instalment, e.g. "PF loan instalment".</summary>
    public string PayslipText { get; set; } = "";
    /// <summary>Largest loan of this type; null = no limit.</summary>
    public decimal? MaxAmount { get; set; }
    /// <summary>Most monthly instalments it may be repaid over; null = no limit.</summary>
    public int? MaxInstallments { get; set; }
    /// <summary>Months of service needed before an employee can have one; null = none.</summary>
    public int? MinServiceMonths { get; set; }
    /// <summary>Lent out of the employee's own provident fund: it comes off their PF balance, and each instalment goes back in.</summary>
    public bool FromProvidentFund { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Why this loan can't be given under the type's limits, or null.</summary>
    public string? CheckLimits(decimal amount, decimal installment, DateOnly joined, DateOnly on)
    {
        if (MaxAmount is { } max && amount > max) return $"A {Name} can be at most {max:N0}.";
        if (MaxInstallments is { } most && installment > 0 && Math.Ceiling(amount / installment) > most)
            return $"A {Name} must be repaid within {most} instalments: an instalment of at least {Math.Ceiling(amount / most):N0}.";
        if (MinServiceMonths is { } months && joined.AddMonths(months) > on)
            return $"A {Name} needs {months} months of service; this employee completes them on {joined.AddMonths(months):dd MMM yyyy}.";
        return null;
    }
}

public class Loan : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public int LoanTypeId { get; set; }
    public LoanType? LoanType { get; set; }
    public decimal Amount { get; set; }
    public decimal InstallmentAmount { get; set; }
    /// <summary>First month a deduction is taken, as the 1st of that month.</summary>
    public DateOnly StartMonth { get; set; }
    /// <summary>When the money was paid out; the PF ledger shows a provident fund loan on this date.</summary>
    public DateOnly? DisbursedOn { get; set; }
    /// <summary>
    /// For a provident fund loan given before HRMS: the imported ledger line it was paid out on.
    /// That line already took the money out of the fund, so the ledger shows only this loan's
    /// instalments coming back, not the loan going out a second time.
    /// </summary>
    public int? ProvidentFundEntryId { get; set; }
    public ProvidentFundEntry? ProvidentFundEntry { get; set; }
    public decimal RecoveredAmount { get; set; }
    public LoanStatus Status { get; set; } = LoanStatus.Active;
    public string Reason { get; set; } = "";
    public string? RecordedBy { get; set; }
    public List<LoanRepayment> Repayments { get; set; } = [];

    public decimal Balance => Amount - RecoveredAmount;
}

public class LoanRepayment : TenantEntity
{
    public int LoanId { get; set; }
    public Loan? Loan { get; set; }
    public int? PayrollRunId { get; set; }
    public PayrollRun? PayrollRun { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    /// <summary>The receipt given for money paid back outside payroll (cash, cheque, bank deposit).</summary>
    public string? ReceiptNumber { get; set; }
    public string? Note { get; set; }
}

/// <summary>
/// How many days to cut one employee's pay by in one run, chosen by payroll staff instead of the
/// figure attendance gives (absent + unpaid leave + late penalty). Kept with the run, so
/// recalculating keeps the decision. No row means attendance's figure.
/// </summary>
public class PayrollAttendanceDeduction : TenantEntity, IEmployeeRecord
{
    public int PayrollRunId { get; set; }
    public PayrollRun? PayrollRun { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public decimal Days { get; set; }
    public string? DecidedBy { get; set; }
}

/// <summary>A one-off amount for one employee in one month: bonus, arrears, a fine.</summary>
public class PayrollAdjustment : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public ComponentKind Kind { get; set; }
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    public bool IsTaxable { get; set; } = true;
    public string? RecordedBy { get; set; }
}

/// <summary>
/// One month's payroll: for the whole company, or only one branch and/or one employment type (say,
/// Permanent and Contract run separately). Runs in a month never cover the same people, and no one
/// is paid twice in it.
/// </summary>
public class PayrollRun : TenantEntity
{
    public int Year { get; set; }
    public int Month { get; set; }
    /// <summary>Null: everyone in the company. Otherwise only that branch's employees.</summary>
    public int? BranchId { get; set; }
    public Branch? Branch { get; set; }
    /// <summary>
    /// Null: every employment type. Otherwise the types it pays, one bit each (<see cref="Bit"/>), so
    /// one run can pay, say, Permanent and Probation staff while Contract staff run separately.
    /// </summary>
    public int? EmploymentTypes { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public PayrollRunStatus Status { get; set; } = PayrollRunStatus.Draft;
    public DateTime? CalculatedAtUtc { get; set; }
    public string? CalculatedBy { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public string? ApprovedBy { get; set; }
    public DateOnly? PaidOn { get; set; }
    public string? Notes { get; set; }
    /// <summary>
    /// Whether pay is cut for absences, unpaid leave and late arrivals. When off, everyone is paid
    /// for every day employed. Per-employee figures are in <see cref="PayrollAttendanceDeduction"/>.
    /// </summary>
    public bool DeductAttendance { get; set; } = true;

    public int EmployeeCount { get; set; }
    public decimal TotalGross { get; set; }
    public decimal TotalDeductions { get; set; }
    public decimal TotalNet { get; set; }
    public decimal TotalEmployerCost { get; set; }

    public List<Payslip> Payslips { get; set; } = [];

    public bool IsLocked => Status is PayrollRunStatus.Approved or PayrollRunStatus.Paid;

    /// <summary>The employment types it pays, in order; null for all of them.</summary>
    public IReadOnlyList<EmploymentType>? Types =>
        EmploymentTypes is { } mask ? Enum.GetValues<EmploymentType>().Where(t => (mask & Bit(t)) != 0).ToList() : null;

    /// <summary>Whether it pays employees of this type.</summary>
    public bool Pays(EmploymentType type) => EmploymentTypes is not { } mask || (mask & Bit(type)) != 0;

    public static int Bit(EmploymentType type) => 1 << (int)type;

    /// <summary>The stored value for these types: null when none or every type is chosen (everyone).</summary>
    public static int? Mask(IEnumerable<EmploymentType>? types)
    {
        var chosen = (types ?? []).Where(Enum.IsDefined).Distinct().ToList();
        return chosen.Count == 0 || chosen.Count == Enum.GetValues<EmploymentType>().Length ? null : chosen.Sum(Bit);
    }
}

/// <summary>
/// One employee's pay for a run. Name, job and bank details are copied at calculation time, so an
/// old payslip still shows what was true then, even after transfers or bank changes.
/// </summary>
public class Payslip : TenantEntity, IEmployeeRecord
{
    public int PayrollRunId { get; set; }
    public PayrollRun? PayrollRun { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public PayslipStatus Status { get; set; } = PayslipStatus.Ok;
    public string? Message { get; set; }

    public string EmployeeCode { get; set; } = "";
    public string EmployeeName { get; set; } = "";
    public string? Department { get; set; }
    public string? Designation { get; set; }
    public string? Branch { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public string? BankName { get; set; }
    public string? BankAccountTitle { get; set; }
    public string? BankAccountNo { get; set; }
    public string? Iban { get; set; }

    public decimal GrossSalary { get; set; }
    public decimal DaysInPeriod { get; set; }
    public decimal PayableDays { get; set; }
    public decimal AbsentDays { get; set; }
    public decimal UnpaidLeaveDays { get; set; }
    public decimal LatePenaltyDays { get; set; }
    /// <summary>Days the pay was actually cut for; differs from the three above when payroll staff chose another figure.</summary>
    public decimal DeductedDays { get; set; }
    public decimal OvertimeHours { get; set; }

    public decimal TotalEarnings { get; set; }
    public decimal TotalDeductions { get; set; }
    public decimal NetPay { get; set; }
    public decimal EmployerContributions { get; set; }
    public decimal TaxableIncome { get; set; }
    public decimal IncomeTax { get; set; }

    public List<PayslipLine> Lines { get; set; } = [];
}

public class PayslipLine : TenantEntity
{
    public int PayslipId { get; set; }
    public Payslip? Payslip { get; set; }
    public int? PayComponentId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public ComponentKind Kind { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Unprorated amount, so the payslip can show "rate" beside "earned".</summary>
    public decimal FullAmount { get; set; }
    public bool IsTaxable { get; set; }
    public int DisplayOrder { get; set; }
}
