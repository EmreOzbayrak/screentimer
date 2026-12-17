# Timetrail for Windows

Timetrail was previously called ScreenTime. Existing history and settings carry over unchanged; the program file and data folder keep the `ScreenTime` name.

A native Windows tray app for screen time, calendar history and app resource sessions. Click its clock beside sound and Bluetooth to open a compact dark panel with a circular activity chart. No browser dashboard or account is required.

- **Private by design.** Everything stays on your PC, encrypted to your Windows account. The app makes no network connections.
- **Daily, weekly and monthly totals** by category (Work, Education, Fun, Social, Other), app and website.
- **Calendar history** for every recorded day, month and year.
- **Insights** into your active hours, focus runs and app switches.
- **App sessions** with CPU, RAM and GPU usage, including time spent running in the background.
- **Personal category learning** that trains on your own reviews, entirely offline.

## Screenshots

| Activity dashboard | Calendar history | App resource usage |
| --- | --- | --- |
| <img src="https://raw.githubusercontent.com/EmreOzbayrak/screentimer/main/docs/screenshots/activity-dashboard.png" width="275" alt="Daily screen time with a category chart and most-used apps"> | <img src="https://raw.githubusercontent.com/EmreOzbayrak/screentimer/main/docs/screenshots/calendar-history.png" width="275" alt="Monthly calendar with daily and monthly screen-time totals"> | <img src="https://raw.githubusercontent.com/EmreOzbayrak/screentimer/main/docs/screenshots/app-resources.png" width="275" alt="App details with historical CPU, RAM and GPU measurements"> |

The screenshots use sample activity.

## Install and run

### Microsoft Store

Get Timetrail from the [Microsoft Store](https://apps.microsoft.com/detail/9P5R6B4PG3V1), or install it from a terminal:

```powershell
winget install --id 9P5R6B4PG3V1 --source msstore
```

The Store version updates automatically and needs no unknown-publisher warning. On first start it copies your existing history from the download below, then keeps its own. To start it at sign-in, turn Timetrail on in **Settings → Apps → Startup**, or use **Open Windows startup settings** in its Settings page. Maintainers can find the packaging and submission steps in [docs/microsoft-store.md](docs/microsoft-store.md).

### Download

Download [ScreenTime.exe](https://github.com/EmreOzbayrak/screentimer/releases/latest/download/ScreenTime.exe) from the [latest release](https://github.com/EmreOzbayrak/screentimer/releases/latest), then double-click it. No extraction or commands are needed. Look for its clock icon beside the Windows clock or under **^ hidden icons**. Enable **Start with Windows** in Settings if you want it to launch when you sign in.

The executable is unsigned, so Windows may show an unknown-publisher warning. It requires Windows 10/11 with .NET Framework 4.8; it does not bundle that Windows runtime.

For an optional Start menu shortcut, extract the Windows release ZIP and run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -EnableStartup
```

This installs to `%LOCALAPPDATA%\ScreenTime\app`, adds a Start menu shortcut and starts in the tray. Omit `-EnableStartup` to keep your existing startup preference (off on a fresh install). You can also run `ScreenTime.exe` directly, then enable startup in Settings; enabling it creates a stable installed copy so moving the download or development folder does not break startup. Windows may place the icon in its **^ hidden icons** menu. Startup is at Windows sign-in, and Windows may delay it. If Task Manager disables the startup entry, re-enable it there or save the enabled option in Timetrail settings.

Click outside the panel, press Escape or × to hide it while tracking continues. Right-click the icon to pause or quit. The panel resembles Quick Settings but is its own tray popup, not part of Windows' Bluetooth controls. Settings and details open inside the same panel.

Requires Windows 10/11 with .NET Framework 4.8. Private RAM measurements require a Windows build supporting `PROCESS_MEMORY_COUNTERS_EX2` (Windows 10/11 22H2 with the September 2023 cumulative update or newer). Unsupported measurements say **Unavailable**. No administrator access, NuGet packages or sensor driver is needed. Initial releases are unsigned; see [SECURITY.md](SECURITY.md).

The ZIP installer registers Timetrail in Windows Installed apps. Uninstalling keeps your history. Signed packages support opt-in update checks at sign-in with `-EnableUpdates`. Unsigned builds require manual updates.

## Insights and recovery

The Windows ZIP includes an experimental Firefox and LibreWolf helper in `browser/firefox`. To test it, open `about:debugging#/runtime/this-firefox`, load `manifest.json` as a temporary add-on, and pin the toolbar button. This developer installation lasts until browser restart. The helper marks regular windows without requesting page access. Timetrail skips the window if its native toolbar indicator cannot be verified.

**Insights** shows the selected calendar week, active hours, Work and Education peaks, recorded app switches and uninterrupted app runs of at least 20 minutes. Hourly details begin with this version. Select a weekday to inspect its hours. Calendar comparisons include partial periods.

Settings includes a light theme, English or Turkish dashboard navigation after restart, an optional retention limit and **Encrypted backups & recovery**. Restoring a backup saves a manual copy first. Recovery requires the same Windows account. The active-history limit leaves training labels and recovery copies intact.

## Personal category learning

Review screens keep your scroll position when a category changes. **Back** returns to the previous screen. **Review → Recently reviewed** lists your latest confirmations first. Use **Save correction** to repair a misclick. Corrections update matching saved activities across days without changing their durations, and update the label used in your next training.

**Review → Category word hints** lets you save comma-separated title words or phrases for each category. A few suggested hints are provided for editing. Saving hints leaves the active model in place. **Check accuracy** evaluates temporary models using your saved hints. **Train category model** fits them into your personal model. Hints form extra features whose influence is learned from your reviewed examples and the fictional starter set. Exact reviews and explicit rules keep priority. Hints can lower accuracy, especially broad words such as “Google” or “YouTube”. Clear the fields and retrain to disable them. Compare results on future reviews as well as cross-validation, since repeatedly tuning hints against one test set can overstate improvement.

Open **Review → Model performance & versions** to see how the saved model scores on newly reviewed examples before training. **Check accuracy** runs a local five-fold evaluation on unique reviews. Each example is scored once by a temporary model trained on the other folds. Starter matches are excluded from testing. These checks leave the saved model and pending reviews intact. Flagged examples can overrepresent difficult cases.

**Review** gathers flagged activities across days, prioritizing low confidence. Browse unreviewed examples to get started. New reviews can include a six-hour time band and measured non-browser CPU, GPU and memory bands. After ten fresh unique reviews, training holds out the newest fifth (at least five) for comparison, then refits on all examples. **Model performance & versions** shows validation metrics and lets you switch back one version. A lower validation score prompts for confirmation. These results reflect your selected reviews.

An amber **● Review** marker appears on Apps and Pages when a saved category and the model's suggestion disagree, or the model has low confidence. Open the app's details and choose **Review category** to see both choices. Select the right category or confirm the saved one, then use **Train category model** in the same review view when ready. Training remains manual. Comparisons also refresh when you load history or train a new model.

Developers can compare the Windows implementation against the Python experiment using `python ml/evaluate_native.py` after building. It uses the fixed deduplicated 20% real holdout and writes local results under the ignored artifacts folder.

The dashboard also shows seven daily activity bars ending on the selected date. Click a bar to open that day's breakdown. Empty days show a dash. These bars use recorded activity totals.

If time appears missing, open **Settings → Tracking diagnostics** for recent tracking state changes and delayed observations. Diagnostics begin with version 0.3.2. They help distinguish recording interruptions from storage failures.

Open an app's details, select **Review category** under a website or activity, and choose a day if several are shown. Changing a category saves immediately and updates that day's totals. Use **Confirm** when the suggested category already fits. An exact reviewed activity takes priority over your website or app defaults. For other activity, Timetrail uses its local model. Low-confidence results are marked for review. Built-in rules apply while a model is unavailable or has no known input features.

Timetrail assigns categories automatically using your saved model, with your exact reviews and explicit category rules taking priority. Use **Settings → Train category model** to train locally in the background from a small fictional starter set and all your explicit reviews, including today's changes. Settings shows how many reviewed activities are awaiting training. A fresh installation uses built-in category rules until you train its first model. To start with existing labels, use **Settings → Import reviewed categories from CSV**, then train. Existing personal reviews take priority on import. The Windows executable handles prediction and training offline.

Automatic CSV export includes reviewed activity rows only. Manual full export requires confirmation. Both files are plaintext. Older reviewed exports may contain unreviewed titles. Use **Delete recorded history → Managed CSV files** to remove previous copies.

Imports allow up to 4 MiB, 25,000 rows, 32 columns and 1,025 characters per title. The combined import budget is 5,000 distinct reviews and 250,000 normalized key characters including existing reviews. Oversized files are rejected before labels are applied.

## Calendar history

Open **Calendar & history** in the tray panel for a month grid. Each day square shows its recorded hours and minutes, with a small bar showing category colors. Click a day to inspect that date's apps, websites and categories, then use **Calendar** above the breakdown to return. Empty days show a dash rather than implying that no time was spent on the PC.

The **Month total** card opens the full month's breakdown. Use the month arrows, **This month**, or the **Saved months** list below the grid to browse all recorded months, including past years. These totals describe recorded foreground activity; background runtime remains in **Background apps**. Calendar browsing never changes or deletes history.

In Settings, set the inactivity timeout to **0** to keep counting without mouse or keyboard input. Otherwise choose 30–3600 seconds. Manual pause, Windows lock and sleep still stop tracking; app exclusions and privacy settings still apply.

Choose **Day**, **Week** or **Month**, then use the arrows or calendar to revisit history. Weeks run Monday–Sunday; months follow the calendar. **Today** returns to the current period. Changing the period never deletes records, and there is no rolling 24-hour/7-day expiration. History survives app updates and Windows restarts because it lives outside the installed app folder.

History autosaves in the background every 15 seconds, at normal app exit, and when Windows reports shutdown, logoff, sleep or lock. The autosave timer uses elapsed time so changing the PC clock cannot delay saving. A rolling backup and up to 30 encrypted daily recovery snapshots help recover an unreadable main file. These backups cannot reconstruct activity that was never recorded. Abrupt power loss or forced termination can lose time since the last successful save (the 15-second autosave interval plus time needed to write the encrypted snapshot). The tray status reports save failures instead of silently appearing to track normally.

Both timing settings appear at the top of Settings. Click **Save preferences** to apply them; a confirmation shows the saved values. A failed save keeps Settings open with an error. The version number is also shown there. The ring's center always shows the selected period's total; hover over a segment to see its individual duration in a tooltip.

When startup is enabled, opening a newer standalone download updates the installed startup copy too. Quit the running app from its tray menu before opening the new EXE. Opening an older download does not replace a newer installed build.

Some packaged launchers redirect Windows user folders into private storage. Timetrail and its installer detect redirected files and directly returned package-private folders, and stop before changing history or startup. The normal location is `%LOCALAPPDATA%\ScreenTime\activity.sqlite`, outside Codex and outside the executable's `app` subfolder. Open Timetrail from the Windows Start menu or File Explorer, or run the installer in a normal PowerShell window, to use the same history and preferences as Windows startup.

The ring and legend show active time with matching colors for Work, Education, Fun, Social and Other. Switch between Categories, Apps and Pages. Click an app to see ranked websites, resource averages and its sessions. Category overrides apply to future and existing matching activity.

In Settings, **Minimum time before logging** sets how many continuous observed seconds an app or browser page must last before it is saved. The default is **10 seconds**. Choose **0–3600 seconds**, with **0** disabling the minimum. Once an app qualifies, its time counts from the start. Switching tabs or changing page titles keeps the browser timer running. Each page qualifies separately for a named entry. Time on shorter pages stays in the browser total without saving their names. Leaving the app, a blocked private window, pause, lock or idle ends the run. Changing the setting applies to new observations. Foreground activity is sampled once a second and stops after the configured idle timeout.

## Sessions and resources

Open **Background apps & sessions**, then choose an app. Each expandable session represents an observed continuous run of the app, including its background time. A three-hour Overwatch run can appear as one session; switching to another app does not end that running session. Closing/restarting the process, restarting Timetrail, pause, lock, sleep, or a long sampling gap starts a new observation session. Apps with the same process name are grouped, including subprocesses. These are observed app-running sessions, not inferred game matches. Sessions crossing midnight retain one identity with daily portions, so calendar totals are not duplicated.

Measurements are sampled approximately every five seconds on a background worker and use the same configurable minimum time before logging. Even with a zero minimum, a complete sampling interval is required. Session details include average and sampled peak app CPU, private RAM and GPU, plus whole-PC CPU, physical RAM in use and GPU during that session. Firmware-reported RAM speed is recorded as configuration information. **Fan RPM is unavailable**: the standard Windows fan class reports a requested target, not a measured tachometer value. Timetrail does not install privileged hardware drivers.

App details refresh automatically and separate **Live now** (the latest CPU/GPU sampling interval and current private RAM) from the selected calendar period's averages and peaks. Live readings always describe the current app, even while viewing an earlier date. Paused, missing or stale samples are not shown as current usage. Expanded sessions and unsaved category choices survive automatic refreshes.

- **CPU** is process execution time divided by elapsed observed time and all logical processors. CPU time sums across subprocesses; runtime is counted once. Task Manager may use frequency-adjusted CPU utility, so its live number is not expected to equal a session average.
- **RAM** is private working set, excluding shared pages. Whole-PC RAM is total physical memory minus available memory. Legacy full working-set records remain separately labelled and are never reinterpreted as private RAM. Values use MiB/GiB (1024-based).
- **GPU** uses Windows GPU Engine utilization counters. Subprocesses are summed within each engine; the busiest engine across adapters determines the app total. Engines are not all added together. Missing/first/changed counters are unavailable until a complete interval can be measured. Drivers or localized performance-counter names can make GPU counters unavailable.
- **Averages** are weighted by measured duration; missing samples do not become zero. Session details show CPU/RAM/GPU measurement coverage. Peaks are the highest sampled values, not instantaneous hardware maxima. Background time requires another app to have focus at both sample endpoints; focus transitions may be unclassified.

Protected processes, subprocess churn and work between samples can be missed. Resource sampling continues through ordinary idle time but stops on pause, lock, sleep and quit. Earlier aggregate history cannot be reconstructed into sessions or corrected resource readings; new measurements start with this version. Whole-PC metrics include other apps and cannot be attributed solely to a game. These are resource estimates, not electricity or money costs.

Definitions follow Microsoft's [memory counters](https://learn.microsoft.com/en-us/windows/win32/api/psapi/ns-psapi-process_memory_counters_ex2), [GPU aggregation explanation](https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/), [system CPU times](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-getsystemtimes), and [fan properties](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-fan).

## Privacy and saving

**Private/incognito recording is off by default.** Unverified browser windows are skipped as well. Page-title/hostname recording and browser resource collection are separate opt-ins, also off by default. Browser resource totals include private subprocesses if enabled. Normal-window verification currently supports selected Chrome/Edge toolbar labels in English, German, Turkish and Polish; other browsers or layouts may be skipped. See [PRIVACY.md](PRIVACY.md) for exact behavior and limitations.

History is encrypted for your Windows account with DPAPI, saved every 15 seconds and at normal exit, using SQLite transactions and an hourly backup. Existing encrypted `activity.json` files are imported on first use and retained as migration backups. Older versions cannot read new data. **Delete recorded history** lets you select activity, resources, learning, rules, managed exports and recovery copies separately. Privacy permissions are checked against the encrypted `activity.sqlite.privacy` file at startup. Review Settings after recovery.

## Build and verify

From the source folder:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -SourceDirectory dist -EnableStartup
```

The build uses Windows' bundled .NET Framework C# compiler, embeds the tray UI and runs regression tests. Use `-OutputDirectory dist\preview-build` to build beside a running version. `dist\ScreenTime.Tests.exe --live` briefly allocates 128 MiB and generates a CPU load to compare native measurements with Windows counters, without saving real history.

`ScreenTime.exe --background` starts hidden in the tray. `--quit` asks the running instance to save and exit. `--smoke-test` uses a separate temporary store and sample data, checks tray controls/history navigation, and renders UI previews beside the test binary. It never modifies real history or startup preferences. Do not publish development preview images or the test executable as runtime files.

Run `package.ps1` to create allowlisted source/runtime ZIPs with checksums. See [PUBLISHING.md](PUBLISHING.md) for GitHub upload instructions and optional certificate signing. Licensed under [MIT](LICENSE).
