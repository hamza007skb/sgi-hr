using Hrms.Core.Common;
using System.ComponentModel.DataAnnotations;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

[Permission(Permissions.CompanyManage)]
[Route("setup/company/{action=Index}")]
public class CompanySettingsController(HrmsDbContext db, FileStorage storage) : AppController
{
    public class Form
    {
        [Required, StringLength(200)] public string Name { get; set; } = "";
        [Display(Name = "Legal name")] public string? LegalName { get; set; }
        [Display(Name = "Registration no.")] public string? RegistrationNo { get; set; }
        [Display(Name = "Tax no.")] public string? TaxNo { get; set; }
        [Required] public string Country { get; set; } = "";
        [Required, StringLength(3, MinimumLength = 3), Display(Name = "Currency")] public string CurrencyCode { get; set; } = "";
        [Required, Display(Name = "Time zone")] public string TimeZoneId { get; set; } = "";
        [Range(1, 12), Display(Name = "Fiscal year starts in month")] public int FiscalYearStartMonth { get; set; } = 7;
        [Display(Name = "Pay frequency")] public PayFrequency PayFrequency { get; set; }
        public string? Address { get; set; }
        public string? Phone { get; set; }
        [EmailAddress] public string? Email { get; set; }
        public string? Website { get; set; }
        [Required, StringLength(10), Display(Name = "Employee code prefix")] public string EmployeeCodePrefix { get; set; } = "";
        [Range(1, int.MaxValue), Display(Name = "Next employee number")] public int NextEmployeeNumber { get; set; }
        [StringLength(1000), Display(Name = "Careers page introduction")] public string? CareersIntro { get; set; }
        public bool HasLogo { get; set; }
        public int MaxEmployees { get; set; }
        public string Code { get; set; } = "";
    }

    public async Task<IActionResult> Index()
    {
        var c = await db.Companies.SingleAsync(x => x.Id == CompanyId);
        return View(new Form
        {
            Name = c.Name, LegalName = c.LegalName, RegistrationNo = c.RegistrationNo, TaxNo = c.TaxNo, Country = c.Country,
            CurrencyCode = c.CurrencyCode, TimeZoneId = c.TimeZoneId, FiscalYearStartMonth = c.FiscalYearStartMonth,
            PayFrequency = c.PayFrequency, Address = c.Address, Phone = c.Phone, Email = c.Email, Website = c.Website,
            EmployeeCodePrefix = c.EmployeeCodePrefix, NextEmployeeNumber = c.NextEmployeeNumber, CareersIntro = c.CareersIntro,
            HasLogo = c.LogoPath is not null, MaxEmployees = c.MaxEmployees, Code = c.Code
        });
    }

    [HttpPost]
    public async Task<IActionResult> Index(Form f, IFormFile? logo)
    {
        var c = await db.Companies.SingleAsync(x => x.Id == CompanyId);
        try { TimeZoneInfo.FindSystemTimeZoneById(f.TimeZoneId); }
        catch (TimeZoneNotFoundException) { ModelState.AddModelError(nameof(f.TimeZoneId), "Unknown time zone."); }
        if (logo is not null && FileStorage.Validate(logo, imagesOnly: true) is { } problem) ModelState.AddModelError("", problem);
        if (!ModelState.IsValid)
        {
            (f.HasLogo, f.MaxEmployees, f.Code) = (c.LogoPath is not null, c.MaxEmployees, c.Code);
            return View(f);
        }

        (c.Name, c.LegalName, c.RegistrationNo, c.TaxNo, c.Country) = (f.Name.Trim(), f.LegalName, f.RegistrationNo, f.TaxNo, f.Country);
        (c.CurrencyCode, c.TimeZoneId, c.FiscalYearStartMonth, c.PayFrequency) = (f.CurrencyCode.ToUpperInvariant(), f.TimeZoneId, f.FiscalYearStartMonth, f.PayFrequency);
        (c.Address, c.Phone, c.Email, c.Website) = (f.Address, f.Phone, f.Email, f.Website);
        (c.EmployeeCodePrefix, c.NextEmployeeNumber) = (f.EmployeeCodePrefix.Trim().ToUpperInvariant(), f.NextEmployeeNumber);
        c.CareersIntro = string.IsNullOrWhiteSpace(f.CareersIntro) ? null : f.CareersIntro.Trim();
        if (logo is not null)
        {
            storage.Delete(c.LogoPath);
            c.LogoPath = await storage.SaveAsync(c.Id, "branding", logo);
        }
        await db.SaveChangesAsync();
        Success("Company settings saved.");
        return RedirectToAction(nameof(Index));
    }

    [HttpGet, AllowAnonymous]
    [Route("/setup/company/logo/{id:int}")]
    [ResponseCache(Duration = 3600)]
    public async Task<IActionResult> Logo(int id)
    {
        // Logos are public by nature: they appear on the careers page and on payslips.
        var path = await db.Companies.Where(c => c.Id == id).Select(c => c.LogoPath).FirstOrDefaultAsync();
        if (path is null || storage.Open(path) is not { } stream) return NotFound();
        return File(stream, ContentTypeFor(path));
    }

    internal static string ContentTypeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png", ".webp" => "image/webp", ".jpg" or ".jpeg" => "image/jpeg",
        ".pdf" => "application/pdf", ".txt" => "text/plain",
        ".doc" => "application/msword", ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xls" => "application/vnd.ms-excel", ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        _ => "application/octet-stream"
    };
}
