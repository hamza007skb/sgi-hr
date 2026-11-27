# HRMS

Multi-company HR, attendance, payroll and hiring system. ASP.NET Core 10 + SQL Server, with a
.NET MAUI mobile app to come. Architecture and phase plan: [docs/ROADMAP.md](docs/ROADMAP.md).

## Projects
| Project | What it is |
|---|---|
| `src/Hrms.Core` | Entities, enums and API contracts. No EF or ASP.NET dependency, so the mobile app can share it. |
| `src/Hrms.Web` | Web portal, `/api/v1` for mobile and devices, EF Core data layer and migrations |
| `src/Hrms.Mobile` | .NET MAUI employee app (Android; iOS when built on a Mac). Not in `Hrms.sln`, so the solution builds without the MAUI workload. |
| `tests/Hrms.Tests` | xUnit, including the tenant-isolation tests |

## Run locally
Needs the .NET 10 SDK and SQL Server (development uses `.\MAOOZ`, Windows auth, database `Hrms_Dev`).

```bash
dotnet run --project src/Hrms.Web --launch-profile http
```

Open http://localhost:5217. Migrations apply on startup and, in Development, a demo company
(Acme Industries, 32 employees) is seeded into an empty database.

**Development logins** (seeded by `DbInitializer` and `appsettings.Development.json`; never used outside Development):

| Login | Password | Role |
|---|---|---|
| superadmin@hrms.local | Admin@123 | Platform administrator |
| admin@acme.local | Admin@123 | Acme company administrator |
| hr@acme.local | Hr@12345 | Acme HR manager |
| employee@acme.local | Employee@123 | Acme employee (self-service and mobile API) |
| recruiter@acme.local | Recruiter@123 | Acme recruiter (hiring only) |

To start again from scratch, drop the `Hrms_Dev` database and restart.

## Migrations
```bash
dotnet ef migrations add <Name> -p src/Hrms.Web -s src/Hrms.Web -o Data/Migrations
```
`dotnet-ef` is pinned in `dotnet-tools.json`; run `dotnet tool restore` once.

## Tests
```bash
dotnet test
```

## Production configuration
Nothing secret is committed. Supply these as environment variables (or a gitignored
`appsettings.Production.json`):

| Setting | Notes |
|---|---|
| `ConnectionStrings__Hrms` | SQL Server connection string |
| `Jwt__Key` | Random, at least 32 characters. Signs mobile-app tokens. |
| `Bootstrap__SuperAdminEmail` / `Bootstrap__SuperAdminPassword` | Creates the first platform admin, only when none exists |
| `App__BaseUrl` | Public address, e.g. `https://hr.example.com`. Used for links in emails. |
| `Email__*` | Mail server; see *Email* below. |
| `Storage__Root` | **Required.** Folder for uploaded photos and documents, outside the app folder (deploys replace that). Back it up with the database. Development defaults to `%LOCALAPPDATA%\Hrms\storage`. |

`Seed:DemoData` must stay `false` outside Development. `appsettings.Development.json` is excluded
from publish output.

## Mobile API
All endpoints except login take `Authorization: Bearer <token>`. Errors come back as `{ "error": "…" }`.

| Endpoint | |
|---|---|
| `POST /api/v1/auth/login` | `{ email, password }` → `{ token, expiresAtUtc, me }`. Only for logins linked to an employee. |
| `GET /api/v1/me` | Current user, company and employee |
| `GET /api/v1/attendance/today` | Shift, geofence, today's punches, whether a punch is allowed, next direction |
| `POST /api/v1/attendance/punch` | `{ latitude, longitude, accuracyMeters, isMockLocation }`. The server checks the geofence; 422 with a message when refused. |
| `GET /api/v1/attendance/days?from=&to=` | Processed days (max ~2 months) |
| `POST /api/v1/attendance/regularizations` | `{ date, checkIn, checkOut, reason }` correction request |
| `GET /api/v1/leave/balances?year=` | Entitled, adjustments, used, pending, available per type |
| `GET/POST /api/v1/leave/requests` | My requests / apply `{ leaveTypeId, fromDate, toDate, isHalfDay, halfDaySession, reason }` |
| `POST /api/v1/leave/requests/{id}/cancel` | Withdraw |
| `GET /api/v1/leave/approvals` | Pending requests I may decide (team, or everyone for HR) |
| `POST /api/v1/leave/requests/{id}/decision` | `{ approve, note }` |
| `GET /api/v1/payslips` | My payslips from approved payroll |
| `POST /api/v1/payslips/{id}/open` | One payslip with its lines; body `{ "pin": "DDMMYY" }`, the employee's date of birth. Five wrong tries lock payslips for 15 minutes (`PayslipLock`) |
| `GET /api/v1/payslips/{id}/pdf` | The payslip as a PDF encrypted (AES-256) with the date of birth as DDMMYY |
| `GET /api/v1/payslips/{id}` | Retired (apps before 1.8): answers 403 `payslip_pin_required`, "update the app" |
| `GET /api/v1/dashboard?month=yyyy-MM` | The app's Home tab: the web "My dashboard" figures; `month` moves the leave calendar |
| `GET/POST/DELETE /api/v1/me/photo` | The employee's own profile photo (app 1.9+): the picture, a new one (multipart `photo`), or none |
| `GET /api/v1/provident-fund?year=yyyy` | My provident fund statement for one fiscal year (`year` = the year it starts in): brought forward, lines with running balance, closing |
| `GET /api/v1/loans` | My loans (not cancelled), active first: balance, instalments left, expected last month, repayments |

## Required employee details
Every current employee must have a work email, mobile number, address (current), gender, date of
birth, CNIC, CNIC expiry date and at least one bank account with its number or IBAN
(`EmployeeForm.MissingRequired`). The employee form and the import both check them. Someone who has
left is exempt, so an old record can still be corrected. A hired candidate is created without them,
and HR completes them on the first edit.

**Legacy code** (optional) is the employee's code in the old system, for matching records with it.
It is unique per company (form and import), searchable on the Employees list, and in the export
and the import template ("Legacy code", also read from "Old code" and the like).

## Importing employees
**Employees → Import** adds existing staff from an Excel sheet (.xlsx).
- **The template** has every column, dropdowns for branches, departments, designations and the
  other choices, and an instructions sheet. Any sheet works, though: headings are matched loosely
  (Emp No, Joining Date, CNIC, Gross Salary…), and columns the import doesn't know are ignored.
- **Uploading saves nothing.** Every row is checked the way the employee form checks it, and a
  preview shows each row as ready, already in HRMS, or with its problems. **Confirming** adds the
  ready rows in one go, all or nothing.
- **Skipped rows:**
  - A row whose employee code is already in HRMS is skipped, so a corrected file can be uploaded
    again.
  - A blank code gets the next number automatically.
- **Departments and designations** that don't exist yet can be created by the import (an option on
  the upload). Branches, grades and shifts must already exist.
- **Reports to** takes the manager's employee code, for someone in HRMS or elsewhere in the sheet.
- **Salary columns** (monthly gross, or pay-scale stage) are read only for payroll staff.
  - A salary starts on the joining date, or the day after the last approved payroll month if that
    is later.
  - Employees' own component amounts, loans and leave balances are not imported.

## Biometric devices
Two ways in, chosen per device under **Setup → Biometric devices**:

- **HRMS reads the device** (most ZKTeco terminals: no Cloud Server / ADMS menu). `DevicePuller`
  speaks ZKTeco's standalone protocol (`Services/Time/Zk/ZkClient.cs`, TCP port 4370, optional comm
  key) and `DevicePullJob` reads every active such device every 5 minutes (`Attendance:DevicePolling`
  turns it off). Read-only: the device is never cleared or changed. Saving the device connects to it
  and fills in its serial number; **Test** and **Read now** are on the list. Records before "Take
  punches from" are left alone; later reads start a day before the newest record already taken.
  Devices whose users never press In/Out record everything as "check-in", so directions are stored
  as unknown (attendance uses first and last punch anyway). The web server must reach the device's
  IP and port, and the IIS app pool should be **AlwaysRunning** with no idle time-out, or background
  jobs stop between visits.
- **The device sends them** (ADMS):

ZKTeco-compatible terminals push to `/iclock/cdata` (ADMS / push protocol). Register each
device's serial number under **Setup → Biometric devices**, point the device at this server,
and set each employee's **biometric ID** to their user number on the device. Device clocks must
be on company local time.

- `/iclock` is the only address served over plain HTTP (most devices can't use HTTPS or follow a
  redirect); every other page still redirects to HTTPS. A proxy in front (Cloudflare's "Always use
  HTTPS") must not redirect it either; on the office network, point devices at the web server's
  local IP and HTTP port instead.
- Punches for a user number no employee has are kept (`UnmatchedPunches`) and listed under
  **Unrecognised user numbers** on the devices page. Linking the number to an employee, or setting it
  as their biometric ID on the employee form or in an import, adds those punches to their attendance. Devices that can't push can be read from an exported CSV/Excel file
under **Attendance → Import punches**.

The protocol has no real authentication, so lock each device to its public IP where possible.
In development the demo device is `DEMO-ZK-0001`; simulate it with:

```bash
printf "1001\t2026-10-13 08:58:00\t0\t1\n" | curl -s -X POST "http://localhost:5217/iclock/cdata?SN=DEMO-ZK-0001&table=ATTLOG" --data-binary @-
```

## Mobile app
Employee app: check in/out (location verified by the server against the branch geofence), month of
attendance, request a correction, leave balances and applications, payslips, and leave approvals
for managers and HR. It uses the same `/api/v1` endpoints and shares its DTOs with the server
through `Hrms.Core`.

**Home (app 1.6+).** The first tab is the employee's dashboard, the same figures as the web's *My
dashboard* (`MyDashboardService`, served by `DashboardApiController`): today's attendance with a way
to the Today tab, tiles for leave, salary and PF loans, the provident fund and this month's estimated
salary, then leave balances, this month's attendance, a leave calendar, recent leave requests and the
salary breakdown. Tabs: Home, Today, Attendance, Leave, More; payslips moved under More (and the
salary card's *My payslips* link). The leave balance tile counts only the everyday leave types (casual
and sick); a type marked **Optional leave** in Setup → Leave types (annual, Hajj, Umrah, maternity,
unpaid…) is listed apart under "Optional leave" and left out of the total (web, and app 1.10+).

**Birthdays and work anniversaries.** Both web dashboards (the employee's and HR's) and the app's Home
(1.10+) show a banner for everyone in the company with a birthday or work anniversary today
(`CelebrationService`, current staff only, whatever the viewer's data access; 29 February counts on
the 28th in other years; an anniversary needs a full year). It's addressed to the person when it's
their own day; birthdays never show the year. The wording is shared (`Hrms.Core` `CelebrationText`),
and each banner can be hidden for the rest of the day. A colleague's photo shows on the banner even
to someone whose data access wouldn't otherwise include them.

**Provident fund and loans (app 1.7+).** More → *Provident fund* (also the Home PF tile and the PF
card's *Statement* link) shows the balance and what makes it up, then the ledger HR prints
(`ProvidentFundService`) one fiscal year at a time, by the company's *Fiscal year starts in month*.
More → *My loans* (also the Home loan tiles) lists each loan with what's left, the instalment, how
many instalments remain and the expected last month, and its repayments. Both are read-only. The web
has the same pages for employees (*My provident fund* `me/ProvidentFund?year=`, *My loans* `me/Loans`,
in the sidebar and linked from the dashboard tiles), built by the same `ProvidentFundApiController.Statement`
and `LoansApiController.Build`, so web and app always agree.

**Payslips open with the date of birth (web and app 1.8+).** Like a bank statement, an employee's
payslip opens only after they type their date of birth as DDMMYY (e.g. 250890 for 25 Aug 1990), on
*My payslips* on the web and in the app; the server checks it and five wrong tries lock that
employee's payslips for 15 minutes. *Download PDF* gives the payslip as a PDF encrypted with the same
date (`PayslipPdf`, PDFsharp/MigraDoc **6.2.4, pinned: 6.5 moved from MIT to AGPL/commercial**).
Employees without a date of birth on record are told to ask HR. HR's own payslip screens are not locked.

**Profile photo (web and app 1.9+).** Employees change their own photo: on the web by clicking their
picture on *My dashboard* (a file from the computer; big pictures are shrunk to 800 px in the browser
before they're sent), in the app by tapping their picture on Home or More, or *Change photo*, then
*Take a photo* (camera) or *Choose from gallery*; *Remove photo* goes back to initials. It's the same
photo HR sets on the employee's page (`EmployeePhotos`), shown everywhere avatars appear and in the top
bar. Only real JPG, PNG or WEBP files are accepted: the first bytes are checked, not just the name.
API: `GET` / `POST` (multipart field `photo`) / `DELETE` `/api/v1/me/photo`.

**Performance (app 1.2+).** *My performance* (from the Today banner when something waits, or More):
propose goals (from the KPI library or your own) and send them to your manager, record progress, write
the self-review, read the released result and agree or disagree, give feedback and answer peer-feedback
requests. Managers get *My team*: agree, add or change goals, keep private notes, write the manager
review (or send it back) and sign off second-level reviews. Endpoints are under `/api/v1/performance`
(`PerformanceApiController`), using the same `PerformanceService` rules as the web; what a viewer may
see follows the web form (`PerformanceDtos`). HR's setup, cycles, calibration and improvement plans
stay on the web. The screens are built in code (`Pages/Kit.cs`) because their content depends on the
appraisal.

**Expenses (app 1.3+).** *My expenses* (More) is read-only: each limit and what's left (fuel this
month, medical this calendar year), the month's slips with their slip numbers and price per litre,
paid or not, and the months before. `GET /api/v1/expenses?year=&month=` (`ExpensesApiController`),
worked out by the same `ExpenseService` as the web. Marking a payout paid pushes "Your Fuel claims have
been paid" (or Medical, and so on) to each person in it.

**Speed (app 1.3+).** Built fully ahead of time (`RunAOTCompilation`, no profile) with the concurrent
garbage collector, so screens aren't compiled on the phone the first time they open; the APK is about
44 MB instead of 32. Every GET's answer is kept by `ApiCache` (memory and disk, per server and
person, wiped on signing out): a screen draws the last answer at once and asks the server again only
when it is older than 45 seconds or pulled to refresh, and doesn't redraw an identical answer. Any
saved change (a punch, leave applied…) marks every cached answer old. Screens that load two things
load them together, and lists are replaced in one go rather than row by row. Forms (self-review,
goals) always load fresh. On the emulator, a launch and ten tab switches went from 19 requests to 8.

**Staying signed in (app 1.1+).** Sign-in asks for `StaySignedIn`: the answer carries a one-hour
access token (`Jwt:AppTokenMinutes`) and a refresh token (`AppSessions` table, hash only). The app
swaps it at `/auth/refresh` whenever the token runs out, so people stay signed in until they sign out
or don't open the app for 90 days. A changed or reset password, a switched-off login or
`/auth/logout` ends it (the security stamp is checked). Being offline never signs anyone out.
App 1.0 still gets one 12-hour token (`Jwt:ExpiryHours`).

**Passwords in the app.** A temporary password (welcome email, administrator reset) is answered with
`ApiError.Code = password_change_required`, and the app asks for a new one (`/auth/change-password`).
"Forgot your password?" calls `/auth/forgot-password`, which emails the same reset link as the website.

**Push notifications.** Firebase Cloud Messaging (HTTP v1). The app registers its token at
`/api/v1/devices` after signing in and removes it when signing out. `Notifier` queues a short
notification next to the email for leave requests and decisions, attendance corrections, payslips and
each performance step (goals to agree, goals agreed, self-review open, review to do, sign-off, result
released, feedback received, peer feedback requested); a tap opens that screen, e.g. the appraisal itself;
`PushDispatcher` sends them in the background and forgets tokens Firebase reports dead. Set up per company
under **Platform → Push notifications** (platform settings permission): pick the company, upload its
Firebase service-account key (stored encrypted, one `PushSettings` row per company), switch sending on,
send a test to someone in that company. A company without a key gets no notifications, and a
notification only goes to phones of logins in its own company, with that company's key. The key must
be from the Firebase project of the app the company's staff install: for the standard SGI HRMS app that
is its own project; a company with its own branded app uses that app's project. The 2026-11-05 upgrade
copied the then shared key to every existing company. The app's
`Platforms/Android/google-services.json` comes from the same Firebase project (Android app
`com.sgicl.hrms`); without it the app still builds, without notifications. A force-stopped app gets
no notifications until it is opened again (Android); some phone makers' battery savers delay them
unless the app's battery use is set to unrestricted.

Needs the MAUI Android workload (`dotnet workload install maui-android`, elevated) and the Android
SDK. Run the server on all interfaces so the emulator can reach it at `10.0.2.2`:

```bash
dotnet run --project src/Hrms.Web --launch-profile http -- --urls http://0.0.0.0:5217
```

```bash
dotnet build src/Hrms.Mobile -f net10.0-android -t:Install
```

Move the emulator to the demo employee's office (Islamabad) to check in: `adb emu geo fix 73.0498 33.7077`.
Plain HTTP is allowed only to `10.0.2.2` (`network_security_config.xml`); real servers need HTTPS.
iOS must be built on macOS: see [docs/IOS-SETUP.md](docs/IOS-SETUP.md).

**Release build** (app name *SGI HRMS*, package `com.sgicl.hrms`, default server `https://hrms.sgicl.com`):

```bash
dotnet publish src/Hrms.Mobile/Hrms.Mobile.csproj -f net10.0-android -c Release -o deploy/mobile
```

This produces a signed `.apk`, to install directly on phones, and an `.aab` for Google Play.
- **Signing:** the release keystore and its password live in `src/Hrms.Mobile/signing/`, which is
  gitignored. Back that folder up: every update must be signed with the same key, or Android
  refuses to install it over the existing app.
- **Each new release:** raise `ApplicationVersion` (and `ApplicationDisplayVersion`) in
  `Hrms.Mobile.csproj`, or phones won't accept it as an update.

## Payroll
Pay is confidential: only **Company admin** and **Payroll officer** see salaries and payroll. HR
managers do not, unless they hold the payroll role too.

- **Pay components** are each company's own: fixed amounts, a percentage of another component,
  a formula, or income tax. Formulas use component codes (`BASIC` = full figure,
  `BASIC_EARNED` = after unpaid days) and attendance values (`OT_HOURS`, `PAYABLE_DAYS`…). The
  engine orders them by dependency and refuses cycles or unknown names when you save.
- **Tax tables** hold annual brackets with an effective date. New companies start with none, so no
  tax is deducted until one is entered. The Acme demo table is *sample data* in the shape of
  Pakistan's salaried slabs; it is not tax advice.
- **A run** goes Draft → Calculated (recalculate freely) → Approved (loan instalments posted, payslips
  visible to staff) → Paid. Approved runs can be reopened until paid. Payslips copy the employee's
  details at calculation time.
- **Provident fund** (Pay → Provident fund): each member's ledger, printed like the old system's
  (Month, Salary, Employee and Employer contribution, P.Fund Profit, P.Fund Loan, Loan Repaid,
  Loan Markup, Cash Withdrawal, Balance, totals and signature lines), one employee or a whole
  branch / department one to a page, for any period with the balance brought forward.
  - Contributions come from approved payroll: the deduction chosen under Settings (found by the
    code `PF`) is the employee's share; the company's is the same amount, or an employer
    contribution component if one is chosen. From the cut-over month on (Settings); earlier
    months come from history.
  - **Import history**: one Excel row per old ledger line (Employee code, Date, Salary, Employee,
    Employer, Profit, Withdrawal, PF loan, Loan repayment, Markup, Note; template on the page).
    All or nothing; contributions on or after the cut-over are refused, so nothing counts twice.
    **PF loans still owed in the history** (PF loan − Loan repayment > 0, per employee) are listed
    right after the import and at the top of Loans & advances, each with *Set up instalments* (the
    new-loan form filled in: PF loan type, the amount still owed, the history date; the type's
    limits don't apply) or *Use loan of …* when one was already entered by hand. The plan is tied
    to the history line (`Loan.ProvidentFundEntryId`), so the PF ledger shows the loan going out
    once (from the history) and only the plan's instalments coming back. Re-importing moves the tie
    to the same line in the new file (or warns if it's gone); a tied line can't be removed.
  - **Year-end profit**: every member's profit and loan markup on one date (30 June by default).
    Single profit, markup or cash withdrawal entries are added on the member's ledger.
  - **Withdrawals**: record a member's cash withdrawal (date, amount, note) and list everyone's,
    imported or entered, by employee and dates. Each is the ledger's Cash Withdrawal column. A
    withdrawal can't exceed the balance on its date, nor today's balance (`WithdrawableAsync`).
  - **Provident fund loans** are ordinary loans of a type marked "Lent from the employee's
    provident fund": paid out (on "Paid out on") off the balance, each instalment back in.
- **Loans & advances list** has a search (employee name, code or department) that stays on while
  switching between Active, Closed and Cancelled, with "n of m loan(s)".
- **A loan's page** (click it under Loans & advances) lists its instalments: serial no., instalment
  date, amount due, received amount and status (Received, Partly received, Paid by receipt,
  Settled, Pending), recovered ones first and then the rest a month apart, with what's received and
  still to recover. Loan managers can change an active loan there: type, amount, instalment,
  paid-out date, first deduction month and reason. Instalments already recovered stay: the amount
  can't go below them, the first deduction month is fixed once one is taken, and a PF loan can't
  switch to another kind (or back). An amount equal to what's recovered closes the loan. If a
  calculated (not yet approved) payroll includes the employee, the page says which one to recalculate.
  - **Settle outside payroll** (also *Settle* on the list) asks for the receipt date (not in the
    future, not before the loan was paid out), receipt number and amount (at most the balance; the
    balance by default). The whole balance closes the loan and the pending instalments go; less is
    taken off the balance and the rest is re-planned at the same monthly instalment (fewer
    instalments). The receipt number is kept on the repayment (`LoanRepayments.ReceiptNumber`).
  - *Cancel* is only for a loan nothing has been recovered on.
- **In parts, by branch or employment type:** a month's payroll is one run for everyone, or runs for
  one branch (*For*) and/or some employment types (*Employees*, a multi-select: e.g. Permanent and
  Probation in one run, Contract in another; none ticked = all types), each calculated, approved,
  paid and exported on its own. `PayrollRun.EmploymentTypes` holds one bit per type
  (`PayrollRun.Bit` = 1 << type; null = all). Runs in a month never cover the same people: an
  all-types run can't sit beside a Permanent one, nor Permanent + Probation beside Probation, but
  Permanent + Probation and Contract can, as can Lahore and Karachi (or "Contract in Lahore"). A run takes the employees whose branch
  and type match when calculated; anyone already paid in another of the month's runs (moved branch
  or confirmed since) is left out, so no one is paid twice. The payroll page lists, for a month run
  in parts, the groups no run pays yet. Salary changes, one-off amounts and loans are locked by the
  employee's own approved payslips, so approving one run doesn't freeze another's people.
- Outputs: payslip (print / save as PDF from the browser), payroll register (Excel), bank transfer CSV.
  - **Salary sheet** (on the run): every payslip with a column per earning and deduction (each
    loan type, such as salary, P.Fund or bike loan, in its own column), gross pay and net pay, grouped
    by branch and then department (as on the payslip) with department, branch and grand totals, and
    Prepared / Checked / Approved by lines. Printed A4 landscape or saved as PDF; can be
    narrowed to one branch or department. Held payslips are listed in grey and left out of totals.
  - **Print payslips**: all of a run's payslips (not held ones), one to a page, in the same order
    and with the same branch / department choice.
- **EOBI and provident fund** are per employee: "Allow EOBI" and "Allow provident fund" on the
  employee form. A pay component set to *Applies to: EOBI members* or *Provident fund members*
  (employee and employer shares alike) is left off the payslip of anyone without the tick.
  Formulas can also read `EOBI_MEMBER` and `PF_MEMBER` (1 or 0).

### Salary systems
Each company chooses one under **Payroll → Pay components → Payroll policy**:

- **Individual salaries** (private sector, the default): each employee has an agreed monthly
  gross, and components split it up (e.g. `BASIC` = 60% of `GROSS`).
- **Pay scales by grade** (government, BPS style):
  - Each grade has a scale, written minimum – annual increment – maximum. An employee's basic pay is
    the minimum plus one increment per stage, never above the maximum.
  - Basic pay is `GROSS` in formulas, so a `BASIC` component is set to 100% of `GROSS`.
  - Formulas can also read `SCALE_MIN`, `SCALE_INCREMENT`, `SCALE_MAX` and `SCALE_STAGE`, for example
    house rent as `ROUND(SCALE_MIN * 0.45)`.
  - A grade can carry standard fixed allowances, such as conveyance per scale. An employee's own
    figure on their salary still wins.
  - Contract staff can be on a lump sum instead of a scale.

How it works for both systems:
- **Where salaries are set:** the employee form has a **Salary** tab, used when adding someone
  or editing them. Payroll → Salaries holds the full history. Salary is visible to company admins
  and payroll officers only.
- **The Salary tab** shows total salary, taxable salary, the year's tax liability and the month's
  income tax, live, above a breakdown of every earning and deduction.
  - A change with no "Salary effective from" date reaches the next payroll: until a payroll has been
    approved for the employee it corrects the salary on record (same date), and after that it starts
    with the first month not yet approved. A raise already dated later stays as planned. A calculated
    payroll then asks to be recalculated, since its payslips still show the old figures.
  - Every amount shows its figure and can be changed; totals, tax and net pay follow as you type.
    A changed amount is that employee's own figure (highlighted) in place of the component's rule;
    the others keep following their rules, worked out from it (provident fund on the allowance it
    is based on, income tax on the new taxable pay).
  - Where the earnings worked out from the gross add up to it (basic and house rent as shares of
    the gross, and a balancing `GROSS - BASIC - HOUSE_RENT`), changing one keeps the others as shown
    and makes the gross their sum, so the total moves instead of the balancing line absorbing it.
    Typing a new gross works the split out from it again. Allowances on top (fuel) stay as they are.
  - **Formula** puts every amount that has a rule back to it; own fixed figures (fuel…) stay.
  - An increment carried onto a split set by hand (from an appraisal, an import) moves each part
    in proportion, so the raise reaches the payslip.
  - Income tax can be typed over too: a fixed monthly tax replaces the tax table for that employee.
  - Attendance-driven lines, such as overtime, can't be typed over.
- **Stop Salary** on the tab holds the employee's payslip in every run until it is unticked.
- **The Benefits tab** holds expense limits and company assets.
  - Expense limits are monthly limits per employee (fuel in litres, mobile, and so on). Only payroll
    staff see them. The heads are kept under Payroll → Expense heads; slips are recorded under
    **Expenses** (below).
  - Company assets (mobile, vehicle, laptop and so on) record the name, purchase date, the date it is
    due for replacement, and the asset code. An asset code can be against one employee at a time.
- **Bank accounts:** an employee can have several. The one marked as the salary account is used on
  payslips and in the bank transfer file.
- **Every change is a dated revision,** which keeps past payslips explainable.
- **The grade is stored on each pay-scale revision,** so a promotion is a dated change. Choosing a
  higher grade in the form starts at the lowest stage that doesn't cut basic pay.
- **Payroll → Salaries → Annual increment** moves everyone on a scale up one stage from a date
  (1 December by default). People at the top of their scale, on a lump sum, or already revised on
  or after that date are skipped.
- **When pay scales are revised** (usually in the budget), update the grades before running that
  month. Approved months keep their payslips.

### Salary changes
**Payroll → Salary changes** lists current employees branch by branch (search by name, code or
legacy code; filter by branch or department). Choosing one opens their change form, their salary
now and after the change, and their last ten changes.

- **Change types:**

  | Type | What it changes |
  |------|-----------------|
  | Salary Increment / Salary Decrement | The gross, by the amount entered |
  | Promotion / Demotion | The designation, and the gross by an optional amount |
  | Salary Revision | The gross, to the figure entered |
  | Designation Change | The designation only |
  | Transfer | The branch, the department, or both |

- **Every change needs** a title, a date and a description.
- **Saving updates the employee:**
  - The new gross is saved as a dated salary revision, the same as one made on Payroll → Salaries.
    Payroll pays it from that date, and an own split of basic, house rent and so on moves in
    proportion.
  - The new designation, branch or department goes onto the employee straight away when the date
    has come. A future-dated one waits for its date, when an hourly job applies it. Nothing else
    can be recorded for that employee until it has taken effect or been undone.
  - Each change also goes into the employee's service history.
- **Limits:**
  - Salary changes work on individual salaries only. For someone on a pay scale, change the grade
    and stage on Payroll → Salaries.
  - A salary change must be dated after the employee's latest revision, and after any month whose
    payroll is approved.
- **Undo** is offered on the employee's latest change. It removes the salary revision it added and
  brings back the old designation, branch or department. A change can't be undone once payroll has
  been approved on its salary.

### Leave encashment

Payroll → Leave encashment pays out unused leave in cash. It works like a payroll run.

- **Starting one:** choose the leave year, the leave type, all branches or one, and the salary
  date. One day's pay is the gross salary divided by a number of days (30 by default). Optionally
  cap the days per employee.
- **The sheet:** everyone with unused days of that type is listed with their balance and their
  days to encash (the full balance by default, up to the cap).
  - **Per day** is the gross salary ÷ 30, rounded to a whole amount. **Amount** is per day × days.
  - **Tax** is the employee's monthly income tax for the same days: monthly tax ÷ 30 × days. The
    monthly tax is the "Income Tax (month)" on the Salary tab of their employee record. That is
    their own fixed figure if one is set there, otherwise what the tax table gives on their salary.
  - **Net** is the amount less tax. Net is what the bank file pays.
  - Change anyone's days and the amount, tax and net update as you type. **Save days** keeps the
    change; days can have up to two decimals.
  - **Recalculate** works it out again from today's balances and salaries, and keeps days changed
    by hand.
  - **Settings** changes the divisor, cap or date.
- **People who left during the year** are included and marked "Left" with their last day.
  - Their leave is prorata: the year's days × the days they worked in the year ÷ the days in the
    year, e.g. 14 × 181 ÷ 365 = 6.94. Leave they took comes off that.
  - Their pay is their salary on their last day, if that came before the salary date.
- **What counts as unused:** the whole year's leave less leave taken, even before the year is out.
  Leave earned month by month counts up to December, so 30 days a year shows 30 in November, not
  27.5. Days already carried into the next year come off, so the same days are never both carried
  forward and paid.
- **Approve** takes each person's encashed days off their leave balance for that year, as a leave
  adjustment. It is refused while anyone has no salary to work from (make their days 0), or if a
  balance has dropped since the sheet was worked out.
  - **Reopen** puts the days back.
  - **Mark paid** is final.
- **Outputs:** the printable encashment sheet (by branch, with subtotals and signature columns),
  an Excel export, and, once approved, a bank file in the payroll bank file's layout.
- **Permissions:** it uses the Payroll permissions. View shows it; Manage starts, edits and
  deletes; Approve approves and reopens; Pay marks paid and downloads the bank file.

### Bonuses

Payroll → Bonuses pays a bonus to everyone at once. It works like leave encashment, with a number
of bonuses in place of days.

- **Starting one:** give the bonus a title (e.g. Eid ul Fitr bonus) and year, choose all branches
  or one and the salary date, and set the number of bonuses (1 is one month's gross; 1.5 or 2 also
  work).
- **Each employee:**
  - **Days** are the days employed in the year: from joining (or 1 January) to the last day (or
    31 December). That is 365 for anyone employed all year.
  - **Amount** is gross salary × the number of bonuses × days ÷ the days in the year (prorata).
  - **Tax** is their monthly income tax from the employee record, worked out the same way.
  - **Net** is amount − tax. Net is what the bank file pays.
  - Change anyone's days (whole days) or number (0 to 24, up to two decimals) and the figures
    update as you type. **Save bonuses** keeps them, and **Recalculate** keeps changes made by hand.
- **Joiners and people who left during the year** get the bonus for their days only. Leavers are
  marked "Left"; set them to 0 to leave them out.
- **The same bonus twice over the same people is refused.** That means the same title and year
  for overlapping branches; give a different bonus another title.
- **Approve** locks the bonus. It is refused while anyone being paid has no salary.
  - **Reopen** unlocks it.
  - **Mark paid** is final.
- **Outputs and permissions** are as for leave encashment: printable sheet, Excel export, bank
  file, and the Payroll permissions.

### Final settlement

Payroll → Final settlement settles someone who leaves in one payment (`FinalSettlementService`).
There is one per employee. Start it for anyone with a last working day; the employee's record also
links to it.

- **Last month's salary:** the month of the last day, worked out as that month's payroll would
  (salary, attendance to the last day, one-off amounts).
  - The monthly payroll leaves the leaver out of that month, so the salary is paid only here.
  - A payroll worked out before the settlement must be recalculated. Until then, neither can be approved.
  - If that month's payroll was already approved with them in it, the settlement says so and
    doesn't pay the month again.
  - Unpaid days can be changed by hand.
- **Gratuity:** last basic salary (the `BASIC` component) × years of service, after
  `GratuityAfterYears` (4) years.
  - A part year of 6 months or more counts as a year.
  - The years can be changed by hand.
- **Provident fund:** the ledger balance, plus provident fund loans recovered back into it, plus the
  last month's own and company contributions.
- **Notice:** for a resignation, the notice days minus the days served (resignation to last day), ×
  gross ÷ 30 rounded to a whole amount. Both the notice and the days short can be changed.
- **Loans:** whatever is still owed is deducted.
- **Expenses:** slips no payout has paid are added.
- **Assets:** each asset is ticked as returned, or an amount is deducted for it.
- **Other amounts:** lines added by hand, paid or deducted (e.g. a compensation management
  approved, or the year's provident fund profit).
- **Every amount can be changed**, since management may decide other figures than those worked out:
  - this covers each salary line, gratuity, the provident fund payout, the notice deduction, each
    loan recovery and each expense line;
  - a changed amount stays when recalculating, with the worked-out figure shown beside it;
  - typing the worked-out figure back makes the line follow the data again;
  - a loan can't be recovered beyond what is owed: recovering less leaves the loan open for the rest;
  - the fund can't pay out more than it holds.
- **Approve:** refused before the last working day.
  - It posts a "Final settlement" repayment that closes each loan.
  - It marks the expenses paid by the settlement, so expense payouts skip them.
  - It writes one provident fund ledger line (last month's contributions in, the payout out), which
    leaves the balance at nil.
  - Pay up to the last day is locked, as with an approved payroll.
- **Reopen** undoes all of that. **Mark paid** is final.
- **Statement:** a printable statement with payable and deductions side by side, signatures and
  the employee's acknowledgement.

## Expenses
Fuel, mobile and other expenses paid back to staff, recorded by HR from the slips staff hand in.
Nothing is submitted by staff; this is the company's record of what each person claimed and was paid.

- **Limits** are set per employee on the Benefits tab of the employee form: litres for a head counted
  in litres (fuel), money for the rest. Blank means no limit. A head's limit covers a month, or the
  calendar year, January to December (whatever the company's financial year).
- **Medical** is one month's gross salary a calendar year, for everyone, and can never be exceeded.
  The limit is the Total Salary on the person's Salary tab (for a pay scale, basic plus allowances)
  in the month the bill counts against, so an increment raises it. Nothing is set per employee.
  Any head can work this way: under Expense heads, "The limit is one month's gross salary" and
  "Never allow more than the limit".
- **Recording a slip** (Expenses → Record expense): employee, expense, slip date, litres (fuel),
  the amount paid as on the slip, slip number and notes.
  - Fuel prices change, so the amount paid is what's on the slip, never litres × a fixed rate. The
    price per litre is worked out from the slip and shown.
  - The form shows what the person has used and has left this month as you type.
  - A slip that takes them over a limit needs a reason, which is kept with it.
  - **Save and add another** keeps the employee and the expense, for a pile of slips.
- **The month page** lists staff with limits and anyone who claimed: used against each limit, the
  month's total and whether it's paid. Each person has a page with their slips and the last 12 months.
  **Export** gives the month in Excel (a summary per employee and every slip).
  The search box finds people by name, employee code, old code or department; it filters the list
  but the totals at the top stay for the whole month. The ledger list has the same search.
- **Ledgers** (Expenses → Ledgers) show one expense, such as fuel or medical, for each person from
  January up to a month, which the arrows move like the month page.
  - The list shows everyone's limit, slips, amount, the balance (yearly heads) and what's unpaid.
  - Open a person, or use **Ledger** on their expenses page (it opens at that page's month), for
    their reimbursement register: code, name, date of joining, designation, department, salary
    (medical) and limit, then each slip's date, particulars (the slip's notes, such as "Family"),
    litres (fuel), amount and the balance of the limit after it, with the total. On screen it also
    shows when each slip was paid.
  - A monthly head (fuel) starts afresh each month. A yearly head (medical) runs from January
    against one gross salary, as it is in the month chosen. Over-limit slips show their reason.
  - **Print** gives it on A4, and **Print all** prints one person a page.
- **Payouts:** at month end (or the start of the next), Expenses → Payouts shows what is unpaid up to
  the chosen month, earlier leftovers included, per employee.
  - Each expense is paid on its own, never combined: fuel, medical and the rest each have a tab,
    their own payout, printout and bank file.
  - A payout made before this (which paid every head together) shows as "All expenses", and can
    still print each head on its own sheet.
  - **Print** gives the payout sheet to sign: employee, designation, department, slips, litres (fuel),
    amount and where it's paid, with Prepared / Checked / Approved / Accounts lines. Before payment it
    is the sheet to approve; after, it is what was paid.
  - **Bank file** is a CSV in the payroll bank file's layout. People paid in cash or cheque, or with
    no account on file, are listed to pay by hand.
  - **Bank letter** (on a payout) is the covering letter sent to the bank with the cheque: who it's
    to (The Manager, bank, branch, city: written once and kept for the next letter), the cheque no.
    and date, then each account to credit (code, name, account no., amount, largest first), the total
    and the total in words, with two signatory lines. Only people paid by bank transfer with an
    account on file are in it; the page lists anyone left out.
  - **Mark paid** records the date and keeps each person's total and account as paid. The count and
    total must still match what was on screen, so a slip recorded meanwhile isn't paid unseen.
  - Paid slips can't be changed or deleted. **Undo** on a payout makes them unpaid again.
- **Permissions:** Expenses View, Manage (record, change, delete) and Pay (bank file and letter, mark paid,
  undo). Payroll officers have all three. Paying needs a login that sees all employees.

### Branch imprest

Expenses → Branch imprest records cash handed to someone at a branch for its running costs.

- **Adding one:** choose the branch and the date. The employee list then shows only that branch's
  current staff. Picking someone fills in their code, name, father name, department, designation,
  date of joining and shift from their record. Then enter the amount and remarks and save.
- **The branch stays as given.** An imprest stays with the branch it was given at, even if the
  person later transfers or leaves.
- **The list** is month by month, grouped by branch with totals. It can be filtered to one branch
  and exported to Excel.
- **Permissions:** it uses the Expenses permissions. View shows the list; Manage adds, edits and
  deletes. A branch with imprests can't be deleted, only deactivated.

## Hiring
- **Jobs** go Draft → Pending approval → Open (HR or an admin approves) → Closed, and are listed on the
  public careers page only while open and published. A job closes itself when every opening is filled.
- **Formatted job text.** "About the role" and "What we're looking for" have a Word-style toolbar
  (`wwwroot/js/rich-editor.js`, on any `<textarea data-rich>`).
  - **Font:** font, size, grow/shrink, change case, clear formatting, bold, italic, underline,
    strikethrough, subscript, superscript, text effects, highlight and font colour.
  - **Paragraph:** bullets, numbering, multilevel lists (Tab / Shift+Tab), indent, sort, show marks,
    alignment, line spacing, shading and borders.
  - The text is saved as HTML cleaned down to formatting only (`RichText`, using HtmlSanitizer), as
    it is shown publicly: no scripts, links, images or event handlers.
  - Job text saved before the editor existed still shows as plain text, and opens in the editor as
    paragraphs, with requirements one bullet per line.
- **Careers page** at `/careers/{company code}` (demo: `/careers/acme`): anonymous, rate-limited to 5
  applications per address per 10 minutes, with a honeypot field against bots. CVs are stored outside
  the web root and served only to the hiring team and the interview panel.
- **Pipeline** per job (drag cards between Applied, Screening, Interview and Offer), interviews with
  panels, independent scorecards under *My interviews*, offers with a printable letter, and
  **Hire**, which creates the employee record from the accepted offer (and the salary, for payroll staff).
- One talent-pool record per email address per company. HR can erase a candidate on request.
- Recruiters see hiring only: no employee records, attendance or pay.

## Performance: goals, KPIs and appraisals
The full design, with the research behind it, is in [docs/PERFORMANCE.md](docs/PERFORMANCE.md).
- **Setup** (*Performance → Rating scale, KPIs, Competencies, Appraisal forms*): a 5-level rating scale
  (score thresholds, the KPI achievement that suggests each rating, suggested increment, guideline share),
  a KPI library, competencies with behavioural indicators, and forms that split the score between goals
  and competencies (e.g. 70/30) with optional self-review and second-level review. **Load starter
  library** adds 10 competencies, 32 insurance-oriented KPIs and three forms to edit.
- **Goals** cascade: company goals → department goals → each employee's weighted goals (a KPI target or
  milestones). Employees propose, their manager agrees; anyone records progress check-ins.
- **Review cycles**: HR creates a cycle (period, form, deadlines), adds people (reviewer = *Reports to*,
  second reviewer = their manager), and launches. Each appraisal goes goal setting → self-review →
  manager review → second-level review → HR → released → acknowledged. Anyone can send it back a step
  with a note. KPI goals suggest a rating from achievement (actual ÷ target, or target ÷ actual when
  lower is better, capped at 150%).
- **Calibration**: rating spread against the guideline, the 9-box grid (performance × potential), and
  final ratings and increments per person. Changing a manager's rating needs a reason, which is kept.
- **Increments**: *Apply increments* turns released increments into dated salary revisions (individual
  salaries only; pay-scale staff move by stages). Needs Performance: Approve and Salaries: Manage.
- **Feedback** (praise, suggestions, managers' private notes), **peer feedback** requested during a
  review, and **improvement plans** with progress reviews and an outcome.
- **My performance** for everyone signed in, with a badge counting what's waiting; **My team** for line
  managers. Employees see their result only once released, and never potential, increments,
  calibration reasons, peer feedback or private notes.
- Permissions: Performance View / Manage / Approve. The migration gives them to roles that started as
  the HR manager template. Emails go under the company's *Performance* email category.

## Email
Notifications go into an outbox table and a background worker sends them, retrying with growing
gaps (1 min → 3 h, 5 attempts). A mail-server outage never fails the action that caused the email.
Company admins see every message, can preview, retry and switch categories off under
**Setup → Email**, and can send themselves a test email.

What is sent: leave requests (to the line manager, or HR if there is none) and decisions, attendance
corrections both ways, "payslip ready" links (no amounts), job-approval requests, candidate
acknowledgements, interview invitations and cancellations **with calendar (.ics) attachments** to the
panel and optionally the candidate, optional decline emails, sign-in details for new logins and administrator password resets (portal
link, sign-in email and a temporary password, which must be replaced at the first sign-in on the web;
the mobile app refuses it until then),
and forgot-password links (24 h, single use, rate-limited, same reply whether the address exists or not).

**Each company has its own mail server**, set in the app under **Platform → Email settings** (platform
staff with the "Platform settings" permission; the platform administrator has it): pick the company,
enter its mail server, mailbox and sender name. One company's emails never go through another's server.
A company with no mail server of its own has its emails recorded but not sent ("not set up", shown on
its Setup → Email page); the one exception is a server whose configuration says `Pickup` (Development),
which writes every company's emails to the folder without setup. The last entry, **Platform staff**, is
the platform's own mail server, used only for emails to platform staff; until it is first saved the
configuration file below stands in for it. Saved values live in the `EmailSettings` table (one row per
company, `CompanyId` null for the platform), passwords encrypted with ASP.NET Core data protection, and
take effect on save (`EmailSettingsStore`; other servers within a minute). "Save and send a test email"
sends straight away through that company's settings and shows the mail server's own error.
`RedirectAllTo`, `PickupDirectory` and `MaxAttempts` stay configuration-only and apply to every company.
The 2026-11-05 upgrade gave every existing company a copy of the then shared mail server (sender name
"{Company} via {FromName}"), so nothing stopped sending; change each one to its own mailbox.

| Setting (platform staff emails only) | |
|---|---|
| `Email__Mode` | `Disabled` (default), `Pickup` (write .eml files; Development uses this) or `Smtp` |
| `Email__Host` / `Email__Port` | e.g. `smtp.office365.com` / `587` |
| `Email__Security` | `Auto`, `StartTls` (587), `SslOnConnect` (465; STARTTLS on 465 hangs) or `None` |
| `Email__Username` / `Email__Password` | Password as an environment variable or user secret, **never** in a committed file |
| `Email__FromAddress` / `Email__FromName` | Sender of platform emails; company emails use the company's own sender, with the company's email as reply-to |
| `Email__RedirectAllTo` | Sends everything to one address (testing). Set it **explicitly empty** in production: omitting it inherits the base value |

In Development, mail is written to `%LOCALAPPDATA%\Hrms\mail` as .eml files; open them in Outlook.

## Audit log
Every insert, update and delete that goes through `HrmsDbContext.SaveChanges` is recorded with who,
when, from which address, and each field's before and after. A change and its audit line are saved
in one transaction. Sign-ins (web and app, including failures and lockouts), sign-outs, password
changes and resets, platform support sessions, and exports of employee, attendance, payroll and bank
files are recorded as events.

- Company administrators see their company's log under **Setup → Audit log**, and an employee's
  whole history from the **Audit trail** button on the employee page. HR managers can't see it,
  because it includes salary changes.
- The platform administrator sees every company's log under **Platform → Audit log**, including
  sign-in attempts on addresses that have no account. When the platform administrator opens a
  company, the company's own log shows it, marked *Platform support*.
- The log is append-only: the DbContext refuses to update or delete audit rows.
- Passwords are never written to the log (shown as *(hidden)*). Not logged: derived rows
  (processed attendance days, payslips, loan repayments posted by an approval), the email outbox
  (it is its own log), and clock-ins from devices and the app (they are the attendance record).
  Punches HR types in are logged.
- Bulk `ExecuteUpdate`/`ExecuteDelete` statements bypass the log. Use them only for bookkeeping.
- Seeding at startup is not logged.
- IP addresses are the connection's address. Behind a reverse proxy or load balancer, configure
  forwarded headers, or every entry will show the proxy's address.

## Access: roles, permissions and data access
Who may do what is set per company, on screens, not in code.
- **Permissions** come from a fixed catalogue: about 15 modules (Employees, Salaries, Attendance,
  Leave, Payroll runs, Loans, Pay setup, Hiring, Organization, Shifts & leave rules, Company
  settings, Email, Users & access, Audit log), each with View, Manage and, where it applies,
  Approve, Import, Export or Pay. The keys live in `Hrms.Core/Common/Permissions.cs` and are never
  renamed.
- **Roles** are named sets of permissions, under **Setup → Users & access → Roles & permissions**.
  - Every company has a locked **Company administrator** role with everything, including
    permissions added later.
  - Companies start with copies of the platform's role templates: HR manager, Payroll officer,
    Recruiter, Line manager and Employee (self-service), which they can change or add to.
  - A role can require two-step sign-in.
- **Logins** hold one or more roles and get what they allow together. Everyone in the company also
  has self-service, and approves their own team's requests (from *Reports to*).
- **Data access:** a login can be limited to some branches and/or departments.
  - Employee lists, profiles, attendance, leave, salaries, loans, payslips and payroll totals then
    show only those employees, plus the person's own records.
  - Company administrators always see everyone.
  - Actions that cover the whole company (payroll runs, annual increment, carry forward) need a
    login that sees everyone.
  - In code, this is an EF named query filter (`Scope`) next to the company filter (`Tenant`); use
    `db.AllEmployees` for checks that must see everyone (codes, headcount, "in use").
- **Safeguards:**
  - Only an administrator can give the administrator role, or change an administrator's login.
  - Others can only hand out permissions they hold themselves.
  - Nobody can switch off their own login, or remove their own right to manage access.
  - The last active administrator stays.
- **Platform:**
  - **Platform → Companies → (company) → Access** opens the same screens for any company.
  - **Role templates** set what new companies start with; "Add to N" copies one to the companies
    that lack it.
  - **Platform staff** have platform roles of their own, such as Support, which can open companies
    but not create or delete them. Platform staff all use two-step sign-in.
- **Upgrading** from the fixed roles happens once at startup: every login gets the company role
  started from the role it had, so nobody gains or loses access. The mobile app still sees the
  built-in role names, and `me` now also returns `permissions` and `canApprove`.

## Two-step sign-in
Platform staff, and holders of any role that requires it (the Company administrator role always
does), must sign in with a code from an authenticator app as well as their password. Microsoft Authenticator, Google Authenticator and most password
managers work. Anyone else can turn it on from **Two-step sign-in** in their user menu.

- An administrator who hasn't set it up is sent to the setup page at sign-in, and can't open
  anything else until it is on. Setup shows a QR code, then 10 one-time recovery codes. The
  recovery codes are shown once only.
- At sign-in, "Don't ask again on this device" skips the code for 30 days. Turning two-step
  sign-in off or resetting it forgets every remembered device and ends other sessions within
  5 minutes.
- **Lost phone:** sign in with a recovery code. With no codes left:
  - anyone who manages access can reset a login's two-step sign-in under **Users & access**;
  - the platform administrator can reset a company administrator's on the company's page under
    **Platform → Companies**.
  
  The person then sets up a new phone at their next sign-in. Each reset is recorded in the
  audit log.
- The mobile app asks for the code too: the API answers `401` with `twoFactorRequired: true`, and
  the app sends the login again with `code`. An administrator who hasn't set it up can't sign in
  to the app until they do so on the website. Without this, the app would be a way around two-step
  sign-in.
- Wrong codes count towards the same 5-attempt lockout as wrong passwords.
- **Platform administrator locked out, with no recovery codes:** nobody above them can reset it.
  Clear it in the database, then sign in and set up a new phone:
  `UPDATE AspNetUsers SET TwoFactorEnabled = 0, SecurityStamp = NEWID() WHERE Email = '…'`
  plus `DELETE FROM AspNetUserTokens WHERE UserId = '…' AND LoginProvider = '[AspNetUserStore]'`.

| Setting | Purpose |
|---|---|
| `Security__RequireTwoFactorForAdmins` | `true` by default. Only switch it off for local development. |
| `Security__AuthenticatorIssuer` | The name shown in the authenticator app (default `HRMS`). |

## Background processing
`AttendanceJob` re-processes yesterday and today for every company every 30 minutes, which is
what turns "no punch" into "absent" once a shift has ended. Disable it with
`Attendance__BackgroundProcessing=false` on all but one server if the app is ever scaled out.
