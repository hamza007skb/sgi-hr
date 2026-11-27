using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;

namespace Hrms.Tests;

public class FormulaTests
{
    private static decimal Eval(string text, params (string, decimal)[] vars) =>
        Formula.Parse(text).Evaluate(vars.ToDictionary(v => v.Item1, v => v.Item2, StringComparer.OrdinalIgnoreCase));

    [Theory]
    [InlineData("1 + 2 * 3", 7)]
    [InlineData("(1 + 2) * 3", 9)]
    [InlineData("-2 + 5", 3)]
    [InlineData("10 / 4", 2.5)]
    [InlineData("ROUND(2.5)", 3)]          // away from zero, not banker's rounding
    [InlineData("ROUND(1.23456, 2)", 1.23)]
    [InlineData("MIN(3, 1, 2) + MAX(4, 9)", 10)]
    [InlineData("IF(2 > 1, 10, 20)", 10)]
    [InlineData("IF(1 > 2 OR 3 >= 3, 1, 0)", 1)]
    [InlineData("NOT (1 = 1)", 0)]
    [InlineData("0.1 + 0.2", 0.3)]         // decimal, so exactly 0.3
    public void Evaluates_arithmetic_and_functions(string text, double expected) =>
        Assert.Equal((decimal)expected, Eval(text));

    [Fact]
    public void Variables_are_case_insensitive_and_reported()
    {
        var f = Formula.Parse("basic * 0.5 + Ot_Hours");
        Assert.Equal(["BASIC", "OT_HOURS"], f.Variables.OrderBy(v => v));
        Assert.Equal(52m, Eval("basic * 0.5 + Ot_Hours", ("BASIC", 100), ("OT_HOURS", 2)));
    }

    [Fact]
    public void IF_only_evaluates_the_chosen_branch() =>
        Assert.Equal(0m, Eval("IF(DAYS = 0, 0, 100 / DAYS)", ("DAYS", 0)));

    [Theory]
    [InlineData("1 +", "ends too early")]
    [InlineData("BASIC * (2", "Expected ')'")]
    [InlineData("FOO(1)", "Unknown function")]
    [InlineData("ROUND(1, 2, 3)", "ROUND takes")]
    [InlineData("1 $ 2", "Unexpected character")]
    [InlineData("", "empty")]
    public void Rejects_bad_formulas_with_a_readable_message(string text, string fragment)
    {
        Assert.False(Formula.TryParse(text, out _, out var error));
        Assert.Contains(fragment, error);
    }

    [Fact]
    public void Division_by_zero_is_a_formula_error_not_a_crash() =>
        Assert.Throws<FormulaException>(() => Eval("1 / X", ("X", 0)));
}

public class PayrollEngineTests
{
    private static int _id;
    private static PayComponent C(string code, ComponentKind kind, ComponentCalculation calc, string? formula = null,
        decimal pct = 0, string? baseCode = null, decimal amount = 0, bool prorate = true, bool taxable = true) =>
        new() { Id = ++_id, Code = code, Name = code, Kind = kind, Calculation = calc, FormulaText = formula, Percentage = pct, BaseCode = baseCode, DefaultAmount = amount, ProrateByAttendance = prorate, IsTaxable = taxable };

    // GROSS 100,000 → BASIC 60,000, HOUSE 30,000 (half of basic), UTIL 10,000 (the rest).
    private static List<PayComponent> Standard() =>
    [
        C("BASIC", ComponentKind.Earning, ComponentCalculation.PercentOf, pct: 60, baseCode: "GROSS"),
        C("HOUSE", ComponentKind.Earning, ComponentCalculation.Formula, "BASIC * 0.5"),
        C("UTIL", ComponentKind.Earning, ComponentCalculation.Formula, "GROSS - BASIC - HOUSE", taxable: false),
        C("OT", ComponentKind.Earning, ComponentCalculation.Formula, "ROUND(OT_HOURS * GROSS / 240 * 1.5)", prorate: false),
        C("TAX", ComponentKind.Deduction, ComponentCalculation.IncomeTax),
        C("PF", ComponentKind.Deduction, ComponentCalculation.Formula, "ROUND(BASIC_EARNED * 0.0833)", prorate: false),
        C("PF_ER", ComponentKind.EmployerContribution, ComponentCalculation.Formula, "PF", prorate: false),
    ];

    private static readonly TaxTable Slabs = new()
    {
        Name = "Sample",
        Brackets =
        [
            new() { From = 0, To = 600_000, RatePercent = 0 },
            new() { From = 600_000, To = 1_200_000, RatePercent = 1 },
            new() { From = 1_200_000, To = 2_200_000, FixedAmount = 6_000, RatePercent = 11 },
            new() { From = 2_200_000, FixedAmount = 116_000, RatePercent = 23 },
        ]
    };

    private static PayResult Pay(PayAttendance attendance, decimal gross = 100_000, List<PayComponent>? components = null,
        IReadOnlyList<PayAdjustment>? adj = null, IReadOnlyList<PayLoanDeduction>? loans = null) =>
        PayrollEngine.Calculate(PayrollEngine.Plan(components ?? Standard()), Slabs,
            new PayInput(gross, new Dictionary<int, decimal>(), attendance, Adjustments: adj, Loans: loans));

    private static decimal Line(PayResult r, string code) => r.Lines.Single(l => l.Code == code).Amount;

    [Fact]
    public void Full_month_hand_checked()
    {
        var r = Pay(PayAttendance.FullMonth(30));
        Assert.Equal(60_000m, Line(r, "BASIC"));
        Assert.Equal(30_000m, Line(r, "HOUSE"));
        Assert.Equal(10_000m, Line(r, "UTIL"));
        Assert.Equal(100_000m, r.TotalEarnings);
        // Taxable = 90,000 (utilities exempt) → 1,080,000 a year → 1% of 480,000 = 4,800 → 400 a month.
        Assert.Equal(90_000m, r.TaxableIncome);
        Assert.Equal(400m, r.IncomeTax);
        Assert.Equal(4_998m, Line(r, "PF"));           // 60,000 × 8.33%
        Assert.Equal(4_998m, r.EmployerContributions); // matched, not deducted
        Assert.Equal(100_000m - 400 - 4_998, r.NetPay);
    }

    [Fact]
    public void Unpaid_days_prorate_flagged_components_only()
    {
        var r = Pay(new PayAttendance(30, 30, AbsentDays: 2, UnpaidLeaveDays: 1, OvertimeHours: 4));
        Assert.Equal(27m, r.PayableDays);
        Assert.Equal(54_000m, Line(r, "BASIC"));        // 60,000 × 27/30
        Assert.Equal(2_500m, Line(r, "OT"));            // 4 h × 100,000/240 × 1.5, at the full rate
        Assert.Equal(60_000m, r.Lines.Single(l => l.Code == "BASIC").FullAmount);
        Assert.Equal(4_498m, Line(r, "PF"));            // on the earned basic
    }

    [Theory]
    [InlineData(0, 30, 60_000)]    // "pay in full": attendance ignored
    [InlineData(1, 29, 58_000)]    // one day of the three
    [InlineData(5, 25, 50_000)]    // more than attendance shows
    [InlineData(40, 0, 0)]         // never more than the days employed
    public void Days_chosen_by_hand_replace_what_attendance_says(decimal chosen, decimal payable, decimal basic)
    {
        var r = Pay(new PayAttendance(30, 30, AbsentDays: 2, UnpaidLeaveDays: 1, DeductDays: chosen));
        Assert.Equal(payable, r.PayableDays);
        Assert.Equal(basic, Line(r, "BASIC"));
    }

    [Fact]
    public void Joiner_mid_month_is_paid_for_employed_days()
    {
        var r = Pay(new PayAttendance(DaysInPeriod: 31, EmployedDays: 10));
        Assert.Equal(Math.Round(60_000m * 10 / 31), Line(r, "BASIC"));
    }

    [Fact]
    public void Adjustments_and_loans_apply_and_loans_never_push_net_below_zero()
    {
        var r = Pay(PayAttendance.FullMonth(30), adj: [new("Festival bonus", ComponentKind.Earning, 20_000, true), new("Late fine", ComponentKind.Deduction, 1_000, false)],
            loans: [new(7, "Car loan", 15_000)]);
        Assert.Equal(120_000m, r.TotalEarnings);
        Assert.Equal(110_000m, r.TaxableIncome);
        Assert.Contains(r.Lines, l => l.Code == "LOAN" && l.LoanId == 7 && l.Amount == 15_000);

        var poor = Pay(new PayAttendance(30, 30, AbsentDays: 29), loans: [new(7, "Car loan", 15_000)]);
        Assert.True(poor.NetPay >= 0);
        Assert.Contains(poor.Warnings, w => w.Contains("Car loan"));
    }

    [Fact]
    public void Tax_brackets_apply_fixed_amount_plus_rate_on_the_excess()
    {
        Assert.Equal(0m, TaxCalculator.AnnualTax(Slabs, 600_000));
        Assert.Equal(6_000m, TaxCalculator.AnnualTax(Slabs, 1_200_000));
        Assert.Equal(6_000m + 11_000, TaxCalculator.AnnualTax(Slabs, 1_300_000));
        Assert.Equal(116_000m + 230_000, TaxCalculator.AnnualTax(Slabs, 3_200_000));
    }

    [Fact]
    public void Months_of_pay_set_the_annual_income_and_deduction_months_spread_the_tax()
    {
        // 200,000 a month: 2,400,000 over 12 months, 3,200,000 over 16 (four bonuses).
        Assert.Equal(13_500m, TaxCalculator.MonthlyTax(Slabs, 200_000)); // 162,000 / 12
        var withBonuses = new TaxTable { Brackets = Slabs.Brackets, IncomeMonths = 16, DeductionMonths = 12 };
        Assert.Equal(3_200_000m, TaxCalculator.AnnualIncome(withBonuses, 200_000));
        Assert.Equal(346_000m, TaxCalculator.AnnualLiability(withBonuses, 200_000));
        Assert.Equal(346_000m / 12, TaxCalculator.MonthlyTax(withBonuses, 200_000));

        var plan = PayrollEngine.Plan([C("BASIC", ComponentKind.Earning, ComponentCalculation.PercentOf, pct: 100, baseCode: "GROSS"), C("TAX", ComponentKind.Deduction, ComponentCalculation.IncomeTax)]);
        var r = PayrollEngine.Calculate(plan, withBonuses, new PayInput(200_000, new Dictionary<int, decimal>(), PayAttendance.FullMonth(30)));
        Assert.Equal(346_000m, r.AnnualTax);
        Assert.Equal(Math.Round(346_000m / 12), r.IncomeTax);
    }

    [Fact]
    public void An_employee_own_income_tax_replaces_the_tax_table()
    {
        var tax = C("TAX", ComponentKind.Deduction, ComponentCalculation.IncomeTax, prorate: false);
        var plan = PayrollEngine.Plan([C("BASIC", ComponentKind.Earning, ComponentCalculation.PercentOf, pct: 100, baseCode: "GROSS"), tax]);
        var r = PayrollEngine.Calculate(plan, Slabs, new PayInput(200_000, new Dictionary<int, decimal> { [tax.Id] = 15_000 }, new PayAttendance(30, 30, AbsentDays: 5)));
        Assert.Equal(15_000m, r.IncomeTax);           // not reduced for absence
        Assert.Equal(15_000m, Line(r, "TAX"));
        Assert.Equal(180_000m, r.AnnualTax);          // × 12 deduction months
        Assert.Equal(r.TotalEarnings - 15_000m, r.NetPay);

        // No tax table at all: the own figure still applies, without the "no tax table" warning.
        var noTable = PayrollEngine.Calculate(plan, null, new PayInput(200_000, new Dictionary<int, decimal> { [tax.Id] = 15_000 }, PayAttendance.FullMonth(30)));
        Assert.Equal(15_000m, noTable.IncomeTax);
        Assert.DoesNotContain(noTable.Warnings, w => w.Contains("No tax table"));
    }

    [Fact]
    public void Tax_table_validation_catches_gaps_and_open_middles()
    {
        Assert.Empty(TaxCalculator.Validate(Slabs.Brackets));
        Assert.NotEmpty(TaxCalculator.Validate([new() { From = 0, To = 100 }, new() { From = 200 }]));
        Assert.NotEmpty(TaxCalculator.Validate([new() { From = 0 }, new() { From = 100, To = 200 }]));
        Assert.NotEmpty(TaxCalculator.Validate([new() { From = 50 }]));
    }

    [Fact]
    public void Plan_rejects_cycles_unknown_names_and_earnings_reading_deductions()
    {
        var cycle = PayrollEngine.Plan([C("A", ComponentKind.Earning, ComponentCalculation.Formula, "B + 1"), C("B", ComponentKind.Earning, ComponentCalculation.Formula, "A + 1")]);
        Assert.Contains(cycle.Errors, e => e.Contains("Circular"));

        var unknown = PayrollEngine.Plan([C("A", ComponentKind.Earning, ComponentCalculation.Formula, "NOPE * 2")]);
        Assert.Contains(unknown.Errors, e => e.Contains("unknown name 'NOPE'"));

        var backwards = PayrollEngine.Plan([C("A", ComponentKind.Earning, ComponentCalculation.Formula, "D"), C("D", ComponentKind.Deduction, ComponentCalculation.Fixed, amount: 5)]);
        Assert.Contains(backwards.Errors, e => e.Contains("earning cannot depend"));

        var taxInEarning = PayrollEngine.Plan([C("A", ComponentKind.Earning, ComponentCalculation.Formula, "TAX")]);
        Assert.Contains(taxInEarning.Errors, e => e.Contains("earnings cannot use TAX"));
    }

    [Fact]
    public void Order_of_definition_does_not_matter()
    {
        var reversed = Standard();
        reversed.Reverse();
        foreach (var (c, i) in reversed.Select((c, i) => (c, i))) c.DisplayOrder = i;
        Assert.Equal(Pay(PayAttendance.FullMonth(30)).NetPay, Pay(PayAttendance.FullMonth(30), components: reversed).NetPay);
    }

    [Fact]
    public void Employee_fixed_amount_overrides_the_component_default()
    {
        var fuel = C("FUEL", ComponentKind.Earning, ComponentCalculation.Fixed, amount: 5_000, prorate: false);
        var plan = PayrollEngine.Plan([fuel]);
        var standard = PayrollEngine.Calculate(plan, null, new PayInput(0, new Dictionary<int, decimal>(), PayAttendance.FullMonth(30)));
        var own = PayrollEngine.Calculate(plan, null, new PayInput(0, new Dictionary<int, decimal> { [fuel.Id] = 12_000 }, PayAttendance.FullMonth(30)));
        Assert.Equal(5_000m, standard.TotalEarnings);
        Assert.Equal(12_000m, own.TotalEarnings);
    }

    [Fact]
    public void Employee_amount_overrides_a_calculated_component_and_what_builds_on_it_follows()
    {
        var components = Standard();
        var basic = components.Single(c => c.Code == "BASIC");
        var r = PayrollEngine.Calculate(PayrollEngine.Plan(components), null,
            new PayInput(100_000, new Dictionary<int, decimal> { [basic.Id] = 50_000 }, PayAttendance.FullMonth(30)));
        Assert.Equal(50_000m, Line(r, "BASIC"));
        Assert.Equal(25_000m, Line(r, "HOUSE"));  // half of the employee's own basic
        Assert.Equal(25_000m, Line(r, "UTIL"));   // still the balance of gross
        Assert.Equal(100_000m, r.TotalEarnings);
    }

    [Fact]
    public void An_own_amount_is_still_reduced_for_unpaid_days()
    {
        var components = Standard();
        var basic = components.Single(c => c.Code == "BASIC");
        var r = PayrollEngine.Calculate(PayrollEngine.Plan(components), null,
            new PayInput(100_000, new Dictionary<int, decimal> { [basic.Id] = 60_000 }, new PayAttendance(30, 30, AbsentDays: 3)));
        Assert.Equal(54_000m, Line(r, "BASIC"));
    }

    [Fact]
    public void A_balancing_earning_pushed_below_zero_is_flagged()
    {
        var components = Standard();
        var basic = components.Single(c => c.Code == "BASIC");
        var r = PayrollEngine.Calculate(PayrollEngine.Plan(components), null,
            new PayInput(100_000, new Dictionary<int, decimal> { [basic.Id] = 80_000 }, PayAttendance.FullMonth(30)));
        Assert.Equal(-20_000m, Line(r, "UTIL"));
        Assert.Contains(r.Warnings, w => w.StartsWith("UTIL works out below zero"));
    }

    [Fact]
    public void Only_components_not_driven_by_attendance_can_take_an_employee_figure()
    {
        var byCode = Standard().ToDictionary(c => c.Code);
        Assert.True(PayrollEngine.IsSetPerEmployee(byCode["BASIC"]));
        Assert.True(PayrollEngine.IsSetPerEmployee(byCode["HOUSE"]));
        Assert.True(PayrollEngine.IsSetPerEmployee(byCode["PF"]));   // reads BASIC_EARNED, a component, not attendance
        Assert.False(PayrollEngine.IsSetPerEmployee(byCode["OT"]));  // overtime follows the hours
        Assert.True(PayrollEngine.IsSetPerEmployee(byCode["TAX"]));  // a fixed monthly tax in place of the table
    }
}
