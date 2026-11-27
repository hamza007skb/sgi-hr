using System.ComponentModel.DataAnnotations;
using Hrms.Core.Entities;

namespace Hrms.Web.Models;

/// <summary>An expense as HR types it in from the slip.</summary>
public class ExpenseForm
{
    public int? Id { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Choose the employee.")]
    public int EmployeeId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Choose what the expense is for.")]
    public int ExpenseHeadId { get; set; }
    /// <summary>The month it counts against, as yyyy-MM (from a month input). Not "Month": the page's ?month= would fill it.</summary>
    public string Period { get; set; } = "";
    public DateOnly Date { get; set; }
    public decimal? Quantity { get; set; }
    [Required(ErrorMessage = "Enter the amount paid, as on the slip.")]
    public decimal? Amount { get; set; }
    [StringLength(50)]
    public string? Reference { get; set; }
    [StringLength(300)]
    public string? Notes { get; set; }
    [StringLength(300)]
    public string? OverLimitReason { get; set; }
    /// <summary>"Save and add another" stays on the same person (several slips each) rather than moving on to the next.</summary>
    public bool KeepEmployee { get; set; } = true;
    /// <summary>The last save went over the limit: show the reason box.</summary>
    public bool NeedsReason { get; set; }

    public bool TryMonth(out int year, out int month)
    {
        (year, month) = (0, 0);
        var parts = Period.Split('-');
        return parts.Length == 2 && int.TryParse(parts[0], out year) && int.TryParse(parts[1], out month) && year is >= 2000 and <= 2100 && month is >= 1 and <= 12;
    }

    public static ExpenseForm From(Expense x) => new()
    {
        Id = x.Id, EmployeeId = x.EmployeeId, ExpenseHeadId = x.ExpenseHeadId, Period = $"{x.Year:D4}-{x.Month:D2}", Date = x.Date,
        Quantity = x.Quantity, Amount = x.Amount, Reference = x.Reference, Notes = x.Notes, OverLimitReason = x.OverLimitReason,
        NeedsReason = x.OverLimitReason is not null,
    };
}
