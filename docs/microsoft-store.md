# Publishing Timetrail on the Microsoft Store

This guide covers getting Timetrail into the Microsoft Store so anyone can install it with:

```powershell
winget install --source msstore "Timetrail"
```

Everything here is free. Microsoft no longer charges individual developers to register, and the Store signs the package for you, so no code-signing certificate is needed.

## About the name

The app was called ScreenTime and is now Timetrail in everything people see. Internal names keep the old spelling on purpose so existing installs keep working: `ScreenTime.exe`, the `%LOCALAPPDATA%\ScreenTime` history folder, the startup registry entry, the code namespace, and the Firefox helper's hidden window marker.

## What the repository already does

- `packaging/msix/AppxManifest.xml` is the package manifest template.
- `packaging/msix/store-identity.json` holds the identity values from Partner Center (placeholders until you paste yours in).
- `package-msix.ps1` turns the `build.ps1` output into an unsigned `artifacts/Timetrail-<version>-x64.msix`. It draws the icons at build time, so the repository contains no binary images.
- The **Windows build** GitHub workflow builds the MSIX on every push and uploads it as the `Timetrail-msix` artifact.

Store-specific app behavior:

- **Startup.** The Store build never writes the `Run` registry key or copies itself into `%LOCALAPPDATA%\ScreenTime\app`. The package declares a startup task that is **off by default**. Settings shows an **Open Windows startup settings** button, and the user turns Timetrail on under **Settings → Apps → Startup**. A sign-in launch has no arguments, so the app checks its activation kind and stays in the tray (Tracking diagnostics then lists "Started by Windows sign-in"). A hidden second app entry would make the Store reject the package as a headless app. Check this on a real PC (step 3).
- **History location.** The manifest turns off AppData write virtualization, so the Store build uses the same `%LOCALAPPDATA%\ScreenTime` history as the ZIP build. History stays after uninstall, as it does today.
- **Updates.** The Store updates the app. `update.ps1` and `install.ps1` are not in the package.

## Step 1: Create a free developer account (your hands)

1. Go to <https://storedeveloper.microsoft.com> and start from there. Other entry points can show the old paid flow.
2. Sign in with a Microsoft account and choose **Individual**. An individual account can't be changed to a company account later.
3. Verify your identity with a government ID and a selfie on your phone, in good light, using the original document.
4. Wait for approval. It is usually quick, but it can take a few days.

## Step 2: Reserve the name and copy the identity

1. In [Partner Center](https://partner.microsoft.com/dashboard/apps-and-games/overview), choose **Apps and games → New product → MSIX or PWA app**.
2. Reserve a name. **Done:** the app is reserved as "Timetrail".
3. Open **Product management → Product identity**. Copy these values into `packaging/msix/store-identity.json`:

   | Partner Center | store-identity.json |
   | --- | --- |
   | Package/Identity/Name | `IdentityName` |
   | Package/Identity/Publisher | `Publisher` (keep the `CN=`) |
   | Package/Properties/PublisherDisplayName | `PublisherDisplayName` |
   | The name you reserved | `DisplayName` |

4. **Done:** the reserved Timetrail identity is already in the file. These values appear in the public Store listing anyway, so they are not secrets.

## Step 3: Build and test the package on your PC

You need the free [Windows SDK](https://developer.microsoft.com/windows/downloads/windows-sdk/) for `makeappx.exe` and `makepri.exe`. You can also download the `Timetrail-msix` artifact from the GitHub Actions run instead of building locally.

To test before uploading, quit the ZIP version from its tray menu, run `uninstall.ps1` so two copies don't both start at sign-in (your history stays), and turn on **Settings → System → For developers → Developer Mode**. Then run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\package-msix.ps1 -LayoutOnly
Add-AppxPackage -Register .\artifacts\msix-layout\AppxManifest.xml
```

Open Timetrail from the Start menu and check that:

- [ ] The tray icon appears and your existing history is still there.
- [ ] **Settings → Open Windows startup settings** opens Startup apps and lists Timetrail as off.
- [ ] After you turn it on there and sign out and back in, Timetrail starts in the tray **without** opening its panel. If the panel opens, Windows ignored the hidden startup entry's `--background`, and the app needs to detect startup-task activation another way before release.

Remove the test install with `Get-AppxPackage *Timetrail* | Remove-AppxPackage`. Optionally, run the **Windows App Certification Kit** from the SDK on the `.msix` to catch problems before Microsoft does.

## Step 4: Build the upload package

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\package-msix.ps1
```

Upload `artifacts\Timetrail-<version>-x64.msix`. Each new upload needs a higher version in `src/AssemblyInfo.cs`. The fourth version number is always `0`, which the Store requires.

## Step 5: Fill in the submission (your hands)

In your product in Partner Center:

- **Pricing and availability:** Free. Choose markets (all is fine).
- **Properties:** Category *Productivity* (or *Utilities & tools*). Privacy policy URL: `https://github.com/EmreOzbayrak/screentimer/blob/main/PRIVACY.md`. Website: the GitHub repository. In system requirements, note Windows 10 version 2004 or newer.
- **Age ratings:** Complete the IARC questionnaire. Timetrail has no user-to-user chat, purchases or online content, so it should rate for everyone.
- **Packages:** Upload the `.msix`.
- **Store listings (English):** A description, at least one screenshot. Run `scripts/New-StoreScreenshots.ps1` after building to create five 1920x1080 Store images from fictional sample data in `artifacts/store-screenshots/`, and short feature bullets. State clearly that it records foreground app names and active time locally, and that page titles are opt-in.
- **Submission options → restricted capabilities:** Partner Center asks why the package uses them. Suggested answers:
  - `runFullTrust`: "Timetrail is a WPF desktop (.NET Framework 4.8) tray app packaged with MSIX. It needs full trust to read the foreground window and per-process CPU/RAM/GPU counters for its local screen-time history."
  - `unvirtualizedResources`: "Timetrail keeps its encrypted history in %LOCALAPPDATA%\ScreenTime so people moving from the standalone download keep their existing history, and so history survives reinstalls as described in the privacy policy. It only writes to its own Timetrail folder."

Submit. Certification usually takes from a few hours to three business days. If it fails, the report says why.

## Step 6: Install with winget

Once the app is live, Partner Center shows a 12-character **Store ID** such as `9ABCDEFGHIJK` under **Product identity**. People can install it with any of these:

```powershell
winget install --source msstore "Timetrail"
winget install --id 9ABCDEFGHIJK --source msstore
```

Add the real ID to the README once you have it. A new listing can take a day or so to appear in winget search.

## Store policy check

Checked against [Microsoft Store Policies 7.20](https://learn.microsoft.com/windows/apps/publish/store-policies):

| Area | Status |
| --- | --- |
| 10.5.1 Privacy policy (always required for desktop apps) | OK. PRIVACY.md covers what is recorded, storage, encryption and controls, and has a Store section. |
| 10.5.2–10.5.3 Sharing personal data | OK. Nothing leaves the PC. |
| 10.5.4 Secure storage | OK. DPAPI-encrypted history. |
| 10.2.2 Downloading or running new code | OK for the Store build: the updater script is not packaged, and the Store handles updates. |
| 10.2.8 Changing Windows settings without consent | OK. Startup is off until the user turns it on in Windows Settings. |
| 10.2.7 Clean uninstall | OK, with disclosure. Windows removes the app. The history folder stays on purpose, which PRIVACY.md says. |
| 10.1.1 Accurate description | Make the listing say it tracks foreground apps locally. Don't undersell it. |
| 10.6 Capabilities | `runFullTrust` is standard. `unvirtualizedResources` needs the justification above. If Microsoft rejects it, the fallback is a package-private history folder, which needs a small code change in `UserStorage.cs`. |

The experimental Firefox helper is not in the Store package.

## A second free route: winget without the Store

You can also submit the GitHub release to the community [winget-pkgs](https://github.com/microsoft/winget-pkgs) repository as a portable app. That gives `winget install EmreOzbayrak.Timetrail` without the Store. The unsigned EXE still shows SmartScreen warnings, though, and every release needs a new manifest pull request. The Store route above avoids both.
