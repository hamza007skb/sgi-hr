using Hrms.Core.Enums;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services;

namespace Hrms.Tests;

public class UiTests
{
    [Theory]
    [InlineData(PaymentMode.BankTransfer, "Bank transfer")]
    [InlineData(EmploymentType.DailyWage, "Daily wage")]
    [InlineData(EmployeeStatus.Active, "Active")]
    public void Humanize_splits_pascal_case(Enum value, string expected) => Assert.Equal(expected, value.Humanize());

    [Theory]
    [InlineData("2024-01-15", "2024-01-14", "< 1 month")]
    [InlineData("2024-01-15", "2024-02-15", "1 mo")]
    [InlineData("2024-01-15", "2025-01-15", "1 yr")]
    [InlineData("2024-01-31", "2025-03-30", "1 yr 1 mo")]
    public void Tenure_counts_whole_months(string joined, string until, string expected) =>
        Assert.Equal(expected, Ui.Tenure(DateOnly.Parse(joined), DateOnly.Parse(until)));

    [Fact]
    public void Avatar_hue_is_stable_across_processes() =>
        // string.GetHashCode is randomised per process; a fixed expectation proves this isn't using it.
        Assert.Equal(340, Ui.AvatarHue("Zara Ahmed"));

    [Theory]
    [InlineData("ACM", 7, "ACM-0007")]
    [InlineData("", 12, "0012")]
    [InlineData("EMP", 12345, "EMP-12345")]
    public void Employee_codes_are_zero_padded(string prefix, int n, string expected) =>
        Assert.Equal(expected, EmployeeNumberService.Format(prefix, n));
}
