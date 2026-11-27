using Hrms.Core.Common;
using System.Globalization;
using ClosedXML.Excel;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Models;
using Hrms.Web.Services.Time;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

[Permission(Permissions.AttendanceView)]
[Route("attendance/{action=Index}/{id?}")]
public class AttendanceController(HrmsDbContext db, AttendanceProcessor processor, PunchService punches, TimeProvider time) : AppController
{
    private async Task<CompanyClock> Clock() => new(await db.Companies.SingleAsync(c => c.Id == CompanyId), time);

    // ---- daily -------------------------------------------------------------------------------

    public async Task<IActionResult> Index(DateOnly? date, int? branchId, int? departmentId, string? status)
    {
        var clock = await Clock();
        var day = date ?? clock.Today;
        var employees = await Scope(branchId, departmentId)
            .Where(e => e.DateOfJoining <= day && (e.DateOfLeaving == null || e.DateOfLeaving >= day))
            .Include(e => e.Department).Include(e => e.Designation).OrderBy(e => e.FirstName).ToListAsync();
        var ids = employees.Select(e => e.Id).ToList();
        var days = await db.AttendanceDays.Include(d => d.LeaveType).Where(d => d.Date == day && ids.Contains(d.EmployeeId)).ToDictionaryAsync(d => d.EmployeeId);

        var rows = employees.Select(e => (e, days.GetValueOrDefault(e.Id))).ToList();
        var counts = new Dictionary<string, int>
        {
            ["present"] = rows.Count(r => r.Item2?.Status is AttendanceStatus.Present or AttendanceStatus.HalfDay or AttendanceStatus.MissingPunch
                                          || (r.Item2?.Status == AttendanceStatus.InProgress && r.Item2.PunchCount > 0)),
            ["late"] = rows.Count(r => r.Item2?.IsLate == true),
            ["absent"] = rows.Count(r => r.Item2?.Status == AttendanceStatus.Absent),
            ["leave"] = rows.Count(r => r.Item2?.Status == AttendanceStatus.OnLeave),
            ["missing"] = rows.Count(r => r.Item2?.Status == AttendanceStatus.MissingPunch),
            ["notin"] = rows.Count(r => r.Item2 is null || (r.Item2.Status == AttendanceStatus.InProgress && r.Item2.PunchCount == 0)),
        };
        rows = status switch
        {
            "present" => rows.Where(r => r.Item2 is { PunchCount: > 0 }).ToList(),
            "late" => rows.Where(r => r.Item2?.IsLate == true).ToList(),
            "absent" => rows.Where(r => r.Item2?.Status == AttendanceStatus.Absent).ToList(),
            "leave" => rows.Where(r => r.Item2?.Status == AttendanceStatus.OnLeave).ToList(),
            "missing" => rows.Where(r => r.Item2?.Status == AttendanceStatus.MissingPunch).ToList(),
            "notin" => rows.Where(r => r.Item2 is null || (r.Item2.Status == AttendanceStatus.InProgress && r.Item2.PunchCount == 0)).ToList(),
            _ => rows
        };
        await Lookups(branchId, departmentId);
        ViewBag.Employees = new SelectList(employees.Select(e => new { e.Id, Name = $"{e.FullName} ({e.EmployeeCode})" }), "Id", "Name");
        return View(new DailyAttendanceViewModel { Date = day, IsToday = day == clock.Today, BranchId = branchId, DepartmentId = departmentId, Status = status, Rows = rows, Counts = counts });
    }

    // ---- monthly register --------------------------------------------------------------------

    public async Task<IActionResult> Register(int? year, int? month, int? branchId, int? departmentId)
    {
        var model = await BuildRegister(year, month, branchId, departmentId);
        await Lookups(branchId, departmentId);
        return View(model);
    }

    public async Task<IActionResult> ExportRegister(int? year, int? month, int? branchId, int? departmentId)
    {
        var m = await BuildRegister(year, month, branchId, departmentId);
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add($"{m.First:MMM yyyy}");
        ws.Cell(1, 1).Value = "Code";
        ws.Cell(1, 2).Value = "Employee";
        for (var d = 1; d <= m.DaysInMonth; d++) ws.Cell(1, 2 + d).Value = d;
        string[] totals = ["Present", "Half", "Absent", "Leave", "Late", "Missing", "Worked h", "OT h"];
        for (var i = 0; i < totals.Length; i++) ws.Cell(1, 3 + m.DaysInMonth + i).Value = totals[i];

        var row = 2;
        foreach (var e in m.Employees)
        {
            ws.Cell(row, 1).Value = e.EmployeeCode;
            ws.Cell(row, 2).Value = e.FullName;
            var own = m.Days.Where(kv => kv.Key.EmployeeId == e.Id).Select(kv => kv.Value).ToList();
            for (var d = 1; d <= m.DaysInMonth; d++)
            {
                var day = m.Days.GetValueOrDefault((e.Id, new DateOnly(m.Year, m.Month, d)));
                var cell = ws.Cell(row, 2 + d);
                cell.Value = AttendanceUi.Badge(day).Code;
                cell.Style.Fill.BackgroundColor = day?.Status switch
                {
                    AttendanceStatus.Absent => XLColor.FromHtml("#FDE2E4"),
                    AttendanceStatus.OnLeave => XLColor.FromHtml("#E0E7FF"),
                    AttendanceStatus.Holiday or AttendanceStatus.WeeklyOff => XLColor.FromHtml("#F1F5F9"),
                    AttendanceStatus.MissingPunch or AttendanceStatus.HalfDay => XLColor.FromHtml("#FEF3C7"),
                    _ => XLColor.NoColor
                };
            }
            var c = 3 + m.DaysInMonth;
            ws.Cell(row, c++).Value = own.Count(x => x.Status == AttendanceStatus.Present);
            ws.Cell(row, c++).Value = own.Count(x => x.Status == AttendanceStatus.HalfDay);
            ws.Cell(row, c++).Value = own.Sum(x => x.AbsentDays);
            ws.Cell(row, c++).Value = own.Sum(x => x.LeaveDays);
            ws.Cell(row, c++).Value = own.Count(x => x.IsLate);
            ws.Cell(row, c++).Value = own.Count(x => x.Status == AttendanceStatus.MissingPunch);
            ws.Cell(row, c++).Value = Math.Round(own.Sum(x => x.WorkedMinutes) / 60.0, 1);
            ws.Cell(row, c).Value = Math.Round(own.Sum(x => x.OvertimeMinutes) / 60.0, 1);
            row++;
        }
        ws.Row(1).Style.Font.Bold = true;
        ws.Range(1, 3, row - 1, 2 + m.DaysInMonth).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.SheetView.FreezeRows(1);
        ws.SheetView.FreezeColumns(2);
        ws.Column(2).AdjustToContents();
        for (var d = 1; d <= m.DaysInMonth; d++) ws.Column(2 + d).Width = 4;

        var stream = new MemoryStream();
        wb.SaveAs(stream);
        stream.Position = 0;
        db.AddAuditEvent(AuditAction.Exported, $"Attendance register, {m.First:MMMM yyyy} (Excel)", CompanyId);
        await db.SaveChangesAsync();
        return File(stream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"attendance-{m.Year}-{m.Month:D2}.xlsx");
    }

    private async Task<MonthRegisterViewModel> BuildRegister(int? year, int? month, int? branchId, int? departmentId)
    {
        var today = (await Clock()).Today;
        var (y, mo) = (year ?? today.Year, Math.Clamp(month ?? today.Month, 1, 12));
        var first = new DateOnly(y, mo, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var employees = await Scope(branchId, departmentId)
            .Where(e => e.DateOfJoining <= last && (e.DateOfLeaving == null || e.DateOfLeaving >= first))
            .OrderBy(e => e.FirstName).ToListAsync();
        var ids = employees.Select(e => e.Id).ToList();
        var days = await db.AttendanceDays.Include(d => d.LeaveType).Where(d => d.Date >= first && d.Date <= last && ids.Contains(d.EmployeeId))
            .ToDictionaryAsync(d => (d.EmployeeId, d.Date));
        return new MonthRegisterViewModel { Year = y, Month = mo, BranchId = branchId, DepartmentId = departmentId, Employees = employees, Days = days };
    }

    // ---- one employee ------------------------------------------------------------------------

    [ActionName("Employee")]
    public async Task<IActionResult> EmployeeMonth(int id, int? year, int? month)
    {
        var e = await db.Employees.Include(x => x.Shift).Include(x => x.Branch).FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();
        return View("EmployeeMonth", await BuildEmployeeMonth(db, await Clock(), e, year, month, selfService: false));
    }

    internal static async Task<EmployeeMonthViewModel> BuildEmployeeMonth(HrmsDbContext db, CompanyClock clock, Employee e, int? year, int? month, bool selfService)
    {
        var today = clock.Today;
        var (y, mo) = (year ?? today.Year, Math.Clamp(month ?? today.Month, 1, 12));
        var first = new DateOnly(y, mo, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var fromUtc = clock.ToUtc(first.ToDateTime(TimeOnly.MinValue).AddHours(-6));
        var toUtc = clock.ToUtc(last.ToDateTime(TimeOnly.MinValue).AddDays(1).AddHours(12));
        return new EmployeeMonthViewModel
        {
            Employee = e, Year = y, Month = mo, SelfService = selfService, ToLocal = clock.ToLocal,
            Days = await db.AttendanceDays.Include(d => d.LeaveType).Include(d => d.Shift)
                .Where(d => d.EmployeeId == e.Id && d.Date >= first && d.Date <= last).OrderBy(d => d.Date).ToListAsync(),
            Punches = await db.AttendancePunches.Include(p => p.Device)
                .Where(p => p.EmployeeId == e.Id && p.PunchTimeUtc >= fromUtc && p.PunchTimeUtc < toUtc).OrderBy(p => p.PunchTimeUtc).ToListAsync()
        };
    }

    // ---- corrections -------------------------------------------------------------------------

    /// <summary>HR records a punch by hand, e.g. the device was down. Kept as its own source, with a note, for the audit trail.</summary>
    [HttpPost, Permission(Permissions.AttendanceManage)]
    public async Task<IActionResult> AddPunch(int employeeId, DateOnly date, TimeOnly time, PunchDirection direction, string? note, string? returnUrl)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == employeeId)) return NotFound();
        if (string.IsNullOrWhiteSpace(note)) Error("Say why the punch is being added by hand.");
        else
        {
            var clock = await Clock();
            var local = date.ToDateTime(time);
            if (local > clock.NowLocal) Error("A punch cannot be in the future.");
            else
            {
                var added = await punches.AddAsync([new NewPunch(employeeId, clock.ToUtc(local), PunchSource.Manual, direction, Note: note.Trim(), RecordedBy: CurrentUserName)]);
                if (added == 0) Error("That punch already exists."); else Success($"Punch added at {local:dd MMM HH:mm}.");
            }
        }
        return LocalRedirectOr(returnUrl, Url.Action("Employee", new { id = employeeId, year = date.Year, month = date.Month })!);
    }

    [HttpGet, Permission(Permissions.AttendanceManage)]
    public IActionResult Import() => View();

    /// <summary>
    /// For devices that can't push: a CSV/Excel export with a biometric ID and a date-time per row.
    /// Re-importing the same file is harmless; duplicates are skipped.
    /// </summary>
    [HttpPost, Permission(Permissions.AttendanceManage)]
    public async Task<IActionResult> Import(IFormFile? file)
    {
        if (file is null || file.Length == 0) { Error("Choose a file."); return View(); }
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        // .dat is what ZKTeco terminals write to a USB stick (1_attlog.dat): user number, tab, date and time.
        if (ext is not (".csv" or ".txt" or ".dat" or ".xlsx")) { Error("Upload a .csv, .xlsx or device .dat file."); return View(); }

        var rows = new List<(int Line, string Pin, string When)>();
        if (ext == ".xlsx")
        {
            using var wb = new XLWorkbook(file.OpenReadStream());
            foreach (var r in wb.Worksheet(1).RowsUsed())
                rows.Add((r.RowNumber(), r.Cell(1).GetString(), r.Cell(2).TryGetValue<DateTime>(out var dt) ? dt.ToString("yyyy-MM-dd HH:mm:ss") : r.Cell(2).GetString()));
        }
        else
        {
            using var reader = new StreamReader(file.OpenReadStream());
            var n = 0;
            while (await reader.ReadLineAsync() is { } line)
            {
                n++;
                var parts = line.Split([',', '\t', ';']);
                if (parts.Length >= 2) rows.Add((n, parts[0].Trim().Trim('"'), parts[1].Trim().Trim('"')));
            }
        }

        var clock = await Clock();
        var pins = await db.Employees.Where(e => e.BiometricId != null).ToDictionaryAsync(e => e.BiometricId!, e => e.Id, StringComparer.OrdinalIgnoreCase);
        string[] formats = ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "dd-MM-yyyy HH:mm", "M/d/yyyy h:mm:ss tt", "M/d/yyyy H:mm"];
        var list = new List<NewPunch>();
        var problems = new List<string>();
        foreach (var (line, pin, when) in rows)
        {
            if (!DateTime.TryParseExact(when, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var local))
            {
                if (line > 1) problems.Add($"Line {line}: can't read the date '{when}'."); // line 1 is usually a header
                continue;
            }
            if (!pins.TryGetValue(pin, out var employeeId)) { problems.Add($"Line {line}: no employee has biometric ID '{pin}'."); continue; }
            list.Add(new NewPunch(employeeId, clock.ToUtc(local), PunchSource.Import, RecordedBy: $"{CurrentUserName} (import {file.FileName})"));
        }
        var added = await punches.AddAsync(list);
        ViewBag.Problems = problems.Take(50).ToList();
        ViewBag.ProblemCount = problems.Count;
        db.AddAuditEvent(AuditAction.Imported, $"Punch file {file.FileName}: {rows.Count} rows, {added} new punches", CompanyId);
        await db.SaveChangesAsync();
        Success($"{rows.Count} rows read, {added} new punches recorded, {list.Count - added} already present.");
        return View();
    }

    [HttpPost, Permission(Permissions.AttendanceManage)]
    public async Task<IActionResult> Reprocess(DateOnly from, DateOnly to, string? returnUrl)
    {
        if (to < from || to.DayNumber - from.DayNumber > 92) Error("Choose a range of up to three months.");
        else
        {
            await processor.ProcessAsync(from, to);
            Success($"Attendance recalculated for {Ui.Date(from)} – {Ui.Date(to)}.");
        }
        return LocalRedirectOr(returnUrl, Url.Action(nameof(Index))!);
    }

    private IActionResult LocalRedirectOr(string? returnUrl, string fallback) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : Redirect(fallback);

    private IQueryable<Employee> Scope(int? branchId, int? departmentId)
    {
        var q = db.Employees.AsQueryable();
        if (branchId is { } b) q = q.Where(e => e.BranchId == b);
        if (departmentId is { } d) q = q.Where(e => e.DepartmentId == d);
        return q;
    }

    private async Task Lookups(int? branchId, int? departmentId)
    {
        ViewBag.Branches = new SelectList(await db.Branches.OrderBy(x => x.Name).ToListAsync(), "Id", "Name", branchId);
        ViewBag.Departments = new SelectList(await db.Departments.OrderBy(x => x.Name).ToListAsync(), "Id", "Name", departmentId);
    }
}
