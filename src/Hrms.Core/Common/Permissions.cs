namespace Hrms.Core.Common;

/// <summary>
/// Everything a role can allow, as stable keys ("employees.manage"). Roles store the keys they
/// grant; screens and actions check them. Keys are never renamed once released: a stored role
/// would silently lose the permission. "*" grants everything, including permissions added later.
/// </summary>
public static class Permissions
{
    public const string All = "*";

    // ---- company: people
    public const string EmployeesView = "employees.view";
    public const string EmployeesManage = "employees.manage";
    public const string EmployeesImport = "employees.import";
    public const string EmployeesExport = "employees.export";
    public const string SalariesView = "salaries.view";
    public const string SalariesManage = "salaries.manage";

    // ---- company: time
    public const string AttendanceView = "attendance.view";
    public const string AttendanceManage = "attendance.manage";
    public const string AttendanceApprove = "attendance.approve";
    public const string LeaveView = "leave.view";
    public const string LeaveManage = "leave.manage";
    public const string LeaveApprove = "leave.approve";

    // ---- company: pay
    public const string PayrollView = "payroll.view";
    public const string PayrollManage = "payroll.manage";
    public const string PayrollApprove = "payroll.approve";
    public const string PayrollPay = "payroll.pay";
    public const string LoansView = "loans.view";
    public const string LoansManage = "loans.manage";
    public const string ExpensesView = "expenses.view";
    public const string ExpensesManage = "expenses.manage";
    public const string ExpensesPay = "expenses.pay";
    public const string ProvidentFundView = "providentfund.view";
    public const string ProvidentFundManage = "providentfund.manage";
    public const string PaySetupView = "paysetup.view";
    public const string PaySetupManage = "paysetup.manage";

    // ---- company: talent
    public const string HiringView = "hiring.view";
    public const string HiringManage = "hiring.manage";
    public const string HiringApprove = "hiring.approve";
    public const string PerformanceView = "performance.view";
    public const string PerformanceManage = "performance.manage";
    public const string PerformanceApprove = "performance.approve";

    // ---- company: setup and administration
    public const string OrganizationView = "organization.view";
    public const string OrganizationManage = "organization.manage";
    public const string TimeSetupView = "timesetup.view";
    public const string TimeSetupManage = "timesetup.manage";
    public const string CompanyManage = "company.manage";
    public const string EmailManage = "email.manage";
    public const string AccessView = "access.view";
    public const string AccessManage = "access.manage";
    public const string AuditView = "audit.view";

    // ---- platform
    public const string PlatformCompaniesView = "platform.companies.view";
    public const string PlatformCompaniesManage = "platform.companies.manage";
    public const string PlatformCompaniesDelete = "platform.companies.delete";
    public const string PlatformSupport = "platform.support";
    public const string PlatformAccess = "platform.access";
    public const string PlatformTemplates = "platform.templates";
    public const string PlatformStaff = "platform.staff";
    public const string PlatformAudit = "platform.audit";
    public const string PlatformSettings = "platform.settings";

    public sealed record Grant(string Key, string Label, string Description);

    /// <summary>One row of the permission grid. Columns are View, Manage, Approve, then any others.</summary>
    public sealed record Module(string Key, string Name, string Group, string Description, IReadOnlyList<Grant> Grants)
    {
        public Grant? Find(string verb) => Grants.FirstOrDefault(g => g.Key == $"{Key}.{verb}");
        public IEnumerable<Grant> Others => Grants.Where(g => g.Key.Split('.')[^1] is not ("view" or "manage" or "approve"));
    }

    private static Grant G(string key, string label, string description) => new(key, label, description);

    public static readonly IReadOnlyList<Module> Company =
    [
        new("employees", "Employees", "People", "Employee records: profiles, documents, service history, separation and self-service logins",
        [
            G(EmployeesView, "View", "See employee lists and profiles"),
            G(EmployeesManage, "Manage", "Add and edit employees, upload documents, separate and rejoin, create self-service logins"),
            G(EmployeesImport, "Import", "Add employees in bulk from an Excel sheet"),
            G(EmployeesExport, "Export", "Download the employee list to Excel"),
        ]),
        new("salaries", "Salaries", "People", "What people earn: salaries, pay breakdowns, expense limits and offered pay",
        [
            G(SalariesView, "View", "See salaries, pay breakdowns and expense limits"),
            G(SalariesManage, "Manage", "Set and revise salaries, expense limits, Stop Salary and annual increments"),
        ]),
        new("attendance", "Attendance", "Time", "Daily attendance, punches and the monthly register",
        [
            G(AttendanceView, "View", "See attendance and the register, and export it"),
            G(AttendanceManage, "Manage", "Add punches, import device files and reprocess days"),
            G(AttendanceApprove, "Approve", "Decide attendance correction requests"),
        ]),
        new("leave", "Leave", "Time", "Leave requests and balances",
        [
            G(LeaveView, "View", "See everyone's leave requests and balances"),
            G(LeaveManage, "Manage", "Record leave for someone, adjust balances, carry forward and cancel"),
            G(LeaveApprove, "Approve", "Decide leave requests"),
        ]),
        new("payroll", "Payroll runs", "Pay", "Monthly payroll, payslips and the payroll register",
        [
            G(PayrollView, "View", "See payroll runs, payslips and the register"),
            G(PayrollManage, "Manage", "Create and calculate runs, hold payslips and add one-off amounts"),
            G(PayrollApprove, "Approve", "Approve and reopen payroll"),
            G(PayrollPay, "Pay", "Mark payroll paid and download the bank transfer file"),
        ]),
        new("loans", "Loans & advances", "Pay", "Employee loans and salary advances",
        [
            G(LoansView, "View", "See loans and their recoveries"),
            G(LoansManage, "Manage", "Give and close loans"),
        ]),
        new("expenses", "Expenses", "Pay", "Fuel, mobile and other expenses paid back to staff, against their monthly limits",
        [
            G(ExpensesView, "View", "See recorded expenses, how much of each limit is used, and payouts"),
            G(ExpensesManage, "Manage", "Record, change and delete expenses from the slips staff hand in"),
            G(ExpensesPay, "Pay", "Mark expenses paid and download the bank transfer file"),
        ]),
        new("providentfund", "Provident fund", "Pay", "Each employee's provident fund ledger: contributions, profit, loans and withdrawals",
        [
            G(ProvidentFundView, "View", "See and print provident fund ledgers and balances"),
            G(ProvidentFundManage, "Manage", "Import history, enter profit, markup and withdrawals, and change the fund's settings"),
        ]),
        new("paysetup", "Pay setup", "Pay", "Pay components, tax tables, loan types, expense heads and payroll rules",
        [
            G(PaySetupView, "View", "See how pay is worked out"),
            G(PaySetupManage, "Manage", "Change pay components, tax tables, loan types, expense heads and payroll rules"),
        ]),
        new("hiring", "Hiring", "Talent", "Job openings, candidates, interviews and offers",
        [
            G(HiringView, "View", "See jobs and candidates"),
            G(HiringManage, "Manage", "Open jobs, move candidates, schedule interviews, make offers and hire"),
            G(HiringApprove, "Approve", "Approve job openings before they are advertised"),
        ]),
        new("performance", "Performance", "Talent", "Goals, KPIs, appraisals and improvement plans",
        [
            G(PerformanceView, "View", "See everyone's goals, appraisals and improvement plans"),
            G(PerformanceManage, "Manage", "Set up the rating scale, KPIs, competencies and forms; run appraisal cycles; set goals and improvement plans for anyone"),
            G(PerformanceApprove, "Approve", "Calibrate final ratings, release results and apply increments"),
        ]),
        new("organization", "Organization", "Setup", "Branches, departments, designations and grades",
        [
            G(OrganizationView, "View", "See the organization setup"),
            G(OrganizationManage, "Manage", "Add and change branches, departments, designations and grades"),
        ]),
        new("timesetup", "Shifts & leave rules", "Setup", "Shifts, holidays, leave types and biometric devices",
        [
            G(TimeSetupView, "View", "See shifts, holidays, leave types and devices"),
            G(TimeSetupManage, "Manage", "Change shifts, holidays, leave types and devices"),
        ]),
        new("company", "Company settings", "Setup", "The company's name, logo, address and defaults",
        [
            G(CompanyManage, "Manage", "Change the company's details and defaults"),
        ]),
        new("email", "Email", "Setup", "Which emails the company sends, and the outbox",
        [
            G(EmailManage, "Manage", "Choose which emails are sent, and see and retry the outbox"),
        ]),
        new("access", "Users & access", "Administration", "Logins, roles, permissions and data access",
        [
            G(AccessView, "View", "See logins, roles and who can do what"),
            G(AccessManage, "Manage", "Add and change logins and roles, and decide who sees which employees"),
        ]),
        new("audit", "Audit log", "Administration", "Who changed what, and every sign-in",
        [
            G(AuditView, "View", "Read the company's audit log"),
        ]),
    ];

    public static readonly IReadOnlyList<Module> Platform =
    [
        new("platform.companies", "Companies", "Platform", "Client companies and their subscriptions",
        [
            G(PlatformCompaniesView, "View", "See the companies and their subscriptions"),
            G(PlatformCompaniesManage, "Manage", "Create companies and change their subscription, licence and active state"),
            G(PlatformCompaniesDelete, "Delete", "Delete a company that was set up by mistake (only while it has no employees or payroll)"),
        ]),
        new("platform.support", "Support access", "Platform", "Working inside a company on its behalf",
        [
            G(PlatformSupport, "Open companies", "Open a company as its administrator, and reset an administrator's two-step sign-in"),
        ]),
        new("platform.access", "Company access", "Platform", "Each company's administrators, roles and logins",
        [
            G(PlatformAccess, "Manage", "Add and change any company's administrators, roles, logins and data access"),
        ]),
        new("platform.templates", "Role templates", "Platform", "The roles every new company starts with",
        [
            G(PlatformTemplates, "Manage", "Change the role templates new companies start with"),
        ]),
        new("platform.staff", "Platform staff", "Platform", "Platform users and platform roles",
        [
            G(PlatformStaff, "Manage", "Add and change platform users and what they may do"),
        ]),
        new("platform.audit", "Platform audit log", "Platform", "Every company's audit trail, and platform activity",
        [
            G(PlatformAudit, "View", "Read the audit log across all companies"),
        ]),
        new("platform.settings", "Platform settings", "Platform", "Settings for the whole installation, such as the mail server",
        [
            G(PlatformSettings, "Manage", "Change the mail server every company's email goes through"),
        ]),
    ];

    public static readonly IReadOnlySet<string> CompanyKeys = Company.SelectMany(m => m.Grants).Select(g => g.Key).ToHashSet();
    public static readonly IReadOnlySet<string> PlatformKeys = Platform.SelectMany(m => m.Grants).Select(g => g.Key).ToHashSet();

    /// <summary>How a permission reads to people, e.g. "Employees: Manage".</summary>
    public static string Label(string key) =>
        Company.Concat(Platform).SelectMany(m => m.Grants.Where(g => g.Key == key).Select(g => $"{m.Name}: {g.Label}")).FirstOrDefault() ?? key;

    /// <summary>Per module, the labels a set of keys grants ("Employees" → View, Manage), in catalogue order.</summary>
    public static List<(Module Module, List<string> Labels)> Summary(IReadOnlySet<string> granted, IReadOnlyList<Module> catalogue) =>
        catalogue.Select(m => (m, m.Grants.Where(g => Grants(granted, g.Key)).Select(g => g.Label).ToList())).Where(x => x.Item2.Count > 0).ToList();

    public static bool IsPlatformKey(string key) => key.StartsWith("platform.", StringComparison.Ordinal);

    /// <summary>The keys a role stores, as text: space-separated, or "*" for everything.</summary>
    public static HashSet<string> Parse(string? stored) =>
        (stored ?? "").Split([' ', ',', ';', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The text to store for a set of ticked keys, keeping only keys of the given catalogue. A key
    /// beyond View (Manage, Approve, Import…) brings that module's View with it: nobody manages what
    /// they can't see.
    /// </summary>
    public static string Format(IEnumerable<string> keys, IReadOnlyList<Module> catalogue)
    {
        var known = catalogue.SelectMany(m => m.Grants).Select(g => g.Key).ToHashSet();
        var set = keys.Where(known.Contains).ToHashSet();
        foreach (var m in catalogue)
            if (m.Find("view") is { } view && m.Grants.Any(g => g.Key != view.Key && set.Contains(g.Key))) set.Add(view.Key);
        var order = catalogue.SelectMany(m => m.Grants).Select(g => g.Key).ToList();
        return string.Join(' ', set.OrderBy(order.IndexOf));
    }

    public static bool Grants(IReadOnlySet<string> granted, string key) => granted.Contains(All) || granted.Contains(key);

    /// <summary>Today's fixed roles, as the starting templates every company gets.</summary>
    public static readonly IReadOnlyList<(string Key, string Name, string Description, string[] Grants)> DefaultTemplates =
    [
        (Roles.HrManager, "HR manager", "Runs HR: employees, attendance, leave, hiring, performance and the organization setup. Doesn't see pay.",
        [
            EmployeesView, EmployeesManage, EmployeesImport, EmployeesExport,
            AttendanceView, AttendanceManage, AttendanceApprove, LeaveView, LeaveManage, LeaveApprove,
            HiringView, HiringManage, HiringApprove, PerformanceView, PerformanceManage, PerformanceApprove, OrganizationView, OrganizationManage, TimeSetupView, TimeSetupManage,
        ]),
        (Roles.PayrollOfficer, "Payroll officer", "Runs payroll: salaries, payroll runs, loans, expenses, provident fund and pay setup.",
        [
            SalariesView, SalariesManage, PayrollView, PayrollManage, PayrollApprove, PayrollPay,
            LoansView, LoansManage, ExpensesView, ExpensesManage, ExpensesPay, ProvidentFundView, ProvidentFundManage, PaySetupView, PaySetupManage,
        ]),
        (Roles.Recruiter, "Recruiter", "Hiring only: jobs, candidates and interviews.", [HiringView, HiringManage]),
        (Roles.Manager, "Line manager", "Approves their own team's leave and corrections, which comes from Reports to on each employee. No back-office access.", []),
        (Roles.Employee, "Employee (self-service)", "Their own attendance, leave and payslips, on the web and the mobile app.", []),
    ];
}
