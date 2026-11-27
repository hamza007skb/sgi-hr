using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Services;
using Hrms.Web.Services.Time;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Data;

/// <summary>
/// Runs at startup: applies migrations, ensures roles, and creates the first platform admin
/// from <c>Bootstrap:SuperAdminEmail</c>/<c>Bootstrap:SuperAdminPassword</c> when none exists.
/// Demo data is only added when <c>Seed:DemoData</c> is true, which only the Development
/// settings file sets. Never enable it against a real database.
/// </summary>
public static class DbInitializer
{
    public static async Task InitializeAsync(IServiceProvider root)
    {
        using var scope = root.CreateScope();
        var sp = scope.ServiceProvider;
        var config = sp.GetRequiredService<IConfiguration>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("DbInitializer");
        var db = sp.GetRequiredService<HrmsDbContext>();
        db.AuditEnabled = false; // seeded rows were made by no one; real changes start being audited after startup

        await db.Database.MigrateAsync();

        var roleManager = sp.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in Roles.CompanyRoles.Append(Roles.SuperAdmin))
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole(role));

        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        if ((await users.GetUsersInRoleAsync(Roles.SuperAdmin)).Count == 0)
        {
            var email = config["Bootstrap:SuperAdminEmail"];
            var password = config["Bootstrap:SuperAdminPassword"];
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
                log.LogWarning("No platform administrator exists. Set Bootstrap__SuperAdminEmail and Bootstrap__SuperAdminPassword to create one.");
            else
            {
                await CreateUserAsync(users, email, password, "Platform Administrator", null, null, Roles.SuperAdmin);
                log.LogInformation("Created platform administrator {Email}.", email);
            }
        }

        var demoCreated = false;
        if (config.GetValue<bool>("Seed:DemoData") && !await db.Companies.AnyAsync())
        {
            await SeedDemoCompanyAsync(sp, users);
            demoCreated = true;
            log.LogInformation("Seeded demo company.");
        }

        // Every company needs a default shift and leave types; companies created before a
        // module existed get them here.
        var options = sp.GetRequiredService<DbContextOptions<HrmsDbContext>>();
        foreach (var companyId in await db.Companies.Select(c => c.Id).ToListAsync())
        {
            await using var tenantDb = new HrmsDbContext(options, new FixedTenantContext(companyId)) { AuditEnabled = false };
            await CompanyDefaults.EnsureAsync(tenantDb);
        }

        // Demo attendance, payroll and hiring go only into a demo company created just now. Checking
        // for "no punches yet" instead would re-seed a dev database whose employees were wiped and
        // re-imported, mixing made-up attendance and payroll into the imported people.
        if (demoCreated && await db.Companies.FirstOrDefaultAsync(c => c.Code == "acme") is { } acme)
        {
            await using var acmeDb = new HrmsDbContext(options, new FixedTenantContext(acme.Id)) { AuditEnabled = false };
            if (await DemoTimeData.SeedAsync(acmeDb, sp.GetRequiredService<TimeProvider>()))
                log.LogInformation("Seeded demo attendance and leave.");
            if (await DemoPayrollData.SeedAsync(acmeDb, sp.GetRequiredService<TimeProvider>()))
                log.LogInformation("Seeded demo payroll.");
            if (await DemoHiringData.SeedAsync(acmeDb, sp.GetRequiredService<FileStorage>(), sp.GetRequiredService<TimeProvider>(), users))
                log.LogInformation("Seeded demo hiring.");
        }

        // Access: templates and platform roles, then each company's roles. Last, so logins the
        // seeders just made on the old fixed roles are moved onto company roles straight away.
        await Services.Access.AccessSeeder.EnsurePlatformAsync(db, users);
        foreach (var companyId in await db.Companies.Select(c => c.Id).ToListAsync())
        {
            await using var tenantDb = new HrmsDbContext(options, new FixedTenantContext(companyId)) { AuditEnabled = false };
            await Services.Access.AccessSeeder.EnsureCompanyAsync(tenantDb);
        }
    }

    public static async Task<ApplicationUser> CreateUserAsync(UserManager<ApplicationUser> users, string email, string password,
        string fullName, int? companyId, int? employeeId, params string[] roles)
    {
        var user = new ApplicationUser
        {
            UserName = email, Email = email, EmailConfirmed = true,
            FullName = fullName, CompanyId = companyId, EmployeeId = employeeId
        };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
            throw new InvalidOperationException($"Could not create {email}: {string.Join("; ", result.Errors.Select(e => e.Description))}");
        await users.AddToRolesAsync(user, roles);
        return user;
    }

    // ---- demo data -------------------------------------------------------------------------

    private static async Task SeedDemoCompanyAsync(IServiceProvider sp, UserManager<ApplicationUser> users)
    {
        var platformDb = sp.GetRequiredService<HrmsDbContext>();
        var company = new Company
        {
            Name = "Acme Industries", Code = "acme", LegalName = "Acme Industries (Pvt) Ltd",
            Country = "Pakistan", CurrencyCode = "PKR", TimeZoneId = "Asia/Karachi", FiscalYearStartMonth = 7,
            Address = "12 Main Boulevard, Gulberg III, Lahore", Phone = "+92 42 3500 0000", Email = "hr@acme.local",
            EmployeeCodePrefix = "ACM", MaxEmployees = 500
        };
        platformDb.Companies.Add(company);
        await platformDb.SaveChangesAsync();

        // A context bound to the new company, exactly as a request from its HR team would be.
        var options = sp.GetRequiredService<DbContextOptions<HrmsDbContext>>();
        await using var db = new HrmsDbContext(options, new FixedTenantContext(company.Id)) { AuditEnabled = false };

        var branches = new[]
        {
            new Branch { Name = "Head Office", Code = "LHR", City = "Lahore", Address = "12 Main Boulevard, Gulberg III", Latitude = 31.5204, Longitude = 74.3587, GeofenceRadiusMeters = 200, IsHeadOffice = true },
            new Branch { Name = "Karachi Office", Code = "KHI", City = "Karachi", Address = "Shahrah-e-Faisal", Latitude = 24.8607, Longitude = 67.0011, GeofenceRadiusMeters = 150 },
            new Branch { Name = "Islamabad Office", Code = "ISB", City = "Islamabad", Address = "Blue Area", Latitude = 33.7077, Longitude = 73.0498, GeofenceRadiusMeters = 150 },
        };
        var departments = new[] { "Human Resources", "Finance & Accounts", "Information Technology", "Sales & Marketing", "Operations", "Administration" }
            .Select((n, i) => new Department { Name = n, Code = new[] { "HR", "FIN", "IT", "SAL", "OPS", "ADM" }[i] }).ToArray();
        var designations = new[] { "Chief Executive Officer", "General Manager", "Manager", "Assistant Manager", "Senior Officer", "Officer",
                                   "Software Engineer", "Accountant", "Sales Executive", "HR Executive", "Driver", "Office Assistant" }
            .Select(t => new Designation { Title = t }).ToArray();
        var grades = Enumerable.Range(1, 8).Select(l => new Grade
        {
            Name = $"G{l}", Level = l, MinSalary = 40_000m * l, MaxSalary = 40_000m * l * 1.8m, AnnualIncrement = 1_600m * l // 20 stages, if the company switches to pay scales
        }).ToArray();
        db.AddRange(branches);
        db.AddRange(departments);
        db.AddRange(designations);
        db.AddRange(grades);
        await db.SaveChangesAsync();

        string[] male = ["Ahmed", "Usman", "Bilal", "Hamza", "Ali", "Faisal", "Imran", "Kashif", "Zeeshan", "Omar", "Saad", "Tariq", "Waqas", "Hassan", "Junaid"];
        string[] female = ["Ayesha", "Fatima", "Sana", "Hira", "Maryam", "Zainab", "Amna", "Iqra", "Mahnoor", "Rabia"];
        string[] surnames = ["Khan", "Malik", "Qureshi", "Sheikh", "Chaudhry", "Butt", "Raza", "Siddiqui", "Hussain", "Javed", "Iqbal", "Mirza"];
        string[] banks = ["Habib Bank Limited", "MCB Bank", "Meezan Bank", "United Bank Limited", "Bank Alfalah"];

        var rng = new Random(42);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var employees = new List<Employee>();
        for (var i = 0; i < 32; i++)
        {
            var isFemale = rng.Next(3) == 0;
            var first = isFemale ? female[rng.Next(female.Length)] : male[rng.Next(male.Length)];
            var last = surnames[rng.Next(surnames.Length)];
            // Employee 0 is the CEO; employee 1 heads HR and gets the HR manager login below.
            var dept = i switch { 0 => departments[5], 1 => departments[0], _ => departments[rng.Next(departments.Length)] };
            var designation = i == 0 ? designations[0] : dept.Code switch
            {
                "IT" => designations[rng.Next(2) == 0 ? 6 : 2],
                "FIN" => designations[7],
                "SAL" => designations[8],
                "HR" => designations[i == 1 ? 2 : 9],
                _ => designations[3 + rng.Next(3)]
            };
            var joined = today.AddDays(-rng.Next(30, 365 * 9));
            var probation = i >= 29; // the newest few are still on probation
            if (probation) joined = today.AddDays(-rng.Next(10, 80));
            employees.Add(new Employee
            {
                EmployeeCode = EmployeeNumberService.Format(company.EmployeeCodePrefix, i + 1),
                FirstName = first, LastName = last,
                FatherOrSpouseName = $"{male[rng.Next(male.Length)]} {last}",
                Gender = isFemale ? Gender.Female : Gender.Male,
                MaritalStatus = rng.Next(2) == 0 ? MaritalStatus.Married : MaritalStatus.Single,
                DateOfBirth = today.AddYears(-rng.Next(22, 55)).AddDays(-rng.Next(365)),
                NationalId = $"35202-{rng.Next(1000000, 9999999)}-{rng.Next(1, 9)}",
                Nationality = "Pakistani",
                WorkEmail = $"{first.ToLowerInvariant()}.{last.ToLowerInvariant()}{i}@acme.local",
                Mobile = $"+92 3{rng.Next(0, 5)}{rng.Next(0, 9)} {rng.Next(1000000, 9999999)}",
                City = branches[i % 3].City,
                Branch = branches[i % 3], Department = dept, Designation = designation,
                Grade = grades[Math.Min(7, designation == designations[0] ? 7 : rng.Next(0, 6))],
                EmploymentType = probation ? EmploymentType.Probation : (rng.Next(6) == 0 ? EmploymentType.Contract : EmploymentType.Permanent),
                Status = EmployeeStatus.Active,
                DateOfJoining = joined,
                ProbationEndDate = joined.AddMonths(3),
                ConfirmationDate = probation ? null : joined.AddMonths(3),
                PaymentMode = PaymentMode.BankTransfer,
                BankName = banks[rng.Next(banks.Length)],
                BankAccountTitle = $"{first} {last}",
                BankAccountNo = rng.NextInt64(10_000_000_000, 99_999_999_999).ToString(),
                BiometricId = (1000 + i + 1).ToString(),
                EmergencyContactName = $"{male[rng.Next(male.Length)]} {last}",
                EmergencyContactRelation = "Brother",
                EmergencyContactPhone = $"+92 300 {rng.Next(1000000, 9999999)}",
            });
        }
        // One leaver, so the separated filter has something to show.
        employees[^4].Status = EmployeeStatus.Separated;
        employees[^4].DateOfLeaving = today.AddDays(-20);
        employees[^4].SeparationType = SeparationType.Resignation;
        employees[^4].SeparationReason = "Moved abroad";

        db.Employees.AddRange(employees);
        await db.SaveChangesAsync();

        foreach (var e in employees.Skip(1)) e.ReportsTo = employees[0];
        foreach (var d in departments) d.HeadEmployee = employees.FirstOrDefault(e => e.Department == d && e.Designation == designations[2]);
        foreach (var e in employees)
        {
            db.EmployeeEvents.Add(new EmployeeEvent { Employee = e, Type = EmployeeEventType.Joined, EffectiveDate = e.DateOfJoining, Summary = $"Joined as {e.Designation!.Title}", RecordedBy = "System" });
            if (e.Status == EmployeeStatus.Separated)
                db.EmployeeEvents.Add(new EmployeeEvent { Employee = e, Type = EmployeeEventType.Separation, EffectiveDate = e.DateOfLeaving!.Value, Summary = "Resignation", Details = e.SeparationReason, RecordedBy = "System" });
        }
        await db.SaveChangesAsync();

        await db.Companies.Where(c => c.Id == company.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.NextEmployeeNumber, employees.Count + 1));

        // Demo logins. Their passwords are recorded in README.md (Development only).
        await CreateUserAsync(users, "admin@acme.local", "Admin@123", "Acme Administrator", company.Id, null, Roles.CompanyAdmin);
        var hrHead = employees.First(e => e.Department == departments[0] && e.Designation == designations[2]);
        var hr = await CreateUserAsync(users, "hr@acme.local", "Hr@12345", hrHead.FullName, company.Id, hrHead.Id, Roles.HrManager, Roles.Employee);
        hrHead.UserId = hr.Id;
        var staff = employees[5];
        var self = await CreateUserAsync(users, "employee@acme.local", "Employee@123", staff.FullName, company.Id, staff.Id, Roles.Employee);
        staff.UserId = self.Id;
        await db.SaveChangesAsync();
    }
}
