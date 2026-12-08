# Kuma Status – Windows 11 widget for Uptime Kuma

A widget for the Windows 11 **Widgets board** (Win+W) that shows the monitors of an
[Uptime Kuma](https://github.com/louislam/uptime-kuma) status page. Monitors that are **down are listed first**,
then pending, maintenance, and finally the ones that are up.

- Summary at the top: `All 12 up`, `2 down · 10 up`, …
- One line per monitor: coloured dot, name, `DOWN` / response time, 24-hour uptime
- Small (3 monitors), medium (5) and large (12) sizes
- Refreshes every minute and whenever the board opens; **Refresh** and **Settings** buttons
- **Last down events** at the bottom (medium and large sizes): the last 2 times a monitor went down, how long
  it lasted and how long ago. With an API key Kuma only reports the current status, so the widget keeps this
  history itself from its checks (saved in `downtime.json`); while the PC is off or asleep it can't watch, and
  such events are marked "about" / "at least".

Two ways to connect:

- **API key (recommended):** shows *every* monitor, without publishing anything. Reads Kuma's
  Prometheus endpoint `/metrics` with HTTP Basic auth (empty user name, API key as password).
  Needs Uptime Kuma 1.21 or later. The key is stored encrypted with Windows DPAPI, readable only by your
  Windows account. Uptime % isn't available this way; response times are.
- **Public status page:** no login. Reads `/api/status-page/<slug>` and `/api/status-page/heartbeat/<slug>`.
  Shows the monitors on that page, with 24-hour uptime. Anyone with the page's address can see the same data.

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
2. Choose how to connect:
   - **API key:** enter your Kuma address (e.g. `https://kuma.example.com`) and an API key
     (in Uptime Kuma: **Settings → API Keys → Add API Key**).
   - **Status page:** paste the status page's address, e.g. `https://kuma.example.com/status/home`
     (in Uptime Kuma: **Status Pages → New Status Page**).
3. Click **Test**, then **Save**.
4. Press **Win+W** → **+** → **Kuma Status** → **Pin**.

## Files

| File | Purpose |
|---|---|
| `Program.cs` | Entry point: COM server for the Widgets board, or the settings window |
| `WidgetProvider.cs` | `IWidgetProvider` implementation and Adaptive Card templates |
| `KumaClient.cs` | Reads Kuma (API key or status page) and sorts monitors (down first) |
| `Downtime.cs` | Records when monitors go down and come back (last down events) |
| `SettingsForm.cs`, `Settings.cs` | Settings window and saved settings |
| `Package/AppxManifest.xml` | Package manifest (COM server + widget definition) |
| `deploy.ps1` | Build, generate icons, register the package |
