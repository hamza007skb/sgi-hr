using Hrms.Core.Entities;

namespace Hrms.Web.Models;

public class DashboardViewModel
{
    public record Slice(string Label, int Count);

    public int Headcount { get; init; }
    public int OnProbation { get; init; }
    public int JoinedThisMonth { get; init; }
    public int LeftThisMonth { get; init; }
    public int Female { get; init; }
    public List<Slice> ByDepartment { get; init; } = [];
    public List<Slice> ByBranch { get; init; } = [];
    public List<Employee> RecentJoiners { get; init; } = [];
    public List<Employee> ProbationEnding { get; init; } = [];
    public List<Employee> ContractsEnding { get; init; } = [];
    public List<Employee> Birthdays { get; init; } = [];
    public List<EmployeeDocument> ExpiringDocuments { get; init; } = [];

    // Today, in the company time zone
    public int CheckedInToday { get; init; }
    public int LateToday { get; init; }
    public int OnLeaveToday { get; init; }
    public int AbsentYesterday { get; init; }
    public int PendingApprovals { get; init; }

    /// <summary>Everyone with a birthday or work anniversary today, for the banners at the top.</summary>
    public List<Services.SelfService.Celebration> Celebrations { get; init; } = [];
    public string CompanyName { get; init; } = "";
    public DateOnly Today { get; init; }
}
