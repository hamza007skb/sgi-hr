# HRMS — architecture and roadmap

A multi-company HR, attendance, payroll and hiring product. One installation serves many
client companies; each sees only its own data.

## Decisions

| Area | Choice | Why |
|---|---|---|
| Tenancy | Shared database, `CompanyId` on every company-owned row | One schema to migrate; isolation enforced in one place (see below) |
| Web | ASP.NET Core 10 MVC + Razor, Bootstrap 5 | Server-rendered; no separate SPA build to deploy |
| API | Same host, `/api/v1/*`, JWT bearer | The mobile app and biometric devices need it; same rules as the web |
| Data | SQL Server, EF Core 10 code-first migrations | Migrations apply on startup |
| Mobile | .NET MAUI (Android + iOS) | C# end to end; shares `Hrms.Core` contracts with the API |
| Statutory rules | Configurable, not hard-coded | Tax slabs and contributions are data per company, so any country can be set up |
| Attendance capture | GPS geofence (mobile) + biometric device sync | Chosen at kickoff |

### Tenant isolation, both halves
- **Reads.** `HrmsDbContext` adds a global query filter `CompanyId == CurrentCompanyId` to every
  `ITenantOwned` entity, including `Find`, `ExecuteUpdate` and `ExecuteDelete`.
  Never filter by company by hand, and never call `IgnoreQueryFilters()` outside platform screens.
- **Writes.** `SaveChanges` stamps `CompanyId` on inserts, and throws if a row would be created in,
  changed in, or moved to a company other than the current one.
- `ApplicationUser` is **not** filtered (login happens before the company is known), so every user
  query scopes by `CompanyId` explicitly. See `UsersController`.
- `tests/Hrms.Tests/TenantIsolationTests.cs` pins all of this down.

### Super-admin "acting as" a company
Platform admins belong to no company. **Open** on the Companies page stores the chosen company in
a data-protected cookie, and `ActAsClaimsTransformation` presents the admin to the app as that
company's administrator. It is a cookie rather than a sign-in claim because Identity rebuilds the
ticket on security-stamp revalidation and would silently drop the claim.

## Phases

### Phase 1: Foundation + employee management (**done**)
- Multi-tenant core, platform admin (companies, licence limits, suspend, act-as)
- Login, roles (Company admin, HR manager, Payroll officer, Recruiter, Manager, Employee), user management
- Company settings, branches with geofence map, departments (hierarchy), designations, grades
- Employees: profile, photo, documents with expiry, bank and statutory IDs, biometric ID,
  auto-numbered codes, search, filters, Excel export
- Lifecycle: probation and confirmation, status changes, separation, rejoin, automatic service history
- HR dashboard; employee self-service landing page
- Mobile API: `POST /api/v1/auth/login`, `GET /api/v1/me`

### Phase 2: Attendance + leave (web and API) (**done**, except rosters)
- Shifts with grace periods, half-day and overtime rules, weekly offs, night shifts; one shift per employee (rotating rosters still to do)
- Holiday calendars per branch
- Mobile and web check-in/out: GPS checked server-side against the branch geofence, mock-location
  and accuracy checks; `AllowRemoteCheckIn` for field staff
- Biometric devices: ZKTeco ADMS/push endpoint (`/iclock/cdata`), device registry per company,
  optional IP lock, punches matched on `Employee.BiometricId`; CSV/Excel import for offline devices
- Daily attendance processing: late, early leaving, overtime, absent, missing punch
- Regularisation requests with manager approval
- Leave types (upfront/monthly/none accrual, min. service, gender, half days, sandwich rule),
  ledger-based balances with adjustments and year-end carry-forward, applications, line-manager/HR approval
- Daily view, monthly register (Excel), per-employee calendar, approvals inbox, self-service pages, mobile API

**How attendance works:** punches are immutable facts (biometric, mobile, web, manual, import,
regularisation). `AttendanceProcessor` rebuilds `AttendanceDay` rows from punches + shift + holidays +
approved leave, and is re-run whenever any of those change. Each day carries `AbsentDays` and
`LeaveDays` (0 / 0.5 / 1) for payroll. A missing check-out counts as present until regularised; payroll
policy may change that.

### Phase 3: Mobile app (.NET MAUI) (**done for Android**, verified on the emulator)
- Sign-in with the token in the platform keystore; automatic return to sign-in when a session ends
- Check-in/out with GPS (mock-location flag sent; the server decides), today's punches and status
- Month of attendance, correction requests, leave balances, apply and withdraw, payslips
- Leave approvals for managers and HR
- **Still to do:** push notifications (needs a Firebase project per deployment), release signing
  keystore and store listings, iOS build on a Mac, offline queueing of punches, biometric app lock,
  approving attendance corrections from the phone (web only for now)

### Phase 4: Payroll (**done**)
- Pay components (earning or deduction; fixed, % of another component, or formula)
- Salary structures and per-employee pay, with dated revisions (increments)
- Two salary systems per company: individual salaries (private sector) or grade pay scales
  (government BPS: minimum – increment – maximum, stages, grade allowances, annual increment run,
  promotions without a pay cut); salary set from the employee form
- Configurable income-tax slabs and statutory contributions per company
- Loans and advances with instalment recovery
- Payroll run: draft → calculate → review → approve → lock; attendance and leave feed unpaid days and overtime
- Payslips (PDF), bank transfer file, payroll register, tax and contribution reports
- Final settlement for separated employees (**not done yet**)
- Expenses (**done**): per-employee monthly limits (litres or money), slips recorded by HR with
  the amount paid, over-limit reasons, monthly payouts with a bank file, Excel export

**Built:** formula engine (decimal, sandboxed, dependency-ordered, cycle-checked), components, dated
salary revisions with per-employee fixed amounts and live preview, annual tax brackets, loans and
advances, one-off adjustments, payroll policy (calendar vs 30-day month, lates-per-day penalty,
missing punch unpaid, rounding), run lifecycle with holds, payslips for HR/self-service/API,
register and bank file.

**Known simplifications, to revisit:**
- Monthly pay frequency only; weekly and fortnightly runs are not supported yet.
- Tax is annualised from the current month (× 12 ÷ 12) without a year-to-date true-up, so people
  with variable or partial-year pay can end the year slightly over- or under-deducted.
- Payslip PDFs come from the browser's print dialog; no server-side PDF yet.
- The bank file is a generic CSV, not any specific bank's bulk format.
- Salary changes after an approved month must be dated after it; arrears go in as one-off amounts.

### Phase 5: Hiring (ATS) (**done**)
- Job requisitions with approval, public careers page per company (`/careers/{code}`)
- Applications with CV upload, pipeline stages (kanban), interviews and scorecards
- Offer letters, then convert hire to employee (pre-fills the employee record)

**Built:** jobs with approval and careers-page publishing, public apply with CV upload (rate limit,
honeypot, consent), talent pool with dedupe by email and erasure, drag-and-drop pipeline,
interviews with panels and independent scorecards, offers (draft → sent → accepted/declined →
hire), printable offer letter, hire → employee (+ salary for payroll roles), Recruiter role.
**Not done:** emails to candidates and interviewers (no mail server configured), configurable
pipeline stages, calendar invites, candidate self-service portal, job-board posting.

### Performance management (**done**, see [PERFORMANCE.md](PERFORMANCE.md))
- Rating scale, KPI library, competency library, appraisal forms, starter library
- Company → department → employee goals with weights, KPI targets or milestones, check-ins
- Review cycles: goal setting, self-review, manager review, second-level review, HR calibration
  (spread vs guideline, 9-box), release, acknowledgement, increments into salary revisions
- Continuous feedback, peer (360°) feedback, performance improvement plans, Excel export
- Mobile app 1.2: goals, self-review, manager and second-level review, result and acknowledgement,
  feedback and peer feedback, with push notifications
- **Not done:** automatic deadline reminders,
  OKR-style quarterly check-in cycles, promotion workflow from a recommendation.

### Phase 6: Hardening and launch
- **Email notifications: done** (outbox + worker, per-company categories, log and preview, calendar
  invites, welcome and forgot-password links)
- **Audit log: done** (automatic field-level change capture in SaveChanges, sign-in and security
  events, exports, platform support sessions; company and platform views; append-only)
- **Two-step sign-in: done** (authenticator app, required for platform and company admins,
  optional for everyone else; recovery codes, remembered devices, admin and platform resets, enforced
  in the mobile app too)
- Rate limiting on login, audit retention/archiving, option to require two-step sign-in for HR and
  payroll staff
- Subscription billing, production deployment guide (IIS), backups
