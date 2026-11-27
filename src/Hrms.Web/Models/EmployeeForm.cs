using System.ComponentModel.DataAnnotations;
using Hrms.Core.Entities;
using Hrms.Core.Enums;

namespace Hrms.Web.Models;

/// <summary>
/// What HR may edit on an employee. A separate model, not the entity, so a crafted post
/// cannot set CompanyId, UserId, Status or separation fields.
/// </summary>
public class EmployeeForm
{
    public int Id { get; set; }

    [StringLength(30), Display(Name = "Employee code", Prompt = "Leave blank to auto-number")]
    public string? EmployeeCode { get; set; }

    [StringLength(30), Display(Name = "Legacy code")] public string? LegacyCode { get; set; }

    [Required, StringLength(100), Display(Name = "First name")] public string FirstName { get; set; } = "";
    [StringLength(100), Display(Name = "Last name")] public string? LastName { get; set; }
    [StringLength(150), Display(Name = "Father / spouse name")] public string? FatherOrSpouseName { get; set; }
    public Gender? Gender { get; set; }
    [DataType(DataType.Date), Display(Name = "Date of birth")] public DateOnly? DateOfBirth { get; set; }
    [Display(Name = "Marital status")] public MaritalStatus? MaritalStatus { get; set; }
    [StringLength(30), Display(Name = "CNIC / national ID")] public string? NationalId { get; set; }
    [DataType(DataType.Date), Display(Name = "CNIC issue date")] public DateOnly? NationalIdIssueDate { get; set; }
    [DataType(DataType.Date), Display(Name = "CNIC expiry date")] public DateOnly? NationalIdExpiryDate { get; set; }
    [StringLength(50)] public string? Nationality { get; set; }
    [StringLength(5), Display(Name = "Blood group")] public string? BloodGroup { get; set; }
    [StringLength(50)] public string? Religion { get; set; }
    [Display(Name = "Disability")] public bool? HasDisability { get; set; }
    [StringLength(200), Display(Name = "Nature of disability")] public string? DisabilityDetails { get; set; }

    [EmailAddress, Display(Name = "Work email")] public string? WorkEmail { get; set; }
    [EmailAddress, Display(Name = "Personal email")] public string? PersonalEmail { get; set; }
    [StringLength(30)] public string? Mobile { get; set; }
    [Display(Name = "Current address")] public string? CurrentAddress { get; set; }
    [Display(Name = "Permanent address")] public string? PermanentAddress { get; set; }
    [StringLength(80)] public string? City { get; set; }
    [Display(Name = "Emergency contact")] public string? EmergencyContactName { get; set; }
    [Display(Name = "Relation")] public string? EmergencyContactRelation { get; set; }
    [Display(Name = "Emergency phone")] public string? EmergencyContactPhone { get; set; }

    [Required, Display(Name = "Branch")] public int? BranchId { get; set; }
    [Required, Display(Name = "Department")] public int? DepartmentId { get; set; }
    [Required, Display(Name = "Designation")] public int? DesignationId { get; set; }
    [Display(Name = "Grade")] public int? GradeId { get; set; }
    [Display(Name = "Reports to")] public int? ReportsToId { get; set; }
    [Display(Name = "Employment type")] public EmploymentType EmploymentType { get; set; } = EmploymentType.Permanent;
    [Required, DataType(DataType.Date), Display(Name = "Date of joining")] public DateOnly? DateOfJoining { get; set; }
    [DataType(DataType.Date), Display(Name = "Probation ends")] public DateOnly? ProbationEndDate { get; set; }
    [DataType(DataType.Date), Display(Name = "Confirmation date")] public DateOnly? ConfirmationDate { get; set; }
    [DataType(DataType.Date), Display(Name = "Contract ends")] public DateOnly? ContractEndDate { get; set; }
    /// <summary>Degrees and certificates. Saved by the controller, like bank accounts, because rows are added, changed and removed.</summary>
    public List<QualificationInput> Qualifications { get; set; } = [];
    /// <summary>Index in <see cref="Qualifications"/> of the highest one.</summary>
    public int? HighestQualification { get; set; }

    [Display(Name = "Payment mode")] public PaymentMode PaymentMode { get; set; } = PaymentMode.BankTransfer;
    /// <summary>All the employee's accounts. Saved by the controller, not ApplyTo, because rows are added, changed and removed.</summary>
    public List<BankAccountInput> BankAccounts { get; set; } = [];
    /// <summary>Index in <see cref="BankAccounts"/> of the salary account.</summary>
    public int? SalaryAccount { get; set; }
    [Display(Name = "Tax no.")] public string? TaxNo { get; set; }
    [Display(Name = "Social security no.")] public string? SocialSecurityNo { get; set; }
    [StringLength(30), Display(Name = "EOBI no.")] public string? EobiNo { get; set; }
    [Display(Name = "Allow EOBI")] public bool AllowEobi { get; set; } = true;
    [Display(Name = "Allow provident fund")] public bool AllowProvidentFund { get; set; } = true;

    [Display(Name = "Shift", Prompt = "Company default")] public int? ShiftId { get; set; }
    [StringLength(30), Display(Name = "Biometric device ID")] public string? BiometricId { get; set; }
    [Display(Name = "May mark attendance from the mobile app")] public bool AllowMobileAttendance { get; set; } = true;
    [Display(Name = "May check in outside the branch geofence (field staff)")] public bool AllowRemoteCheckIn { get; set; }

    // Salary: only for payroll staff, and never through ApplyTo. A change becomes a dated revision
    // (SalaryService), so past payslips stay explainable. On a pay scale the grade is GradeId above.
    [Display(Name = "Paid on")] public SalarySystem? SalaryBasis { get; set; }
    [Range(0, 1_000_000_000), Display(Name = "Monthly gross")] public decimal? GrossSalary { get; set; }
    [Range(0, 100), Display(Name = "Stage")] public int? SalaryStage { get; set; }
    [DataType(DataType.Date), Display(Name = "Salary effective from")] public DateOnly? SalaryEffectiveFrom { get; set; }
    /// <summary>The employee's own monthly figures by pay component id. A component left out follows its rule.</summary>
    public Dictionary<int, decimal?> SalaryAmounts { get; set; } = [];
    [Display(Name = "Stop Salary")] public bool StopSalary { get; set; }
    /// <summary>Monthly expense limits by expense head id. Blank or 0 = no limit set.</summary>
    public Dictionary<int, decimal?> ExpenseLimits { get; set; } = [];
    /// <summary>Company assets in the employee's hands. Saved by the controller, like bank accounts, because rows are added, changed and removed.</summary>
    public List<AssetInput> Assets { get; set; } = [];

    public bool HasSalary => SalaryBasis == SalarySystem.PayScale ? SalaryStage is not null : GrossSalary is > 0;

    // Resignation: existing employees only, and never through ApplyTo, because these change the
    // employee's status (on notice, separated) and switch off their login.
    /// <summary>Ticked: the employee has resigned. Unticking withdraws the resignation.</summary>
    [Display(Name = "Resignation")] public bool Resigned { get; set; }
    [DataType(DataType.Date), Display(Name = "Resign Date")] public DateOnly? ResignationDate { get; set; }
    [Range(0, 365, ErrorMessage = "Enter the notice period in days, from 0 to 365."), Display(Name = "Resign Notice (days)")] public int? ResignationNoticeDays { get; set; }
    [StringLength(1000), Display(Name = "Resign Remarks")] public string? ResignationRemarks { get; set; }
    [DataType(DataType.Date), Display(Name = "Last working day")] public DateOnly? DateOfLeaving { get; set; }
    [Display(Name = "Separation type")] public SeparationType? SeparationType { get; set; }
    [StringLength(1000), Display(Name = "Reason")] public string? SeparationReason { get; set; }
    [Display(Name = "Separate now: the last working day has been reached")] public bool SeparateNow { get; set; }
    /// <summary>Shown only: whether they have already left.</summary>
    [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever] public bool IsSeparated { get; set; }

    /// <summary>
    /// What every current employee's record must have, as (field, message). Checked on the form and
    /// in the import; someone who has left is exempt, so an old record can still be corrected.
    /// </summary>
    public IEnumerable<(string Member, string Message)> MissingRequired()
    {
        if (string.IsNullOrWhiteSpace(WorkEmail)) yield return (nameof(WorkEmail), "Work email is required.");
        if (string.IsNullOrWhiteSpace(Mobile)) yield return (nameof(Mobile), "Mobile number is required.");
        if (string.IsNullOrWhiteSpace(CurrentAddress)) yield return (nameof(CurrentAddress), "Address is required.");
        if (Gender is null) yield return (nameof(Gender), "Gender is required.");
        if (DateOfBirth is null) yield return (nameof(DateOfBirth), "Date of birth is required.");
        if (string.IsNullOrWhiteSpace(NationalId)) yield return (nameof(NationalId), "CNIC is required.");
        if (NationalIdExpiryDate is null) yield return (nameof(NationalIdExpiryDate), "CNIC expiry date is required.");
        if (!BankAccounts.Any(a => !string.IsNullOrWhiteSpace(a.AccountNo) || !string.IsNullOrWhiteSpace(a.Iban)))
            yield return (nameof(BankAccounts), "At least one bank account (account number or IBAN) is required.");
    }

    public static EmployeeForm From(Employee e) => new()
    {
        Id = e.Id, EmployeeCode = e.EmployeeCode, LegacyCode = e.LegacyCode, FirstName = e.FirstName, LastName = e.LastName,
        FatherOrSpouseName = e.FatherOrSpouseName, Gender = e.Gender, DateOfBirth = e.DateOfBirth, MaritalStatus = e.MaritalStatus,
        NationalId = e.NationalId, NationalIdIssueDate = e.NationalIdIssueDate, NationalIdExpiryDate = e.NationalIdExpiryDate,
        Nationality = e.Nationality, BloodGroup = e.BloodGroup,
        Religion = e.Religion, HasDisability = e.HasDisability, DisabilityDetails = e.DisabilityDetails,
        WorkEmail = e.WorkEmail, PersonalEmail = e.PersonalEmail, Mobile = e.Mobile, CurrentAddress = e.CurrentAddress,
        PermanentAddress = e.PermanentAddress, City = e.City, EmergencyContactName = e.EmergencyContactName,
        EmergencyContactRelation = e.EmergencyContactRelation, EmergencyContactPhone = e.EmergencyContactPhone,
        BranchId = e.BranchId, DepartmentId = e.DepartmentId, DesignationId = e.DesignationId, GradeId = e.GradeId,
        ReportsToId = e.ReportsToId, EmploymentType = e.EmploymentType, DateOfJoining = e.DateOfJoining,
        ProbationEndDate = e.ProbationEndDate, ConfirmationDate = e.ConfirmationDate, ContractEndDate = e.ContractEndDate,
        PaymentMode = e.PaymentMode,
        TaxNo = e.TaxNo, SocialSecurityNo = e.SocialSecurityNo,
        EobiNo = e.EobiNo, AllowEobi = e.AllowEobi, AllowProvidentFund = e.AllowProvidentFund, StopSalary = e.StopSalary,
        ShiftId = e.ShiftId, BiometricId = e.BiometricId, AllowMobileAttendance = e.AllowMobileAttendance, AllowRemoteCheckIn = e.AllowRemoteCheckIn,
        Resigned = e.ResignationDate is not null, ResignationDate = e.ResignationDate, ResignationNoticeDays = e.ResignationNoticeDays, ResignationRemarks = e.ResignationRemarks,
        DateOfLeaving = e.DateOfLeaving, SeparationType = e.SeparationType, SeparationReason = e.SeparationReason,
        IsSeparated = !e.IsCurrent
    };

    public void ApplyTo(Employee e)
    {
        e.FirstName = FirstName.Trim();
        e.LastName = LastName?.Trim();
        e.FatherOrSpouseName = FatherOrSpouseName;
        e.Gender = Gender;
        e.DateOfBirth = DateOfBirth;
        e.MaritalStatus = MaritalStatus;
        e.NationalId = NationalId;
        e.NationalIdIssueDate = NationalIdIssueDate;
        e.NationalIdExpiryDate = NationalIdExpiryDate;
        e.Nationality = Nationality;
        e.BloodGroup = BloodGroup;
        e.Religion = string.IsNullOrWhiteSpace(Religion) ? null : Religion.Trim();
        e.HasDisability = HasDisability;
        // The nature is kept only for someone with a disability.
        e.DisabilityDetails = HasDisability == true && !string.IsNullOrWhiteSpace(DisabilityDetails) ? DisabilityDetails.Trim() : null;
        e.WorkEmail = WorkEmail?.Trim();
        e.PersonalEmail = PersonalEmail?.Trim();
        e.Mobile = Mobile;
        e.CurrentAddress = CurrentAddress;
        e.PermanentAddress = PermanentAddress;
        e.City = City;
        e.EmergencyContactName = EmergencyContactName;
        e.EmergencyContactRelation = EmergencyContactRelation;
        e.EmergencyContactPhone = EmergencyContactPhone;
        e.BranchId = BranchId;
        e.DepartmentId = DepartmentId;
        e.DesignationId = DesignationId;
        e.GradeId = GradeId;
        e.ReportsToId = ReportsToId;
        e.EmploymentType = EmploymentType;
        e.DateOfJoining = DateOfJoining!.Value;
        e.ProbationEndDate = ProbationEndDate;
        e.ConfirmationDate = ConfirmationDate;
        e.ContractEndDate = ContractEndDate;
        e.PaymentMode = PaymentMode;
        e.TaxNo = TaxNo;
        e.SocialSecurityNo = SocialSecurityNo;
        e.EobiNo = string.IsNullOrWhiteSpace(EobiNo) ? null : EobiNo.Trim();
        e.AllowEobi = AllowEobi;
        e.AllowProvidentFund = AllowProvidentFund;
        e.ShiftId = ShiftId;
        e.BiometricId = string.IsNullOrWhiteSpace(BiometricId) ? null : BiometricId.Trim();
        e.LegacyCode = string.IsNullOrWhiteSpace(LegacyCode) ? null : LegacyCode.Trim();
        e.AllowMobileAttendance = AllowMobileAttendance;
        e.AllowRemoteCheckIn = AllowRemoteCheckIn;
    }
}

public class EmployeeListQuery
{
    public string? Q { get; set; }
    public int? BranchId { get; set; }
    public int? DepartmentId { get; set; }
    public int? DesignationId { get; set; }
    public EmploymentType? Type { get; set; }
    /// <summary>"current" (default), "separated" or "all".</summary>
    public string Show { get; set; } = "current";
    public int Page { get; set; } = 1;
    /// <summary>Column the list is sorted by: code (default), name, department, branch, type, joined or status.</summary>
    public string Sort { get; set; } = "code";
    /// <summary>Largest first (Z–A, newest first).</summary>
    public bool Desc { get; set; }
}

public class EmployeeListViewModel
{
    public EmployeeListQuery Query { get; init; } = new();
    public List<Employee> Items { get; init; } = [];
    public int Total { get; init; }
    public int PageSize { get; init; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
}

public class SeparationForm
{
    public int EmployeeId { get; set; }
    [Required, DataType(DataType.Date), Display(Name = "Last working day")] public DateOnly? DateOfLeaving { get; set; }
    [Required, Display(Name = "Separation type")] public SeparationType? SeparationType { get; set; }
    [Required, StringLength(1000)] public string Reason { get; set; } = "";
}

/// <summary>One row of the bank accounts list on the employee form. Id is 0 for a new account.</summary>
public class BankAccountInput
{
    public int Id { get; set; }
    [StringLength(150), Display(Name = "Bank")] public string? BankName { get; set; }
    [StringLength(150), Display(Name = "Branch")] public string? BankBranch { get; set; }
    [StringLength(150), Display(Name = "Account title")] public string? AccountTitle { get; set; }
    [StringLength(50), Display(Name = "Account no.")] public string? AccountNo { get; set; }
    [StringLength(34), Display(Name = "IBAN")] public string? Iban { get; set; }

    public bool IsBlank => string.IsNullOrWhiteSpace(BankName) && string.IsNullOrWhiteSpace(BankBranch) && string.IsNullOrWhiteSpace(AccountTitle)
                           && string.IsNullOrWhiteSpace(AccountNo) && string.IsNullOrWhiteSpace(Iban);

    public static BankAccountInput From(EmployeeBankAccount a) => new()
        { Id = a.Id, BankName = a.BankName, BankBranch = a.BankBranch, AccountTitle = a.AccountTitle, AccountNo = a.AccountNo, Iban = a.Iban };
}

/// <summary>What the bank-account row partial needs. Index is "__i__" in the template the page copies for new rows.</summary>
public record BankAccountRow(string Index, BankAccountInput Row, bool IsSalary);

/// <summary>One row of the assets list on the Benefits tab. Id is 0 for a new asset.</summary>
public class AssetInput
{
    public int Id { get; set; }
    [StringLength(50), Display(Name = "Asset")] public string? Category { get; set; }
    [StringLength(150), Display(Name = "Name")] public string? Name { get; set; }
    [DataType(DataType.Date), Display(Name = "Purchase")] public DateOnly? PurchaseDate { get; set; }
    [DataType(DataType.Date), Display(Name = "Due")] public DateOnly? DueDate { get; set; }
    [StringLength(50), Display(Name = "Asset code")] public string? AssetCode { get; set; }

    public bool IsBlank => string.IsNullOrWhiteSpace(Category) && string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(AssetCode)
                           && PurchaseDate is null && DueDate is null;

    public static AssetInput From(EmployeeAsset a) => new()
        { Id = a.Id, Category = a.Category, Name = a.Name, PurchaseDate = a.PurchaseDate, DueDate = a.DueDate, AssetCode = a.AssetCode };
}

/// <summary>What the asset-row partial needs. Index is "__i__" in the template the page copies for new rows.</summary>
public record AssetRow(string Index, AssetInput Row);

/// <summary>One row of the qualifications list on the employee form. Id is 0 for a new one.</summary>
public class QualificationInput
{
    public int Id { get; set; }
    [StringLength(150), Display(Name = "Qualification")] public string? Degree { get; set; }
    [StringLength(150), Display(Name = "Major")] public string? Major { get; set; }
    [StringLength(200), Display(Name = "Institute")] public string? Institute { get; set; }
    [Display(Name = "Year")] public int? YearPassed { get; set; }
    [StringLength(50), Display(Name = "Grade / CGPA")] public string? Result { get; set; }

    public bool IsBlank => string.IsNullOrWhiteSpace(Degree) && string.IsNullOrWhiteSpace(Major) && string.IsNullOrWhiteSpace(Institute)
                           && YearPassed is null && string.IsNullOrWhiteSpace(Result);

    public static QualificationInput From(EmployeeQualification q) => new()
        { Id = q.Id, Degree = q.Degree, Major = q.Major, Institute = q.Institute, YearPassed = q.YearPassed, Result = q.Result };

    /// <summary>How the qualification reads on one line, e.g. "MBA (Finance)".</summary>
    public static string Describe(string degree, string? major) =>
        string.IsNullOrWhiteSpace(major) ? degree.Trim() : $"{degree.Trim()} ({major.Trim()})";
}

/// <summary>What the qualification-row partial needs. Index is "__i__" in the template the page copies for new rows.</summary>
public record QualificationRow(string Index, QualificationInput Row, bool IsHighest);
