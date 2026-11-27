# iPhone build of the HRMS app — Mac setup guide

This file hands the iOS work over to a Claude session running on the MacBook. The Windows PC, where
the rest of HRMS is developed, holds notes that the Mac cannot see. Everything the Mac needs is here.
Scope: **the HRMS employee app (`src/Hrms.Mobile`) only.** The SGI Helpdesk app is handled
separately, so don't touch it.

## Who you are working with
- The owner is **completely new to macOS**. Whenever they have to do something, say exactly where it
  is: which app, which menu, which button, and what the screen looks like. One step at a time;
  wait for them to confirm.
- **They do these themselves.** Tell them when, and walk them through it:
  - typing any password (Mac login or admin prompts, Apple ID, App Store);
  - Apple Developer Program enrolment and payment;
  - accepting Apple's terms;
  - security settings: FileVault, Privacy & Security permission toggles, Developer Mode on the iPhone.
- **You do everything else** in the terminal: installs that don't need a password, cloning, code
  changes, builds, running the simulator.
- Never ask them to paste passwords, keys or certificates into the chat.

## Project rules (same as on Windows)
- Repo: `github.com/maoozusman01/sgi-hrms`, branch `main`. **Commit and push only when asked.**
- **Never commit secrets:**
  - `src/Hrms.Mobile/signing/` (the Android keystore, gitignored);
  - any Apple certificate (`.p12`, `.cer`), provisioning profile, or APNs key (`.p8`);
  - Firebase service-account keys.
  - `GoogleService-Info.plist` is not a secret (it ships inside the app), but it is committed only
    alongside the matching `google-services.json`.
- The web server runs live at **https://hrms.sgicl.com**, and the owner deploys it themselves.
  Don't test against live data: it is a real company's HR and payroll.
- Match the surrounding code: comments explain *why*, in plain sentences; names follow what is there.

## What already exists for iOS
- **Project file:** `Hrms.Mobile.csproj` adds the `net10.0-ios` target automatically when built on macOS.
  - App ID `com.sgicl.hrms`, display name *SGI HRMS*, minimum iOS 15.
  - The version is raised in the csproj, shared with Android.
- **`Platforms/iOS/Info.plist`** already has `NSLocationWhenInUseUsageDescription`. GPS check-in needs it.
- **`Services/Session.cs` → `DefaultServer`:**
  - Debug builds on iOS use `http://localhost:5217`;
  - Release builds use `https://hrms.sgicl.com`;
  - the sign-in screen has a **Server** field to change it.
- **Push notifications are Android-only today:**
  - `Services/PushService.cs` is wrapped in `#if ANDROID`;
  - the `Plugin.Firebase.CloudMessaging` package is referenced only for Android.
  - The server needs no change. `Services/Push/PushSender.cs` sends a generic FCM `notification` +
    `data.route` payload, which Firebase forwards to Apple once an APNs key is uploaded. The `android`
    block in it is ignored on iPhones.
  - The app reports its platform when registering (`DeviceInfo.Platform`).
- **iOS has never been built.** Expect a first round of compile or runtime fixes, for example
  platform-specific code that assumes Android.

## Phase 1 — Mac setup
1. **Start the Apple Developer Program enrolment first:** developer.apple.com → Account.
   - Enrol as the organisation (SGI), not as an individual.
   - It needs a free **D-U-N-S number**, which can take one to two weeks, so it runs in the
     background while you do the rest.
   - The owner does this. Guide them.
2. **Install Xcode** from the App Store (owner signs in with their Apple ID).
   - Install the Xcode version that the current .NET MAUI iOS workload requires: check the MAUI release
     notes or the build error. This is not automatically the newest one.
   - Open Xcode once, accept the licence, and in Settings → Components install the iOS Simulator.
   - Then run `xcode-select -p` and check it points into `/Applications/Xcode.app`.
3. **Install the .NET 10 SDK** from the same feature band as Windows: 10.0.4xx (Windows has 10.0.401).
   - Then run `sudo dotnet workload install maui-ios`. The owner types their Mac password at the prompt.
   - If a build later says a workload is missing after an SDK update, re-run this first.
4. **Install Git:** it comes with Xcode's command-line tools. Then:
   - install the GitHub CLI (`gh`) and run `gh auth login`; the owner completes the sign-in in the browser;
   - clone the repo into `~/Projects/sgi-hrms`.

**Status, 2 November 2026: done, apart from the enrolment.**
- **Installed:** Command Line Tools, Homebrew, `gh` (signed in as `maoozusman01`), .NET SDK 10.0.403,
  the `maui-ios` and `android` workloads, Xcode 27.2, and the iOS 27.2 Simulator runtime.
- **Enrolment:** SGI had no D-U-N-S number, so the owner requested one through Apple's lookup page
  (developer.apple.com/enroll/duns-lookup). Wait for it, then about two business days more,
  before enrolling.
- **Xcode is one minor version ahead.** The workload set that SDK 10.0.403 installs (iOS pack
  27.1.10018) requires Xcode 27.1, but the App Store only offers 27.2, and 27.1 is a 10 GB download
  from developer.apple.com/download/all.
  - Until Microsoft ships 27.2 support, build with `-p:ValidateXcodeVersion=false`. It is fine for
    the Simulator.
  - Before any App Store or TestFlight upload, move to a matching pair: a newer workload, or Xcode 27.1.
  - Check with `dotnet workload update`, then look at github.com/dotnet/macios/releases.
- **The Mac also needs the `android` workload.** Restore evaluates every target framework in the
  csproj, including `net10.0-android`, so without it even an iOS-only build stops with NETSDK1147.
  - Install it with `sudo dotnet workload install android`. No Android SDK is needed for this.
  - Don't work around it with `-p:TargetFrameworks=net10.0-ios`: the global property reaches
    `Hrms.Core` too, which then fails with NETSDK1005.
- **First iOS build:** succeeded with no code changes, no errors and no warnings. It launches to the
  sign-in screen on an iPhone 18 Pro simulator.
  ```bash
  dotnet build -f net10.0-ios -p:ValidateXcodeVersion=false -p:RuntimeIdentifier=iossimulator-arm64
  ```

## Phase 2 — first run in the iPhone Simulator
The app needs an HRMS server with **test** data. Use the Windows PC's development server over the
office network; don't use the live server.
- On the Windows PC, start the server on all interfaces:
  ```bash
  dotnet run --project src/Hrms.Web --launch-profile http -- --urls http://0.0.0.0:5217
  ```
  It seeds a demo company. The development logins are in `README.md` (e.g. the Acme employee).
  Windows Firewall must allow inbound TCP 5217.
- **Plain HTTP:** no exception was needed. App Transport Security doesn't cover connections to bare IP
  addresses, so `http://<PC's IP>:5217` works with the default `Info.plist`. The logs confirmed the
  request goes through `NSURLSession`, so ATS is in force. Host *names* over HTTP are still blocked.
  - Unlike Android's `network_security_config.xml`, this also holds in Release: someone could type an
    `http://` IP into the Server field. Release's default stays `https://hrms.sgicl.com`.
- Build and launch from `src/Hrms.Mobile`:
  ```bash
  dotnet build -t:Run -f net10.0-ios -p:ValidateXcodeVersion=false
  ```
  Drop `-p:ValidateXcodeVersion=false` once the workload matches the installed Xcode (see Phase 1).
- On the sign-in screen, set **Server** to `http://<PC's IP>:5217`.
- **Check:**
  - sign in;
  - Today, Attendance, Leave, Payslips and More all load;
  - apply for leave;
  - check in: set the simulator's location (Features → Location → Custom) to the demo office,
    Islamabad 33.7077, 73.0498.

**Status, 2 November 2026: done.** On an iPhone 18 Pro simulator (iOS 27.2), against the PC's
development server, every check above passes.
- **Server address:** use the PC's **Ethernet** address. Its Wi-Fi address refused connections from
  the Mac.
- **Check-in needed one fix.** The Simulator flags every location as simulated, MAUI passes that on as
  `IsFromMockProvider`, and the server refuses mock locations.
  - `TodayPage.IsMock` now drops the flag in **Debug builds on the iOS Simulator only**. Real phones
    and Release builds still send it.
  - The Android emulator doesn't set the flag, which is why this never came up there.
- **Dates:** the Simulator uses the Mac's time zone. When the Mac is behind Pakistan, "today" in the
  leave form can be a day earlier than on the server. Phones in Pakistan won't see this.
- **Location prompt:** it shows the `NSLocationWhenInUseUsageDescription` text, as intended.
- **For Phase 3:** on a real iPhone, the first connection to the PC triggers iOS's *Local Network*
  permission prompt. Consider adding an `NSLocalNetworkUsageDescription`, so it explains why.

**Release build check, 4 November 2026: passed.** The App Store build is trimmed and compiled ahead of
time, so some problems only show up in Release. This one was run in the Simulator against the PC's
development server, before any App Store upload.
- **Build with the App Store settings:**
  ```bash
  dotnet build -f net10.0-ios -c Release -p:ValidateXcodeVersion=false -p:RuntimeIdentifier=iossimulator-arm64
  ```
  Release uses `TrimMode=partial` for both the Simulator and the device, so this tests the same
  trimming the App Store build gets. Don't pass `-p:MtouchLink=None` for this check: it switches
  trimming off. It took 2.5 minutes and gave no errors or warnings.
- **Check the server first.** A Release build defaults to `https://hrms.sgicl.com`, the live server.
  Before signing in, check that the Server field (or the More tab) shows the PC.
- **Passed:**
  - sign-in, sign-out and sign-in again;
  - all five tabs, another month's attendance, the payslip detail, My performance, My expenses, and
    the Fix a day form;
  - withdrawing a leave request;
  - an overlapping leave request, which shows the server's message.
- **Check-in is refused as a mock location in Release,** as intended: `TodayPage.IsMock` skips the
  Simulator's flag only in Debug.
- **Simulator location resets.** If the Simulator restarts, its custom location is cleared. Check-in then
  waits 20 s and shows "Couldn't get your location". Set the location again:
  `xcrun simctl location booted set 33.7077,73.0498`.
- **Logs:** no exceptions or crash reports. Two harmless messages appear:
  - "OpenSans-Regular already exists", from the font being registered twice;
  - a CoreLocation hint about checking authorisation on the main thread, which comes from MAUI
    Essentials, not this app.

**Rotation and iPad, 4 November 2026.**
- **The iPhone now stays upright.** `Info.plist` lists only portrait for iPhone. Sideways, the pages
  didn't keep clear of the camera cut-out, which hid labels such as "First in" and "Annual leave".
  The Check in button also sat half under the tab bar. The pages set no safe-area handling at all.
  Most staff hold the phone upright, so locking it was simpler than reworking every page.
- **iPad stays supported, in all four orientations.** Checked on an iPad (A16) simulator: sign-in,
  Today and Leave work both ways up. It is the phone layout, wider. The App Store listing will need
  iPad screenshots too.
- **After editing `Info.plist`, do a clean build** (delete `bin/Debug` and `obj/Debug`). An incremental
  build kept the old `Info.plist` inside the app.
- **Android still rotates.** Decide separately whether to lock it to portrait for consistency.

**Dark mode, large text and small screens, 4 November 2026.**
- **Dark mode broke the forms, so the app is now light only.** The pages use fixed light colours, but
  the template styles in `Resources/Styles/Styles.xaml` switch some controls to their dark colours.
  - In dark mode the Leave type, date and reason fields showed white text on white, and their contents
    were invisible.
  - Buttons turned pale lavender, and the tab bar turned dark grey.
  - `Info.plist` now sets `UIUserInterfaceStyle` to `Light`. Checked in dark mode afterwards: the form
    is readable, and buttons and the tab bar look as they do in light mode.
  - **Android probably has the same problem.** It uses the same styles. Check the Android app in dark
    mode. `Application.Current.UserAppTheme = AppTheme.Light` would fix both platforms at once.
- **Large text works.** At the largest standard text size (Settings → Accessibility → Display & Text
  Size), Today and the payslip detail grow and wrap, with nothing cut off.
- **Small screens work.** On an iPhone SE (2nd generation, 4.7"), sign-in, Today, Leave and the payslip
  detail all fit. The sign-in form scrolls so the field being typed in stays above the keyboard.

**Older iOS and App Store preparation, 5 November 2026.**
- **Only iOS 26 and newer can be tested in the Simulator.** Xcode 27.2 offers Simulator downloads for
  iOS 26.x only. Asking for 15.x, 16.x, 17.x or 18.x replies "not available for download".
  - The app's minimum is iOS 15, so check iOS 15–18 on real phones when Phase 3 starts, if staff have
    any.
  - Download a runtime with `xcodebuild -downloadPlatform iOS -buildVersion 26.5`. It is about 8 GB.
- **iOS 26.5 passes.** On an iPhone 17 simulator: sign-in, Attendance, Leave, the payslip detail, the
  location prompt and a check-in, with no errors in the log. iOS 26.0 and 26.2 runtimes are also
  installed but untested.
- **Privacy manifest fixed.** `PrivacyInfo.xcprivacy` now declares `UserDefaults` (reason `CA92.1`),
  because `Session` keeps the server address and the signed-in profile in Preferences. It was
  commented out in the MAUI template, and without it App Store Connect rejects the upload (ITMS-91053).
- **The App Store listing is drafted** in [`docs/app-store/`](app-store/README.md): description,
  keywords, privacy answers and screenshots for the 6.9" iPhone and the 13" iPad.
  - **The owner still needs to provide** a privacy policy URL and a support URL.
  - **Retake the screenshots** on a freshly seeded database: the Leave screen shows the leftover
    "IOS simulator test" request.

## Phase 3 — real iPhone
1. **Signing:** the owner signs in to Xcode with the developer Apple ID (Xcode → Settings → Accounts).
   - Register the App ID `com.sgicl.hrms`.
   - Create a development certificate and provisioning profile (Xcode's automatic signing can do this).
   - Keep certificates and profiles out of the repo.
2. **Developer Mode on the iPhone:** Settings → Privacy & Security → Developer Mode. The owner does
   this; the phone restarts.
3. **Install and test:**
   - connect the phone by cable and trust the computer;
   - build to the device;
   - test GPS check-in at the real office, then against the live server with the owner's own account.

## Phase 4 — push notifications on iPhone
1. **APNs key:** Apple Developer → Keys → create an APNs key (`.p8`). The owner downloads it; it can only
   be downloaded once, so store it safely and never commit it.
2. **Firebase:** Firebase console → the HRMS project → Project settings → Cloud Messaging.
   - Upload the `.p8` with its Key ID and Team ID.
   - Add an iOS app `com.sgicl.hrms` and download `GoogleService-Info.plist`.
3. **App:**
   - reference `Plugin.Firebase.CloudMessaging` for iOS too;
   - add `GoogleService-Info.plist` (only if present, like `google-services.json`);
   - add the Push Notifications entitlement;
   - initialise Firebase in `AppDelegate`;
   - open `PushService` to iOS. iOS asks for notification permission through the plugin, not
     `Permissions.PostNotifications`.
   - A tapped notification must still open its screen (`data.route`).
4. Send a test from **Platform → Push notifications** on the server.

## Phase 5 — giving it to staff
- **TestFlight** suits internal use: invite people by email; builds last 90 days.
- **App Store** suits HRMS being sold to other companies.
- Release builds and uploads need a distribution certificate. Raise `ApplicationVersion` for every
  upload, exactly as for Android.
- Ask the owner which route before preparing it.

When a phase is done, update this file (what changed, anything that surprised you) so the next
session starts from the truth. Keep the README's *Mobile app* section in step for anything permanent.
