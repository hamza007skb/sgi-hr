using Hrms.Core.Common;

namespace Hrms.Tests;

public class NumberWordsTests
{
    [Theory]
    [InlineData(644_780, "SIX HUNDRED FORTY-FOUR THOUSAND SEVEN HUNDRED EIGHTY ONLY")] // the bank letter on paper
    [InlineData(5_329, "FIVE THOUSAND THREE HUNDRED TWENTY-NINE ONLY")]
    [InlineData(19_450, "NINETEEN THOUSAND FOUR HUNDRED FIFTY ONLY")]
    [InlineData(1_000_000, "ONE MILLION ONLY")]
    [InlineData(2_305_017, "TWO MILLION THREE HUNDRED FIVE THOUSAND SEVENTEEN ONLY")]
    [InlineData(1_000_000_011, "ONE BILLION ELEVEN ONLY")]
    [InlineData(100, "ONE HUNDRED ONLY")]
    [InlineData(0, "ZERO ONLY")]
    public void Whole_amounts(long amount, string words) => Assert.Equal(words, NumberWords.Amount(amount));

    [Fact]
    public void A_fraction_is_written_over_a_hundred() =>
        Assert.Equal("TWELVE THOUSAND THREE HUNDRED TWELVE AND 50/100 ONLY", NumberWords.Amount(12_312.50m));
}
