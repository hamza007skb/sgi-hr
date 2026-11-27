using Hrms.Core.Entities;
using Hrms.Web.Services.Payroll;

namespace Hrms.Web.Models;

/// <summary>Payroll → Salary changes: one employee's change form, their salary now, and what changed before.</summary>
public class SalaryChangePage
{
    public required Employee Employee { get; init; }
    /// <summary>Everyone the form's employee box can switch to.</summary>
    public required List<Employee> Employees { get; init; }
    public required List<Designation> Designations { get; init; }
    public required List<Branch> Branches { get; init; }
    public required List<Department> Departments { get; init; }
    /// <summary>The latest salary revision (it may start in the future); null when none is set.</summary>
    public EmployeeSalary? Salary { get; init; }
    public required List<HistoryRow> History { get; init; }
    /// <summary>A change still waiting for its date to move the employee.</summary>
    public EmployeeChange? Pending { get; init; }
    /// <summary>What was typed, when a save was refused.</summary>
    public EmployeeChangeInput? Input { get; init; }
    public required string Currency { get; init; }

    /// <summary>Increments, decrements and revised salaries work on an individual gross, not on a pay scale.</summary>
    public bool CanChangePay => Salary is { Basis: Core.Enums.SalarySystem.Individual };

    /// <summary>
    /// One line of the history: a change made on this page, or a salary revision made elsewhere
    /// (the Salaries page, the employee form, an import).
    /// </summary>
    public record HistoryRow(DateOnly Date, string Kind, string? Title, decimal? Increment, decimal? Decrement, decimal? Percent, decimal? Gross,
        string? Moves, EmployeeChange? Change, bool CanUndo);
}

/// <summary>A line of the Salary changes employee list.</summary>
public record SalaryChangeListRow(Employee Employee, decimal? Gross, EmployeeChange? LastChange);
