using System.Linq.Expressions;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Services.Audit;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Hrms.Web.Data;

public class HrmsDbContext(DbContextOptions<HrmsDbContext> options, ITenantContext tenant)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Designation> Designations => Set<Designation>();
    public DbSet<Grade> Grades => Set<Grade>();
    public DbSet<GradeAllowance> GradeAllowances => Set<GradeAllowance>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeeDocument> EmployeeDocuments => Set<EmployeeDocument>();
    public DbSet<EmployeeEvent> EmployeeEvents => Set<EmployeeEvent>();
    public DbSet<EmployeeBankAccount> EmployeeBankAccounts => Set<EmployeeBankAccount>();
    public DbSet<EmployeeAsset> EmployeeAssets => Set<EmployeeAsset>();
    public DbSet<EmployeeQualification> EmployeeQualifications => Set<EmployeeQualification>();
    public DbSet<AccessRole> AccessRoles => Set<AccessRole>();
    public DbSet<UserAccessRole> UserAccessRoles => Set<UserAccessRole>();
    public DbSet<PlatformRole> PlatformRoles => Set<PlatformRole>();
    public DbSet<UserPlatformRole> UserPlatformRoles => Set<UserPlatformRole>();
    public DbSet<RoleTemplate> RoleTemplates => Set<RoleTemplate>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<BiometricDevice> BiometricDevices => Set<BiometricDevice>();
    public DbSet<UnmatchedPunch> UnmatchedPunches => Set<UnmatchedPunch>();
    public DbSet<EmailSettingsRecord> EmailSettings => Set<EmailSettingsRecord>();
    public DbSet<AppSession> AppSessions => Set<AppSession>();
    public DbSet<PushDevice> PushDevices => Set<PushDevice>();
    public DbSet<PushSettingsRecord> PushSettings => Set<PushSettingsRecord>();
    public DbSet<AttendancePunch> AttendancePunches => Set<AttendancePunch>();
    public DbSet<AttendanceDay> AttendanceDays => Set<AttendanceDay>();
    public DbSet<AttendanceRegularization> AttendanceRegularizations => Set<AttendanceRegularization>();
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<LeaveAdjustment> LeaveAdjustments => Set<LeaveAdjustment>();
    public DbSet<PayComponent> PayComponents => Set<PayComponent>();
    public DbSet<TaxTable> TaxTables => Set<TaxTable>();
    public DbSet<TaxBracket> TaxBrackets => Set<TaxBracket>();
    public DbSet<EmployeeSalary> EmployeeSalaries => Set<EmployeeSalary>();
    public DbSet<EmployeeSalaryLine> EmployeeSalaryLines => Set<EmployeeSalaryLine>();
    public DbSet<EmployeeChange> EmployeeChanges => Set<EmployeeChange>();
    public DbSet<ExpenseHead> ExpenseHeads => Set<ExpenseHead>();
    public DbSet<EmployeeExpenseLimit> EmployeeExpenseLimits => Set<EmployeeExpenseLimit>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<ProvidentFundEntry> ProvidentFundEntries => Set<ProvidentFundEntry>();
    public DbSet<ProvidentFundSettings> ProvidentFundSettings => Set<ProvidentFundSettings>();
    public DbSet<ExpensePayout> ExpensePayouts => Set<ExpensePayout>();
    public DbSet<ExpensePayoutLine> ExpensePayoutLines => Set<ExpensePayoutLine>();
    public DbSet<Imprest> Imprests => Set<Imprest>();
    public DbSet<LeaveEncashmentRun> LeaveEncashmentRuns => Set<LeaveEncashmentRun>();
    public DbSet<LeaveEncashmentLine> LeaveEncashmentLines => Set<LeaveEncashmentLine>();
    public DbSet<BonusRun> BonusRuns => Set<BonusRun>();
    public DbSet<BonusLine> BonusLines => Set<BonusLine>();
    public DbSet<FinalSettlement> FinalSettlements => Set<FinalSettlement>();
    public DbSet<FinalSettlementItem> FinalSettlementItems => Set<FinalSettlementItem>();
    public DbSet<LoanType> LoanTypes => Set<LoanType>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<LoanRepayment> LoanRepayments => Set<LoanRepayment>();
    public DbSet<PayrollAdjustment> PayrollAdjustments => Set<PayrollAdjustment>();
    public DbSet<PayrollAttendanceDeduction> PayrollAttendanceDeductions => Set<PayrollAttendanceDeduction>();
    public DbSet<PayrollRun> PayrollRuns => Set<PayrollRun>();
    public DbSet<Payslip> Payslips => Set<Payslip>();
    public DbSet<PayslipLine> PayslipLines => Set<PayslipLine>();
    public DbSet<JobOpening> JobOpenings => Set<JobOpening>();
    public DbSet<Candidate> Candidates => Set<Candidate>();
    public DbSet<JobApplication> JobApplications => Set<JobApplication>();
    public DbSet<ApplicationEvent> ApplicationEvents => Set<ApplicationEvent>();
    public DbSet<Interview> Interviews => Set<Interview>();
    public DbSet<InterviewPanelist> InterviewPanelists => Set<InterviewPanelist>();
    public DbSet<Scorecard> Scorecards => Set<Scorecard>();
    public DbSet<JobOffer> JobOffers => Set<JobOffer>();
    public DbSet<RatingLevel> RatingLevels => Set<RatingLevel>();
    public DbSet<Kpi> Kpis => Set<Kpi>();
    public DbSet<Competency> Competencies => Set<Competency>();
    public DbSet<AppraisalTemplate> AppraisalTemplates => Set<AppraisalTemplate>();
    public DbSet<AppraisalTemplateCompetency> AppraisalTemplateCompetencies => Set<AppraisalTemplateCompetency>();
    public DbSet<OrgGoal> OrgGoals => Set<OrgGoal>();
    public DbSet<EmployeeGoal> EmployeeGoals => Set<EmployeeGoal>();
    public DbSet<GoalCheckIn> GoalCheckIns => Set<GoalCheckIn>();
    public DbSet<PerformanceFeedback> PerformanceFeedback => Set<PerformanceFeedback>();
    public DbSet<AppraisalCycle> AppraisalCycles => Set<AppraisalCycle>();
    public DbSet<Appraisal> Appraisals => Set<Appraisal>();
    public DbSet<AppraisalItem> AppraisalItems => Set<AppraisalItem>();
    public DbSet<PeerFeedbackRequest> PeerFeedbackRequests => Set<PeerFeedbackRequest>();
    public DbSet<ImprovementPlan> ImprovementPlans => Set<ImprovementPlan>();
    public DbSet<ImprovementPlanReview> ImprovementPlanReviews => Set<ImprovementPlanReview>();
    public DbSet<EmailMessage> EmailMessages => Set<EmailMessage>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    /// <summary>Read by the query filters. EF parameterises it, so each context instance filters by its own tenant.</summary>
    public int? CurrentCompanyId => tenant.CompanyId;

    // ---- data access ----
    // Two named filters on every company row: Tenant (only this company) and, on employees and
    // their records, Scope (only the branches and departments the user's login allows). Code that
    // must see every employee whatever the user (uniqueness checks, company-wide totals) ignores
    // just the Scope filter: IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).
    public const string TenantFilter = "Tenant";
    public const string ScopeFilter = "Scope";

    /// <summary>
    /// The request's user, whose data access limits employee queries. No request (background jobs,
    /// seeding, tests) means no limit. A company user whose access hasn't been worked out yet is a
    /// bug, so it fails rather than showing everyone.
    /// </summary>
    private Services.Access.UserAccess? ScopeAccess
    {
        get
        {
            var http = this.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider
                ?.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>()?.HttpContext;
            if (http is null) return null;
            if (http.Items[Services.Access.AccessService.ItemKey] is Services.Access.UserAccess access) return access;
            if (http.User.Identity?.IsAuthenticated == true && http.User.HasClaim(c => c.Type == HrmsClaims.CompanyId))
                throw new InvalidOperationException("Employee data was read before the user's access was worked out (AccessService.GetAsync).");
            return null;
        }
    }

    /// <summary>
    /// Every employee of the company, whatever the user's data access: for uniqueness checks (codes,
    /// biometric ids), the licence headcount, "is this in use" checks, and picking a manager.
    /// </summary>
    public IQueryable<Employee> AllEmployees => Employees.IgnoreQueryFilters([ScopeFilter]);

    public bool ScopeOn => ScopeAccess?.IsDataLimited == true;
    public bool ScopeByBranch => ScopeAccess is { IsDataLimited: true, BranchIds.Count: > 0 };
    public bool ScopeByDepartment => ScopeAccess is { IsDataLimited: true, DepartmentIds.Count: > 0 };
    public List<int> ScopeBranchIds => ScopeAccess?.BranchIds.ToList() ?? [];
    public List<int> ScopeDepartmentIds => ScopeAccess?.DepartmentIds.ToList() ?? [];
    /// <summary>People always see their own records.</summary>
    public int ScopeOwnEmployeeId => ScopeAccess?.EmployeeId ?? -1;

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<ApplicationUser>(e =>
        {
            e.Property(u => u.FullName).HasMaxLength(150);
            e.HasIndex(u => u.CompanyId);
            e.HasOne<Company>().WithMany().HasForeignKey(u => u.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(u => u.AccessBranchIds).HasMaxLength(1000);
            e.Property(u => u.AccessDepartmentIds).HasMaxLength(1000);
        });

        // ---- access ----
        b.Entity<AccessRole>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.SystemKey).HasMaxLength(50);
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
        });
        b.Entity<UserAccessRole>(e =>
        {
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.AccessRole).WithMany(x => x.Users).HasForeignKey(x => x.AccessRoleId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.UserId, x.AccessRoleId }).IsUnique();
        });
        b.Entity<PlatformRole>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(300);
            e.HasIndex(x => x.Name).IsUnique();
        });
        b.Entity<UserPlatformRole>(e =>
        {
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.PlatformRole).WithMany(x => x.Users).HasForeignKey(x => x.PlatformRoleId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.UserId, x.PlatformRoleId }).IsUnique();
        });
        b.Entity<RoleTemplate>(e =>
        {
            e.Property(x => x.Key).HasMaxLength(50);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(300);
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<Company>(e =>
        {
            e.HasIndex(c => c.Code).IsUnique();
            e.Property(c => c.Name).HasMaxLength(200);
            e.Property(c => c.Code).HasMaxLength(40);
            e.Property(c => c.CurrencyCode).HasMaxLength(3);
            e.Property(c => c.TimeZoneId).HasMaxLength(64);
            e.Property(c => c.EmployeeCodePrefix).HasMaxLength(10);
            e.Property(c => c.BankLetterTo).HasMaxLength(300);
        });

        b.Entity<Branch>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(150);
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
        });
        b.Entity<Department>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(150);
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
            e.HasOne(x => x.ParentDepartment).WithMany().HasForeignKey(x => x.ParentDepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.HeadEmployee).WithMany().HasForeignKey(x => x.HeadEmployeeId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Designation>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(150);
            e.HasIndex(x => new { x.CompanyId, x.Title }).IsUnique();
        });
        b.Entity<Grade>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(50);
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
            e.HasMany(x => x.Allowances).WithOne(x => x.Grade).HasForeignKey(x => x.GradeId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<GradeAllowance>(e =>
        {
            e.HasIndex(x => new { x.GradeId, x.PayComponentId }).IsUnique();
            e.HasOne(x => x.PayComponent).WithMany().HasForeignKey(x => x.PayComponentId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Employee>(e =>
        {
            e.Ignore(x => x.FullName);
            e.Ignore(x => x.IsCurrent);
            e.Property(x => x.EmployeeCode).HasMaxLength(30);
            e.Property(x => x.FirstName).HasMaxLength(100);
            e.Property(x => x.LastName).HasMaxLength(100);
            e.Property(x => x.BiometricId).HasMaxLength(30);
            e.Property(x => x.LegacyCode).HasMaxLength(30);
            e.HasIndex(x => new { x.CompanyId, x.LegacyCode });
            e.Property(x => x.Qualification).HasMaxLength(150);
            e.Property(x => x.EobiNo).HasMaxLength(30);
            e.Property(x => x.ResignationRemarks).HasMaxLength(1000);
            e.Property(x => x.Religion).HasMaxLength(50);
            e.Property(x => x.DisabilityDetails).HasMaxLength(200);
            e.HasIndex(x => new { x.CompanyId, x.EmployeeCode }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.BiometricId }).IsUnique().HasFilter("[BiometricId] IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Designation).WithMany().HasForeignKey(x => x.DesignationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Grade).WithMany().HasForeignKey(x => x.GradeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ReportsTo).WithMany().HasForeignKey(x => x.ReportsToId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Shift).WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---- time ----
        b.Entity<Shift>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
        });
        b.Entity<Holiday>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(150);
            e.HasIndex(x => new { x.CompanyId, x.Date });
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<BiometricDevice>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.SerialNumber).HasMaxLength(64);
            // Global, not per company: a device names itself only by serial, before we know whose it is.
            e.HasIndex(x => x.SerialNumber).IsUnique();
            e.Property(x => x.IpAddress).HasMaxLength(100);
            e.Property(x => x.LastError).HasMaxLength(500);
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AttendancePunch>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Device).WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Restrict);
            // Devices resend their log after a reconnect; the same punch must not land twice.
            e.HasIndex(x => new { x.EmployeeId, x.PunchTimeUtc, x.Source }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.PunchTimeUtc });
            e.Property(x => x.Note).HasMaxLength(300);
        });
        b.Entity<AttendanceDay>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Shift).WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.LeaveType).WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.EmployeeId, x.Date }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Date });
            e.Property(x => x.AbsentDays).HasPrecision(4, 2);
            e.Property(x => x.LeaveDays).HasPrecision(4, 2);
        });
        b.Entity<AttendanceRegularization>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.Property(x => x.Reason).HasMaxLength(500);
        });

        // ---- leave ----
        b.Entity<LeaveType>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Code).HasMaxLength(10);
            e.Property(x => x.Color).HasMaxLength(9);
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
        });
        b.Entity<LeaveRequest>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.LeaveType).WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.EmployeeId, x.FromDate });
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.Property(x => x.Reason).HasMaxLength(500);
        });
        // ---- audit trail ----
        b.Entity<AuditEntry>(e =>
        {
            e.Property(x => x.UserId).HasMaxLength(450);
            e.Property(x => x.ActorName).HasMaxLength(200);
            e.Property(x => x.IpAddress).HasMaxLength(45);
            e.Property(x => x.RequestId).HasMaxLength(100);
            e.Property(x => x.EntityType).HasMaxLength(100);
            e.Property(x => x.EntityId).HasMaxLength(100);
            e.Property(x => x.Label).HasMaxLength(300);
            e.HasIndex(x => new { x.CompanyId, x.Id });          // the log, newest first
            e.HasIndex(x => new { x.CompanyId, x.EmployeeId });  // one employee's history
            e.HasIndex(x => new { x.CompanyId, x.EntityType, x.EntityId }); // one record's history
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---- email outbox ----
        b.Entity<EmailMessage>(e =>
        {
            e.Property(x => x.ToAddress).HasMaxLength(256);
            e.Property(x => x.ToName).HasMaxLength(200);
            e.Property(x => x.FromName).HasMaxLength(200);
            e.Property(x => x.ReplyTo).HasMaxLength(256);
            e.Property(x => x.Subject).HasMaxLength(300);
            e.Property(x => x.LastError).HasMaxLength(2000);
            e.HasIndex(x => new { x.Status, x.NextAttemptAtUtc }); // the worker's queue scan
            e.HasIndex(x => new { x.CompanyId, x.CreatedAtUtc });  // the per-company log
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---- hiring ----
        b.Entity<JobOpening>(e =>
        {
            e.Property(x => x.Reference).HasMaxLength(20);
            e.Property(x => x.Title).HasMaxLength(200);
            e.HasIndex(x => new { x.CompanyId, x.Reference }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status, x.IsPublished });
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Designation).WithMany().HasForeignKey(x => x.DesignationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.HiringManager).WithMany().HasForeignKey(x => x.HiringManagerId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Candidate>(e =>
        {
            e.Ignore(x => x.FullName);
            e.Property(x => x.FirstName).HasMaxLength(100);
            e.Property(x => x.LastName).HasMaxLength(100);
            e.Property(x => x.Email).HasMaxLength(256);
            // One talent-pool record per person: a second application reuses it.
            e.HasIndex(x => new { x.CompanyId, x.Email }).IsUnique();
        });
        b.Entity<JobApplication>(e =>
        {
            e.Ignore(x => x.IsActive);
            e.HasOne(x => x.JobOpening).WithMany(x => x.Applications).HasForeignKey(x => x.JobOpeningId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Candidate).WithMany(x => x.Applications).HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ReferredBy).WithMany().HasForeignKey(x => x.ReferredById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.HiredEmployee).WithMany().HasForeignKey(x => x.HiredEmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.JobOpeningId, x.CandidateId }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Stage });
        });
        b.Entity<ApplicationEvent>(e =>
        {
            e.HasOne(x => x.JobApplication).WithMany(x => x.Events).HasForeignKey(x => x.JobApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Summary).HasMaxLength(300);
        });
        b.Entity<Interview>(e =>
        {
            e.HasOne(x => x.JobApplication).WithMany(x => x.Interviews).HasForeignKey(x => x.JobApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.CompanyId, x.ScheduledAt });
            e.Property(x => x.Title).HasMaxLength(150);
            e.Property(x => x.Location).HasMaxLength(500);
        });
        b.Entity<InterviewPanelist>(e =>
        {
            e.HasOne(x => x.Interview).WithMany(x => x.Panel).HasForeignKey(x => x.InterviewId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InterviewId, x.EmployeeId }).IsUnique();
        });
        b.Entity<Scorecard>(e =>
        {
            e.HasOne(x => x.Interview).WithMany(x => x.Scorecards).HasForeignKey(x => x.InterviewId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Interviewer).WithMany().HasForeignKey(x => x.InterviewerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InterviewId, x.InterviewerId }).IsUnique();
        });
        b.Entity<JobOffer>(e =>
        {
            e.HasOne(x => x.JobApplication).WithMany(x => x.Offers).HasForeignKey(x => x.JobApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Designation).WithMany().HasForeignKey(x => x.DesignationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---- performance ----
        b.Entity<RatingLevel>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Color).HasMaxLength(9);
            e.HasIndex(x => new { x.CompanyId, x.Value }).IsUnique();
        });
        b.Entity<Kpi>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Formula).HasMaxLength(500);
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Competency>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(150);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Indicators).HasMaxLength(2000);
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
        });
        b.Entity<AppraisalTemplate>(e =>
        {
            e.Ignore(x => x.CompetenciesWeight);
            e.Property(x => x.Name).HasMaxLength(150);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
            e.HasMany(x => x.Competencies).WithOne(x => x.AppraisalTemplate).HasForeignKey(x => x.AppraisalTemplateId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AppraisalTemplateCompetency>(e =>
        {
            e.HasOne(x => x.Competency).WithMany().HasForeignKey(x => x.CompetencyId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.AppraisalTemplateId, x.CompetencyId }).IsUnique();
        });
        b.Entity<OrgGoal>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.DueDate });
        });
        b.Entity<EmployeeGoal>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.Property(x => x.ApprovedBy).HasMaxLength(200);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Kpi).WithMany().HasForeignKey(x => x.KpiId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.OrgGoal).WithMany().HasForeignKey(x => x.OrgGoalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.AppraisalCycle).WithMany().HasForeignKey(x => x.AppraisalCycleId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.EmployeeId, x.DueDate });
        });
        b.Entity<GoalCheckIn>(e =>
        {
            e.Property(x => x.Comment).HasMaxLength(1000);
            e.Property(x => x.RecordedBy).HasMaxLength(200);
            e.HasOne(x => x.EmployeeGoal).WithMany(x => x.CheckIns).HasForeignKey(x => x.EmployeeGoalId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<PerformanceFeedback>(e =>
        {
            e.Property(x => x.FromName).HasMaxLength(200);
            e.Property(x => x.Text).HasMaxLength(2000);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.FromEmployee).WithMany().HasForeignKey(x => x.FromEmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.EmployeeId, x.CreatedAtUtc });
        });
        b.Entity<AppraisalCycle>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(150);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
            e.HasOne(x => x.AppraisalTemplate).WithMany().HasForeignKey(x => x.AppraisalTemplateId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Appraisals).WithOne(x => x.AppraisalCycle).HasForeignKey(x => x.AppraisalCycleId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Appraisal>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.AppraisalTemplate).WithMany().HasForeignKey(x => x.AppraisalTemplateId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Reviewer).WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.SecondReviewer).WithMany().HasForeignKey(x => x.SecondReviewerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Items).WithOne(x => x.Appraisal).HasForeignKey(x => x.AppraisalId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.PeerRequests).WithOne(x => x.Appraisal).HasForeignKey(x => x.AppraisalId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.AppraisalCycleId, x.EmployeeId }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Stage });
            e.Property(x => x.Achievements).HasMaxLength(4000);
            e.Property(x => x.Challenges).HasMaxLength(4000);
            e.Property(x => x.TrainingNeeds).HasMaxLength(2000);
            e.Property(x => x.Strengths).HasMaxLength(4000);
            e.Property(x => x.Improvements).HasMaxLength(4000);
            e.Property(x => x.DevelopmentPlan).HasMaxLength(4000);
            e.Property(x => x.ManagerComment).HasMaxLength(4000);
            e.Property(x => x.SecondReviewerComment).HasMaxLength(4000);
            e.Property(x => x.HrComment).HasMaxLength(4000);
            e.Property(x => x.CalibrationReason).HasMaxLength(1000);
            e.Property(x => x.EmployeeResponse).HasMaxLength(4000);
            e.Property(x => x.ReturnNote).HasMaxLength(1000);
            e.Property(x => x.ManagerName).HasMaxLength(200);
            e.Property(x => x.SecondReviewerName).HasMaxLength(200);
            e.Property(x => x.CalibratedBy).HasMaxLength(200);
        });
        b.Entity<AppraisalItem>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.SelfComment).HasMaxLength(2000);
            e.Property(x => x.ManagerComment).HasMaxLength(2000);
            e.HasOne(x => x.EmployeeGoal).WithMany().HasForeignKey(x => x.EmployeeGoalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Competency).WithMany().HasForeignKey(x => x.CompetencyId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<PeerFeedbackRequest>(e =>
        {
            e.Property(x => x.RequestedBy).HasMaxLength(200);
            e.Property(x => x.Strengths).HasMaxLength(2000);
            e.Property(x => x.Improvements).HasMaxLength(2000);
            e.HasOne(x => x.Peer).WithMany().HasForeignKey(x => x.PeerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.AppraisalId, x.PeerId }).IsUnique();
        });
        b.Entity<ImprovementPlan>(e =>
        {
            e.Ignore(x => x.IsOpen);
            e.Property(x => x.Concerns).HasMaxLength(4000);
            e.Property(x => x.Objectives).HasMaxLength(4000);
            e.Property(x => x.Support).HasMaxLength(2000);
            e.Property(x => x.Outcome).HasMaxLength(2000);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.Property(x => x.EmployeeResponse).HasMaxLength(2000);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Manager).WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Appraisal).WithMany().HasForeignKey(x => x.AppraisalId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Reviews).WithOne(x => x.ImprovementPlan).HasForeignKey(x => x.ImprovementPlanId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ImprovementPlanReview>(e =>
        {
            e.Property(x => x.Note).HasMaxLength(2000);
            e.Property(x => x.RecordedBy).HasMaxLength(200);
        });

        // ---- payroll ----
        b.Entity<PayComponent>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.BaseCode).HasMaxLength(30);
            e.Property(x => x.FormulaText).HasMaxLength(1000);
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
        });
        b.Entity<TaxTable>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => new { x.CompanyId, x.EffectiveFrom }).IsUnique();
            e.HasMany(x => x.Brackets).WithOne(x => x.TaxTable).HasForeignKey(x => x.TaxTableId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<EmployeeSalary>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.EmployeeId, x.EffectiveFrom }).IsUnique();
            e.HasMany(x => x.Lines).WithOne(x => x.EmployeeSalary).HasForeignKey(x => x.EmployeeSalaryId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Grade).WithMany().HasForeignKey(x => x.GradeId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<EmployeeSalaryLine>(e => e.HasOne(x => x.PayComponent).WithMany().HasForeignKey(x => x.PayComponentId).OnDelete(DeleteBehavior.Restrict));
        b.Entity<EmployeeChange>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            // A revision deleted on the Salaries page just loses its link.
            e.HasOne(x => x.EmployeeSalary).WithMany().HasForeignKey(x => x.EmployeeSalaryId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.EmployeeEvent).WithMany().HasForeignKey(x => x.EmployeeEventId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.OldDesignation).WithMany().HasForeignKey(x => x.OldDesignationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.NewDesignation).WithMany().HasForeignKey(x => x.NewDesignationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.OldBranch).WithMany().HasForeignKey(x => x.OldBranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.NewBranch).WithMany().HasForeignKey(x => x.NewBranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.OldDepartment).WithMany().HasForeignKey(x => x.OldDepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.NewDepartment).WithMany().HasForeignKey(x => x.NewDepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.EmployeeId, x.EffectiveDate });
            e.Property(x => x.Title).HasMaxLength(150);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.RecordedBy).HasMaxLength(256);
        });
        b.Entity<ExpenseHead>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
        });
        b.Entity<EmployeeExpenseLimit>(e =>
        {
            e.HasOne(x => x.Employee).WithMany(x => x.ExpenseLimits).HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.ExpenseHead).WithMany().HasForeignKey(x => x.ExpenseHeadId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.EmployeeId, x.ExpenseHeadId }).IsUnique();
        });
        b.Entity<Expense>(e =>
        {
            e.Ignore(x => x.Rate);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ExpenseHead).WithMany().HasForeignKey(x => x.ExpenseHeadId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ExpensePayout).WithMany(x => x.Expenses).HasForeignKey(x => x.ExpensePayoutId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.FinalSettlement).WithMany().HasForeignKey(x => x.FinalSettlementId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.Year, x.Month });
            e.HasIndex(x => new { x.EmployeeId, x.Year, x.Month });
            e.Property(x => x.Reference).HasMaxLength(50);
            e.Property(x => x.Notes).HasMaxLength(300);
            e.Property(x => x.OverLimitReason).HasMaxLength(300);
            e.Property(x => x.RecordedBy).HasMaxLength(256);
        });
        b.Entity<ProvidentFundEntry>(e =>
        {
            e.Ignore(x => x.Change);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.EmployeeId, x.Date });
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.RecordedBy).HasMaxLength(256);
        });
        b.Entity<ProvidentFundSettings>(e =>
        {
            e.HasIndex(x => x.CompanyId).IsUnique();
            e.HasOne(x => x.EmployeeComponent).WithMany().HasForeignKey(x => x.EmployeeComponentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.EmployerComponent).WithMany().HasForeignKey(x => x.EmployerComponentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Signatures).HasMaxLength(500);
        });
        b.Entity<ExpensePayout>(e =>
        {
            e.HasMany(x => x.Lines).WithOne(x => x.ExpensePayout).HasForeignKey(x => x.ExpensePayoutId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.ExpenseHead).WithMany().HasForeignKey(x => x.ExpenseHeadId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.Year, x.Month });
            e.Property(x => x.Notes).HasMaxLength(300);
            e.Property(x => x.PaidBy).HasMaxLength(256);
            e.Property(x => x.ChequeNo).HasMaxLength(30);
        });
        b.Entity<ExpensePayoutLine>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Imprest>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.Date });
            e.HasIndex(x => new { x.BranchId, x.Date });
            e.Property(x => x.Remarks).HasMaxLength(500);
            e.Property(x => x.RecordedBy).HasMaxLength(256);
        });
        b.Entity<LeaveEncashmentRun>(e =>
        {
            e.Ignore(x => x.IsLocked);
            e.HasOne(x => x.LeaveType).WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(x => x.LeaveEncashmentRun).HasForeignKey(x => x.LeaveEncashmentRunId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.CompanyId, x.Year });
            e.Property(x => x.DaysInMonth).HasPrecision(6, 2);
            e.Property(x => x.MaxDays).HasPrecision(8, 2);
            e.Property(x => x.TotalDays).HasPrecision(12, 2);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.CreatedBy).HasMaxLength(256);
            e.Property(x => x.CalculatedBy).HasMaxLength(256);
            e.Property(x => x.ApprovedBy).HasMaxLength(256);
        });
        b.Entity<LeaveEncashmentLine>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.LeaveAdjustment).WithMany().HasForeignKey(x => x.LeaveAdjustmentId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.LeaveEncashmentRunId, x.EmployeeId }).IsUnique();
            e.Property(x => x.Balance).HasPrecision(8, 2);
            e.Property(x => x.Days).HasPrecision(8, 2);
            e.Property(x => x.Entitled).HasPrecision(8, 2);
            e.Property(x => x.PerDay).HasPrecision(18, 4);
            e.Property(x => x.EmployeeCode).HasMaxLength(50);
            e.Property(x => x.EmployeeName).HasMaxLength(200);
            e.Property(x => x.Designation).HasMaxLength(150);
            e.Property(x => x.Department).HasMaxLength(150);
            e.Property(x => x.Branch).HasMaxLength(150);
            e.Property(x => x.Message).HasMaxLength(300);
            e.Property(x => x.BankName).HasMaxLength(150);
            e.Property(x => x.BankAccountTitle).HasMaxLength(150);
            e.Property(x => x.BankAccountNo).HasMaxLength(50);
            e.Property(x => x.Iban).HasMaxLength(50);
        });
        b.Entity<BonusRun>(e =>
        {
            e.Ignore(x => x.IsLocked);
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(x => x.BonusRun).HasForeignKey(x => x.BonusRunId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.CompanyId, x.Year });
            e.Property(x => x.Title).HasMaxLength(150);
            e.Property(x => x.Bonuses).HasPrecision(6, 2);
            e.Property(x => x.TotalBonuses).HasPrecision(12, 2);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.CreatedBy).HasMaxLength(256);
            e.Property(x => x.CalculatedBy).HasMaxLength(256);
            e.Property(x => x.ApprovedBy).HasMaxLength(256);
        });
        b.Entity<BonusLine>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.BonusRunId, x.EmployeeId }).IsUnique();
            e.Property(x => x.Entitled).HasPrecision(6, 2);
            e.Property(x => x.Days).HasPrecision(6, 2);
            e.Property(x => x.Bonuses).HasPrecision(6, 2);
            e.Property(x => x.EmployeeCode).HasMaxLength(50);
            e.Property(x => x.EmployeeName).HasMaxLength(200);
            e.Property(x => x.Designation).HasMaxLength(150);
            e.Property(x => x.Department).HasMaxLength(150);
            e.Property(x => x.Branch).HasMaxLength(150);
            e.Property(x => x.Message).HasMaxLength(300);
            e.Property(x => x.BankName).HasMaxLength(150);
            e.Property(x => x.BankAccountTitle).HasMaxLength(150);
            e.Property(x => x.BankAccountNo).HasMaxLength(50);
            e.Property(x => x.Iban).HasMaxLength(50);
        });
        b.Entity<FinalSettlement>(e =>
        {
            e.Ignore(x => x.IsLocked);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ProvidentFundEntry).WithMany().HasForeignKey(x => x.ProvidentFundEntryId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Items).WithOne(x => x.FinalSettlement).HasForeignKey(x => x.FinalSettlementId).OnDelete(DeleteBehavior.Cascade);
            // One per employee: a second would pay the same salary, gratuity and fund again.
            e.HasIndex(x => x.EmployeeId).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.LeftOn });
            foreach (var p in new[] { nameof(FinalSettlement.SalaryDaysInPeriod), nameof(FinalSettlement.SalaryEmployedDays), nameof(FinalSettlement.AttendanceUnpaidDays),
                         nameof(FinalSettlement.UnpaidDays), nameof(FinalSettlement.PayableDays), nameof(FinalSettlement.NoticeShortDays), nameof(FinalSettlement.GratuityYears) })
                e.Property(p).HasPrecision(8, 2);
            e.Property(x => x.EmployeeCode).HasMaxLength(50);
            e.Property(x => x.EmployeeName).HasMaxLength(200);
            e.Property(x => x.FatherName).HasMaxLength(200);
            e.Property(x => x.Designation).HasMaxLength(150);
            e.Property(x => x.Department).HasMaxLength(150);
            e.Property(x => x.Branch).HasMaxLength(150);
            e.Property(x => x.SeparationReason).HasMaxLength(500);
            e.Property(x => x.BankName).HasMaxLength(150);
            e.Property(x => x.BankAccountTitle).HasMaxLength(150);
            e.Property(x => x.BankAccountNo).HasMaxLength(50);
            e.Property(x => x.Iban).HasMaxLength(50);
            e.Property(x => x.SalaryMessage).HasMaxLength(300);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.CreatedBy).HasMaxLength(256);
            e.Property(x => x.CalculatedBy).HasMaxLength(256);
            e.Property(x => x.ApprovedBy).HasMaxLength(256);
        });
        b.Entity<FinalSettlementItem>(e =>
        {
            e.Ignore(x => x.IsEarning);
            e.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.LoanRepayment).WithMany().HasForeignKey(x => x.LoanRepaymentId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.EmployeeAsset).WithMany().HasForeignKey(x => x.EmployeeAssetId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.Description).HasMaxLength(200);
            e.Property(x => x.SourceKey).HasMaxLength(250);
        });
        b.Entity<LoanType>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.PayslipText).HasMaxLength(150);
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
        });
        b.Entity<Loan>(e =>
        {
            e.Ignore(x => x.Balance);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.LoanType).WithMany().HasForeignKey(x => x.LoanTypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Repayments).WithOne(x => x.Loan).HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
            // Re-importing history moves the link to the new line (ProvidentFundImporter); a line removed for good just drops it.
            e.HasOne(x => x.ProvidentFundEntry).WithMany().HasForeignKey(x => x.ProvidentFundEntryId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.Reason).HasMaxLength(300);
        });
        b.Entity<LoanRepayment>(e =>
        {
            e.HasOne(x => x.PayrollRun).WithMany().HasForeignKey(x => x.PayrollRunId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ReceiptNumber).HasMaxLength(50);
        });
        b.Entity<PayrollAdjustment>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.Year, x.Month });
            e.Property(x => x.Description).HasMaxLength(200);
        });
        b.Entity<PushDevice>(e =>
        {
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Token).HasMaxLength(400);
            e.HasIndex(x => x.Token).IsUnique();
            e.Property(x => x.Platform).HasMaxLength(20);
            e.Property(x => x.DeviceName).HasMaxLength(100);
        });
        b.Entity<PushSettingsRecord>(e =>
        {
            e.ToTable("PushSettings");
            // One Firebase key per company.
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.CompanyId).IsUnique();
            e.Property(x => x.ProjectId).HasMaxLength(200);
            e.Property(x => x.ClientEmail).HasMaxLength(300);
            e.Property(x => x.UpdatedBy).HasMaxLength(200);
        });
        b.Entity<AppSession>(e =>
        {
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.Property(x => x.SecurityStamp).HasMaxLength(256);
            e.Property(x => x.DeviceName).HasMaxLength(100);
        });
        b.Entity<EmailSettingsRecord>(e =>
        {
            e.ToTable("EmailSettings");
            // One mail server per company; the row without a company is the platform's own.
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.CompanyId).IsUnique();
            e.Property(x => x.Host).HasMaxLength(200);
            e.Property(x => x.Username).HasMaxLength(200);
            e.Property(x => x.ProtectedPassword).HasMaxLength(2000);
            e.Property(x => x.FromAddress).HasMaxLength(200);
            e.Property(x => x.FromName).HasMaxLength(100);
            e.Property(x => x.UpdatedBy).HasMaxLength(200);
        });
        b.Entity<UnmatchedPunch>(e =>
        {
            e.HasOne(x => x.Device).WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.DeviceUserId).HasMaxLength(50);
            e.Property(x => x.DeviceUserName).HasMaxLength(100);
            e.HasIndex(x => new { x.CompanyId, x.DeviceUserId, x.PunchTimeUtc });
        });
        b.Entity<PayrollAttendanceDeduction>(e =>
        {
            e.HasOne(x => x.PayrollRun).WithMany().HasForeignKey(x => x.PayrollRunId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.PayrollRunId, x.EmployeeId }).IsUnique();
            e.Property(x => x.DecidedBy).HasMaxLength(200);
        });
        b.Entity<PayrollRun>(e =>
        {
            e.Ignore(x => x.IsLocked);
            // One run a month per branch and employment type, either of which may be "all" (null). No filter, so
            // SQL Server counts nulls as equal and two all-branch runs clash too. PayrollService.CreateRunAsync
            // also refuses runs whose people overlap, such as an all-types run beside a Permanent one.
            e.HasIndex(x => new { x.CompanyId, x.Year, x.Month, x.BranchId, x.EmploymentTypes }).IsUnique().HasFilter(null);
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Payslips).WithOne(x => x.PayrollRun).HasForeignKey(x => x.PayrollRunId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Payslip>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.PayrollRunId, x.EmployeeId }).IsUnique();
            e.HasMany(x => x.Lines).WithOne(x => x.Payslip).HasForeignKey(x => x.PayslipId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.EmployeeName).HasMaxLength(200);
            e.Property(x => x.Message).HasMaxLength(1000);
        });
        b.Entity<PayslipLine>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Code).HasMaxLength(30);
        });

        b.Entity<LeaveAdjustment>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.LeaveType).WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.EmployeeId, x.LeaveTypeId, x.Year });
        });
        b.Entity<EmployeeDocument>(e =>
        {
            e.HasOne(x => x.Employee).WithMany(x => x.Documents).HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.StoragePath).HasMaxLength(400);
        });
        b.Entity<EmployeeEvent>(e =>
        {
            e.HasOne(x => x.Employee).WithMany(x => x.Events).HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Summary).HasMaxLength(300);
        });
        b.Entity<EmployeeBankAccount>(e =>
        {
            e.HasOne(x => x.Employee).WithMany(x => x.BankAccounts).HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.BankName).HasMaxLength(150);
            e.Property(x => x.BankBranch).HasMaxLength(150);
            e.Property(x => x.AccountTitle).HasMaxLength(150);
            e.Property(x => x.AccountNo).HasMaxLength(50);
            e.Property(x => x.Iban).HasMaxLength(34);
            e.HasIndex(x => x.EmployeeId);
        });
        b.Entity<EmployeeAsset>(e =>
        {
            e.HasOne(x => x.Employee).WithMany(x => x.Assets).HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Category).HasMaxLength(50);
            e.Property(x => x.Name).HasMaxLength(150);
            e.Property(x => x.AssetCode).HasMaxLength(50);
            e.HasIndex(x => x.EmployeeId);
            e.HasIndex(x => new { x.CompanyId, x.AssetCode });
        });
        b.Entity<EmployeeQualification>(e =>
        {
            e.HasOne(x => x.Employee).WithMany(x => x.Qualifications).HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Degree).HasMaxLength(150);
            e.Property(x => x.Major).HasMaxLength(150);
            e.Property(x => x.Institute).HasMaxLength(200);
            e.Property(x => x.Result).HasMaxLength(50);
            e.HasIndex(x => x.EmployeeId);
        });

        foreach (var entityType in b.Model.GetEntityTypes().ToList())
        {
            var clr = entityType.ClrType;
            if (typeof(ITenantOwned).IsAssignableFrom(clr))
            {
                // Every company-owned row points at its company, and is invisible to every other one.
                b.Entity(clr).HasOne(typeof(Company)).WithMany().HasForeignKey(nameof(ITenantOwned.CompanyId)).OnDelete(DeleteBehavior.Restrict);
                GetType().GetMethod(nameof(ApplyTenantFilter), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .MakeGenericMethod(clr).Invoke(this, [b]);
            }
            if (typeof(IEmployeeRecord).IsAssignableFrom(clr))
                GetType().GetMethod(nameof(ApplyScopeFilter), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .MakeGenericMethod(clr).Invoke(this, [b]);
        }
        b.Entity<Employee>().HasQueryFilter(ScopeFilter, e => !ScopeOn || e.Id == ScopeOwnEmployeeId
            || ((!ScopeByBranch || (e.BranchId != null && ScopeBranchIds.Contains(e.BranchId.Value)))
                && (!ScopeByDepartment || (e.DepartmentId != null && ScopeDepartmentIds.Contains(e.DepartmentId.Value)))));

        foreach (var p in b.Model.GetEntityTypes().SelectMany(t => t.GetProperties())
                     .Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)))
        {
            p.SetPrecision(18);
            p.SetScale(2);
        }
        // Percentages like 8.333% (one month in twelve, for provident fund) need a third decimal.
        b.Entity<PayComponent>().Property(x => x.Percentage).HasPrecision(18, 3);
    }

    private void ApplyTenantFilter<T>(ModelBuilder b) where T : class, ITenantOwned
    {
        Expression<Func<T, bool>> filter = e => e.CompanyId == CurrentCompanyId;
        b.Entity<T>().HasQueryFilter(TenantFilter, filter);
    }

    /// <summary>An employee's records follow the employee: visible when the employee is.</summary>
    private void ApplyScopeFilter<T>(ModelBuilder b) where T : class, IEmployeeRecord
    {
        Expression<Func<T, bool>> filter = x => !ScopeOn || x.EmployeeId == ScopeOwnEmployeeId
            || ((!ScopeByBranch || (x.Employee!.BranchId != null && ScopeBranchIds.Contains(x.Employee.BranchId.Value)))
                && (!ScopeByDepartment || (x.Employee!.DepartmentId != null && ScopeDepartmentIds.Contains(x.Employee.DepartmentId.Value))));
        b.Entity<T>().HasQueryFilter(ScopeFilter, filter);
    }

    /// <summary>Off only for startup seeding, whose rows nobody made.</summary>
    public bool AuditEnabled { get; set; } = true;

    private IAuditActor? _auditActor;

    /// <summary>
    /// Who changes are attributed to. A context built from the app's options (including the
    /// hand-built ones in jobs and seeders) finds the request's user by itself; tests set it.
    /// </summary>
    public IAuditActor? AuditActor
    {
        get => _auditActor ??= this.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider?.GetService<IAuditActor>();
        set => _auditActor = value;
    }

    private AuditActorInfo CurrentActor => AuditActor?.Current ?? AuditActorInfo.System;

    /// <summary>Queues a security or activity event; the next SaveChanges writes it.</summary>
    public AuditEntry AddAuditEvent(AuditAction action, string label, int? companyId, AuditActorInfo? actor = null,
        string? entityType = null, string? entityId = null, int? employeeId = null)
    {
        var current = CurrentActor;
        var who = actor is null ? current : actor with { IpAddress = actor.IpAddress ?? current.IpAddress, RequestId = actor.RequestId ?? current.RequestId };
        var row = AuditTrail.NewRow(who, DateTime.UtcNow, action);
        row.CompanyId = companyId;
        row.Label = AuditTrail.Truncate(label, 300);
        row.EntityType = entityType;
        row.EntityId = entityId;
        row.EmployeeId = employeeId;
        AuditEntries.Add(row);
        return row;
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampEntities();
        var drafts = CollectAudit(acceptAllChangesOnSuccess);
        if (drafts.Count == 0) return base.SaveChanges(acceptAllChangesOnSuccess);
        if (!drafts.Any(d => d.NeedsKeys))
            return WithAudit(drafts, () => base.SaveChanges(acceptAllChangesOnSuccess)) - drafts.Count;

        // New rows only have their keys after the insert, so their audit lines follow in a second
        // statement inside one transaction: a change is never saved without its audit line.
        var own = Database.CurrentTransaction is null ? Database.BeginTransaction() : null;
        try
        {
            var saved = base.SaveChanges(true);
            WithAudit(drafts, () => base.SaveChanges(true));
            own?.Commit();
            return saved;
        }
        finally { own?.Dispose(); }
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        StampEntities();
        var drafts = CollectAudit(acceptAllChangesOnSuccess);
        if (drafts.Count == 0) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
        if (!drafts.Any(d => d.NeedsKeys))
            return await WithAuditAsync(drafts, () => base.SaveChangesAsync(acceptAllChangesOnSuccess, ct)) - drafts.Count;

        var own = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(ct) : null;
        try
        {
            var saved = await base.SaveChangesAsync(true, ct);
            await WithAuditAsync(drafts, () => base.SaveChangesAsync(true, ct));
            if (own is not null) await own.CommitAsync(ct);
            return saved;
        }
        finally { if (own is not null) await own.DisposeAsync(); }
    }

    private List<AuditDraft> CollectAudit(bool acceptAllChangesOnSuccess) =>
        AuditEnabled && acceptAllChangesOnSuccess ? AuditTrail.Collect(this, CurrentActor, DateTime.UtcNow) : [];

    private int WithAudit(List<AuditDraft> drafts, Func<int> save)
    {
        var rows = drafts.Select(d => d.Complete()).ToList();
        AuditEntries.AddRange(rows);
        try { return save(); }
        catch { DetachAll(rows); throw; }
    }

    private async Task<int> WithAuditAsync(List<AuditDraft> drafts, Func<Task<int>> save)
    {
        var rows = drafts.Select(d => d.Complete()).ToList();
        AuditEntries.AddRange(rows);
        try { return await save(); }
        catch { DetachAll(rows); throw; }
    }

    /// <summary>A failed save must not leave its audit lines queued, or a retry would write them twice.</summary>
    private void DetachAll(List<AuditEntry> rows)
    {
        foreach (var r in rows) Entry(r).State = EntityState.Detached;
    }

    /// <summary>
    /// Sets timestamps and the owning company, and refuses any write that would put a row in,
    /// or move a row to, a company other than the current one. The query filter only protects
    /// reads; this is what protects writes.
    /// </summary>
    private void StampEntities()
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is AuditEntry && entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("The audit log is append-only.");

            if (entry.Entity is Entity entity)
            {
                if (entry.State == EntityState.Added) entity.CreatedAtUtc = now;
                else if (entry.State == EntityState.Modified) entity.UpdatedAtUtc = now;
            }

            if (entry.Entity is not ITenantOwned owned) continue;
            switch (entry.State)
            {
                case EntityState.Added:
                    if (owned.CompanyId == 0)
                        owned.CompanyId = CurrentCompanyId
                            ?? throw new InvalidOperationException($"Cannot create a {entry.Metadata.ClrType.Name} outside a company context.");
                    else if (CurrentCompanyId is { } current && owned.CompanyId != current)
                        throw new InvalidOperationException($"Refused to create a {entry.Metadata.ClrType.Name} in another company.");
                    break;
                case EntityState.Modified:
                case EntityState.Deleted:
                    var original = (int)entry.OriginalValues[nameof(ITenantOwned.CompanyId)]!;
                    if (owned.CompanyId != original || (CurrentCompanyId is { } c && original != c))
                        throw new InvalidOperationException($"Refused to change a {entry.Metadata.ClrType.Name} belonging to another company.");
                    break;
            }
        }
    }
}
