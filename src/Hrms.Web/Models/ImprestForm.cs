using System.ComponentModel.DataAnnotations;
using Hrms.Core.Entities;

namespace Hrms.Web.Models;

/// <summary>A branch imprest as HR types it in: the branch and date, then the person and the amount.</summary>
public class ImprestForm
{
    public int? Id { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Choose the branch.")]
    public int BranchId { get; set; }
    public DateOnly Date { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Choose the employee.")]
    public int EmployeeId { get; set; }
    [Required(ErrorMessage = "Enter the amount."), Range(0.01, 999_999_999, ErrorMessage = "Enter the amount.")]
    public decimal? Amount { get; set; }
    [Required(ErrorMessage = "Enter the remarks."), StringLength(500)]
    public string? Remarks { get; set; }

    public static ImprestForm From(Imprest x) => new() { Id = x.Id, BranchId = x.BranchId, Date = x.Date, EmployeeId = x.EmployeeId, Amount = x.Amount, Remarks = x.Remarks };
}

/// <summary>What the form shows of a person once chosen, as in the employee's record.</summary>
public record ImprestPerson(int Id, int? BranchId, string Code, string Name, string? FatherName, string? Department, string? Designation, string? Shift, string Joined);
