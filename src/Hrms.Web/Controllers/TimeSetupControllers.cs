using Hrms.Core.Common;
using System.ComponentModel.DataAnnotations;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

[Permission(Permissions.TimeSetupView)]
[Route("setup/shifts/{action=Index}/{id?}")]
public class ShiftsController(HrmsDbContext db) : AppController
{
    public class Form
    {
        public int Id { get; set; }
        [Required, StringLength(100)] public string Name { get; set; } = "";
        [Required, Display(Name = "Starts")] public TimeOnly StartTime { get; set; } = new(9, 0);
        [Required, Display(Name = "Ends")] public TimeOnly EndTime { get; set; } = new(18, 0);
        [Range(0, 240), Display(Name = "Unpaid break (min)")] public int BreakMinutes { get; set; } = 60;
        [Range(0, 240), Display(Name = "Late after (grace, min)")] public int LateGraceMinutes { get; set; } = 15;
        [Range(0, 240), Display(Name = "Early-leave grace (min)")] public int EarlyLeaveGraceMinutes { get; set; } = 15;
        [Range(0.5, 24), Display(Name = "Hours for a full day")] public double FullDayHours { get; set; } = 7;
        [Range(0.5, 24), Display(Name = "Hours for a half day")] public double HalfDayHours { get; set; } = 4;
        [Range(0, 600), Display(Name = "Overtime after (min extra)")] public int OvertimeThresholdMinutes { get; set; } = 30;
        // Empty by default: when every box is unticked nothing is posted, and a non-empty default would come back silently.
        public List<DayOfWeek> WeeklyOff { get; set; } = [];
        [Display(Name = "Default for employees without a shift")] public bool IsDefault { get; set; }
        [Display(Name = "Active")] public bool IsActive { get; set; } = true;
    }

    public async Task<IActionResult> Index()
    {
        ViewBag.Counts = await db.Employees.Where(e => e.Status != EmployeeStatus.Separated && e.ShiftId != null)
            .GroupBy(e => e.ShiftId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        ViewBag.Unassigned = await db.Employees.CountAsync(e => e.Status != EmployeeStatus.Separated && e.ShiftId == null);
        return View(await db.Shifts.OrderByDescending(s => s.IsDefault).ThenBy(s => s.StartTime).ToListAsync());
    }

    [HttpGet, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> Edit(int? id)
    {
        if (id is null) return View(new Form { IsDefault = !await db.Shifts.AnyAsync(), WeeklyOff = [DayOfWeek.Saturday, DayOfWeek.Sunday] });
        var s = await db.Shifts.FindAsync(id);
        if (s is null) return NotFound();
        return View(new Form
        {
            Id = s.Id, Name = s.Name, StartTime = s.StartTime, EndTime = s.EndTime, BreakMinutes = s.BreakMinutes,
            LateGraceMinutes = s.LateGraceMinutes, EarlyLeaveGraceMinutes = s.EarlyLeaveGraceMinutes,
            FullDayHours = s.FullDayMinutes / 60.0, HalfDayHours = s.HalfDayMinutes / 60.0, OvertimeThresholdMinutes = s.OvertimeThresholdMinutes,
            WeeklyOff = Enum.GetValues<DayOfWeek>().Where(d => s.WeeklyOffDays.Includes(d)).ToList(), IsDefault = s.IsDefault, IsActive = s.IsActive
        });
    }

    [HttpPost, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> Edit(Form f)
    {
        if (await db.Shifts.AnyAsync(s => s.Name == f.Name && s.Id != f.Id)) ModelState.AddModelError(nameof(f.Name), "A shift with this name already exists.");
        if (f.HalfDayHours > f.FullDayHours) ModelState.AddModelError(nameof(f.HalfDayHours), "A half day cannot need more hours than a full day.");
        if (f.WeeklyOff.Count == 7) ModelState.AddModelError(nameof(f.WeeklyOff), "At least one day must be a working day.");
        if (f.Id != 0 && !f.IsDefault && await db.Shifts.AnyAsync(s => s.Id == f.Id && s.IsDefault))
            ModelState.AddModelError(nameof(f.IsDefault), "Make another shift the default instead; there must always be one.");
        if (!f.IsActive && f.IsDefault) ModelState.AddModelError(nameof(f.IsActive), "The default shift must stay active.");
        if (!ModelState.IsValid) return View(f);

        var s = f.Id == 0 ? db.Shifts.Add(new Shift()).Entity : await db.Shifts.FindAsync(f.Id);
        if (s is null) return NotFound();
        (s.Name, s.StartTime, s.EndTime, s.BreakMinutes) = (f.Name.Trim(), f.StartTime, f.EndTime, f.BreakMinutes);
        (s.LateGraceMinutes, s.EarlyLeaveGraceMinutes, s.OvertimeThresholdMinutes) = (f.LateGraceMinutes, f.EarlyLeaveGraceMinutes, f.OvertimeThresholdMinutes);
        (s.FullDayMinutes, s.HalfDayMinutes) = ((int)Math.Round(f.FullDayHours * 60), (int)Math.Round(f.HalfDayHours * 60));
        s.WeeklyOffDays = f.WeeklyOff.Aggregate(WeekDays.None, (acc, d) => acc | d.ToFlag());
        (s.IsDefault, s.IsActive) = (f.IsDefault, f.IsActive);
        if (f.IsDefault)
            await db.Shifts.Where(x => x.Id != f.Id && x.IsDefault).ExecuteUpdateAsync(x => x.SetProperty(y => y.IsDefault, false));
        await db.SaveChangesAsync();
        Success($"Shift '{s.Name}' saved. Past days keep their results until reprocessed from the attendance screen.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var s = await db.Shifts.FindAsync(id);
        if (s is null) return NotFound();
        if (s.IsDefault) Error("The default shift cannot be deleted.");
        else if (await db.AllEmployees.AnyAsync(e => e.ShiftId == id) || await db.AttendanceDays.AnyAsync(d => d.ShiftId == id))
            Error($"'{s.Name}' is in use. Deactivate it instead.");
        else { db.Shifts.Remove(s); await db.SaveChangesAsync(); Success($"Shift '{s.Name}' deleted."); }
        return RedirectToAction(nameof(Index));
    }
}

[Permission(Permissions.TimeSetupView)]
[Route("setup/holidays/{action=Index}/{id?}")]
public class HolidaysController(HrmsDbContext db) : AppController
{
    public async Task<IActionResult> Index(int? year)
    {
        var y = year ?? DateTime.Today.Year;
        ViewBag.Year = y;
        ViewBag.Branches = new SelectList(await db.Branches.Where(b => b.IsActive).OrderBy(b => b.Name).ToListAsync(), "Id", "Name");
        return View(await db.Holidays.Include(h => h.Branch).Where(h => h.Date.Year == y).OrderBy(h => h.Date).ToListAsync());
    }

    [HttpPost, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> Add(DateOnly? date, string? name, int? branchId)
    {
        if (date is null || string.IsNullOrWhiteSpace(name)) Error("Enter a date and a name.");
        else if (await db.Holidays.AnyAsync(h => h.Date == date && h.BranchId == branchId)) Error($"There is already a holiday on {Ui.Date(date)}.");
        else if (branchId is { } b && !await db.Branches.AnyAsync(x => x.Id == b)) Error("Unknown branch.");
        else
        {
            db.Holidays.Add(new Holiday { Date = date.Value, Name = name.Trim(), BranchId = branchId });
            await db.SaveChangesAsync();
            Success($"{name.Trim()} added on {Ui.Date(date)}.");
        }
        return RedirectToAction(nameof(Index), new { year = date?.Year });
    }

    [HttpPost, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var h = await db.Holidays.FindAsync(id);
        if (h is null) return NotFound();
        db.Holidays.Remove(h);
        await db.SaveChangesAsync();
        Success($"{h.Name} removed. Reprocess attendance for {Ui.Date(h.Date)} if it has passed.");
        return RedirectToAction(nameof(Index), new { year = h.Date.Year });
    }

    /// <summary>Fixed-date holidays repeat; moving ones (e.g. religious festivals) need editing after copying.</summary>
    [HttpPost, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> CopyToNextYear(int year)
    {
        var source = await db.Holidays.Where(h => h.Date.Year == year).ToListAsync();
        var existing = (await db.Holidays.Where(h => h.Date.Year == year + 1).Select(h => new { h.Date, h.BranchId }).ToListAsync())
            .Select(h => (h.Date, h.BranchId)).ToHashSet();
        var copied = 0;
        foreach (var h in source)
        {
            var date = new DateOnly(year + 1, h.Date.Month, Math.Min(h.Date.Day, DateTime.DaysInMonth(year + 1, h.Date.Month)));
            if (!existing.Add((date, h.BranchId))) continue;
            db.Holidays.Add(new Holiday { Date = date, Name = h.Name, BranchId = h.BranchId });
            copied++;
        }
        await db.SaveChangesAsync();
        Success($"{copied} holiday(s) copied to {year + 1}. Check the dates of any that move each year.");
        return RedirectToAction(nameof(Index), new { year = year + 1 });
    }
}

[Permission(Permissions.TimeSetupView)]
[Route("setup/leave-types/{action=Index}/{id?}")]
public class LeaveTypesController(HrmsDbContext db) : AppController
{
    public async Task<IActionResult> Index() => View(await db.LeaveTypes.OrderBy(t => t.Name).ToListAsync());

    [HttpGet, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> Edit(int? id) =>
        id is null ? View(new LeaveType()) : await db.LeaveTypes.FindAsync(id) is { } t ? View(t) : NotFound();

    [HttpPost, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> Edit(int id, [Bind("Name,Code,AnnualDays,Accrual,IsPaid,MaxCarryForwardDays,AllowHalfDay,AllowNegativeBalance,CountsNonWorkingDays,MinServiceMonths,OnlyForGender,Color,IsOptional,IsActive")] LeaveType input)
    {
        input.Code = input.Code?.Trim().ToUpperInvariant() ?? "";
        if (string.IsNullOrWhiteSpace(input.Name)) ModelState.AddModelError(nameof(input.Name), "Name is required.");
        if (string.IsNullOrWhiteSpace(input.Code)) ModelState.AddModelError(nameof(input.Code), "Code is required.");
        else if (await db.LeaveTypes.AnyAsync(t => t.Code == input.Code && t.Id != id)) ModelState.AddModelError(nameof(input.Code), "This code is already used.");
        if (input.AnnualDays < 0 || input.AnnualDays > 365) ModelState.AddModelError(nameof(input.AnnualDays), "Between 0 and 365.");
        if (input.Accrual != LeaveAccrual.None && input.AnnualDays == 0) ModelState.AddModelError(nameof(input.AnnualDays), "Set the yearly days, or choose 'None' as the accrual.");
        if (!ModelState.IsValid) { input.Id = id; return View(input); }

        var t = id == 0 ? db.LeaveTypes.Add(new LeaveType()).Entity : await db.LeaveTypes.FindAsync(id);
        if (t is null) return NotFound();
        (t.Name, t.Code, t.AnnualDays, t.Accrual, t.IsPaid) = (input.Name.Trim(), input.Code, input.AnnualDays, input.Accrual, input.IsPaid);
        (t.MaxCarryForwardDays, t.AllowHalfDay, t.AllowNegativeBalance, t.CountsNonWorkingDays) = (input.MaxCarryForwardDays, input.AllowHalfDay, input.AllowNegativeBalance, input.CountsNonWorkingDays);
        (t.MinServiceMonths, t.OnlyForGender, t.Color, t.IsOptional, t.IsActive) = (input.MinServiceMonths, input.OnlyForGender, string.IsNullOrWhiteSpace(input.Color) ? "#4f46e5" : input.Color, input.IsOptional, input.IsActive);
        await db.SaveChangesAsync();
        Success($"Leave type '{t.Name}' saved.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var t = await db.LeaveTypes.FindAsync(id);
        if (t is null) return NotFound();
        if (await db.LeaveRequests.AnyAsync(r => r.LeaveTypeId == id) || await db.LeaveAdjustments.AnyAsync(a => a.LeaveTypeId == id))
            Error($"'{t.Name}' has been used. Deactivate it instead.");
        else { db.LeaveTypes.Remove(t); await db.SaveChangesAsync(); Success($"Leave type '{t.Name}' deleted."); }
        return RedirectToAction(nameof(Index));
    }
}

[Permission(Permissions.TimeSetupView)]
[Route("setup/devices/{action=Index}/{id?}")]
public class DevicesController(HrmsDbContext db, Services.Time.PunchService punches, Services.Time.Zk.DevicePuller puller, TimeProvider time) : AppController
{
    /// <summary>A user number a device sent punches for that no employee has.</summary>
    /// <summary>Someone with no way to mark attendance: no biometric ID for a device, and no app.</summary>
    public record Unreachable(int Id, string Code, string Name, bool HasLogin, bool MobileAllowed);

    public record UnknownUser(string UserId, string? Name, int Punches, DateTime FirstUtc, DateTime LastUtc, string Devices);

    public async Task<IActionResult> Index()
    {
        // Some staff use a device, others the app; only those with neither need attention. The app
        // needs mobile attendance switched on and an active login.
        ViewBag.Unreachable = (await db.Employees
                .Where(e => e.Status != EmployeeStatus.Separated && e.BiometricId == null
                            && !(e.AllowMobileAttendance && e.UserId != null && db.Users.Any(u => u.Id == e.UserId && u.IsActive)))
                .OrderBy(e => e.EmployeeCode)
                .Select(e => new { e.Id, e.EmployeeCode, e.FirstName, e.LastName, HasLogin = e.UserId != null, e.AllowMobileAttendance })
                .ToListAsync())
            .Select(e => new Unreachable(e.Id, e.EmployeeCode, $"{e.FirstName} {e.LastName}".Trim(), e.HasLogin, e.AllowMobileAttendance)).ToList();
        ViewBag.ServerUrl = $"{Request.Scheme}://{Request.Host}";
        ViewBag.UnknownUsers = (await db.UnmatchedPunches
                .GroupBy(x => x.DeviceUserId)
                .Select(g => new { UserId = g.Key, Name = g.Max(x => x.DeviceUserName), Count = g.Count(), First = g.Min(x => x.PunchTimeUtc), Last = g.Max(x => x.PunchTimeUtc), Devices = g.Select(x => x.Device!.Name).Distinct().ToList() })
                .ToListAsync())
            .Select(x => new UnknownUser(x.UserId, x.Name, x.Count, x.First, x.Last, string.Join(", ", x.Devices)))
            .OrderBy(x => x.UserId.Length).ThenBy(x => x.UserId).ToList();
        // Who can be linked: current staff without a biometric ID yet.
        ViewBag.Linkable = await db.Employees.Where(e => e.Status != EmployeeStatus.Separated && e.BiometricId == null)
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName)
            .Select(e => new SelectListItem($"{e.FirstName} {e.LastName} ({e.EmployeeCode})", e.Id.ToString())).ToListAsync();
        return View(await db.BiometricDevices.Include(d => d.Branch).OrderBy(d => d.Name).ToListAsync());
    }

    [HttpGet, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> Edit(int? id)
    {
        await Lookups();
        if (id is not null) return await db.BiometricDevices.FindAsync(id) is { } d ? View(d) : NotFound();
        // Most terminals can't push, so reading them is the usual case; start from this month.
        var company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        var today = new Services.Time.CompanyClock(company, time).Today;
        return View(new BiometricDevice { Connection = DeviceConnection.Pull, PullFrom = new DateOnly(today.Year, today.Month, 1) });
    }

    [HttpPost, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> Edit(int id, [Bind("Name,SerialNumber,BranchId,IsActive,AllowedIpAddress,Connection,IpAddress,Port,CommKey,PullFrom")] BiometricDevice input)
    {
        // Checked below: a device HRMS reads can leave it blank and have it read from the device.
        ModelState.Remove(nameof(input.SerialNumber));
        input.SerialNumber = input.SerialNumber?.Trim() ?? "";
        input.IpAddress = string.IsNullOrWhiteSpace(input.IpAddress) ? null : input.IpAddress.Trim();
        var pull = input.Connection == DeviceConnection.Pull;
        if (string.IsNullOrWhiteSpace(input.Name)) ModelState.AddModelError(nameof(input.Name), "Name is required.");
        if (pull)
        {
            if (input.IpAddress is null) ModelState.AddModelError(nameof(input.IpAddress), "Enter the device's IP address (Comm. → Ethernet on the device).");
            else if (Uri.CheckHostName(input.IpAddress) == UriHostNameType.Unknown) ModelState.AddModelError(nameof(input.IpAddress), "That isn't an IP address or host name.");
            if (input.Port is < 1 or > 65535) ModelState.AddModelError(nameof(input.Port), "Between 1 and 65535; usually 4370.");
            if (input.CommKey < 0) ModelState.AddModelError(nameof(input.CommKey), "0 or more.");
        }
        else if (string.IsNullOrWhiteSpace(input.SerialNumber)) ModelState.AddModelError(nameof(input.SerialNumber), "The serial number is required; the device identifies itself with it.");
        if (input.BranchId is { } b && !await db.Branches.AnyAsync(x => x.Id == b)) ModelState.AddModelError(nameof(input.BranchId), "Unknown branch.");

        // A device HRMS reads is checked as it is saved, which also fills in its serial number.
        string? connected = null;
        if (ModelState.IsValid && pull && input.IsActive)
        {
            var (info, error) = await Services.Time.Zk.DevicePuller.TestAsync(input.IpAddress!, input.Port, input.CommKey);
            if (info is not null)
            {
                if (string.IsNullOrWhiteSpace(input.SerialNumber)) input.SerialNumber = info.SerialNumber ?? "";
                connected = $" Connected: {info.Records:N0} records and {info.Users} users on the device.";
            }
            else if (string.IsNullOrWhiteSpace(input.SerialNumber))
                ModelState.AddModelError("", $"Couldn't reach the device: {error} Check the address and that this server can reach it, or enter the serial number to save it anyway.");
        }
        if (ModelState.IsValid && string.IsNullOrWhiteSpace(input.SerialNumber)) ModelState.AddModelError(nameof(input.SerialNumber), "The device didn't report a serial number; enter it from System Info → Device Info.");
        // Serial numbers are unique across every company, so this check must look beyond our own.
        else if (ModelState.IsValid && await db.BiometricDevices.IgnoreQueryFilters().AnyAsync(d => d.SerialNumber == input.SerialNumber && d.Id != id))
            ModelState.AddModelError(nameof(input.SerialNumber), "This serial number is already registered.");
        if (!ModelState.IsValid) { input.Id = id; await Lookups(); return View(input); }

        var d = id == 0 ? db.BiometricDevices.Add(new BiometricDevice()).Entity : await db.BiometricDevices.FindAsync(id);
        if (d is null) return NotFound();
        var readFromChanged = d.PullFrom != input.PullFrom || d.IpAddress != input.IpAddress;
        (d.Name, d.SerialNumber, d.BranchId, d.IsActive) = (input.Name.Trim(), input.SerialNumber, input.BranchId, input.IsActive);
        d.AllowedIpAddress = pull || string.IsNullOrWhiteSpace(input.AllowedIpAddress) ? null : input.AllowedIpAddress.Trim();
        (d.Connection, d.IpAddress, d.Port, d.CommKey, d.PullFrom) = (input.Connection, pull ? input.IpAddress : null, input.Port, input.CommKey, input.PullFrom);
        // A new start date (or another device at this address) means reading from the start again.
        if (readFromChanged) d.LastPulledPunchUtc = null;
        await db.SaveChangesAsync();
        Success($"Device '{d.Name}' saved." + connected + (pull && connected is not null ? " Use Read now to fetch punches straight away; otherwise they arrive within 5 minutes." : ""));
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Connects to a device HRMS reads and reports what it says about itself.</summary>
    [HttpPost, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> Test(int id)
    {
        var d = await db.BiometricDevices.FindAsync(id);
        if (d is null) return NotFound();
        if (d.Connection != DeviceConnection.Pull || d.IpAddress is null) { Error("This device sends its punches itself; HRMS doesn't connect to it."); return RedirectToAction(nameof(Index)); }
        var (info, error) = await Services.Time.Zk.DevicePuller.TestAsync(d.IpAddress, d.Port, d.CommKey);
        if (info is null) Error($"'{d.Name}': {error}");
        else
        {
            var company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
            var now = new Services.Time.CompanyClock(company, time).NowLocal;
            var drift = info.DeviceTime is { } t ? (t - now).TotalMinutes : (double?)null;
            Success($"'{d.Name}' answered: serial {info.SerialNumber ?? "?"}, {info.Firmware ?? info.Platform ?? "unknown firmware"}, {info.Users} users, {info.Records:N0} records."
                + (drift is { } m ? Math.Abs(m) < 2 ? " Its clock is right." : $" Its clock is {Math.Abs(m):0} minutes {(m < 0 ? "behind" : "ahead")}: correct it on the device (System → Date Time)." : ""));
        }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Reads a device now instead of waiting for the next 5-minute round.</summary>
    [HttpPost, Permission(Permissions.TimeSetupManage), AllEmployees]
    public async Task<IActionResult> Pull(int id)
    {
        if (!await db.BiometricDevices.AnyAsync(d => d.Id == id)) return NotFound();
        var result = await puller.PullAsync(id);
        if (result.Ok) Success(result.Message); else Error(result.Message);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Gives an employee the device's user number as their biometric ID and adds the punches already sent for it.</summary>
    [HttpPost, Permission(Permissions.TimeSetupManage), Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> Link(string userId, int employeeId)
    {
        userId = (userId ?? "").Trim();
        var e = await db.Employees.FirstOrDefaultAsync(x => x.Id == employeeId);
        if (e is null || userId.Length == 0) { Error("Choose the employee who uses this user number on the device."); return RedirectToAction(nameof(Index)); }
        if (await db.AllEmployees.AnyAsync(x => x.BiometricId == userId)) { Error($"User number {userId} is already someone's biometric ID."); return RedirectToAction(nameof(Index)); }
        if (e.BiometricId is not null) { Error($"{e.FullName} already has biometric ID {e.BiometricId}. Change it on their record if it's wrong."); return RedirectToAction(nameof(Index)); }
        e.BiometricId = userId;
        await db.SaveChangesAsync();
        var added = await punches.ClaimUnmatchedAsync(e);
        Success($"User number {userId} is now {e.FullName}'s biometric ID; {added} punch{(added == 1 ? "" : "es")} added to their attendance.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Throws away punches for a user number nobody will claim, e.g. a test enrolment or someone who has left.</summary>
    [HttpPost, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> Dismiss(string userId)
    {
        var removed = await db.UnmatchedPunches.Where(x => x.DeviceUserId == userId).ExecuteDeleteAsync();
        Success($"{removed} punch{(removed == 1 ? "" : "es")} for user number {userId} discarded.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Permission(Permissions.TimeSetupManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var d = await db.BiometricDevices.FindAsync(id);
        if (d is null) return NotFound();
        if (await db.AttendancePunches.AnyAsync(p => p.DeviceId == id)) Error($"'{d.Name}' has recorded punches. Deactivate it instead.");
        else { db.BiometricDevices.Remove(d); await db.SaveChangesAsync(); Success($"Device '{d.Name}' removed."); }
        return RedirectToAction(nameof(Index));
    }

    private async Task Lookups() =>
        ViewBag.Branches = new SelectList(await db.Branches.Where(b => b.IsActive).OrderBy(b => b.Name).ToListAsync(), "Id", "Name");
}
