namespace Hrms.Core.Common;

/// <summary>Amounts in words for bank letters and cheques: "SIX HUNDRED FORTY-FOUR THOUSAND SEVEN HUNDRED EIGHTY ONLY".</summary>
public static class NumberWords
{
    private static readonly string[] Ones =
        ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
         "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] Tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];
    private static readonly (long Size, string Name)[] Scales = [(1_000_000_000_000, "trillion"), (1_000_000_000, "billion"), (1_000_000, "million"), (1_000, "thousand")];

    /// <summary>A whole number in words, lower case: 644780 → "six hundred forty-four thousand seven hundred eighty".</summary>
    public static string Words(long n)
    {
        if (n == 0) return "zero";
        if (n < 0) return "minus " + Words(-n);
        var parts = new List<string>();
        foreach (var (size, name) in Scales)
        {
            if (n < size) continue;
            parts.Add($"{UnderThousand((int)(n / size))} {name}");
            n %= size;
        }
        if (n > 0) parts.Add(UnderThousand((int)n));
        return string.Join(" ", parts);
    }

    private static string UnderThousand(int n)
    {
        var parts = new List<string>();
        if (n >= 100) { parts.Add($"{Ones[n / 100]} hundred"); n %= 100; }
        if (n >= 20) parts.Add(n % 10 == 0 ? Tens[n / 10] : $"{Tens[n / 10]}-{Ones[n % 10]}");
        else if (n > 0) parts.Add(Ones[n]);
        return string.Join(" ", parts);
    }

    /// <summary>An amount as a bank letter writes it, in capitals ending "ONLY"; any fraction as "AND 50/100".</summary>
    public static string Amount(decimal amount)
    {
        var rounded = Math.Round(Math.Abs(amount), 2);
        var whole = (long)Math.Truncate(rounded);
        var cents = (int)((rounded - whole) * 100);
        var words = Words(whole) + (cents > 0 ? $" and {cents:00}/100" : "");
        return $"{(amount < 0 ? "minus " : "")}{words} only".ToUpperInvariant();
    }
}
