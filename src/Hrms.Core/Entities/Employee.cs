using Hrms.Core.Common;
using Hrms.Core.Enums;

namespace Hrms.Core.Entities;

public class Employee : TenantEntity
{
    public string EmployeeCode { get; set; } = "";
    /// <summary>The employee's code in the old (legacy) system, to match records with it.</summary>
    public string? LegacyCode { get; set; }

    // Personal
    public string FirstName { get; set; } = "";
    public string? LastName { get; set; }
    public string? FatherOrSpouseName { get; set; }
    public Gender? Gender { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public MaritalStatus? MaritalStatus { get; set; }
    /// <summary>CNIC in Pakistan.</summary>
    public string? NationalId { get; set; }
    public DateOnly? NationalIdIssueDate { get; set; }
    public DateOnly? NationalIdExpiryDate { get; set; }
    public string? Nationality { get; set; }
    public string? BloodGroup { get; set; }
    public string? Religion { get; set; }
    /// <summary>Yes or no; null when not recorded.</summary>
    public bool? HasDisability { get; set; }
    /// <summary>The nature of the disability, when there is one.</summary>
    public string? DisabilityDetails { get; set; }
    public string? PhotoPath { get; set; }

    // Contact
    public string? WorkEmail { get; set; }
    public string? PersonalEmail { get; set; }
    public string? Mobile { get; set; }
    public string? CurrentAddress { get; set; }
    public string? PermanentAddress { get; set; }
    public string? City { get; set; }
    public string? EmergencyContactName { get; set; }
    public string? EmergencyContactRelation { get; set; }
    public string? EmergencyContactPhone { get; set; }

    // Job
    public int? BranchId { get; set; }
    public Branch? Branch { get; set; }
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public int? DesignationId { get; set; }
    public Designation? Designation { get; set; }
    public int? GradeId { get; set; }
    public Grade? Grade { get; set; }
    public int? ReportsToId { get; set; }
    public Employee? ReportsTo { get; set; }
    public EmploymentType EmploymentType { get; set; } = EmploymentType.Permanent;
    public EmployeeStatus Status { get; set; } = EmployeeStatus.Active;
    public DateOnly DateOfJoining { get; set; }
    public DateOnly? ProbationEndDate { get; set; }
    public DateOnly? ConfirmationDate { get; set; }
    public DateOnly? ContractEndDate { get; set; }
    /// <summary>Highest qualification, e.g. "MBA (Finance)".</summary>
    /// <summary>The highest qualification as text: a copy of the Qualifications entry marked highest, kept in step on every save.</summary>
    public string? Qualification { get; set; }

    // Separation
    /// <summary>When the resignation letter was received; the employee is on notice from then until the last working day.</summary>
    public DateOnly? ResignationDate { get; set; }
    /// <summary>Notice period the employee is serving, in days.</summary>
    public int? ResignationNoticeDays { get; set; }
    public string? ResignationRemarks { get; set; }
    /// <summary>Last working day. Set ahead of time while on notice; payroll and attendance stop after it.</summary>
    public DateOnly? DateOfLeaving { get; set; }
    public SeparationType? SeparationType { get; set; }
    public string? SeparationReason { get; set; }

    // Pay. The bank fields hold the salary account: a copy of the BankAccounts entry marked as
    // primary, kept in step on every save, so payslips and the bank file read one place.
    public PaymentMode PaymentMode { get; set; } = PaymentMode.BankTransfer;
    public string? BankName { get; set; }
    public string? BankBranch { get; set; }
    public string? BankAccountTitle { get; set; }
    public string? BankAccountNo { get; set; }
    public string? Iban { get; set; }
    public string? TaxNo { get; set; }
    public string? SocialSecurityNo { get; set; }
    public string? EobiNo { get; set; }
    /// <summary>Pay components marked for EOBI members (employee and employer EOBI) apply only when this is on.</summary>
    public bool AllowEobi { get; set; } = true;
    /// <summary>Pay components marked for provident fund members apply only when this is on.</summary>
    public bool AllowProvidentFund { get; set; } = true;
    /// <summary>Salary withheld: payroll still works the payslip out, but holds it until this is turned off.</summary>
    public bool StopSalary { get; set; }

    // Attendance
    /// <summary>Null means the company's default shift.</summary>
    public int? ShiftId { get; set; }
    public Shift? Shift { get; set; }
    /// <summary>User number enrolled on the biometric device; punches are matched on this.</summary>
    public string? BiometricId { get; set; }
    public bool AllowMobileAttendance { get; set; } = true;
    /// <summary>Field staff may check in anywhere; their location is still recorded.</summary>
    public bool AllowRemoteCheckIn { get; set; }

    /// <summary>Linked self-service login, if one has been created.</summary>
    public string? UserId { get; set; }

    public List<EmployeeBankAccount> BankAccounts { get; set; } = [];
    public List<EmployeeExpenseLimit> ExpenseLimits { get; set; } = [];
    public List<EmployeeAsset> Assets { get; set; } = [];
    public List<EmployeeQualification> Qualifications { get; set; } = [];
    public List<EmployeeDocument> Documents { get; set; } = [];
    public List<EmployeeEvent> Events { get; set; } = [];

    public string FullName => string.IsNullOrWhiteSpace(LastName) ? FirstName : $"{FirstName} {LastName}";
    public bool IsCurrent => Status != EmployeeStatus.Separated;
}

public class EmployeeDocument : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public string Title { get; set; } = "";
    public string? DocumentType { get; set; }
    public string FileName { get; set; } = "";
    /// <summary>Path relative to the configured storage root, which is never under wwwroot.</summary>
    public string StoragePath { get; set; } = "";
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public string? UploadedBy { get; set; }
}

/// <summary>
/// A row about one employee (documents, attendance, leave, pay…). Data access follows the employee:
/// someone limited to some branches or departments sees only these rows for employees in them.
/// </summary>
public interface IEmployeeRecord
{
    int EmployeeId { get; }
    Employee? Employee { get; }
}

/// <summary>Service-history timeline: joining, transfers, promotions, separation.</summary>
public class EmployeeEvent : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public EmployeeEventType Type { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public string Summary { get; set; } = "";
    public string? Details { get; set; }
    public string? RecordedBy { get; set; }
}

/// <summary>One of an employee's bank accounts. Exactly one, the salary account, is primary.</summary>
public class EmployeeBankAccount : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public string BankName { get; set; } = "";
    public string? BankBranch { get; set; }
    public string? AccountTitle { get; set; }
    public string? AccountNo { get; set; }
    public string? Iban { get; set; }
    /// <summary>The account salary is paid into.</summary>
    public bool IsPrimary { get; set; }
}

/// <summary>Company property in the employee's hands, such as a mobile, vehicle or laptop.</summary>
public class EmployeeAsset : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    /// <summary>What kind of thing it is, e.g. Mobile, Vehicle, Laptop. Free text, suggested from what the company already uses.</summary>
    public string Category { get; set; } = "";
    /// <summary>Make and model, e.g. "Honda City 1.2".</summary>
    public string Name { get; set; } = "";
    public string? AssetCode { get; set; }
    public DateOnly? PurchaseDate { get; set; }
    /// <summary>When it falls due for replacement.</summary>
    public DateOnly? DueDate { get; set; }
}

/// <summary>A degree, diploma or certificate the employee holds.</summary>
public class EmployeeQualification : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    /// <summary>e.g. MBA, BS (4-year), ACCA.</summary>
    public string Degree { get; set; } = "";
    /// <summary>Major or specialisation, e.g. Finance.</summary>
    public string? Major { get; set; }
    public string? Institute { get; set; }
    public int? YearPassed { get; set; }
    /// <summary>Grade, division, CGPA or percentage, as the certificate states it.</summary>
    public string? Result { get; set; }
    /// <summary>The highest one, copied to <see cref="Employee.Qualification"/> for lists and exports.</summary>
    public bool IsHighest { get; set; }
}
