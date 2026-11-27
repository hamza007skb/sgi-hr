using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Services;
using Hrms.Web.Services.Payroll;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers.Api;

/// <summary>
/// The signed-in employee's payslips. The list is open; a payslip itself opens only with the
/// employee's date of birth (DDMMYY, see <see cref="PayslipLock"/>), and its PDF is encrypted with it.
/// </summary>
[Route("api/v1/payslips")]
public class PayslipsApiController(HrmsDbContext db, PayslipLock locks, FileStorage storage) : EmployeeApiController
{
    [HttpGet]
    public async Task<List<PayslipSummaryDto>> Mine() =>
        await MeController.VisiblePayslips(db, Me).OrderByDescending(p => p.PayrollRun!.Year).ThenByDescending(p => p.PayrollRun!.Month)
            .Select(p => new PayslipSummaryDto(p.Id, p.PayrollRun!.Year, p.PayrollRun.Month, p.TotalEarnings, p.TotalDeductions, p.NetPay, p.PayrollRun.PaidOn))
            .ToListAsync();

    /// <summary>Apps before 1.8 open payslips this way, without the date of birth: they're asked to update.</summary>
    [HttpGet("{id:int}")]
    public ActionResult<PayslipDto> One(int id) =>
        StatusCode(403, new ApiError("Payslips are now protected with your date of birth. Update the app to open them.", Code: ApiErrorCodes.PayslipPinRequired));

    [HttpPost("{id:int}/open")]
    public async Task<ActionResult<PayslipDto>> Open(int id, OpenPayslipRequest request)
    {
        if (!await MeController.VisiblePayslips(db, Me).AnyAsync(p => p.Id == id)) return Fail("Payslip not found.", 404);
        if (Refused(await DateOfBirthAsync(), request.Pin) is { } refused) return refused;
        var p = (await PayrollController.LoadPayslip(db, id))!;
        var currency = await db.Companies.Where(c => c.Id == p.CompanyId).Select(c => c.CurrencyCode).SingleAsync();
        return new PayslipDto(p.Id, p.PayrollRun!.Year, p.PayrollRun.Month, currency, p.EmployeeCode, p.EmployeeName, p.Designation, p.Department,
            p.GrossSalary, p.DaysInPeriod, p.PayableDays, p.DeductedDays,
            p.TotalEarnings, p.TotalDeductions, p.NetPay, p.EmployerContributions, p.IncomeTax, p.PayrollRun.PaidOn,
            p.Lines.OrderBy(l => l.Kind).ThenBy(l => l.DisplayOrder).Select(l => new PayslipLineDto(l.Name, l.Kind, l.Amount)).ToList());
    }

    /// <summary>The payslip as a PDF that opens only with the date of birth; the file itself is the lock.</summary>
    [HttpGet("{id:int}/pdf")]
    public async Task<IActionResult> Pdf(int id)
    {
        if (!await MeController.VisiblePayslips(db, Me).AnyAsync(p => p.Id == id)) return Fail("Payslip not found.", 404);
        if (PayslipLock.PinFor(await DateOfBirthAsync()) is not { } pin)
            return StatusCode(409, new ApiError("Your date of birth isn't on record, so your payslip can't be locked. Ask HR to add it.", Code: ApiErrorCodes.PayslipNoDateOfBirth));
        var p = (await PayrollController.LoadPayslip(db, id))!;
        return File(await PayslipPdf.RenderAsync(db, storage, p, pin), "application/pdf", PayslipPdf.FileName(p));
    }

    private Task<DateOnly?> DateOfBirthAsync() => db.Employees.Where(e => e.Id == Me).Select(e => e.DateOfBirth).SingleAsync();

    /// <summary>Null when the date of birth matches; otherwise the refusal, with a code the app acts on.</summary>
    private ObjectResult? Refused(DateOnly? dateOfBirth, string? pin)
    {
        var check = locks.Check(Me, dateOfBirth, pin);
        return check.Result switch
        {
            PayslipPinResult.Ok => null,
            PayslipPinResult.Missing => StatusCode(403, new ApiError(check.Message!, Code: ApiErrorCodes.PayslipPinRequired)),
            PayslipPinResult.Wrong => StatusCode(403, new ApiError(check.Message!, Code: ApiErrorCodes.PayslipPinWrong)),
            PayslipPinResult.LockedOut => StatusCode(429, new ApiError(check.Message!, Code: ApiErrorCodes.PayslipLocked)),
            _ => StatusCode(409, new ApiError(check.Message!, Code: ApiErrorCodes.PayslipNoDateOfBirth)),
        };
    }
}
