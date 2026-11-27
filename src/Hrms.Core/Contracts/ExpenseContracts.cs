namespace Hrms.Core.Contracts;

/// <summary>
/// One expense limit and what's used of it: in the month, or in the financial year for a yearly head
/// such as medical. <see cref="Used"/> is in litres when <see cref="Litres"/>, money otherwise.
/// </summary>
public record ExpenseUsageDto(string Name, bool Litres, bool Yearly, string Period, decimal? Limit, decimal Used, decimal Amount, decimal? Left,
    bool Over, int Slips, string? Rule);

/// <summary>One slip HR recorded, and whether it has been paid.</summary>
public record ExpenseSlipDto(int Id, DateOnly Date, string Expense, decimal? Litres, decimal? Rate, decimal Amount, string? Reference, string? Notes, DateOnly? PaidOn);

/// <summary>A month's total, for the history list.</summary>
public record ExpenseMonthDto(int Year, int Month, int Slips, decimal Amount, decimal Unpaid);

/// <summary>My expenses for one month: each limit, the month's slips, and the months before.</summary>
public record MyExpensesDto(int Year, int Month, string Currency, List<ExpenseUsageDto> Limits, List<ExpenseSlipDto> Slips,
    decimal Amount, decimal Unpaid, List<ExpenseMonthDto> History);
