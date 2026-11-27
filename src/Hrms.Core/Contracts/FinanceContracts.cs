using Hrms.Core.Enums;

namespace Hrms.Core.Contracts;

/// <summary>What a provident fund line is. Also the order of lines on the same date.</summary>
public enum PfLineKind { EarlierRecords = 1, Contribution = 2, Profit = 3, LoanTaken = 4, LoanRepaid = 5, Markup = 6, Withdrawal = 7 }

/// <summary>Provident fund figures added up: the whole fund, or one year's movements.</summary>
public record PfTotalsDto(decimal Employee, decimal Employer, decimal Profit, decimal Loan, decimal LoanRepayment, decimal Markup, decimal Withdrawal, decimal Balance);

/// <summary>One line of the statement, with the balance after it.</summary>
public record PfLineDto(DateOnly Date, PfLineKind Kind, string Title, string? Note, decimal? Salary,
    decimal Employee, decimal Employer, decimal Profit, decimal Loan, decimal LoanRepayment, decimal Markup, decimal Withdrawal,
    decimal Change, decimal Balance);

/// <summary>
/// The signed-in employee's provident fund statement for one fiscal year (<see cref="Year"/> is the
/// year it starts in): the balance brought forward, the year's lines oldest first, and the closing
/// balance. <see cref="Years"/> lists the fiscal years from the first line to this one, newest first.
/// </summary>
public record MyProvidentFundDto(
    string Currency, bool Member, PfTotalsDto Fund,
    int Year, string YearLabel, DateOnly From, DateOnly To,
    decimal Opening, PfTotalsDto YearTotals, decimal Closing,
    IReadOnlyList<PfLineDto> Lines, IReadOnlyList<int> Years, int CurrentYear);

public record LoanRepaymentDto(DateOnly Date, decimal Amount, bool FromPayroll, string? Note);

/// <summary>
/// One of the employee's loans. <see cref="InstallmentsLeft"/> and <see cref="LastInstallmentMonth"/>
/// are what payroll will take at the current instalment, when nothing else changes.
/// </summary>
public record LoanDto(int Id, string Type, bool FromProvidentFund, LoanStatus Status, decimal Amount, decimal Installment,
    DateOnly StartMonth, DateOnly? DisbursedOn, decimal Recovered, decimal Balance, int InstallmentsLeft, DateOnly? LastInstallmentMonth,
    string? Reason, IReadOnlyList<LoanRepaymentDto> Repayments);

/// <summary>The signed-in employee's loans, active first; cancelled ones are left out.</summary>
public record MyLoansDto(string Currency, decimal SalaryOutstanding, decimal ProvidentFundOutstanding, IReadOnlyList<LoanDto> Loans);
