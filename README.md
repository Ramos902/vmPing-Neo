# vmPing-Neo

**vmPing-Neo** is a modernized **.NET 10 (WPF)** fork of [vmPing](https://github.com/R-Smith/vmPing) (Visual Multi Ping), enhanced for continuous multi-host monitoring and 24/7 NOC dashboards on both widescreen and vertical (`9:16`) displays.

Each monitored host gets its own responsive, color-coded tile with live latency sparklines, real-time statistics, and visual/audio outage alerting.

## Before & After

| Classic vmPing (Original) | vmPing-Neo (`NocSlate` Theme) |
| :---: | :---: |
| ![Classic vmPing](screenshots/vmPing-MainWindow02.png "Classic vmPing") | ![vmPing-Neo](screenshots/vmPing-Neo-MainWindow.png "vmPing-Neo") |

<sub>*vmPing-Neo shown with 2 categories (`Banner + Accent Bar`), 6 fictitious hosts (ICMP + TCP `:443` + simulated offline link), host IP subtitles, live 40-sample latency sparklines, pulsing outage highlight, streamlined top menus (`Add`, `Stop all`, `Grid`, `View`), and the Grafana-style bottom status summary bar.*</sub>

### Paged NOC Wallboard Mode (`HighContrast` Theme)

![vmPing-Neo Paged NOC Wallboard](screenshots/vmPing-Neo-Paged-NOC.png "vmPing-Neo Paged NOC Wallboard")

<sub>*Chart-only wallboard layout (`Ping log` hidden) with `Bold Title + Thick Line` category header, `1 Category per Page` (`Grid 3×2 · Cat`), expanded sparklines, and the bottom page rotation bar showing an active outage indicator dot on page 3.*</sub>

## Highlights in vmPing-Neo

- **Modernized UI & Built-In Themes (.NET 10):** Migrated from .NET Framework 4.7.2 to `.NET 10` (`net10.0-windows7.0`) with modern card styling, live latency sparklines with horizontal gridlines, and 7 built-in themes: `System`, `Light`, `Dark`, `NocSlate`, `Nord`, `Emerald`, and `HighContrast` (plus custom theme support).
- **Categories & Customizable Section Headers:** Group hosts into full-width sections using **`+ Add` > `Category...`**, right-click **Add category above...**, `# Name` entries, or native `<category name="...">` XML blocks in favorites. Switch live between 3 header styles under **View > Category Style** or **Options > Appearance**: **Banner + Accent Bar**, **Bold Title + Thick Line**, and **Minimal (Thin Line)**, with hover actions to drag, add hosts, rename, or remove a category while keeping its hosts.
- **Paged Grid Rotation & 1 Category per Page:** Click **Grid** in the top bar to pick columns and rows visually (`8×8` grid picker + `3×3`, `3×5`, `3×6`, `4×4`, and `Show all` presets) or enable **1 Category per Page** so each section gets its own clean page. Supports automatic timed page rotation (`PageRotationIntervalSeconds`), footer navigation (`◀ 1/3 · Category ▶` with pause/resume and per-page red outage dots), and automatic jump to the affected page when a host goes down (`IsJumpToDownPageEnabled`).
- **Auto-Responsive Cards & Flexible Display Toggles:** Borderless Full Screen NOC mode (`F11`, auto-hiding top menu bar, or `-fullscreen`) paired with cards that adapt layout and typography for dense grids. Toggle **Host IP Subtitle** (`IsHostIpVisible`, shown at 75% scale below the alias), **Ping Log** (`IsPingLogVisible`, hide for chart-only wallboards), **Latency Chart** (`IsChartVisible`), and **Individual Start/Stop Buttons** (`IsIndividualStartStopVisible`, with right-click Start/Stop always available) from **View** or **Options > Appearance**.
- **IP Camera & Facial Terminal Monitoring (HTTP Snapshot & Embedded LibVLC RTSP):** Monitor technical rooms, NVRs, IP cameras, and facial access terminals alongside ping/TCP hosts from **+ Add > Camera host...** or **Manage cameras...**. Each camera independently supports lightweight **Snapshot (HTTP)** polling (Digest/Basic auth) or live **RTSP** video decoded via embedded `LibVLCSharp` (`VideoLAN.LibVLC.Windows`), with an **Intelbras** preset (substream `subtype=1` on the grid, automatic fallback to `subtype=0` when unsupported, and 1-click **HD Zoom** via `subtype=0`) plus **Custom URL** support. Cameras display on dedicated `16:9` rotating pages (auto-pausing RTSP off-screen while maintaining lightweight background RTSP health checks), trigger unified outage alerts (pulsing red border, automatic page jump, repeating audio alarm with silence toggle, and Status History logging), and report live totals in the NOC footer **`CAM`** chip.
- **Streamlined Top Bar & Grafana-Style Bottom Status Bar:** Compact 4-control toolbar (**`+ Add`**, **`Stop all`**, **`Grid`**, **`View`**) paired with a fixed-height telemetry footer optimized for vertical `9:16` and widescreen screens, displaying unified availability (`%` + `UP/Total` bar across hosts and cameras), `UP / DOWN / WARN / IDLE` counts, clickable **`CAM`** status chip, `AVG / MAX` latency, packet `LOSS %`, clickable last alert (opens Status History), pagination controls, live clock, and quick alarm silencing. Toggleable via **View > Status Summary Bar** or **Options > Appearance**.
- **Global Responsive UI Zoom (`75%`–`180%`):** Scales hostnames, category headers, status badges, latency values, sparklines, statistics, buttons, and the bottom bar proportionally while keeping all tiles fitted inside the viewport. Adjust from **View > Zoom** (slider + `85%`, `100%`, `125%`, `150%` presets), `Ctrl + Scroll`, keyboard shortcuts, or **Options > Appearance**.
- **Pulsing Outage Alerts & Intermittent Audio Alarm:** Down hosts stand out with a smooth pulsing border/glow (**View > Pulse Down Alerts**) paired with a centralized repeating audio alarm (**Options > Sounds**, configurable interval from `1` to `3600` seconds, default `10s`). Silence the ongoing outage with **Ctrl+M** or the footer **Silence** button; the alarm automatically re-arms if another host goes down or all hosts recover.
- **AppData Auto-Configuration & In-App XML Editor:** Automatically creates and safely writes `%APPDATA%\vmPing-Neo\vmPing-Neo.xml` (migrating legacy `%APPDATA%\vmPing\vmPing.xml` and `%LOCALAPPDATA%\vmPing\vmPing.xml` when present, while keeping portable `vmPing-Neo.xml` or `vmPing.xml` next to `vmPing-Neo.exe`). Includes an **Options > Configuration** tab to edit raw XML directly, apply (auto-reloading the active favorite when its layout changes), reload, import/export backups, open the config folder, or restore defaults.
- **Self-Contained Single-File Builds:** Includes [`build-windows.bat`](build-windows.bat) to produce a truly standalone `vmPing-Neo.exe` (`win-x64`, `win-x86`, or `win-arm64`) with the native `LibVLC` runtime DLLs embedded inside the executable for automatic self-extraction (no separate `libvlc` folder, preinstalled .NET runtime, or external VLC installation required), plus optional embedded seed configuration (`vmPing-Neo\Configuration\vmPing-Neo.seed.xml`).

## Core Features

- **Multi-Host ICMP Ping:** Monitor dozens of hosts simultaneously with live response logs, sparkline charts, and Sent/Received/Lost counters.
- **TCP Port Ping:** Continuously test TCP connectivity by entering `HOSTNAME:PORT` (for example, `WebserverA:80` or `10.0.0.1:443`).
- **Built-In Network Tools:** Type `/` in an empty hostname field to switch between **Ping**, **DNS Lookup** (forward and reverse), and **Traceroute**, or launch **Flood Host** for stress testing.
- **High Latency Detection:** Fixed threshold or dynamic baseline alerting via **Options > Monitoring**.
- **Flexible Alerting & Logging:** Popup alerts, async SMTP email alerts (with SSL/TLS), audio alerts with intermittent down repeat, output logging, status-change logging (`vmPing-Neo-status.txt`), and filterable/exportable **Status History** (`F12`).
- **Favorites, Categories & Aliases:** Organize hosts into grouped favorites with `<category name="...">` sections (or `# Category` labels) and friendly display aliases.

## Keyboard Shortcuts

| Shortcut | Action |
| :--- | :--- |
| `F11` | Toggle Full Screen NOC mode |
| `Esc` | Exit Full Screen mode |
| `Ctrl + M` | Silence active repeating down alarm (re-arms on next outage) |
| `Ctrl + +` / `Ctrl + -` / `Ctrl + 0` | Zoom In (`+10%`), Zoom Out (`-10%`), Reset Zoom (`100%`) |
| `Ctrl + Mouse Wheel` | Fine-adjust UI Zoom (`5%` steps) |
| `Page Down` / `Alt + Right` | Next page (when grid pagination or 1 Category per Page is active) |
| `Page Up` / `Alt + Left` | Previous page (when grid pagination or 1 Category per Page is active) |
| `F5` | Start / Stop all probes |
| `F2` | Open Multi-Input window |
| `F10` | Open Options |
| `F12` | Open Status History |
| `F1` | Open Help |
| `Ctrl + A` | Add a new host tile |
| `Ctrl + N` | Open a new vmPing-Neo window |
| `Ctrl + T` | Open standalone Traceroute tool |
| `Ctrl + F` | Open Flood Host tool |

## Command Line Usage

```text
vmPing-Neo.exe [-i interval] [-w timeout] [-minimized] [-fullscreen] [<target_host>...] [<file_to_load>...]
```

| Option | Description |
| :--- | :--- |
| `-i <seconds>` | Ping interval (`1`–`86400` seconds) |
| `-w <seconds>` | Ping timeout (`1`–`60` seconds) |
| `-minimized` | Start minimized |
| `-fullscreen` | Start directly in borderless Full Screen NOC mode |
| `-h` / `-?` | Show command line usage dialog |

Options accept `-`, `--`, or `/` prefixes (for example, `-fullscreen`, `--fullscreen`, or `/fullscreen`).

## Building from Source

### Requirements
- Windows 10/11 (targets `net10.0-windows7.0`)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### Development Build
```powershell
dotnet build vmPing-Neo\vmPing-Neo.csproj
```

### Self-Contained Single-File Release (No Runtime Required)
Run [`build-windows.bat`](build-windows.bat) from the repository root:

```cmd
build-windows.bat            REM Builds publish\win-x64\vmPing-Neo.exe (default)
build-windows.bat win-x86    REM Builds 32-bit executable
build-windows.bat win-arm64  REM Builds ARM64 executable
```

> **Optional seed configuration:** If you place a `vmPing-Neo.seed.xml` file at `vmPing-Neo\Configuration\vmPing-Neo.seed.xml` (git-ignored) before running `build-windows.bat`, it will be embedded as the default configuration used on first launch when no `vmPing-Neo.xml` exists yet.

## Configuration Storage

vmPing-Neo resolves its configuration file in the following order:
1. **Portable mode:** `vmPing-Neo.xml` (or legacy `vmPing.xml`) in the same folder as `vmPing-Neo.exe` (if present).
2. **Default mode:** `%APPDATA%\vmPing-Neo\vmPing-Neo.xml` (auto-created on startup; automatically migrates legacy `%APPDATA%\vmPing\vmPing.xml` or `%LOCALAPPDATA%\vmPing\vmPing.xml` if found).

You can inspect, edit, import, export, or reset the XML directly inside the app under **Options > Configuration**. Both `<vmping-neo>` (default for new files) and legacy `<vmping>` root elements are supported.

### Organizing Favorites with `<category>` Blocks

Favorites can group hosts using native `<category name="...">` elements (legacy `<host># Name</host>` entries remain fully compatible):

```xml
<favorite title="NOC Demo" columncount="3">
  <category name="WAN &amp; DNS Resolvers">
    <host>8.8.8.8</host>
    <host>1.0.0.1</host>
    <host>192.0.2.1</host>
  </category>
  <category name="Core Services">
    <host>1.0.0.1:443</host>
    <host>9.9.9.9</host>
    <host>208.67.222.222</host>
  </category>
</favorite>
```

### Configuring Cameras in `vmPing-Neo.xml`

Cameras can be managed directly through **+ Add > Camera host...** and **Manage cameras...** (or **Options > Cameras**), and are persisted in the `<cameras>` section of `vmPing-Neo.xml` (passwords are automatically obfuscated as `enc:...` on save; keep real credentials and host lists outside Git):

```xml
<cameras>
  <camera id="cam-room-a"
          name="Server Room A"
          enabled="true"
          mode="SnapshotHttp"
          preset="Intelbras"
          host="192.0.2.50"
          httpPort="80"
          rtspPort="554"
          channel="1"
          intervalSeconds="3"
          failureThreshold="3"
          alertOnDown="true"
          username="viewer"
          password="" />
  <camera id="cam-entry"
          name="Main Entrance"
          enabled="true"
          mode="Rtsp"
          preset="Intelbras"
          host="198.51.100.25"
          httpPort="80"
          rtspPort="554"
          channel="1"
          intervalSeconds="3"
          failureThreshold="3"
          alertOnDown="true"
          username="viewer"
          password="" />
</cameras>
```

## Additional Screenshots (Upstream Reference)

<details>
<summary>Classic Options & Popup Notification GIFs</summary>

##### Options
![Options Window](screenshots/vmPing-Options.gif)

##### Popup Notification
![Popup Notification](screenshots/vmPing-PopupNotification.gif)

</details>

## Changelog

### vmPing-Neo

- **IP Camera Monitoring (HTTP Snapshot + Embedded LibVLC RTSP + Unified Alerts):**
  - Added `<cameras>` XML persistence with obfuscated credentials, **Add / Edit Camera**, **Manage Cameras**, and **Options > Cameras** dialogs, plus dedicated `16:9` rotating camera pages (`CameraGridColumns`, `CameraGridRows`, `IsCameraPagesInRotationEnabled`, `CameraPageRotationIntervalSeconds`).
  - Added dual per-camera streaming modes: **Snapshot (HTTP)** with automatic HTTP Digest/Basic auth and live **RTSP** playback via embedded `LibVLCSharp` (`VideoLAN.LibVLC.Windows`) rendered into triple-buffered WPF `WriteableBitmap` frames (no `HwndHost` airspace glitches), with single-file self-extraction resolution (`NATIVE_DLL_SEARCH_DIRECTORIES` + matching-architecture VLC fallback), off-screen auto-pause, background RTSP health probing, automatic Intelbras `subtype=0` fallback, live RTSP frame preview on connection test, and 1-click **HD Zoom** (`CameraZoomWindow`).
  - Integrated camera outages with `DownAlertManager` (pulsing red card border respecting **Pulse Down Alerts**, automatic page jump to the offline camera page, unified repeating audio alarm and `Silence` control, Status History `F12` + popup + status file logging) and unified NOC footer counters including a clickable **`CAM`** status chip.
  - Streamlined the top toolbar into 4 grouped menus (**`+ Add`**, **`Stop all`**, **`Grid`**, **`View`**) alongside the overflow menu.
- **Full `vmPing-Neo` Branding & Seamless Legacy Migration:**
  - Renamed solution (`vmPing-Neo.sln`), project (`vmPing-Neo\vmPing-Neo.csproj`), executable (`vmPing-Neo.exe`), icon, assembly metadata, window titles, dialogs, email alerts, and status log (`vmPing-Neo-status.txt`).
  - Updated default configuration path to `%APPDATA%\vmPing-Neo\vmPing-Neo.xml` with automatic migration from legacy `%APPDATA%\vmPing\vmPing.xml` / `%LOCALAPPDATA%\vmPing\vmPing.xml`, portable fallback (`vmPing-Neo.xml` or `vmPing.xml`), and compatibility with both `<vmping-neo>` and `<vmping>` XML roots.
- **Categories, Customizable Header Styles & XML `<category>` Blocks:**
  - Added full-width category section headers in `ProbeGrid` with toolbar **Add category**, right-click **Add category above...**, and header actions (drag, add host, rename, remove keeping hosts).
  - Added 3 selectable category header styles (`Banner + Accent Bar`, `Bold Title + Thick Line`, `Minimal`) under **View > Category Style** and **Options > Appearance**, plus **1 Category per Page** mode (`CategoryHeaderStyle`, `IsOneCategoryPerPageEnabled`).
  - Added native `<category name="...">` serialization/parsing for favorites in XML and automatic reload of the active favorite when applying XML edits in **Options > Configuration**.
- **Paged Grid Rotation & Card Display Toggles:**
  - Added visual `8×8` **Grid** selector with quick presets, rotating pages (`PageRows`, `IsPageRotationEnabled`, `PageRotationIntervalSeconds`), footer pagination controls with per-page outage dots, and automatic jump to the affected page on host down (`IsJumpToDownPageEnabled`).
  - Added **Host IP Subtitle** (`IsHostIpVisible`), toggleable **Ping Log** (`IsPingLogVisible` for chart-only wallboards), toggleable **Individual Start/Stop Buttons** (`IsIndividualStartStopVisible` + right-click Start/Stop), balanced 50/50 chart/log split, and extra sparkline gridlines.
- **Bottom Status Summary Bar & Global UI Zoom:**
  - Added Grafana-style bottom status summary bar with availability bar, `UP/DOWN/WARN/IDLE` chips, `AVG/MAX` latency, packet loss %, clickable last alert, live clock, and footer Silence Alarm button.
  - Added global responsive UI zoom (`75%`–`180%`) across cards, sparklines, and status bar via top **Zoom** menu, **View > Zoom**, `Ctrl+Scroll`, `Ctrl++`/`Ctrl+-`/`Ctrl+0`, and **Options > Appearance**.
  - Persisted `IsStatusBarVisible` and `UiZoomPercent` in `vmPing-Neo.xml`.
- **Full Screen Mode, Responsive Cards & Outage Alerts:**
  - Added borderless Full Screen mode (`F11`, `Esc`, **View > Full Screen**, `-fullscreen`) with auto-hiding top menu bar.
  - Rebuilt card layout with elastic height distribution and responsive hostname font scaling so statistics and long aliases do not clip on dense NOC grids.
  - Added pulsing visual highlight around down host tiles (`IsDownPulseAnimationEnabled`) and centralized repeating audio alarm (`IsAudioDownRepeatEnabled`, `AudioDownRepeatIntervalSeconds`) with quick silencing (`Ctrl+M`).
  - Added [`build-windows.bat`](build-windows.bat) for single-file self-contained Windows releases.
- **AppData Auto-Configuration & Built-In XML Editor:**
  - Auto-created `%APPDATA%\vmPing-Neo\vmPing-Neo.xml` on startup with automatic migration from legacy `vmPing.xml` locations and optional embedded seed support.
  - Added **Options > Configuration** tab with live XML editor, apply/reload, import/export, open folder, and restore defaults.
- **.NET 10 Migration & Visual Modernization:**
  - Migrated project to `.NET 10` (`net10.0-windows7.0`).
  - Added live latency sparklines (`LatencySparkline`), modern card styling, and new themes (`NocSlate`, `Nord`, `Emerald`, `HighContrast`, alongside `System`, `Light`, and `Dark`).

<details>
<summary>Upstream vmPing History (1.3.14 – 1.4.1)</summary>

### Version 1.4.1
- Favorites can now be organized into groups.
  - Each group shows as a submenu in the Favorites menu.
  - Choose a group when saving or editing a favorite.
  - In Manage Favorites, drag favorites between groups, or right-click a group to rename or remove it.
- Redesigned the Manage Favorites window.
  - Edit favorites directly in the window, without opening another window.
- 'Create New Favorite Set' is renamed to 'Save as Favorite', and only asks for a name and group.
- The New Alias and Edit Alias windows are combined into one window.
  - Aliases can be removed from the alias window.
- Ping output and status change logs now use one log folder. Status changes are logged to `vmPing-status.txt`. Existing log settings are carried over.
- The log folder is checked for write access when saving options.
- The log folder Browse button now uses the modern Windows folder picker.
- The default ping data now matches Windows ping (32 bytes). This fixes timeouts with devices that don't reply to the previous 33-byte pings (#101).
- Packet size and custom packet data are now saved as separate options. Packet settings from earlier versions are reset to the default.
- The Multi-Input window now supports `# labels`.
- Favorite and group names with underscores now show correctly in the Favorites menu.
- Fixed: Saving options with a packet size other than 33 failed and could corrupt the configuration file.
- The configuration file is now saved safely. If a save fails, the existing file is left unchanged.

### Version 1.4.0
- Choose a probe type by typing `/` in an empty hostname box (Ping, DNS lookup, Traceroute).
- New high latency detection. Access via Options > General.
  - Fixed mode: alert when latency is at or above your set threshold.
  - Dynamic mode: alert when latency goes up by your set threshold from the host's lowest reply time.
- New startup options for window size and position (remember or fixed). Access via Options > Startup.
- New startup option to start minimized. Access via Options > Startup or cli argument `-minimized` or `/minimized`.
- Probe output text can now be selected and copied.
- Aliases now show in place of the hostname.
- Probes show a grip icon and move live while you drag them.
- Favorites can name hosts: `10.0.0.1 # core switch` shows "core switch" in place of the address.
- Comments in favorites (lines starting with `#`) now show as labels instead of probes.
- New option to always show the tray icon.
- Change minimum required .NET framework from 4.5 to 4.7.2.
- Opening the multi-input window automatically selects all text.
- The default TTL is now 128, to match Windows.
- The `D/` and `T/` hostname prefixes have been replaced by the `/` probe type menu.
- Window titles no longer add " - vmPing".
- The alias color options have been removed.
- Windows now open centered over the main window and stay fully on screen.
- Changing a startup option automatically checks "Save as vmPing defaults".
- Email sending is now async (it won't pause the app while sending).
- 'Input Addresses' is renamed to 'Multi-Input'.
- 'Favorite Sets' is renamed to 'Favorites'.
- TCP probes now use the ping timeout setting.
- Selecting a host from the Aliases menu now uses the correct host and respects the column count.
- Alias lookups are no longer case sensitive.
- Options are all checked before any are saved rather than during save.
- Invalid values in the configuration file are skipped instead of causing errors.
- Don't Fragment is now off by default.
- Ping intervals over 24 hours are rejected.
- Fixed an error when exporting the status history failed.
- Fixed the statistics color for indeterminate status.

### Version 1.3.23
- Fix: Force software rendering. This should fix high GPU usage on some video cards.
- Fix: Loading a favorite on startup was not using the column count for the favorite.
- Fix: Scroll indicator icon would unnecessarily display when the window was resized to small dimensions.
- The position and size of the status history window is now remembered rather than resetting each time it's opened.
- Switch to using SnapToDevicePixels on the main window.
- Removed gaps when hovering mouse between menu buttons (Add Host, Columns, Start/Stop All). Removed gap from right edge of main menu button.
- Some of the menu headers have been renamed on the options screen.

### Version 1.3.21
- Automatic scrolling pauses when scrolling up in a ping window and resumes at the bottom.
- Added *always on top*, *minimize to tray*, and *exit to tray* options.
- Aliases included when logging status changes to a text file.
- Visual refinements to alerts, menus, and windows.

### Version 1.3.19
- Added CSV/tab/space export and clear filter button to the Status History window.
- Auto-scrolling pauses while holding the scrollbar.

### Version 1.3.18
- Performance and crash fixes (#70, #72); popup notification scaling (#67); SSL/TLS option for email notifications (#73).

### Version 1.3.17
- Windows XP/7 Status History fix; Status History filters; continuous pinging on network errors; code signing.

### Version 1.3.16
- CLI precedence over startup config; Status History window (`F12`); slimmer scrollbars and updated control styles.

### Version 1.3.15
- Startup mode configuration; regional date/time formatting.

### Version 1.3.14
- Portable mode support (`vmPing.xml` next to `vmPing.exe`); refreshed traceroute window.

</details>

## Credits & License

vmPing-Neo is based on [vmPing](https://github.com/R-Smith/vmPing) created by Ryan Smith. See [`LICENSE`](LICENSE) for license details.

If you would like to support the original upstream project:
[![Donate to upstream vmPing using PayPal](https://img.shields.io/badge/Donate-PayPal-green.svg?style=flat)](https://paypal.me/SmithRyn/15)
[![Join the upstream Discord chat](https://img.shields.io/discord/817276291262447697.svg?style=flat)](https://discord.gg/Guf66Zk6US)
