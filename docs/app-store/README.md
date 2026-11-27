# App Store listing: SGI HRMS (iPhone and iPad)

Everything App Store Connect asks for, ready to paste once the SGI developer account exists. Drafted on
5 November 2026 from the app as it is on `main`. Check the wording with SGI before submitting.

## Still needed from SGI
- **Privacy policy URL.** Apple requires a public page. Nothing exists yet on hrms.sgicl.com or
  sgicl.com. The [privacy policy outline](#privacy-policy-outline) below covers what the page should say.
- **Support URL**, a public page or a contact page for staff with problems, for example on sgicl.com.
- **A review account, if the app goes to the App Store or to external TestFlight testers.** Apple's
  reviewer must be able to sign in. The app's Release build talks to the live server, so it needs a
  demo login there that shows no real staff data, for example a separate demo company. Internal
  TestFlight (SGI's own team members in App Store Connect) needs no review account.

## Listing text

| Field | Limit | Text |
|---|---|---|
| Name | 30 | SGI HRMS |
| Subtitle | 30 | Attendance, leave and payslips |
| Primary category | | Business |
| Secondary category | | Productivity |
| Age rating | | 4+ (answer "None" to every content question) |
| Price | | Free |

**Promotional text** (170 characters, can change without a new build):

> Check in at the office with one tap, apply for leave and see your balances, and read your payslips,
> all from your phone.

**Description** (4,000 characters):

> SGI HRMS is the employee app for SGI's HR system. Sign in with the work email and password your
> HR team gives you.
>
> CHECK IN AND OUT
> Tap once to check in or out. Your location is checked against your office, so you can only mark
> attendance where you work. See today's punches and status at a glance.
>
> ATTENDANCE
> See every day of the month: present, late, on leave, weekly off or absent. Forgot to check out?
> Use "Fix a day" to send the correct times to your manager.
>
> LEAVE
> See how much annual, casual and sick leave you have left. Apply for leave, including half days,
> and follow each request until it's approved. Withdraw a request if your plans change.
>
> PAYSLIPS
> Read your payslip for each month: earnings, deductions, provident fund and net pay.
>
> MORE
> Propose your goals, see your appraisals and feedback, and check your expense claims and what's
> left of your allowance.
>
> SGI HRMS works only with an account from your employer. It has no ads and doesn't track you.

**Keywords** (100 characters, commas, no spaces):

```
HR,HRMS,attendance,check in,leave,payslip,salary,employee,timesheet,self service,SGI
```

## Screenshots

In [`screenshots/`](screenshots/), taken from the Simulator against the development server's demo
company:

| Folder | Device | Size (pixels) | App Store Connect slot |
|---|---|---|---|
| `iphone-6.9/` | iPhone 18 Pro Max | 1320 × 2868 | iPhone 6.9" display |
| `ipad-13/` | iPad Pro 13-inch | 2064 × 2752 | iPad 13" display |

Each folder has the same five screens, in upload order: Today, Attendance, Leave, a payslip, and
Apply for leave. Apple scales these down for smaller devices.

**Retake before submitting.** The Leave screen shows a cancelled request reading "IOS simulator test",
left over from testing. Retake on a freshly seeded demo database:
- set the Simulator's status bar first:
  `xcrun simctl status_bar booted override --time 9:41 --batteryState charged --batteryLevel 100`;
- then save each screen: `xcrun simctl io booted screenshot <file>.png`.

## App Privacy answers

App Store Connect → App Privacy. The app has no analytics, advertising or crash-reporting SDKs, and
no tracking.

**Do you or your third-party partners collect data from this app?** Yes.

| Data type | Collected because | Linked to the user | Used for tracking |
|---|---|---|---|
| Contact Info → Email Address | Signing in | Yes | No |
| Location → Precise Location | Checking in or out, only when the button is tapped | Yes | No |
| User Content → Other User Content | Leave and attendance-correction reasons, goals, feedback | Yes | No |
| Identifiers → User ID | The employee account the app acts for | Yes | No |
| Other Data → Other Data Types | Device model, which labels the signed-in phone in the account's sessions | Yes | No |

Every row's purpose is **App Functionality** only.

- Payslips, balances and names are shown to the user but not sent from the phone, so they aren't
  "collected" in Apple's sense.
- **When iPhone push notifications are added** (IOS-SETUP.md Phase 4), add Identifiers → Device ID
  (the Firebase token), for App Functionality.

**Privacy manifest:** `Platforms/iOS/Resources/PrivacyInfo.xcprivacy` declares the required-reason APIs:
- file timestamps, boot time and disk space, which .NET and MAUI use;
- `UserDefaults`, which `Session` uses through Preferences. Without this one, App Store Connect
  rejects the upload (ITMS-91053).

## Other questions App Store Connect asks
- **Encryption.** The app uses only HTTPS and the iOS Keychain, so it qualifies for the standard
  exemption. Answer "None of the algorithms mentioned above" when asked. To stop being asked on every
  upload, `ITSAppUsesNonExemptEncryption` = `NO` can go in `Info.plist`. That is SGI's declaration to
  make, so it hasn't been added.
- **Sign in with Apple** isn't required: there is no third-party login, only employer-issued accounts.
- **Account deletion** isn't required: people can't create accounts in the app; the employer does.
- **Content rights:** the app shows only the employer's own data.

## Privacy policy outline
The public page should say, in plain words:
- **Who:** SGI (the legal entity), and how to contact them about privacy.
- **What the app sends:**
  - email and password to sign in;
  - precise location, only at the moment of checking in or out, so the server can confirm the office
    location;
  - text people type (leave reasons, corrections, goals, feedback);
  - the phone's model name, to label the signed-in device.
- **Why:** to run attendance, leave, payroll and performance for the employer. No advertising, no
  tracking, no selling of data.
- **Where it goes:** SGI's own HRMS server. Nothing goes to third parties, until push notifications
  are added; then name Google Firebase and Apple Push Notification service.
- **How long:** as long as the employer keeps employment records, under its HR and legal duties.
- **Rights:** how staff can ask HR to see or correct their data.
