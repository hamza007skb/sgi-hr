using Hrms.Core.Common;
using Hrms.Core.Enums;

namespace Hrms.Core.Entities;

/// <summary>
/// Everything owed to and by someone who leaves, settled in one payment: the last month's salary
/// (held back from the monthly payroll), gratuity, the provident fund, unpaid expenses, less the
/// notice not served, loans still owed and company assets not returned. One per employee. While a
/// draft, payroll staff can change the days and amounts; approving recovers the loans, pays the
/// expenses and empties the provident fund, and reopening undoes that.
/// </summary>
public class FinalSettlement : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    // The employee as they were when it was worked out, for the printed statement.
    public string EmployeeCode { get; set; } = "";
    public string EmployeeName { get; set; } = "";
    public string? FatherName { get; set; }
    public string? Designation { get; set; }
    public string? Department { get; set; }
    public string? Branch { get; set; }
    public DateOnly DateOfJoining { get; set; }
    /// <summary>Last working day.</summary>
    public DateOnly LeftOn { get; set; }
    public DateOnly? ResignationDate { get; set; }
    public SeparationType? SeparationType { get; set; }
    public string? SeparationReason { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public string? BankName { get; set; }
    public string? BankAccountTitle { get; set; }
    public string? BankAccountNo { get; set; }
    public string? Iban { get; set; }

    public PayoutStatus Status { get; set; } = PayoutStatus.Draft;
    public string? CreatedBy { get; set; }
    public DateTime? CalculatedAtUtc { get; set; }
    public string? CalculatedBy { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public string? ApprovedBy { get; set; }
    public DateOnly? PaidOn { get; set; }
    public string? Notes { get; set; }

    /// <summary>A full month's gross salary on the last day: notice is priced from it.</summary>
    public decimal? MonthlyGross { get; set; }
    /// <summary>A full month's basic salary on the last day: gratuity is priced from it.</summary>
    public decimal? Basic { get; set; }

    // Last month's salary: the month of the last day, worked out as that month's payroll would.
    /// <summary>The month's payroll already paid it (approved before the settlement), so the settlement doesn't.</summary>
    public bool SalaryPaidInPayroll { get; set; }
    public decimal SalaryDaysInPeriod { get; set; }
    /// <summary>Days employed in the month: from the 1st (or joining) to the last day.</summary>
    public decimal SalaryEmployedDays { get; set; }
    /// <summary>What attendance says is unpaid: absences, unpaid leave, late penalty.</summary>
    public decimal AttendanceUnpaidDays { get; set; }
    public decimal UnpaidDays { get; set; }
    /// <summary>Unpaid days were set by hand, so recalculating keeps them.</summary>
    public bool UnpaidDaysChanged { get; set; }
    public decimal PayableDays { get; set; }
    public decimal SalaryIncomeTax { get; set; }
    /// <summary>Why the salary couldn't be worked out, e.g. no salary set.</summary>
    public string? SalaryMessage { get; set; }

    // Notice period.
    /// <summary>The notice the employee should have served, in days.</summary>
    public int? NoticeDays { get; set; }
    /// <summary>Days from the resignation to the last day, both counted.</summary>
    public int? NoticeServedDays { get; set; }
    public decimal NoticeShortDays { get; set; }
    public bool NoticeShortChanged { get; set; }
    /// <summary>Gross ÷ 30, rounded to a whole amount, as leave encashment prices a day.</summary>
    public decimal? NoticePerDay { get; set; }
    public decimal NoticeDeduction { get; set; }
    /// <summary>Days short × the day's pay. <see cref="NoticeDeduction"/> is this unless changed by hand.</summary>
    public decimal NoticeDeductionCalculated { get; set; }
    public bool NoticeDeductionChanged { get; set; }

    // Gratuity.
    public int ServiceYears { get; set; }
    public int ServiceMonths { get; set; }
    public int ServiceDays { get; set; }
    /// <summary>Served the company long enough for gratuity.</summary>
    public bool GratuityEligible { get; set; }
    /// <summary>Years paid for: completed years, a part year of six months or more counting as one.</summary>
    public decimal GratuityYears { get; set; }
    public bool GratuityYearsChanged { get; set; }
    /// <summary>What is paid: <see cref="GratuityCalculated"/> unless management decided another figure.</summary>
    public decimal Gratuity { get; set; }
    /// <summary>Last basic salary × years.</summary>
    public decimal GratuityCalculated { get; set; }
    public bool GratuityChanged { get; set; }

    // Provident fund.
    /// <summary>The ledger's balance when worked out.</summary>
    public decimal PfBalance { get; set; }
    /// <summary>Provident fund loans still owed: recovered in the settlement, so they go back into the fund.</summary>
    public decimal PfLoanRecovered { get; set; }
    /// <summary>The last month's contributions, which no payroll put in the ledger.</summary>
    public decimal PfEmployeeShare { get; set; }
    public decimal PfEmployerShare { get; set; }
    public decimal PfPayout { get; set; }
    /// <summary>Everything in the fund for them: the most <see cref="PfPayout"/> can be.</summary>
    public decimal PfPayoutCalculated { get; set; }
    public bool PfPayoutChanged { get; set; }
    /// <summary>The ledger line approving made: the last month's contributions in, the payout out.</summary>
    public int? ProvidentFundEntryId { get; set; }
    public ProvidentFundEntry? ProvidentFundEntry { get; set; }

    public decimal TotalEarnings { get; set; }
    public decimal TotalDeductions { get; set; }
    /// <summary>What is paid to the employee; below zero, what they owe the company.</summary>
    public decimal NetPayable { get; set; }

    public List<FinalSettlementItem> Items { get; set; } = [];

    public bool IsLocked => Status != PayoutStatus.Draft;
}

/// <summary>
/// A line of a final settlement: a salary component of the last month, unpaid expenses of one
/// head, a loan recovered, a company asset, or an amount added or deducted by hand.
/// </summary>
public class FinalSettlementItem : TenantEntity
{
    public int FinalSettlementId { get; set; }
    public FinalSettlement? FinalSettlement { get; set; }
    public SettlementItemKind Kind { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Always zero or more: the kind says whether it is paid or deducted. For an asset, what is deducted for it.</summary>
    public decimal Amount { get; set; }
    /// <summary>What HRMS worked out. <see cref="Amount"/> is this unless changed by hand.</summary>
    public decimal CalculatedAmount { get; set; }
    public bool AmountChanged { get; set; }
    /// <summary>Which salary line it is (component and name), so a figure changed by hand stays with its line when worked out again.</summary>
    public string? SourceKey { get; set; }
    public int DisplayOrder { get; set; }
    public int? LoanId { get; set; }
    public Loan? Loan { get; set; }
    /// <summary>The recovery approving posted against the loan.</summary>
    public int? LoanRepaymentId { get; set; }
    public LoanRepayment? LoanRepayment { get; set; }
    public int? ExpenseHeadId { get; set; }
    public int? EmployeeAssetId { get; set; }
    public EmployeeAsset? EmployeeAsset { get; set; }
    /// <summary>For an asset: handed back.</summary>
    public bool Returned { get; set; }

    public bool IsEarning => Kind is SettlementItemKind.SalaryEarning or SettlementItemKind.Expense or SettlementItemKind.OtherAddition;
}
