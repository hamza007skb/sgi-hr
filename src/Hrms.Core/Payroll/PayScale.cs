using System.Globalization;
using Hrms.Core.Entities;

namespace Hrms.Core.Payroll;

/// <summary>
/// A grade's pay scale, written minimum – increment – maximum (e.g. 45,070 – 3,420 – 147,670).
/// Stage 0 is the minimum; each stage adds one annual increment; the maximum is never exceeded.
/// </summary>
public readonly record struct PayScale(decimal Minimum, decimal Increment, decimal Maximum)
{
    /// <summary>The grade's scale, or null when it has no complete one (it's then only a salary band).</summary>
    public static PayScale? Of(Grade? g) =>
        g is { MinSalary: { } min, AnnualIncrement: { } inc, MaxSalary: { } max } && min >= 0 && inc > 0 && max >= min ? new PayScale(min, inc, max) : null;

    /// <summary>Increments it takes to reach the maximum: the highest stage.</summary>
    public int Stages => (int)Math.Ceiling((Maximum - Minimum) / Increment);

    public decimal BasicAt(int stage) => Math.Min(Minimum + Math.Clamp(stage, 0, Stages) * Increment, Maximum);

    /// <summary>
    /// The lowest stage paying at least <paramref name="amount"/>: where someone lands when moved to
    /// this scale (on promotion) without a pay cut. The top stage if even that pays less.
    /// </summary>
    public int StageFor(decimal amount) =>
        amount <= Minimum ? 0 : Math.Min(Stages, (int)Math.Ceiling((amount - Minimum) / Increment));

    public override string ToString() => string.Join(" – ", new[] { Minimum, Increment, Maximum }.Select(v => v.ToString("#,0.##", CultureInfo.InvariantCulture)));
}

/// <summary>What payroll needs from a salary revision, whichever way pay is set.</summary>
public sealed record ResolvedSalary(decimal Gross, IReadOnlyDictionary<int, decimal> FixedAmounts, PayScale? Scale, int Stage, int GradeLevel);

public static class SalaryResolution
{
    /// <summary>
    /// Individual: the agreed gross and the employee's own fixed amounts. Pay scale: basic pay from
    /// the revision's grade and stage, the grade's allowances, and the employee's own amounts on top.
    /// </summary>
    /// <param name="grade">For pay scale: the revision's grade, with its allowances. Otherwise the employee's grade (for GRADE_LEVEL), or null.</param>
    public static (ResolvedSalary? Salary, string? Error) Resolve(EmployeeSalary salary, Grade? grade)
    {
        var own = salary.Lines.ToDictionary(l => l.PayComponentId, l => l.Amount);
        if (salary.Basis != Enums.SalarySystem.PayScale)
            return (new ResolvedSalary(salary.GrossSalary, own, null, 0, grade?.Level ?? 0), null);

        if (grade is null || grade.Id != salary.GradeId) return (null, "The salary is on a pay scale but its grade is missing.");
        if (PayScale.Of(grade) is not { } scale)
            return (null, $"Grade {grade.Name} has no complete pay scale. Set its minimum, annual increment and maximum.");
        var stage = Math.Clamp(salary.Stage ?? 0, 0, scale.Stages);
        var amounts = grade.Allowances.ToDictionary(a => a.PayComponentId, a => a.Amount);
        foreach (var (component, amount) in own) amounts[component] = amount;
        return (new ResolvedSalary(scale.BasicAt(stage), amounts, scale, stage, grade.Level), null);
    }
}
