namespace Hrms.Core.Common;

public static class Roles
{
    /// <summary>Platform operator: manages client companies. Belongs to no company.</summary>
    public const string SuperAdmin = "SuperAdmin";
    public const string CompanyAdmin = "CompanyAdmin";
    public const string HrManager = "HrManager";
    public const string PayrollOfficer = "PayrollOfficer";
    public const string Recruiter = "Recruiter";
    public const string Manager = "Manager";
    public const string Employee = "Employee";

    public static readonly string[] CompanyRoles = [CompanyAdmin, HrManager, PayrollOfficer, Recruiter, Manager, Employee];

    /// <summary>Roles allowed into the HR back office (employee records, setup).</summary>
    public const string HrStaff = $"{CompanyAdmin},{HrManager}";

    public static string Describe(string role) => role switch
    {
        SuperAdmin => "Platform administrator",
        CompanyAdmin => "Company administrator",
        HrManager => "HR manager",
        PayrollOfficer => "Payroll officer",
        Recruiter => "Recruiter",
        Manager => "Line manager",
        Employee => "Employee (self-service)",
        _ => role
    };
}

public static class HrmsClaims
{
    public const string CompanyId = "hrms:company_id";
    public const string CompanyName = "hrms:company_name";
    public const string EmployeeId = "hrms:employee_id";
    public const string FullName = "hrms:full_name";
}
