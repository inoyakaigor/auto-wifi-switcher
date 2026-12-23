# Auto Wi-Fi Switcher

A Windows tray app that keeps you on your preferred Wi-Fi network. When a network higher in your list comes into range, it switches Windows to it and shows a notification.

## Using it

- **Left-click the tray icon** to open the window.
- **Networks tab.** Drag networks to set their priority; the top one wins. The bin button removes a network. **Import from Windows** adds the networks Windows has saved.
- When you connect to a network that is not in the list, a notification offers **Add** or **Ignore**.
- **Settings & Credits tab:**
  - **Look for a better network every 60 seconds:** use this if switching feels slow. The scan pauses while you are on the top network in your list. When off, the app waits for Windows' own scans, which can take many minutes. Off by default.
  - **Don't suggest adding unknown networks:** turns off the Add/Ignore notification.
- **Right-click the tray icon** for **Check for updates** and **Close**.

The app can only switch to networks that already have a saved profile in Windows, so you must have connected to each one at least once.

Windows 11 shows Wi-Fi networks only to apps that have location access. Without it, the tray icon shows a red triangle. To fix this, turn on **Settings → Privacy & security → Location → Let desktop apps access your location**.

Settings are saved in `%APPDATA%\Igor Zviagintsev\Auto Wi-Fi Switcher\settings.json`.

## Install

Download the latest installer from [Releases](https://github.com/inoyakaigor/auto-wifi-switcher/releases/latest). It installs the app to `Program Files\Igor Zviagintsev\Auto Wi-Fi Switcher` and sets it to start when you sign in. If the .NET 10 Runtime or Windows App Runtime 2.0 is missing, the installer downloads it.

## Build

```powershell
pwsh installer\build.ps1
```

You need the .NET 10 SDK and Inno Setup 6 (`winget install -e --id JRSoftware.InnoSetup`). The installer is written to `dist\`.

Versions are the build time, `yy.M.d.HHmm`.

Every push to `master` builds an installer (`build.yml`). Once a day, `release.yml` publishes the newest successful build as a release.

To redraw the icons, run `pwsh tools\make-icons.ps1`.
