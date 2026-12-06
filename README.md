# Kuma Status – Windows 11 widget for Uptime Kuma

A widget for the Windows 11 **Widgets board** (Win+W) that shows the monitors of an
[Uptime Kuma](https://github.com/louislam/uptime-kuma) status page. Monitors that are **down are listed first**,
then pending, maintenance, and finally the ones that are up.

- Summary at the top: `All 12 up`, `2 down · 10 up`, …
- One line per monitor: coloured dot, name, `DOWN` / response time, 24-hour uptime
- Small (3 monitors), medium (5) and large (12) sizes
- Refreshes every minute and whenever the board opens; **Refresh** and **Settings** buttons

It reads only the public JSON of a status page (`/api/status-page/<slug>` and
`/api/status-page/heartbeat/<slug>`), so no login or API key is needed.

## Requirements

- Windows 11 on **ARM64** (change `win-arm64` / `arm64` in the project, manifest and script for x64)
- [.NET SDK 10](https://dotnet.microsoft.com/download)
- Windows App Runtime 1.8 (usually already installed; otherwise from Microsoft's Windows App SDK downloads)
- **Developer Mode** on: Settings → System → For developers

## Install

```powershell
powershell -ExecutionPolicy Bypass -File .\deploy.ps1
```

This builds the app to `%USERPROFILE%\Apps\KumaStatusWidget` and registers it as a development package.
Run it from a normal PowerShell window, and again after any code change.

## Set up

1. Open **Kuma Status** from the Start menu (or press **Settings** on the widget).
2. Paste the address of your status page, e.g. `https://kuma.example.com/status/home`, click **Test**, then **Save**.
3. Press **Win+W** → **+** → **Kuma Status** → **Pin**.

No status page yet? In Uptime Kuma: **Status Pages → New Status Page**, choose a slug, add your monitors, and save.

## Files

| File | Purpose |
|---|---|
| `Program.cs` | Entry point: COM server for the Widgets board, or the settings window |
| `WidgetProvider.cs` | `IWidgetProvider` implementation and Adaptive Card templates |
| `KumaClient.cs` | Reads the status page and sorts monitors (down first) |
| `SettingsForm.cs`, `Settings.cs` | Settings window and saved settings |
| `Package/AppxManifest.xml` | Package manifest (COM server + widget definition) |
| `deploy.ps1` | Build, generate icons, register the package |
