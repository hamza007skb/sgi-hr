using Hrms.Core.Enums;

namespace Hrms.Core.Contracts;

public record PayslipSummaryDto(int Id, int Year, int Month, decimal TotalEarnings, decimal TotalDeductions, decimal NetPay, DateOnly? PaidOn);

public record PayslipLineDto(string Name, ComponentKind Kind, decimal Amount);

public record PayslipDto(
    int Id, int Year, int Month, string Currency,
    string EmployeeCode, string EmployeeName, string? Designation, string? Department,
    decimal GrossSalary, decimal DaysInPeriod, decimal PayableDays, decimal UnpaidDays,
    decimal TotalEarnings, decimal TotalDeductions, decimal NetPay, decimal EmployerContributions, decimal IncomeTax,
    DateOnly? PaidOn,
    IReadOnlyList<PayslipLineDto> Lines);

/// <summary>Opens a payslip (POST /payslips/{id}/open): the employee's date of birth as DDMMYY.</summary>
public record OpenPayslipRequest(string Pin);
