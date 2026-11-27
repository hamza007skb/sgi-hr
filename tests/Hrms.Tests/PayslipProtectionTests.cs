using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Services.Payroll;
using PdfSharp.Pdf.IO;

namespace Hrms.Tests;

/// <summary>Payslips open with the date of birth as DDMMYY, on screen and as the PDF's password.</summary>
public class PayslipProtectionTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 10, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly DateOnly Born = new(1990, 8, 25);

    [Fact]
    public void The_pin_is_the_date_of_birth_as_ddmmyy_and_separators_are_ignored()
    {
        Assert.Equal("250890", PayslipLock.PinFor(Born));
        Assert.Equal("050107", PayslipLock.PinFor(new DateOnly(2007, 1, 5)));
        Assert.Null(PayslipLock.PinFor(null));

        var locks = new PayslipLock(new Clock());
        Assert.True(locks.Check(1, Born, "25/08/90").Ok);
        Assert.True(locks.Check(1, Born, " 250890 ").Ok);
        Assert.Equal(PayslipPinResult.Missing, locks.Check(1, Born, "").Result);
        Assert.Equal(PayslipPinResult.NoDateOfBirth, locks.Check(1, null, "250890").Result);
    }

    [Fact]
    public void Five_wrong_tries_lock_the_payslips_for_fifteen_minutes()
    {
        var clock = new Clock();
        var locks = new PayslipLock(clock);
        for (var i = 1; i < PayslipLock.MaxTries; i++)
        {
            var wrong = locks.Check(7, Born, "010101");
            Assert.Equal(PayslipPinResult.Wrong, wrong.Result);
            Assert.Contains($"{PayslipLock.MaxTries - i} tr", wrong.Message);
        }
        Assert.Equal(PayslipPinResult.LockedOut, locks.Check(7, Born, "010101").Result);
        // Locked: even the right date is refused, and someone else isn't affected.
        Assert.Equal(PayslipPinResult.LockedOut, locks.Check(7, Born, "250890").Result);
        Assert.True(locks.Check(8, Born, "250890").Ok);

        clock.Now += PayslipLock.LockFor + TimeSpan.FromSeconds(1);
        Assert.Equal(PayslipPinResult.Wrong, locks.Check(7, Born, "010101").Result); // a fresh count
        Assert.True(locks.Check(7, Born, "250890").Ok);
    }

    [Fact]
    public void The_right_date_clears_the_wrong_tries()
    {
        var locks = new PayslipLock(new Clock());
        for (var i = 0; i < PayslipLock.MaxTries - 1; i++) locks.Check(3, Born, "111111");
        Assert.True(locks.Check(3, Born, "250890").Ok);
        Assert.Contains($"{PayslipLock.MaxTries - 1} tries left", locks.Check(3, Born, "111111").Message);
    }

    [Fact]
    public void The_pdf_opens_only_with_the_date_of_birth()
    {
        var slip = new Payslip
        {
            Id = 1, EmployeeCode = "E-1", EmployeeName = "Ayesha Rahman", Designation = "Officer", PaymentMode = PaymentMode.BankTransfer, BankName = "HBL", Iban = "PK00HABB0000",
            GrossSalary = 100000, DaysInPeriod = 30, PayableDays = 30, TotalEarnings = 100000, TotalDeductions = 5000, NetPay = 95000, TaxableIncome = 100000,
            PayrollRun = new PayrollRun { PeriodStart = new DateOnly(2026, 10, 1), PeriodEnd = new DateOnly(2026, 10, 31) },
            Lines =
            [
                new PayslipLine { Name = "Basic", Kind = ComponentKind.Earning, Amount = 100000, FullAmount = 100000, DisplayOrder = 1 },
                new PayslipLine { Name = "Provident fund", Kind = ComponentKind.Deduction, Amount = 5000, FullAmount = 5000, DisplayOrder = 2 },
            ],
        };
        var bytes = PayslipPdf.Render(slip, new Company { Name = "Globex", CurrencyCode = "PKR" }, null, "250890");

        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Contains("/Encrypt", System.Text.Encoding.Latin1.GetString(bytes));
        Assert.ThrowsAny<Exception>(() => PdfReader.Open(new MemoryStream(bytes), "010101", PdfDocumentOpenMode.Import));
        using var opened = PdfReader.Open(new MemoryStream(bytes), "250890", PdfDocumentOpenMode.Import);
        Assert.Equal(1, opened.PageCount);
        Assert.Equal("PDF", PayslipPdf.FileName(slip)[^3..].ToUpperInvariant());
    }
}
