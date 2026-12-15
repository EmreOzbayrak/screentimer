# Privacy

ScreenTime runs locally. The tray executable sends no activity data and makes no network requests. Signed ZIP installations can opt into a separate PowerShell updater. At sign-in it contacts GitHub for the latest release and downloads newer binaries. GitHub receives ordinary connection metadata such as your IP address.

## What is recorded

- Foreground app names, dates, categories, active duration, hourly totals and start times of qualifying foreground runs. Apps and browser visits must reach the configured minimum time before logging (10 continuous observed seconds by default; 0–3600 seconds allowed). Zero disables the minimum. Separate short visits do not combine. The same threshold applies to resource sessions; qualifying visits include their initial time. Changing this setting does not erase existing records.
- Browser page titles and hostnames only if enabled. Complete URLs, URL paths, query strings, page contents, keystrokes and screenshots are not saved. A title can still contain sensitive information.
- Accessible processes in the current Windows session: observed runtime, CPU execution time, private and total working-set RAM, GPU utilization when available, and app-running session boundaries. Whole-PC CPU, used physical RAM, GPU, and firmware-reported RAM speed accompany sessions. No hardware serial numbers are read.
- Preferences, app exclusions, category rules and goal estimates.
- Up to 1,000 recent tracking diagnostics in the encrypted history file, recording timestamps for startup, exit, pause, idle, Windows lock/sleep and delayed observations or saves. Diagnostic events contain no app names or page titles. View them through Settings → Tracking diagnostics. Delete recorded history clears them.
- Category reviews, optional category word hints, locally imported labels, and personal model weights and vocabulary share the encrypted history file and its recovery copies. The trainer uses app names, hostnames, optional titles, a six-hour time band and available non-browser CPU, RAM and GPU bands. The prior model and validation counts are retained for rollback. It uses confirmed or corrected labels and a built-in set of fictional examples. The learning group in Delete recorded history removes reviews, predictions and both model versions. CSV files are plaintext. Automatic export writes only confirmed or corrected activity rows to `exports/reviewed-activities.csv`. Earlier versions may have included unreviewed activity there. Manual full export requires confirmation and writes `exports/all-activities.csv`. Exports escape spreadsheet formula prefixes and include a csv_format marker so ScreenTime can restore the original text when importing.

## Private browsing

The optional Firefox and LibreWolf helper disables private-window access and marks only regular windows through its per-window toolbar title. ScreenTime requires the named native button and marker together. Unsupported accessibility layouts can still cause normal windows to be skipped.

**Record incognito / private browser windows is off by default.** When off, ScreenTime skips both private windows and windows whose privacy status cannot be verified. It checks native browser toolbar controls before reading a title or address. Chrome and Edge require a recognized address control and a named profile label such as `Profile: Person 1` or `Profil: Person 1`. Generic profile buttons are insufficient. Other browsers, translations, hidden/custom toolbars, browser updates and Firefox always-private mode may be unverified and skipped. This is conservative, best-effort accessibility detection, not a browser-provided security boundary. Exclude a browser entirely when you require it never to be recorded.

Page title/hostname recording also defaults off. Enabling private recording permits unverified browser windows; the separate title setting still controls page metadata. These settings affect future records. Existing history is retained until deleted.

**Browser resource collection defaults off separately.** Browser subprocesses can serve both normal and private windows, so enabling this option records their combined CPU/RAM/GPU and runtime, including private processes. It never extracts page names from background processes. Whole-PC usage naturally includes every workload but does not identify private pages.

## Storage and retention

The separately encrypted `activity.sqlite.privacy` file records sensitive recording options, automatic export, app exclusions and retention. Restoring database files cannot grant a permission that this file denies. If it is missing or unreadable on a SQLite installation, browser metadata, private recording, browser resource collection and automatic export default off. Review exclusions and retention after recovery. A healthy first migration from legacy JSON uses the existing settings.

History stays in `%LOCALAPPDATA%\ScreenTime\activity.sqlite`. SQLite stores DPAPI-encrypted blocks and an encrypted manifest in a transaction. The database structure, approximate size and file timestamps remain visible. The app keeps an hourly `.bak` and up to 30 daily recovery snapshots in `activity.sqlite.snapshots`. The first run imports readable legacy `activity.json` history and retains the old encrypted files for recovery. Older releases cannot see subsequent SQLite activity. Background autosaves start on a 15-second cadence, with one save at a time. Snapshot writing adds to the time before the newest data reaches disk. Explicit saves also occur at normal exit, lock and suspend. A sudden power loss can omit activity since the last completed save; measurement gaps are never filled in later.

If the main file cannot be read, ScreenTime checks the rolling backup and dated snapshots from newest to oldest. It preserves an encrypted unreadable copy of the primary file and commits the recovered state before recording again. Recovery is reported in the app; a recovered copy may omit newer activity. If no copy is recoverable, it stops with an error instead of replacing history with an empty file. Do not delete the originals while troubleshooting. A missing main file with an intact backup is recoverable.

By default history is retained indefinitely. A positive retention setting trims active history and diagnostics by calendar day. Reviews, models, legacy files and recovery copies can retain older information. Manual backups in `activity.sqlite.manual` persist until deletion. Selecting a period only filters the display. Delete recorded history offers six groups for activity and diagnostics, resources and sessions, learning, rules, managed CSV files and backups. Select all to erase every group. Backup removal includes manual copies and migrated legacy files. Unchecked groups can retain personal data. Preferences and exclusions persist. New activity, exports and recovery copies follow your settings. Independent copies made for troubleshooting or Windows backups are not app-managed and must be removed separately. Logical deletion is not a guarantee of forensic erasure from an SSD or independent backups.

DPAPI protects files at rest; software already running as your Windows account can still decrypt them. Copying the encrypted file to a different account or reinstalling Windows may make it unreadable. Keep normal Windows/user-profile backups if long-term recovery is important. ScreenTime does not have a cloud copy.

## Controls

Pause, exclude an app by process name, disable browser options, or quit via the tray icon. Foreground recording stops on idle; resource sampling continues through ordinary inactivity and stops on pause, lock, suspend or quit. Exclusions apply to both app histories. Changes to settings discard pending samples.

## Microsoft Store version

The Microsoft Store build records the same data in the same `%LOCALAPPDATA%\ScreenTime` folder, so it shares history with the standalone download. It contains no updater and makes no network requests; the Microsoft Store installs its updates. Starting at sign-in is off until you turn ScreenTime on in **Settings → Apps → Startup**. Uninstalling the Store app removes the program but keeps your encrypted history; delete it in the app first, or remove the `ScreenTime` folder yourself, if you want it gone.
