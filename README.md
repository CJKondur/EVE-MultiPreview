<div align="center">

# EVE MultiPreview

**See every EVE client at once, and jump to the one that needs you.**

[![Latest release](https://img.shields.io/github/v/release/CJKondur/EVE-MultiPreview?label=release)](https://github.com/CJKondur/EVE-MultiPreview/releases/latest) [![Downloads](https://img.shields.io/github/downloads/CJKondur/EVE-MultiPreview/total)](https://github.com/CJKondur/EVE-MultiPreview/releases) [![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE) ![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6) ![Linux preview](https://img.shields.io/badge/Linux-preview-FCC624)

### [⬇ Download the latest release](https://github.com/CJKondur/EVE-MultiPreview/releases/latest)

</div>

<!-- Screenshot idea: a few live thumbnails with an alert border and a toast, beside the settings window. -->

EVE MultiPreview is a free app for players who run several EVE Online clients. It shows a live thumbnail of every client, switches between them with a click or a hotkey, and tells you when something happens in a client you aren't looking at: you're under attack, scrammed, decloaked, your cargo is full.

- **Free, forever.** No account, no ads, no telemetry. MIT licensed.
- **One file.** No installer and no .NET to install; it carries everything it needs.
- **Plays fair.** One key press is one action in one client. See [Fair play](#fair-play).

---

## Contents

- [Install](#install)
- [Getting started](#getting-started)
- [Features](#features)
- [Windows and Linux](#windows-and-linux)
- [Fair play](#fair-play)
- [Privacy](#privacy)
- [Settings, updates and uninstalling](#settings-updates-and-uninstalling)
- [Troubleshooting and bug reports](#troubleshooting-and-bug-reports)
- [Building from source](#building-from-source)
- [License and credits](#license-and-credits)

---

## Install

### Windows

Needs 64-bit Windows 10 (version 2004 or later) or Windows 11.

1. Download **`EVE.MultiPreview.exe`** from the [latest release](https://github.com/CJKondur/EVE-MultiPreview/releases/latest).
2. Put it in a folder of its own, for example `C:\Games\EVE MultiPreview\`.
3. Run it. The exe isn't code-signed yet, so Windows SmartScreen may warn the first time: click **More info → Run anyway**.

Coming from **EVE-O Preview** or **EVE-X-Preview**? On first start MultiPreview finds their settings and imports them.

### Linux (preview)

For EVE under Proton/Steam. Needs 64-bit Linux with X11, or XWayland on a Wayland desktop.

```bash
tar -xzf EVE.MultiPreview-linux-x64.tar.gz
./eve-multipreview/eve-multipreview
```

The archive holds one self-contained program and a `.desktop` entry. It uses the same settings format as the Windows app and can import a Windows settings file. See [Windows and Linux](#windows-and-linux) for what differs.

Optional tools it uses when installed: `pactl` (per-client volume), `notify-send` (desktop notifications), `systemd-inhibit` (keep the screen awake), `xdg-open` (links and folders).

---

## Getting started

1. **Setup wizard** (Windows): on first start, pick a thumbnail size preset (Dual monitor, Multi-box or Fleet), a look, and optionally a hotkey for each character and keys to cycle the character-select screen.
2. **Log your clients in.** Each one gets a live thumbnail. Click a thumbnail to bring that client to the front; drag it to move it.
3. **Open Settings** from the tray icon. **Simple** mode shows one Home page with what most players need: client tiles, group keys, next/previous client, thumbnail size, the four most-used alerts and an alert sound. Switch to **All settings** for everything else.
4. **Stuck?** Every settings page has a *Help for this page* pane, and **Ctrl+F** searches all settings by name.

The tray menu has the quick toggles: pause hotkeys, do not disturb, focus mode, streamer mode, lock positions, hide thumbnails, click-through, and saving or restoring client window positions.

---

## Features

### See all your clients

- **Live thumbnails** of every client, plus optional second thumbnails and **crop windows** that show one part of a client (a crop can also replace that client's thumbnail).
- **Text on thumbnails:** character name, your own label, solar system, session timer, CPU / memory / GPU use, or your own template.
- **Borders** for the active client, per group or per character, and marks for clients that are not logged in, frozen or disconnected.
- **Name bar:** a row of character buttons instead of thumbnails, with a live preview on hover.
- **Focus mode:** show only one group's thumbnails.
- **Right-click a thumbnail** to open the character's system or jump range on Dotlan, or the character on zKillboard or EveWho.
- **Low-GPU modes:** still pictures, or thumbnails that freeze while EVE is in the background.

### Switch fast

- **Hotkeys** per character, per group and for all clients, on keyboard keys, mouse buttons, media keys and F13–F24. Hold a cycle key to keep cycling.
- **Cycle order** you set yourself, plus filters: same system only, unseen alerts only, skip muted characters.
- **Back to the previous client**, jump to the last alert, a quick-switch wheel and a command palette.
- **Game pad switching** and **character-select cycling**.
- Hotkeys stay hidden from EVE. A hotkey cheat sheet shows what's bound, and a list shows any keys another program has already taken.

### Alerts

Read from EVE's own chat and game logs, so they work for every client, not just the one in front.

- **24 events**, including under attack, warp scrambled, decloaked, neutralized, jammed, reps stopped, left behind, fleet invite, cargo full, asteroid depleted and client not responding.
- **Three severities** (critical, warning, info), each with its own colour, thumbnail border, badge and text.
- **Sounds:** your own files or built-in tones, per group if you like. Also spoken alerts, Windows notifications, and **Discord webhooks** to get alerts on your phone.
- **Alert hub** with toasts, enlarge-on-alert, repeating critical alerts, snooze, do not disturb and quiet hours.
- **Custom rules** that match game-log or chat-channel text, with a regex tester.
- **PVE mode** ignores NPC aggression.
- **Alert history** kept on your PC, with CSV export.
- **Downtime countdown** in the tray, with warnings 15 and 5 minutes before 11:00 UTC.

### Stats and session tools

- **Stats overlay:** damage, logistics, mining and ratting (including ISK per hour), with optional CSV logging.
- **Fleet board** (Windows): every character's system, time in system, session length, last alert, CPU and memory in one table.
- **Session reports** (Windows): per-day tables and charts of active time, bounties, mining, damage and reps.

### Layouts and profiles

- **Drag, snap, align and lock** thumbnails, with undo/redo. Save layouts, including one per monitor setup that loads itself when your monitors change.
- **Share codes** for layouts and looks, to swap with corpmates.
- **Profiles** with their own hotkeys, or switched automatically by who is logged in.
- **Client windows:** save and restore positions, snap clients to slots, and set per-client game volume.
- **Copy EVE's settings** (overview, window layout, chat channels) between characters and accounts, with backups.

### Performance

- **Background priority** (Windows): clients you aren't looking at drop to below-normal CPU priority, while a client under fire keeps full speed. Optionally pin each character to its own CPU core.
- **Background frame-rate limits** through RTSS (Windows).
- **Low-GPU quick setup:** one button for the lightest thumbnail settings.

### Stream Deck and other programs

- **Stream Deck plugin** (Windows), packed inside the exe; install it from *Settings → App settings → General → Commands for buttons*. Live keys show which client is in front, per-character alert keys use EVE icons, and slot keys fill with your running characters.
- **Command-line commands** for AutoHotkey, Touch Portal and shortcuts (`--focus "Character"`, `--cycle "Group"` and more), once you turn on *Take commands from other programs*. They go over a local pipe that only programs of your own Windows account can open, and a program asking to connect (like the Stream Deck plugin) gets an Allow/Deny prompt.

### The app

- **12 looks** and **9 languages** (English, German, French, Spanish, Italian, Russian, Japanese, Korean, Chinese). High-contrast themes and Windows light/dark are supported.
- **Streamer mode** hides character names, labels and systems everywhere MultiPreview draws them.
- **Settings backups**, export/import, and a *Recently changed* list that undoes any of your last 20 changes.
- **Updates in one click** from GitHub (see [Updates](#updates)).
- **Bug reports** you read before you save them (see [Troubleshooting](#troubleshooting-and-bug-reports)).
- **Keep the PC awake** while EVE runs.

---

## Windows and Linux

Most of the app is shared: settings, alerts, profiles, hotkeys and the settings pages. These parts are Windows-only and hidden in the Linux app:

| Windows only | Why |
|---|---|
| Setup wizard | Not built for Linux yet; set up from Settings instead. |
| Fleet board, session reports | Not ported yet. |
| Game pad switching | Uses Windows XInput. |
| Background CPU priority and core pinning, RTSS frame limits | Windows process and RTSS APIs. |
| Stream Deck plugin | Stream Deck has no Linux app. |
| Windows notifications, DWM thumbnails | Linux uses `notify-send` and draws thumbnails from the X server. |
| The held-key options in [Fair play](#fair-play) | Windows input APIs. |

---

## Fair play

MultiPreview works like EVE-O Preview and EVE-X-Preview: it **shows and switches windows**. One key press is one action in one client, and you cycle through your clients yourself.

- It does **not** broadcast input to several clients.
- It does **not** read the game's memory or touch the client. Alerts come from the chat and game log files EVE writes to your Documents folder.
- Two options carry a key you are holding (a modifier, or a held key) into the next client when you switch. Both are **off** unless you turn them on.

CCP has not endorsed MultiPreview. You are responsible for how you use it under the [EVE Online EULA](https://www.eveonline.com/eula).

---

## Privacy

No telemetry, no account, no analytics. MultiPreview itself connects to these and nothing else:

| Connects to | When |
|---|---|
| `api.github.com`, `github.com` | Checking for updates (at startup, unless you turn that off) and downloading one you accept. |
| `esi.evetech.net` (EVE's public API) | Only when you press *Fetch names* to look up character names for EVE settings files. No login. |
| `discord.com` | Only if you set up a Discord webhook for alerts. |

Dotlan, zKillboard and EveWho links open in your own browser; the app doesn't contact them.

---

## Settings, updates and uninstalling

### Where settings live

| | Location |
|---|---|
| Windows | `%APPDATA%\EVE MultiPreview\` |
| Linux | `~/.config/EVE MultiPreview/` |

That folder holds your settings, saved layouts, backups, logs and alert history. **Portable mode:** put an empty file named `portable.txt` next to the exe (or the Linux program) and everything is stored beside it instead.

### Updates

MultiPreview checks GitHub for a new release and installs it in one click. The download is checked against the SHA-256 checksum GitHub publishes for it; if GitHub has no checksum for that file, the app tells you and installs only if you confirm.

### Uninstalling

*Settings → App settings → About & updates* has a clean uninstall that removes the app's settings and data. Or close the app and delete the exe and the settings folder above.

---

## Troubleshooting and bug reports

- **Hotkeys do nothing while a certain window is in front:** Windows doesn't let a normal app read keys aimed at a program running as administrator. Clicks on thumbnails still work; the tray shows a note when this happens.
- **A hotkey never fires:** another program has probably taken it. *Settings → Clients → Hotkeys & switching* lists keys other programs own.
- **Alerts don't fire:** check that EVE's chat and game logs are enabled in the EVE client (*Esc → General Settings → Log Chat to File*), and that the event is on under *Settings → Alerts → Events*.

**Reporting a bug:** *Settings → App settings → Diagnostics → Create bug report* makes a zip (version, Windows, monitors, settings, the end of each log). You see exactly what's in it before you save it, and MultiPreview sends nothing itself. Your Windows user name, PC name and webhook addresses are always removed and your character names are hidden by default, but **names it doesn't know, such as other players in your logs, are left in**, so read it before you share it. Then [open an issue](https://github.com/CJKondur/EVE-MultiPreview/issues) and attach it.

---

## Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (10.0.100 or later). The Windows and Linux apps are two projects in this repository; most code (settings, alerts, profiles, settings pages) is shared, and each project adds its own platform layer.

| App | Project | Build on | UI |
|---|---|---|---|
| Windows | `EveMultiPreview.csproj` | Windows | WPF + WinForms; thumbnails via the DWM Thumbnail API |
| Linux | `Linux/EveMultiPreview.Linux.csproj` | Linux or Windows (always produces linux-x64) | [Avalonia](https://avaloniaui.net/); thumbnails via X Composite and XRender |

### Windows

```powershell
git clone https://github.com/CJKondur/EVE-MultiPreview.git
cd EVE-MultiPreview
dotnet build EveMultiPreview.csproj -c Release     # development build
dotnet publish EveMultiPreview.csproj -c Release   # self-contained single-file exe
```

`publish` writes to `..\EVE-MultiPreview-Release\` (outside the repository); add `-o <folder>` to change it. A test build shares `%APPDATA%\EVE MultiPreview` with your normal copy unless you put `portable.txt` beside it first.

### Linux

```bash
git clone https://github.com/CJKondur/EVE-MultiPreview.git
cd EVE-MultiPreview
dotnet publish Linux/EveMultiPreview.Linux.csproj -c Release -o publish-linux \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
./publish-linux/eve-multipreview
```

The result is one self-contained file that needs no .NET on the machine that runs it. `eve-multipreview --help` lists the commands other programs can send it.

---

## License and credits

MIT License, © 2026 CJ Kondur. See [LICENSE](LICENSE).

A ground-up rewrite inspired by **EVE-O Preview** by [Phrynohyas](https://github.com/Phrynohyas/eve-o-preview) and **EVE-X-Preview** by [g0nzo83](https://github.com/g0nzo83), both MIT.

Typefaces (Barlow, IBM Plex Sans, IBM Plex Mono, Figtree, Rubik, Overpass, Overpass Mono, Saira, Saira Condensed, DM Sans, Archivo) are used unchanged under the SIL Open Font License 1.1.

Icons: EVE Online Image Export Collection, (c) CCP hf. (c) 2014 CCP hf. All rights reserved. "EVE", "EVE Online", "CCP", and all related logos and images are trademarks or registered trademarks of CCP hf. EVE MultiPreview is not made or endorsed by CCP. This material is used with limited permission of CCP Games. No official affiliation or endorsement by CCP Games is stated or implied.
