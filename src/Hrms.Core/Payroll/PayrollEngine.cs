using Hrms.Core.Entities;
using Hrms.Core.Enums;

namespace Hrms.Core.Payroll;

/// <summary>The month's attendance as payroll sees it. Days are already on the company's days basis.</summary>
public record PayAttendance(
    decimal DaysInPeriod,
    decimal EmployedDays,
    decimal AbsentDays = 0,
    decimal UnpaidLeaveDays = 0,
    decimal PaidLeaveDays = 0,
    int LateDays = 0,
    decimal LatePenaltyDays = 0,
    decimal OvertimeHours = 0,
    decimal WorkedHours = 0,
    decimal? DeductDays = null)
{
    /// <summary>What attendance says is unpaid: absences, unpaid leave and the late-arrival penalty.</summary>
    public decimal AttendanceUnpaidDays => AbsentDays + UnpaidLeaveDays + LatePenaltyDays;
    /// <summary>The days pay is cut for: attendance's figure, unless payroll staff decided otherwise (<see cref="DeductDays"/>).</summary>
    public decimal UnpaidDays => Math.Clamp(DeductDays ?? AttendanceUnpaidDays, 0, EmployedDays);
    public decimal PayableDays => Math.Max(0, EmployedDays - UnpaidDays);

    /// <summary>A full month with nothing unpaid: what a salary "looks like", for previews.</summary>
    public static PayAttendance FullMonth(decimal days) => new(days, days);
}

public record PayAdjustment(string Description, ComponentKind Kind, decimal Amount, bool IsTaxable);
public record PayLoanDeduction(int LoanId, string Description, decimal Amount);

public record PayInput(
    decimal GrossSalary,
    IReadOnlyDictionary<int, decimal> FixedAmounts,
    PayAttendance Attendance,
    decimal YearsOfService = 0,
    int GradeLevel = 0,
    IReadOnlyList<PayAdjustment>? Adjustments = null,
    IReadOnlyList<PayLoanDeduction>? Loans = null,
    int Decimals = 0,
    PayScale? Scale = null,
    int Stage = 0,
    bool EobiMember = true,
    bool ProvidentFundMember = true);

public record PayLine(int? ComponentId, string Code, string Name, ComponentKind Kind, decimal Amount, decimal FullAmount, bool IsTaxable, int DisplayOrder, int? LoanId = null);

public record PayResult(
    IReadOnlyList<PayLine> Lines,
    decimal TotalEarnings,
    decimal TotalDeductions,
    decimal NetPay,
    decimal EmployerContributions,
    decimal TaxableIncome,
    decimal IncomeTax,
    decimal PayableDays,
    IReadOnlyList<string> Warnings,
    // The year's tax liability that this month's pay implies.
    decimal AnnualTax = 0);

public sealed class PayrollException(string message) : Exception(message);

/// <summary>Components validated and put in an order where everything a formula reads is computed before it.</summary>
public sealed class PayrollPlan
{
    internal record Step(PayComponent Component, Formula? Formula);
    internal List<Step> Earnings { get; } = [];
    internal List<Step> Taxes { get; } = [];
    internal List<Step> Others { get; } = [];
    public IReadOnlyList<string> Errors { get; init; } = [];
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Calculates one payslip. Pure: everything it needs is passed in, so the same code serves the
/// payroll run, the salary preview and the tests.
///
/// Formulas see each component twice: <c>BASIC</c> is the full monthly figure and
/// <c>BASIC_EARNED</c> the amount after proration. Rates (overtime per hour, a day's pay) should use
/// the full figure; contributions on what was actually paid should use the _EARNED one.
/// </summary>
public static class PayrollEngine
{
    public static readonly IReadOnlyDictionary<string, string> SystemVariables = new Dictionary<string, string>
    {
        ["GROSS"] = "Monthly gross salary from the employee's salary record; on a pay scale, the basic pay from the scale",
        ["DAYS_IN_PERIOD"] = "Days in the month on the company's basis (calendar days, or 30)",
        ["EMPLOYED_DAYS"] = "Days employed this month (less for joiners and leavers)",
        ["PAYABLE_DAYS"] = "Employed days minus unpaid days",
        ["ABSENT_DAYS"] = "Absent days (half days count 0.5)",
        ["UNPAID_LEAVE_DAYS"] = "Days of unpaid leave",
        ["PAID_LEAVE_DAYS"] = "Days of paid leave",
        ["LATE_DAYS"] = "Late arrivals this month",
        ["LATE_PENALTY_DAYS"] = "Days deducted under the late-arrival rule",
        ["OT_HOURS"] = "Overtime hours",
        ["WORKED_HOURS"] = "Hours worked",
        ["PRORATION"] = "PAYABLE_DAYS / DAYS_IN_PERIOD",
        ["YEARS_OF_SERVICE"] = "Completed years since joining (decimal)",
        ["GRADE_LEVEL"] = "The employee's grade level number (0 if none)",
        ["SCALE_MIN"] = "Pay scale: the grade's minimum (initial) pay; 0 when not on a scale",
        ["SCALE_INCREMENT"] = "Pay scale: one annual increment",
        ["SCALE_MAX"] = "Pay scale: the grade's maximum pay",
        ["SCALE_STAGE"] = "Pay scale: increments earned (0 at the minimum)",
        ["EOBI_MEMBER"] = "1 if the employee has \"Allow EOBI\" on, otherwise 0",
        ["PF_MEMBER"] = "1 if the employee has \"Allow provident fund\" on, otherwise 0",
        ["TAXABLE_INCOME"] = "Taxable earnings this month (deductions only)",
        ["TAX"] = "Income tax this month (deductions only)",
    };

    private static readonly HashSet<string> DeductionOnly = new(StringComparer.OrdinalIgnoreCase) { "TAXABLE_INCOME", "TAX" };

    /// <summary>Variables that change month to month with attendance.</summary>
    private static readonly HashSet<string> AttendanceVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "DAYS_IN_PERIOD", "EMPLOYED_DAYS", "PAYABLE_DAYS", "ABSENT_DAYS", "UNPAID_LEAVE_DAYS", "PAID_LEAVE_DAYS",
        "LATE_DAYS", "LATE_PENALTY_DAYS", "OT_HOURS", "WORKED_HOURS", "PRORATION",
    };

    /// <summary>
    /// Whether an employee can have their own monthly figure for this component, in place of its rule.
    /// Income tax can (a fixed monthly deduction agreed with the employee, instead of the tax table).
    /// Anything worked out from the month's attendance, like overtime, can't: a fixed figure there
    /// would stop it following the hours.
    /// </summary>
    public static bool IsSetPerEmployee(PayComponent c) => c.Calculation switch
    {
        ComponentCalculation.Fixed or ComponentCalculation.PercentOf or ComponentCalculation.IncomeTax => true,
        ComponentCalculation.Formula => Formula.TryParse(c.FormulaText ?? "", out var f, out _) && !f!.Variables.Any(AttendanceVariables.Contains),
        _ => false
    };

    /// <summary>
    /// The earnings that share out the gross: worked out from GROSS, directly or through another
    /// earning that is (basic as a percentage of gross, a balancing GROSS - BASIC - HOUSE_RENT).
    /// Together they come to the gross; fixed allowances such as fuel are paid on top. Only those an
    /// employee can have their own figure for.
    /// </summary>
    public static IReadOnlySet<int> GrossSplit(IEnumerable<PayComponent> components)
    {
        var earnings = components.Where(c => c.IsActive && c.Kind == ComponentKind.Earning).ToList();
        var byCode = earnings.GroupBy(c => c.Code, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        static IEnumerable<string> Reads(PayComponent c) => c.Calculation switch
        {
            ComponentCalculation.PercentOf when c.BaseCode is { } b => [b],
            ComponentCalculation.Formula when Formula.TryParse(c.FormulaText ?? "", out var f, out _) => f!.Variables,
            _ => [],
        };
        var known = new Dictionary<PayComponent, bool>();
        bool FromGross(PayComponent c, HashSet<PayComponent> path)
        {
            if (known.TryGetValue(c, out var answer)) return answer;
            if (!path.Add(c)) return false; // a cycle; Plan reports it
            answer = Reads(c).Any(name => string.Equals(name, "GROSS", StringComparison.OrdinalIgnoreCase)
                || (byCode.TryGetValue(name.EndsWith("_EARNED", StringComparison.OrdinalIgnoreCase) ? name[..^7] : name, out var other) && FromGross(other, path)));
            path.Remove(c);
            return known[c] = answer;
        }
        return earnings.Where(c => IsSetPerEmployee(c) && FromGross(c, [])).Select(c => c.Id).ToHashSet();
    }

    public static PayrollPlan Plan(IEnumerable<PayComponent> components)
    {
        var active = components.Where(c => c.IsActive).OrderBy(c => c.DisplayOrder).ThenBy(c => c.Code).ToList();
        var errors = new List<string>();
        var byCode = new Dictionary<string, PayComponent>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in active)
            if (!byCode.TryAdd(c.Code, c)) errors.Add($"Two active components share the code {c.Code}.");

        var formulas = new Dictionary<PayComponent, Formula?>();
        var deps = new Dictionary<PayComponent, HashSet<PayComponent>>();
        foreach (var c in active)
        {
            Formula? f = null;
            var reads = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            switch (c.Calculation)
            {
                case ComponentCalculation.Formula:
                    if (!Formula.TryParse(c.FormulaText ?? "", out f, out var parseError)) { errors.Add($"{c.Name}: {parseError}"); break; }
                    reads.UnionWith(f!.Variables);
                    break;
                case ComponentCalculation.PercentOf:
                    if (string.IsNullOrWhiteSpace(c.BaseCode)) errors.Add($"{c.Name}: choose what the percentage is of.");
                    else reads.Add(c.BaseCode);
                    break;
            }

            var mine = new HashSet<PayComponent>();
            foreach (var name in reads)
            {
                if (SystemVariables.ContainsKey(name))
                {
                    if (DeductionOnly.Contains(name) && c.Kind == ComponentKind.Earning) errors.Add($"{c.Name}: earnings cannot use {name}; it depends on the earnings.");
                    continue;
                }
                var code = name.EndsWith("_EARNED", StringComparison.OrdinalIgnoreCase) ? name[..^7] : name;
                if (!byCode.TryGetValue(code, out var other)) { errors.Add($"{c.Name}: unknown name '{name}'."); continue; }
                if (other == c) { errors.Add($"{c.Name}: a component cannot use itself."); continue; }
                if (c.Kind == ComponentKind.Earning && other.Kind != ComponentKind.Earning) errors.Add($"{c.Name}: an earning cannot depend on {other.Name}, which is a {other.Kind.ToString().ToLowerInvariant()}.");
                mine.Add(other);
            }
            formulas[c] = f;
            deps[c] = mine;
        }

        // Taxes implicitly depend on every taxable earning; nothing else needs that edge to order correctly
        // because earnings are always computed first.
        var plan = new PayrollPlan { Errors = errors };
        if (errors.Count > 0) return plan;

        var ordered = new List<PayComponent>();
        var state = new Dictionary<PayComponent, int>(); // 1 = visiting, 2 = done
        bool Visit(PayComponent c, Stack<string> path)
        {
            if (state.GetValueOrDefault(c) == 2) return true;
            if (state.GetValueOrDefault(c) == 1) { errors.Add($"Circular formulas: {string.Join(" → ", path.Reverse().Append(c.Code))}."); return false; }
            state[c] = 1;
            path.Push(c.Code);
            foreach (var d in deps[c]) if (!Visit(d, path)) return false;
            path.Pop();
            state[c] = 2;
            ordered.Add(c);
            return true;
        }
        foreach (var c in active) if (!Visit(c, new Stack<string>())) return new PayrollPlan { Errors = errors };

        foreach (var c in ordered)
        {
            var step = new PayrollPlan.Step(c, formulas[c]);
            if (c.Kind == ComponentKind.Earning) plan.Earnings.Add(step);
            else if (c.Calculation == ComponentCalculation.IncomeTax) plan.Taxes.Add(step);
            else plan.Others.Add(step);
        }
        return plan;
    }

    public static PayResult Calculate(PayrollPlan plan, TaxTable? taxTable, PayInput input)
    {
        if (!plan.IsValid) throw new PayrollException("Pay components have errors: " + string.Join(" ", plan.Errors));
        var a = input.Attendance;
        var warnings = new List<string>();
        var proration = a.DaysInPeriod <= 0 ? 0 : a.PayableDays / a.DaysInPeriod;
        decimal R(decimal v) => Math.Round(v, input.Decimals, MidpointRounding.AwayFromZero);

        var vars = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["GROSS"] = input.GrossSalary,
            ["DAYS_IN_PERIOD"] = a.DaysInPeriod,
            ["EMPLOYED_DAYS"] = a.EmployedDays,
            ["PAYABLE_DAYS"] = a.PayableDays,
            ["ABSENT_DAYS"] = a.AbsentDays,
            ["UNPAID_LEAVE_DAYS"] = a.UnpaidLeaveDays,
            ["PAID_LEAVE_DAYS"] = a.PaidLeaveDays,
            ["LATE_DAYS"] = a.LateDays,
            ["LATE_PENALTY_DAYS"] = a.LatePenaltyDays,
            ["OT_HOURS"] = a.OvertimeHours,
            ["WORKED_HOURS"] = a.WorkedHours,
            ["PRORATION"] = proration,
            ["YEARS_OF_SERVICE"] = input.YearsOfService,
            ["GRADE_LEVEL"] = input.GradeLevel,
            ["SCALE_MIN"] = input.Scale?.Minimum ?? 0,
            ["SCALE_INCREMENT"] = input.Scale?.Increment ?? 0,
            ["SCALE_MAX"] = input.Scale?.Maximum ?? 0,
            ["SCALE_STAGE"] = input.Scale is null ? 0 : input.Stage,
            ["EOBI_MEMBER"] = input.EobiMember ? 1 : 0,
            ["PF_MEMBER"] = input.ProvidentFundMember ? 1 : 0,
        };
        bool AppliesHere(PayComponent c) => c.AppliesTo switch
        {
            ComponentAppliesTo.EobiMembers => input.EobiMember,
            ComponentAppliesTo.ProvidentFundMembers => input.ProvidentFundMember,
            _ => true
        };

        var lines = new List<PayLine>();
        void Compute(PayrollPlan.Step step)
        {
            var c = step.Component;
            decimal full;
            try
            {
                // The employee's own figure replaces the rule, whatever the rule is.
                full = input.FixedAmounts.TryGetValue(c.Id, out var own) ? own : c.Calculation switch
                {
                    ComponentCalculation.Fixed => c.DefaultAmount,
                    ComponentCalculation.PercentOf => Lookup(vars, c.BaseCode!) * c.Percentage / 100m,
                    ComponentCalculation.Formula => step.Formula!.Evaluate(vars),
                    _ => 0
                };
            }
            catch (FormulaException ex) { throw new PayrollException($"{c.Name}: {ex.Message}"); }
            // Not a member: the line is zero, so it's left off the payslip and anything built on it
            // (the employer's matching share, say) comes to zero too.
            if (!AppliesHere(c)) full = 0;
            full = R(full);
            // Usually a balancing rule (GROSS - BASIC - ...) after an own figure took more than the gross.
            if (c.Kind == ComponentKind.Earning && full < 0) warnings.Add($"{c.Name} works out below zero ({full:N0}). Check the amounts entered, or its rule under Pay components.");
            var earned = c.ProrateByAttendance ? R(full * proration) : full;
            vars[c.Code] = full;
            vars[c.Code + "_EARNED"] = earned;
            // A line that is zero even at the full rate (e.g. an allowance this employee doesn't get) is
            // left off the payslip; one reduced to zero by absence stays, so the deduction is visible.
            if (earned != 0 || full != 0)
                lines.Add(new PayLine(c.Id, c.Code, c.Name, c.Kind, earned, full, c.Kind == ComponentKind.Earning && c.IsTaxable, c.DisplayOrder));
        }

        foreach (var step in plan.Earnings) Compute(step);

        var order = 1000;
        foreach (var adj in (input.Adjustments ?? []).Where(x => x.Kind == ComponentKind.Earning))
            lines.Add(new PayLine(null, "ADJ", adj.Description, ComponentKind.Earning, R(adj.Amount), R(adj.Amount), adj.IsTaxable, order++));

        var taxable = lines.Where(l => l.Kind == ComponentKind.Earning && l.IsTaxable).Sum(l => l.Amount);
        vars["TAXABLE_INCOME"] = taxable;

        decimal tax = 0, annualTax = 0;
        foreach (var step in plan.Taxes)
        {
            decimal monthly;
            if (input.FixedAmounts.TryGetValue(step.Component.Id, out var ownTax))
            {
                // The employee's own monthly tax replaces the tax table; the year is that × the months it's deducted over.
                monthly = R(ownTax);
                annualTax += monthly * (taxTable?.DeductionMonths ?? 12);
            }
            else
            {
                if (taxTable is null && taxable > 0) warnings.Add("No tax table is in force for this period, so no income tax was deducted.");
                monthly = R(TaxCalculator.MonthlyTax(taxTable, taxable));
                annualTax += TaxCalculator.AnnualLiability(taxTable, taxable);
            }
            tax += monthly;
            vars[step.Component.Code] = monthly;
            vars[step.Component.Code + "_EARNED"] = monthly;
            if (monthly != 0) lines.Add(new PayLine(step.Component.Id, step.Component.Code, step.Component.Name, ComponentKind.Deduction, monthly, monthly, false, step.Component.DisplayOrder));
        }
        vars["TAX"] = tax;

        foreach (var step in plan.Others) Compute(step);

        foreach (var adj in (input.Adjustments ?? []).Where(x => x.Kind == ComponentKind.Deduction))
            lines.Add(new PayLine(null, "ADJ", adj.Description, ComponentKind.Deduction, R(adj.Amount), R(adj.Amount), false, order++));

        // Loan instalments come last and give way first: they shrink rather than push net pay below zero.
        var earnings = lines.Where(l => l.Kind == ComponentKind.Earning).Sum(l => l.Amount);
        var deductions = lines.Where(l => l.Kind == ComponentKind.Deduction).Sum(l => l.Amount);
        foreach (var loan in input.Loans ?? [])
        {
            var room = Math.Max(0, earnings - deductions);
            var amount = R(Math.Min(loan.Amount, room));
            if (amount < loan.Amount) warnings.Add($"{loan.Description}: only {amount} of the {loan.Amount} instalment could be recovered this month.");
            if (amount <= 0) continue;
            lines.Add(new PayLine(null, "LOAN", loan.Description, ComponentKind.Deduction, amount, R(loan.Amount), false, order++, loan.LoanId));
            deductions += amount;
        }

        var net = earnings - deductions;
        if (net < 0) warnings.Add("Deductions exceed earnings: net pay is negative.");
        var employer = lines.Where(l => l.Kind == ComponentKind.EmployerContribution).Sum(l => l.Amount);
        return new PayResult(lines.OrderBy(l => l.Kind).ThenBy(l => l.DisplayOrder).ToList(),
            earnings, deductions, net, employer, taxable, tax, a.PayableDays, warnings, R(annualTax));
    }

    private static decimal Lookup(Dictionary<string, decimal> vars, string name) =>
        vars.TryGetValue(name, out var v) ? v : throw new PayrollException($"'{name}' has no value yet.");
}

public static class TaxCalculator
{
    /// <summary>
    /// Annualised method: this month's taxable income × the table's months of pay (12, or 16 with
    /// four bonuses), taxed on the annual brackets, ÷ the months it is deducted over (12).
    /// Simple and stable month to month; it does not true-up against year-to-date pay, so a
    /// variable or partial-year income can end the year slightly over- or under-deducted.
    /// </summary>
    public static decimal MonthlyTax(TaxTable? table, decimal monthlyTaxable) =>
        table is null ? 0 : AnnualLiability(table, monthlyTaxable) / Math.Max(1, table.DeductionMonths);

    /// <summary>The year's tax on this month's taxable pay, counted over the table's months of pay.</summary>
    public static decimal AnnualLiability(TaxTable? table, decimal monthlyTaxable) =>
        table is null || monthlyTaxable <= 0 ? 0 : AnnualTax(table, AnnualIncome(table, monthlyTaxable));

    public static decimal AnnualIncome(TaxTable table, decimal monthlyTaxable) => monthlyTaxable * Math.Max(1, table.IncomeMonths);

    public static decimal AnnualTax(TaxTable table, decimal annualIncome)
    {
        var bracket = table.Brackets.OrderBy(b => b.From)
            .LastOrDefault(b => annualIncome > b.From || (b.From == 0 && annualIncome >= 0));
        if (bracket is null) return 0;
        return bracket.FixedAmount + (annualIncome - bracket.From) * bracket.RatePercent / 100m;
    }

    /// <summary>Brackets must start at 0, run without gaps or overlaps, and only the last may be open-ended.</summary>
    public static List<string> Validate(IReadOnlyList<TaxBracket> brackets)
    {
        var errors = new List<string>();
        var sorted = brackets.OrderBy(b => b.From).ToList();
        if (sorted.Count == 0) { errors.Add("Add at least one bracket."); return errors; }
        if (sorted[0].From != 0) errors.Add("The first bracket must start at 0.");
        for (var i = 0; i < sorted.Count; i++)
        {
            var b = sorted[i];
            if (b.RatePercent is < 0 or > 100) errors.Add($"Bracket from {b.From:N0}: rate must be between 0 and 100%.");
            if (b.To is { } to && to <= b.From) errors.Add($"Bracket from {b.From:N0}: 'to' must be above 'from'.");
            if (i < sorted.Count - 1)
            {
                if (b.To is null) errors.Add($"Only the last bracket can be open-ended (bracket from {b.From:N0}).");
                else if (b.To != sorted[i + 1].From) errors.Add($"Gap or overlap between {b.To:N0} and {sorted[i + 1].From:N0}.");
            }
        }
        return errors;
    }
}
