using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;

namespace Hrms.Tests;

public class StatutoryMembershipTests
{
    private static readonly PayrollPlan Plan = PayrollEngine.Plan(
    [
        new PayComponent { Id = 1, Code = "BASIC", Name = "Basic", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 60, BaseCode = "GROSS" },
        new PayComponent { Id = 2, Code = "PF", Name = "Provident fund", Kind = ComponentKind.Deduction, Calculation = ComponentCalculation.Formula, FormulaText = "ROUND(BASIC_EARNED * 0.0833)", AppliesTo = ComponentAppliesTo.ProvidentFundMembers },
        new PayComponent { Id = 3, Code = "PF_EMPLOYER", Name = "PF (employer)", Kind = ComponentKind.EmployerContribution, Calculation = ComponentCalculation.Formula, FormulaText = "PF", AppliesTo = ComponentAppliesTo.ProvidentFundMembers },
        new PayComponent { Id = 4, Code = "EOBI", Name = "EOBI", Kind = ComponentKind.Deduction, Calculation = ComponentCalculation.Fixed, DefaultAmount = 370, ProrateByAttendance = false, AppliesTo = ComponentAppliesTo.EobiMembers },
        new PayComponent { Id = 5, Code = "EOBI_EMPLOYER", Name = "EOBI (employer)", Kind = ComponentKind.EmployerContribution, Calculation = ComponentCalculation.Fixed, DefaultAmount = 1_850, ProrateByAttendance = false, AppliesTo = ComponentAppliesTo.EobiMembers },
        new PayComponent { Id = 6, Code = "WELFARE", Name = "Welfare", Kind = ComponentKind.Deduction, Calculation = ComponentCalculation.Formula, FormulaText = "IF(PF_MEMBER, 100, 50)" },
    ]);

    private static PayResult Pay(bool eobi, bool pf) =>
        PayrollEngine.Calculate(Plan, null, new PayInput(100_000, new Dictionary<int, decimal>(), PayAttendance.FullMonth(30), EobiMember: eobi, ProvidentFundMember: pf));

    [Fact]
    public void Members_pay_both_and_the_employer_matches()
    {
        var r = Pay(eobi: true, pf: true);
        Assert.Equal(new[] { "EOBI", "PF", "WELFARE" }, r.Lines.Where(l => l.Kind == ComponentKind.Deduction).Select(l => l.Code).Order());
        Assert.Equal(4_998 + 370 + 100, r.TotalDeductions);          // PF 8.33% of 60,000
        Assert.Equal(4_998 + 1_850, r.EmployerContributions);
    }

    [Fact]
    public void Someone_outside_the_provident_fund_has_no_PF_lines_at_all()
    {
        var r = Pay(eobi: true, pf: false);
        Assert.DoesNotContain(r.Lines, l => l.Code is "PF" or "PF_EMPLOYER"); // the employer share follows the employee's
        Assert.Equal(1_850, r.EmployerContributions);
        Assert.Equal(370 + 50, r.TotalDeductions);                    // formulas can read PF_MEMBER too
    }

    [Fact]
    public void Someone_outside_EOBI_has_no_EOBI_lines()
    {
        var r = Pay(eobi: false, pf: true);
        Assert.DoesNotContain(r.Lines, l => l.Code.StartsWith("EOBI"));
        Assert.Equal(4_998, r.EmployerContributions);
    }
}
