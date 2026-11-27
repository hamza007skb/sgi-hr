namespace Hrms.Core.Enums;

public enum ComponentKind
{
    Earning = 1,
    Deduction = 2,
    /// <summary>Paid by the employer on top of salary (e.g. employer's provident fund share). Not deducted from net pay.</summary>
    EmployerContribution = 3,
}

public enum ComponentCalculation
{
    /// <summary>A fixed amount: the component's default, or the employee's own figure from their salary.</summary>
    Fixed = 1,
    /// <summary>A percentage of another component, or of GROSS.</summary>
    PercentOf = 2,
    /// <summary>An expression over salary, attendance and other components.</summary>
    Formula = 3,
    /// <summary>Income tax from the company's tax table, on the taxable earnings.</summary>
    IncomeTax = 4,
}

public enum PayrollDaysBasis
{
    /// <summary>A month is as long as it is: 28–31 days.</summary>
    CalendarDays = 1,
    /// <summary>Every month counts as 30 days, so a day's pay never varies.</summary>
    Fixed30 = 2,
}

public enum PayrollRunStatus { Draft = 1, Calculated = 2, Approved = 3, Paid = 4 }

public enum PayslipStatus { Ok = 1, OnHold = 2, Error = 3 }

/// <summary>A leave encashment, bonus run or final settlement: worked out and editable, then approved (locked), then paid.</summary>
public enum PayoutStatus { Draft = 1, Approved = 2, Paid = 3 }

/// <summary>What a line of a final settlement is. The salary, gratuity, provident fund and notice figures are on the settlement itself.</summary>
public enum SettlementItemKind { SalaryEarning = 1, SalaryDeduction = 2, Expense = 3, Loan = 4, Asset = 5, OtherAddition = 6, OtherDeduction = 7 }

public enum ExpenseUnit { Amount = 1, Litres = 2 }

/// <summary>What an expense limit covers: a calendar month, or the company's financial year.</summary>
public enum ExpenseLimitPeriod { Month = 1, Year = 2 }


public enum LoanStatus { Active = 1, Closed = 2, Cancelled = 3 }

/// <summary>The kinds of change recorded on Payroll → Salary changes.</summary>
public enum EmployeeChangeType
{
    Increment = 1,
    Decrement = 2,
    Promotion = 3,
    Demotion = 4,
    /// <summary>A new gross salary typed in, rather than an amount added or taken off.</summary>
    Revision = 5,
    DesignationChange = 6,
    /// <summary>To another branch, department, or both.</summary>
    Transfer = 7
}

/// <summary>How pay is set: one figure per person (private sector), or a grade's pay scale (government).</summary>
public enum SalarySystem
{
    /// <summary>Each employee has their own gross salary, agreed individually.</summary>
    Individual = 1,
    /// <summary>Basic pay comes from the grade's scale (minimum + increments) and the stage the employee has reached, e.g. BPS.</summary>
    PayScale = 2,
}

/// <summary>Who a pay component is taken from or paid to. Membership is ticked per employee.</summary>
public enum ComponentAppliesTo
{
    Everyone = 1,
    /// <summary>Only employees with "Allow EOBI" on (employee and employer EOBI).</summary>
    EobiMembers = 2,
    /// <summary>Only employees with "Allow provident fund" on (employee and employer shares).</summary>
    ProvidentFundMembers = 3,
}
