using Hrms.Core.Entities;

namespace Hrms.Tests;

public class LoanTypeTests
{
    private static readonly DateOnly Joined = new(2025, 1, 15);

    [Fact]
    public void A_type_without_limits_allows_any_loan()
    {
        var t = new LoanType { Name = "Salary Loan" };
        Assert.Null(t.CheckLimits(5_000_000, 1_000, Joined, Joined));
    }

    [Fact]
    public void Each_limit_is_checked_with_a_reason()
    {
        var t = new LoanType { Name = "Provident Fund Loan", MaxAmount = 500_000, MaxInstallments = 24, MinServiceMonths = 12 };
        var on = new DateOnly(2026, 10, 15);
        Assert.Null(t.CheckLimits(480_000, 20_000, Joined, on));                              // 24 instalments, 21 months' service
        Assert.Contains("at most 500,000", t.CheckLimits(600_000, 50_000, Joined, on));
        Assert.Contains("within 24 instalments", t.CheckLimits(480_000, 10_000, Joined, on)); // 48 instalments
        Assert.Contains("at least 20,000", t.CheckLimits(480_000, 10_000, Joined, on));
        Assert.Contains("12 months of service", t.CheckLimits(100_000, 10_000, Joined, new DateOnly(2025, 12, 1)));
    }
}
