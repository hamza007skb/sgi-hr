using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;

namespace Hrms.Tests;

public class PayScaleTests
{
    // A BPS-style scale written 32,040 – 2,350 – 102,540: 30 increments from bottom to top.
    private static readonly PayScale Bps = new(32_040, 2_350, 102_540);

    [Fact]
    public void Basic_pay_rises_one_increment_a_stage_and_stops_at_the_maximum()
    {
        Assert.Equal(30, Bps.Stages);
        Assert.Equal(32_040, Bps.BasicAt(0));
        Assert.Equal(34_390, Bps.BasicAt(1));
        Assert.Equal(102_540, Bps.BasicAt(30));
        Assert.Equal(102_540, Bps.BasicAt(31)); // past the top: still the maximum
        Assert.Equal(32_040, Bps.BasicAt(-1));
        Assert.Equal("32,040 – 2,350 – 102,540", Bps.ToString());
    }

    [Fact]
    public void A_last_increment_that_overshoots_is_cut_to_the_maximum()
    {
        var s = new PayScale(10_000, 3_000, 20_000);
        Assert.Equal(4, s.Stages);
        Assert.Equal(19_000, s.BasicAt(3));
        Assert.Equal(20_000, s.BasicAt(4));
    }

    [Fact]
    public void Promotion_lands_on_the_lowest_stage_that_doesnt_cut_pay()
    {
        Assert.Equal(8, Bps.StageFor(50_000));      // 50,840; stage 7 would be 48,490
        Assert.Equal(0, Bps.StageFor(20_000));      // below the new scale: its minimum
        Assert.Equal(30, Bps.StageFor(500_000));    // above it: the top
        Assert.Equal(1, Bps.StageFor(34_390));      // exactly a stage: that stage
    }

    [Fact]
    public void Only_a_complete_scale_is_a_pay_scale()
    {
        Assert.NotNull(PayScale.Of(new Grade { MinSalary = 1, AnnualIncrement = 1, MaxSalary = 5 }));
        Assert.Null(PayScale.Of(new Grade { MinSalary = 1, MaxSalary = 5 }));                        // a band, no increment
        Assert.Null(PayScale.Of(new Grade { MinSalary = 9, AnnualIncrement = 1, MaxSalary = 5 }));   // upside down
        Assert.Null(PayScale.Of(new Grade { MinSalary = 1, AnnualIncrement = 0, MaxSalary = 5 }));
        Assert.Null(PayScale.Of(null));
    }

    private static Grade Bps16() => new()
    {
        Id = 16, Name = "BPS-16", Level = 16, MinSalary = 32_040, AnnualIncrement = 2_350, MaxSalary = 102_540,
        Allowances = [new GradeAllowance { PayComponentId = 3, Amount = 5_000 }, new GradeAllowance { PayComponentId = 4, Amount = 1_000 }]
    };

    [Fact]
    public void A_pay_scale_salary_takes_basic_from_the_scale_and_allowances_from_the_grade()
    {
        var salary = new EmployeeSalary { Basis = SalarySystem.PayScale, GradeId = 16, Stage = 5, GrossSalary = 1, Lines = [new EmployeeSalaryLine { PayComponentId = 4, Amount = 2_500 }] };
        var (pay, error) = SalaryResolution.Resolve(salary, Bps16());
        Assert.Null(error);
        Assert.Equal(43_790, pay!.Gross);          // 32,040 + 5 × 2,350; the stored figure is ignored
        Assert.Equal(5_000, pay.FixedAmounts[3]);  // the grade's standard allowance
        Assert.Equal(2_500, pay.FixedAmounts[4]);  // the employee's own figure wins
        Assert.Equal((5, 16), (pay.Stage, pay.GradeLevel));
    }

    [Fact]
    public void An_individual_salary_ignores_grade_allowances()
    {
        var salary = new EmployeeSalary { Basis = SalarySystem.Individual, GrossSalary = 150_000 };
        var (pay, _) = SalaryResolution.Resolve(salary, Bps16());
        Assert.Equal(150_000, pay!.Gross);
        Assert.Empty(pay.FixedAmounts);
        Assert.Null(pay.Scale);
        Assert.Equal(16, pay.GradeLevel);
    }

    [Fact]
    public void A_pay_scale_salary_on_a_grade_without_a_scale_is_an_error_not_a_zero_payslip()
    {
        var salary = new EmployeeSalary { Basis = SalarySystem.PayScale, GradeId = 7, Stage = 2 };
        var (pay, error) = SalaryResolution.Resolve(salary, new Grade { Id = 7, Name = "G7", MinSalary = 1, MaxSalary = 2 });
        Assert.Null(pay);
        Assert.Contains("G7", error);
    }

    [Fact]
    public void Government_style_allowances_can_be_written_on_the_scale()
    {
        PayComponent C(int id, string code, ComponentCalculation calc, string? formula = null, decimal pct = 0, string? baseCode = null) =>
            new() { Id = id, Code = code, Name = code, Kind = ComponentKind.Earning, Calculation = calc, FormulaText = formula, Percentage = pct, BaseCode = baseCode };
        var plan = PayrollEngine.Plan(
        [
            C(1, "BASIC", ComponentCalculation.PercentOf, pct: 100, baseCode: "GROSS"),
            C(2, "HOUSE_RENT", ComponentCalculation.Formula, "ROUND(SCALE_MIN * 0.45)"),   // a share of the scale's minimum, not of running basic
            C(3, "CONVEYANCE", ComponentCalculation.Fixed),
            C(5, "MEDICAL", ComponentCalculation.Formula, "ROUND(BASIC * 0.25)"),
        ]);
        Assert.True(plan.IsValid, string.Join(" ", plan.Errors));

        var salary = new EmployeeSalary { Basis = SalarySystem.PayScale, GradeId = 16, Stage = 5 };
        var (pay, _) = SalaryResolution.Resolve(salary, Bps16());
        var r = PayrollEngine.Calculate(plan, null, new PayInput(pay!.Gross, pay.FixedAmounts, PayAttendance.FullMonth(30), GradeLevel: pay.GradeLevel, Scale: pay.Scale, Stage: pay.Stage));

        decimal Line(string code) => r.Lines.Single(l => l.Code == code).Amount;
        Assert.Equal(43_790, Line("BASIC"));
        Assert.Equal(14_418, Line("HOUSE_RENT"));  // 45% of 32,040
        Assert.Equal(5_000, Line("CONVEYANCE"));   // BPS-16's standard amount
        Assert.Equal(10_948, Line("MEDICAL"));     // 25% of 43,790, rounded
        Assert.Equal(43_790 + 14_418 + 5_000 + 10_948, r.TotalEarnings);
    }
}
