using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Infrastructure;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;

namespace Hrms.Web.Services.Payroll;

public enum PayslipPinResult { Ok, Missing, Wrong, LockedOut, NoDateOfBirth }

/// <summary>The outcome of a try, with what to tell the employee.</summary>
public sealed record PayslipPinCheck(PayslipPinResult Result, string? Message)
{
    public bool Ok => Result == PayslipPinResult.Ok;
}

/// <summary>
/// An employee's payslips open with their date of birth as DDMMYY, the way a bank statement's PDF
/// does: on screen (web and app) and as the password of the downloaded PDF. A six-digit date is
/// easy to guess, so five wrong tries lock that employee's payslips for fifteen minutes, on the web
/// and the app alike. Kept in memory: a restart forgets the count, which is fine for this.
/// </summary>
public sealed class PayslipLock(TimeProvider time)
{
    public const int MaxTries = 5;
    public static readonly TimeSpan LockFor = TimeSpan.FromMinutes(15);
    public const string Hint = "Enter your date of birth as DDMMYY, for example 250890 for 25 August 1990.";

    private readonly ConcurrentDictionary<int, (int Fails, DateTimeOffset? Until)> _tries = new();

    /// <summary>The PIN for a date of birth: day, month and year, two digits each.</summary>
    public static string? PinFor(DateOnly? dateOfBirth) => dateOfBirth?.ToString("ddMMyy", CultureInfo.InvariantCulture);

    /// <summary>Only the digits typed: "25/08/90" and "25 08 90" both count as 250890.</summary>
    public static string Digits(string? typed) => new((typed ?? "").Where(char.IsAsciiDigit).ToArray());

    public PayslipPinCheck Check(int employeeId, DateOnly? dateOfBirth, string? typed)
    {
        var now = time.GetUtcNow();
        var state = _tries.GetValueOrDefault(employeeId);
        if (state.Until is { } until && until > now)
            return new(PayslipPinResult.LockedOut, $"Too many wrong tries. Your payslips are locked for {Math.Max(1, (int)Math.Ceiling((until - now).TotalMinutes))} more minute(s).");
        if (PinFor(dateOfBirth) is not { } pin)
            return new(PayslipPinResult.NoDateOfBirth, "Your date of birth isn't on record, so your payslip can't be unlocked. Ask HR to add it.");
        var digits = Digits(typed);
        if (digits.Length == 0) return new(PayslipPinResult.Missing, $"Your payslip is protected. {Hint}");

        if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(digits), Encoding.ASCII.GetBytes(pin)))
        {
            _tries.TryRemove(employeeId, out _);
            return new(PayslipPinResult.Ok, null);
        }
        var fails = (state.Until is null ? state.Fails : 0) + 1; // a lock that has run out starts the count again
        if (fails >= MaxTries)
        {
            _tries[employeeId] = (0, now + LockFor);
            return new(PayslipPinResult.LockedOut, $"That's {MaxTries} wrong tries. Your payslips are locked for {LockFor.TotalMinutes:0} minutes.");
        }
        _tries[employeeId] = (fails, null);
        var left = MaxTries - fails;
        return new(PayslipPinResult.Wrong, $"That date of birth doesn't match our records. {Hint} {left} {(left == 1 ? "try" : "tries")} left.");
    }
}

/// <summary>
/// A payslip as a PDF that opens only with the employee's date of birth (DDMMYY), AES-256 encrypted.
/// The same content as the payslip screen. Fonts come from Windows (the server runs on IIS).
/// </summary>
public static class PayslipPdf
{
    private static readonly Color Brand = new(0x4F, 0x46, 0xE5), Ink = new(0x0F, 0x17, 0x2A), Muted = new(0x64, 0x74, 0x8B),
        Line = new(0xE2, 0xE8, 0xF0), Tint = new(0xEE, 0xF2, 0xFF);

    static PayslipPdf()
    {
        if (OperatingSystem.IsWindows()) GlobalFontSettings.UseWindowsFontsUnderWindows = true;
    }

    public static string FileName(Payslip p) => $"Payslip-{p.PayrollRun!.PeriodStart:yyyy-MM}-{p.EmployeeCode}.pdf";

    /// <summary>The PDF of a loaded payslip, with the company's logo, locked with <paramref name="password"/>.</summary>
    public static async Task<byte[]> RenderAsync(Hrms.Web.Data.HrmsDbContext db, FileStorage storage, Payslip p, string password)
    {
        var company = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(db.Companies, c => c.Id == p.CompanyId);
        (byte[], string)? logo = null;
        if (company.LogoPath is { } path && storage.Open(path) is { } stream)
        {
            await using (stream)
            {
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy);
                logo = (copy.ToArray(), Path.GetExtension(path));
            }
        }
        return Render(p, company, logo, password);
    }

    /// <param name="logo">The company logo's bytes and file extension, when it has one PDFs can show.</param>
    public static byte[] Render(Payslip p, Company company, (byte[] Bytes, string Extension)? logo, string password)
    {
        var run = p.PayrollRun!;
        var currency = company.CurrencyCode;
        var doc = new Document();
        doc.Info.Title = $"Payslip {run.PeriodStart:MMMM yyyy} · {p.EmployeeName}";
        doc.Info.Author = company.LegalName ?? company.Name;
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = "Arial";
        normal.Font.Size = 9.5;
        normal.Font.Color = Ink;

        var section = doc.AddSection();
        section.PageSetup = doc.DefaultPageSetup.Clone();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromCentimeter(1.6);
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromCentimeter(1.8);
        var width = Unit.FromCentimeter(21 - 3.6);

        // Company on the left, "Payslip" and the month on the right.
        var head = section.AddTable();
        head.AddColumn(width * 0.62);
        head.AddColumn(width * 0.38);
        var hr = head.AddRow();
        var left = hr.Cells[0];
        if (logo is { } l && l.Extension.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp")
        {
            var image = left.AddImage("base64:" + Convert.ToBase64String(l.Bytes));
            image.Height = Unit.FromCentimeter(1.4);
            image.LockAspectRatio = true;
            left.AddParagraph().Format.SpaceAfter = 2;
        }
        var name = left.AddParagraph(company.LegalName ?? company.Name);
        name.Format.Font.Size = 13;
        name.Format.Font.Bold = true;
        if (!string.IsNullOrWhiteSpace(company.Address)) Small(left.AddParagraph(company.Address));
        var right = hr.Cells[1];
        right.Format.Alignment = ParagraphAlignment.Right;
        var title = right.AddParagraph("PAYSLIP");
        title.Format.Font.Size = 16;
        title.Format.Font.Bold = true;
        title.Format.Font.Color = Brand;
        right.AddParagraph(run.PeriodStart.ToString("MMMM yyyy")).Format.Font.Size = 11;
        Rule(section);

        // Who, and how they were paid.
        var facts = section.AddTable();
        foreach (var share in new[] { 0.17, 0.33, 0.17, 0.33 }) facts.AddColumn(width * share);
        var bank = string.Join(" ", new[] { p.BankName, p.Iban ?? p.BankAccountNo }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var payment = p.PaymentMode.Humanize() + (p.PaymentMode == PaymentMode.BankTransfer && bank.Length > 0 ? $" · {bank}" : "");
        var days = $"{p.PayableDays:0.#} of {p.DaysInPeriod:0}" + (p.DeductedDays > 0 ? $" ({p.DeductedDays:0.#} unpaid)" : "");
        (string, string)[] leftFacts = [("Employee", $"{p.EmployeeName} ({p.EmployeeCode})"), ("Designation", p.Designation ?? "—"), ("Department", p.Department ?? "—"), ("Branch", p.Branch ?? "—")];
        var rightFacts = new List<(string, string)> { ("Monthly gross", $"{currency} {Ui.Money(p.GrossSalary)}"), ("Payable days", days) };
        if (p.OvertimeHours > 0) rightFacts.Add(("Overtime", $"{p.OvertimeHours:0.#} h"));
        rightFacts.Add(("Payment", payment));
        for (var i = 0; i < Math.Max(leftFacts.Length, rightFacts.Count); i++)
        {
            var row = facts.AddRow();
            row.TopPadding = row.BottomPadding = 2;
            if (i < leftFacts.Length) Fact(row, 0, leftFacts[i]);
            if (i < rightFacts.Count) Fact(row, 2, rightFacts[i]);
        }
        section.AddParagraph().Format.SpaceAfter = 8;

        // Earnings beside deductions.
        var earnings = p.Lines.Where(x => x.Kind == ComponentKind.Earning).OrderBy(x => x.DisplayOrder).ToList();
        var deductions = p.Lines.Where(x => x.Kind == ComponentKind.Deduction).OrderBy(x => x.DisplayOrder).ToList();
        var lines = section.AddTable();
        lines.Borders.Bottom.Color = Line;
        foreach (var share in new[] { 0.32, 0.18, 0.32, 0.18 }) lines.AddColumn(width * share);
        var th = lines.AddRow();
        th.Shading.Color = Tint;
        th.Format.Font.Bold = true;
        th.TopPadding = th.BottomPadding = 4;
        Cell(th, 0, "Earnings");
        Cell(th, 1, "Amount", right: true);
        Cell(th, 2, "Deductions");
        Cell(th, 3, "Amount", right: true);
        for (var i = 0; i < Math.Max(Math.Max(earnings.Count, deductions.Count), 1); i++)
        {
            var row = lines.AddRow();
            row.TopPadding = row.BottomPadding = 3;
            row.Borders.Bottom.Color = Line;
            if (i < earnings.Count) { Cell(row, 0, earnings[i].Name); Cell(row, 1, Ui.Money(earnings[i].Amount), right: true); }
            if (i < deductions.Count) { Cell(row, 2, deductions[i].Name); Cell(row, 3, Ui.Money(deductions[i].Amount), right: true); }
            else if (i == 0) Cell(row, 2, "None", color: Muted);
        }
        var total = lines.AddRow();
        total.Format.Font.Bold = true;
        total.TopPadding = total.BottomPadding = 4;
        Cell(total, 0, "Total earnings");
        Cell(total, 1, Ui.Money(p.TotalEarnings), right: true);
        Cell(total, 2, "Total deductions");
        Cell(total, 3, Ui.Money(p.TotalDeductions), right: true);
        section.AddParagraph().Format.SpaceAfter = 10;

        // Net pay.
        var net = section.AddTable();
        net.AddColumn(width * 0.6);
        net.AddColumn(width * 0.4);
        var nr = net.AddRow();
        nr.Shading.Color = Tint;
        nr.TopPadding = nr.BottomPadding = 8;
        nr.Cells[0].AddParagraph("Net pay").Format.Font.Color = Muted;
        var amount = nr.Cells[0].AddParagraph($"{currency} {Ui.Money(p.NetPay)}");
        amount.Format.Font.Size = 16;
        amount.Format.Font.Bold = true;
        amount.Format.LeftIndent = nr.Cells[0].Format.LeftIndent = Unit.FromPoint(6);
        nr.Cells[1].Format.Alignment = ParagraphAlignment.Right;
        nr.Cells[1].Format.RightIndent = Unit.FromPoint(6);
        nr.Cells[1].VerticalAlignment = VerticalAlignment.Center;
        if (run.PaidOn is { } paid) { nr.Cells[1].AddParagraph("Paid on").Format.Font.Color = Muted; nr.Cells[1].AddParagraph(Ui.Date(paid)).Format.Font.Bold = true; }
        else nr.Cells[1].AddParagraph("Approved, payment pending").Format.Font.Color = Muted;
        section.AddParagraph().Format.SpaceAfter = 8;

        var employer = p.Lines.Where(x => x.Kind == ComponentKind.EmployerContribution).OrderBy(x => x.DisplayOrder).ToList();
        if (employer.Count > 0)
            Small(section.AddParagraph("Paid by the employer on your behalf: " + string.Join(" · ", employer.Select(x => $"{x.Name} {Ui.Money(x.Amount)}"))));
        Small(section.AddParagraph($"Taxable income this month: {Ui.Money(p.TaxableIncome)}" + (p.IncomeTax > 0 ? $" · income tax {Ui.Money(p.IncomeTax)}" : "") + "."));
        Small(section.AddParagraph("This is a computer-generated payslip and needs no signature. It is protected with your date of birth (DDMMYY)."));

        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        var pdf = renderer.PdfDocument;
        // AES-256. Opening needs the date of birth; changing it would need a random owner password nobody has.
        pdf.SecurityHandler.SetEncryptionToV5();
        pdf.SecuritySettings.UserPassword = password;
        pdf.SecuritySettings.OwnerPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        pdf.SecuritySettings.PermitModifyDocument = false;
        pdf.SecuritySettings.PermitAnnotations = false;
        pdf.SecuritySettings.PermitAssembleDocument = false;
        using var stream = new MemoryStream();
        pdf.Save(stream, false);
        return stream.ToArray();
    }

    private static void Small(Paragraph p)
    {
        p.Format.Font.Size = 8.5;
        p.Format.Font.Color = Muted;
        p.Format.SpaceAfter = 3;
    }

    private static void Rule(Section section)
    {
        var p = section.AddParagraph();
        p.Format.Borders.Bottom.Color = Line;
        p.Format.Borders.Bottom.Width = 1;
        p.Format.SpaceAfter = 10;
    }

    private static void Fact(Row row, int column, (string Label, string Value) fact)
    {
        row.Cells[column].AddParagraph(fact.Label).Format.Font.Color = Muted;
        row.Cells[column + 1].AddParagraph(fact.Value).Format.Font.Bold = column == 0 && fact.Label == "Employee";
    }

    private static void Cell(Row row, int column, string text, bool right = false, Color? color = null)
    {
        var p = row.Cells[column].AddParagraph(text);
        if (right) p.Format.Alignment = ParagraphAlignment.Right;
        if (color is { } c) p.Format.Font.Color = c;
        row.Cells[column].Format.LeftIndent = Unit.FromPoint(4);
        row.Cells[column].Format.RightIndent = Unit.FromPoint(4);
    }
}
