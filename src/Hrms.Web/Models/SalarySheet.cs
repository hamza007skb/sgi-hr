using Hrms.Core.Entities;
using Hrms.Core.Enums;

namespace Hrms.Web.Models;

/// <summary>
/// A payroll run on paper: one row per employee, a column per earning and deduction, grouped by
/// branch and department (as they were when the payroll was calculated) with subtotals, for
/// signing off and filing. Held payslips are listed but left out of the totals, as in the run.
/// </summary>
public class SalarySheet
{
    public required PayrollRun Run { get; init; }
    public required Company Company { get; init; }
    public required List<Payslip> Payslips { get; init; }
    /// <summary>Every earning and deduction any payslip on the sheet has, in payslip order.</summary>
    public required List<Column> Columns { get; init; }
    public string? Branch { get; init; }
    public string? Department { get; init; }
    public List<string> Branches { get; init; } = [];
    public List<string> Departments { get; init; } = [];
    /// <summary>Only what the viewer's data access lets them see, not the whole run.</summary>
    public bool Partial { get; init; }

    /// <summary>
    /// A column of the sheet. Loan instalments all have the code LOAN and differ only by the loan
    /// type's payslip text (salary loan, PF loan, bike loan...), so they get a column per name.
    /// </summary>
    public record Column(ComponentKind Kind, string Code, string Name, bool ByName = false);

    public const string LoanCode = "LOAN";

    /// <summary>The column a payslip line belongs to: its kind and code, plus its name for loans.</summary>
    public static (ComponentKind Kind, string Code, string? Name) KeyOf(PayslipLine l) =>
        (l.Kind, l.Code, l.Code == LoanCode ? l.Name : null);

    public const string None = "(none)";
    public static string BranchOf(Payslip p) => string.IsNullOrWhiteSpace(p.Branch) ? None : p.Branch;
    public static string DepartmentOf(Payslip p) => string.IsNullOrWhiteSpace(p.Department) ? None : p.Department;

    public IEnumerable<Column> Earnings => Columns.Where(c => c.Kind == ComponentKind.Earning);
    public IEnumerable<Column> Deductions => Columns.Where(c => c.Kind == ComponentKind.Deduction);

    public static decimal Amount(Payslip p, Column c) =>
        p.Lines.Where(l => l.Kind == c.Kind && l.Code == c.Code && (!c.ByName || l.Name == c.Name)).Sum(l => l.Amount);

    /// <summary>What a group of payslips adds up to; held ones don't count.</summary>
    public static Totals Sum(IEnumerable<Payslip> slips, IReadOnlyList<Column> columns)
    {
        var paid = slips.Where(p => p.Status == PayslipStatus.Ok).ToList();
        return new Totals(paid.Count, columns.Select(c => paid.Sum(p => Amount(p, c))).ToList(),
            paid.Sum(p => p.TotalEarnings), paid.Sum(p => p.TotalDeductions), paid.Sum(p => p.NetPay));
    }

    public record Totals(int People, List<decimal> ByColumn, decimal Earnings, decimal Deductions, decimal Net);

    /// <summary>Payslips grouped by branch, then department, in the sheet's order.</summary>
    public IEnumerable<(string Branch, IEnumerable<(string Department, List<Payslip> Slips)> Departments)> Groups() =>
        Payslips.GroupBy(BranchOf).OrderBy(g => g.Key == None).ThenBy(g => g.Key)
            .Select(b => (b.Key, b.GroupBy(DepartmentOf).OrderBy(g => g.Key == None).ThenBy(g => g.Key)
                .Select(d => (d.Key, d.OrderBy(p => p.EmployeeCode).ToList()))));
}
