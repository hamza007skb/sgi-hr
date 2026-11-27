using System.Globalization;
using ClosedXML.Excel;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Services.Employees;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Payroll;

/// <summary>
/// Provident fund history from the old system, one Excel row per ledger line: the month's
/// contributions, a profit, a withdrawal, a loan out or back, markup. All or nothing: a file with
/// any problem imports no rows, and says which rows to fix.
/// </summary>
public class ProvidentFundImporter(HrmsDbContext db, ProvidentFundService fund)
{
    /// <summary>The template's columns; the import also accepts the names in <see cref="Aliases"/>.</summary>
    public static readonly string[] Columns = ["Employee code", "Date", "Salary", "Employee", "Employer", "Profit", "Withdrawal", "PF loan", "Loan repayment", "Markup", "Note"];

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["code"] = "Employee code", ["emp code"] = "Employee code", ["employee code"] = "Employee code",
        ["date"] = "Date", ["month"] = "Date",
        ["salary"] = "Salary",
        ["employee"] = "Employee", ["employee share"] = "Employee", ["employee contribution"] = "Employee",
        ["employer"] = "Employer", ["employer share"] = "Employer", ["employer contribution"] = "Employer",
        ["profit"] = "Profit", ["p.fund profit"] = "Profit", ["pf profit"] = "Profit",
        ["withdrawal"] = "Withdrawal", ["cash withdrawal"] = "Withdrawal", ["cash withdrawl"] = "Withdrawal",
        ["pf loan"] = "PF loan", ["p.fund loan"] = "PF loan", ["loan"] = "PF loan",
        ["loan repayment"] = "Loan repayment", ["repayment"] = "Loan repayment", ["salary loan"] = "Loan repayment",
        ["markup"] = "Markup", ["p.fund markup"] = "Markup", ["loan markup"] = "Markup",
        ["note"] = "Note", ["notes"] = "Note",
    };

    /// <summary><paramref name="Warnings"/>: imported, but worth a look (an instalment plan that lost its loan line).</summary>
    public sealed record Result(int Rows, int Employees, List<string> Errors, List<string>? Warnings = null)
    {
        /// <summary>The employees in the file, for finding their loans still without an instalment plan.</summary>
        public List<int> EmployeeIds { get; init; } = [];
    }

    /// <summary>A workbook with the columns and one example row.</summary>
    public static byte[] Template()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("PF history");
        for (var c = 0; c < Columns.Length; c++) ws.Cell(1, c + 1).Value = Columns[c];
        object[] example = ["00073", new DateTime(2016, 12, 1), 20000, 1533, 1533, "", "", "", "", "", "Example: delete this row"];
        for (var c = 0; c < example.Length; c++) ws.Cell(2, c + 1).Value = example[c] switch { DateTime d => d, int i => i, string s => s, _ => Blank.Value };
        ws.Column(2).Style.DateFormat.Format = "dd/MM/yyyy";
        ws.Row(1).Style.Font.Bold = true;
        ws.Columns().AdjustToContents();
        using var stream = new MemoryStream();
        wb.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>
    /// Reads and adds the rows. <paramref name="replace"/>: history already imported for the
    /// employees in the file is removed first, so a corrected file can be loaded again.
    /// </summary>
    public async Task<Result> ImportAsync(Stream file, bool replace, string by)
    {
        XLWorkbook wb;
        try { wb = new XLWorkbook(file); }
        catch (Exception) { return new(0, 0, ["That isn't an Excel workbook (.xlsx)."]); }
        using var _ = wb;
        var ws = wb.Worksheets.First();
        var header = new Dictionary<string, int>();
        foreach (var cell in ws.Row(1).CellsUsed())
            if (Aliases.TryGetValue(cell.GetString().Trim(), out var name)) header.TryAdd(name, cell.Address.ColumnNumber);
        var missing = new[] { "Employee code", "Date" }.Where(c => !header.ContainsKey(c)).ToList();
        if (missing.Count > 0) return new(0, 0, [$"The first row needs the column(s) {string.Join(", ", missing)}. Download the template for the layout."]);

        var settings = await fund.SettingsAsync();
        // Codes compared as the employee import does: Excel turns 00073 into 73.
        var employees = (await db.Employees.ToListAsync()).GroupBy(e => EmployeeImporter.CodeKey(e.EmployeeCode)).ToDictionary(g => g.Key, g => g.First());
        var errors = new List<string>();
        var entries = new List<ProvidentFundEntry>();
        foreach (var row in ws.RowsUsed().Skip(1))
        {
            string? Text(string column) => header.TryGetValue(column, out var c) ? EmployeeImporter.Text(row.Cell(c))?.Trim() : null;
            decimal? Number(string column, List<string> problems)
            {
                var text = Text(column);
                if (string.IsNullOrEmpty(text) || text is "-" or "—") return null;
                if (decimal.TryParse(text.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v >= 0) return v;
                problems.Add($"{column} \"{text}\" isn't an amount");
                return null;
            }
            var code = Text("Employee code");
            if (string.IsNullOrEmpty(code) && row.CellsUsed().All(c => string.IsNullOrWhiteSpace(c.GetString()))) continue;
            var line = row.RowNumber();
            var problems = new List<string>();
            if (string.IsNullOrEmpty(code) || !employees.TryGetValue(EmployeeImporter.CodeKey(code), out var employee)) { problems.Add($"no employee with code \"{code}\""); employee = null; }
            DateOnly date = default;
            if (!(header.TryGetValue("Date", out var dc) && EmployeeImporter.TryDate(row.Cell(dc), out date))) problems.Add("the date is missing or not a date");
            var entry = new ProvidentFundEntry
            {
                Kind = ProvidentFundEntryKind.History, Date = date, Salary = Number("Salary", problems),
                EmployeeShare = Number("Employee", problems) ?? 0, EmployerShare = Number("Employer", problems) ?? 0,
                Profit = Number("Profit", problems) ?? 0, Withdrawal = Number("Withdrawal", problems) ?? 0,
                Loan = Number("PF loan", problems) ?? 0, LoanRepayment = Number("Loan repayment", problems) ?? 0, Markup = Number("Markup", problems) ?? 0,
                Note = Text("Note") is { Length: > 0 } note ? note[..Math.Min(note.Length, 300)] : null, RecordedBy = by,
            };
            if (problems.Count == 0 && entry.EmployeeShare + entry.EmployerShare + entry.Profit + entry.Withdrawal + entry.Loan + entry.LoanRepayment + entry.Markup == 0)
                continue; // a month with nothing in it (the "-" rows of the old ledger)
            // Contributions from the cut-over on come from payroll; importing them too would count them twice.
            if (settings.PayrollFrom is { } from && date >= from && entry.EmployeeShare + entry.EmployerShare > 0)
                problems.Add($"contributions dated {date:dd/MM/yyyy} fall in months taken from payroll (from {from:MMMM yyyy})");
            if (problems.Count > 0) { errors.Add($"Row {line}: {string.Join("; ", problems)}."); continue; }
            entry.EmployeeId = employee!.Id;
            entries.Add(entry);
        }
        if (errors.Count > 0) return new(0, 0, errors);
        if (entries.Count == 0) return new(0, 0, ["The file has no rows with amounts."]);

        var ids = entries.Select(x => x.EmployeeId).Distinct().ToList();
        var warnings = new List<string>();
        if (replace)
        {
            var old = await db.ProvidentFundEntries.Where(x => x.Kind == ProvidentFundEntryKind.History && ids.Contains(x.EmployeeId)).ToListAsync();
            var oldIds = old.Select(x => x.Id).ToList();
            // An instalment plan set up from an old loan line moves to the same line in the new file.
            foreach (var loan in await db.Loans.Include(l => l.Employee).Where(l => l.ProvidentFundEntryId != null && oldIds.Contains(l.ProvidentFundEntryId.Value)).ToListAsync())
            {
                var was = old.First(x => x.Id == loan.ProvidentFundEntryId);
                if (entries.FirstOrDefault(x => x.EmployeeId == was.EmployeeId && x.Date == was.Date && x.Loan == was.Loan) is { } same) loan.ProvidentFundEntry = same;
                else
                {
                    loan.ProvidentFundEntryId = null;
                    warnings.Add($"{loan.Employee?.FullName}'s PF loan of {was.Loan:N0} on {was.Date:dd/MM/yyyy} isn't in this file any more, so their loan under Loans & advances now shows as paid out on its own date. Check it.");
                }
            }
            db.ProvidentFundEntries.RemoveRange(old);
        }
        db.ProvidentFundEntries.AddRange(entries);
        await db.SaveChangesAsync();
        return new(entries.Count, ids.Count, [], warnings) { EmployeeIds = ids };
    }
}
