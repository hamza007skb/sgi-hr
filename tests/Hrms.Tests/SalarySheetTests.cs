using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Models;

namespace Hrms.Tests;

/// <summary>The salary sheet's columns: every loan type gets its own deduction column.</summary>
public class SalarySheetTests
{
    private static PayslipLine Line(string code, string name, ComponentKind kind, decimal amount) =>
        new() { Code = code, Name = name, Kind = kind, Amount = amount };

    [Fact]
    public void Each_loan_type_has_its_own_column_and_other_codes_still_share_one()
    {
        var a = new Payslip { Lines = [
            Line("BASIC", "Basic", ComponentKind.Earning, 50_000),
            Line("LOAN", "Salary loan", ComponentKind.Deduction, 2_000),
            Line("LOAN", "P.Fund loan", ComponentKind.Deduction, 3_000),
            Line("ADJ", "Fine", ComponentKind.Deduction, 100)] };
        var b = new Payslip { Lines = [
            Line("BASIC", "Basic", ComponentKind.Earning, 40_000),
            Line("LOAN", "Bike loan", ComponentKind.Deduction, 1_500),
            Line("ADJ", "Mobile bill", ComponentKind.Deduction, 200)] };

        var keys = new[] { a, b }.SelectMany(p => p.Lines).Select(SalarySheet.KeyOf).Distinct().ToList();
        Assert.Equal(5, keys.Count); // basic, three loans and one shared ADJ column
        Assert.Contains((ComponentKind.Deduction, "LOAN", (string?)"Bike loan"), keys);
        Assert.Contains((ComponentKind.Deduction, "ADJ", (string?)null), keys);

        var salaryLoan = new SalarySheet.Column(ComponentKind.Deduction, "LOAN", "Salary loan", ByName: true);
        var pfLoan = new SalarySheet.Column(ComponentKind.Deduction, "LOAN", "P.Fund loan", ByName: true);
        var bikeLoan = new SalarySheet.Column(ComponentKind.Deduction, "LOAN", "Bike loan", ByName: true);
        var adj = new SalarySheet.Column(ComponentKind.Deduction, "ADJ", "Fine");
        Assert.Equal(2_000, SalarySheet.Amount(a, salaryLoan));
        Assert.Equal(3_000, SalarySheet.Amount(a, pfLoan));
        Assert.Equal(0, SalarySheet.Amount(a, bikeLoan));
        Assert.Equal(1_500, SalarySheet.Amount(b, bikeLoan));
        Assert.Equal(200, SalarySheet.Amount(b, adj));
    }
}
