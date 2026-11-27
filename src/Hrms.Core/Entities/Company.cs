using Hrms.Core.Common;
using Hrms.Core.Enums;

namespace Hrms.Core.Entities;

/// <summary>A client company (tenant). Not itself tenant-owned.</summary>
public class Company : Entity
{
    public string Name { get; set; } = "";
    /// <summary>Short unique slug, used in the careers-page URL and device registration.</summary>
    public string Code { get; set; } = "";
    public string? LegalName { get; set; }
    public string? RegistrationNo { get; set; }
    public string? TaxNo { get; set; }
    public string Country { get; set; } = "";
    /// <summary>ISO 4217 code, e.g. PKR, USD, AED.</summary>
    public string CurrencyCode { get; set; } = "USD";
    /// <summary>Windows or IANA time zone id; attendance days are cut in this zone.</summary>
    public string TimeZoneId { get; set; } = "UTC";
    public int FiscalYearStartMonth { get; set; } = 7;
    public PayFrequency PayFrequency { get; set; } = PayFrequency.Monthly;
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Website { get; set; }
    public string? LogoPath { get; set; }
    /// <summary>Who expense payout bank letters go to, a line each, e.g. "The Manager," / "MCB Bank Limited" / "Gulberg Branch," / "Lahore."</summary>
    public string? BankLetterTo { get; set; }
    /// <summary>Prefix for auto-generated employee codes, e.g. "EMP" gives EMP-0001.</summary>
    public string EmployeeCodePrefix { get; set; } = "EMP";
    public int NextEmployeeNumber { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    /// <summary>Licensed headcount; creating employees beyond it is refused.</summary>
    public int MaxEmployees { get; set; } = 50;

    /// <summary>Email categories this company has switched off. Stored as flags of <see cref="EmailCategory"/>.</summary>
    public EmailCategory DisabledEmails { get; set; }

    // Hiring
    public int NextJobNumber { get; set; } = 1;
    /// <summary>Shown at the top of the public careers page.</summary>
    public string? CareersIntro { get; set; }

    // Payroll policy
    public PayrollDaysBasis PayrollDaysBasis { get; set; } = PayrollDaysBasis.CalendarDays;
    /// <summary>Every this-many late arrivals in a month cost one day's pay. 0 turns the rule off.</summary>
    public int LatesPerDayDeducted { get; set; }
    /// <summary>When true, a day with only one punch is unpaid until it is regularised.</summary>
    public bool MissingPunchIsUnpaid { get; set; }
    /// <summary>Decimal places for payslip amounts: 0 for whole units (PKR, INR), 2 for currencies paid in cents.</summary>
    public int PayrollDecimals { get; set; }
    /// <summary>The usual way pay is set here. On pay scales, a person can still be on a lump sum (contract staff).</summary>
    public SalarySystem SalarySystem { get; set; } = SalarySystem.Individual;
}
