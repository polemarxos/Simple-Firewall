<p align="center"><img src="docs/icon.png" alt="Simple Firewall icon" width="128"></p>

# Simple Firewall

[![Build](https://github.com/polemarxos/Simple-Firewall/actions/workflows/build.yml/badge.svg)](https://github.com/polemarxos/Simple-Firewall/actions/workflows/build.yml)
[![Latest release](https://img.shields.io/github/v/release/polemarxos/Simple-Firewall)](https://github.com/polemarxos/Simple-Firewall/releases/latest)

A friendly desktop front-end for the **Windows 11 / Windows 10 firewall**, written in VB.NET (.NET 10, WinForms).
Allow or block **incoming and outgoing connections per application**, get asked when a new app connects, and see
what your PC is talking to.

> **Status: early / experimental.** Use it on a test machine or VM first. A wrong rule can cut your network
> (see [Recovering from a lockout](#recovering-from-a-lockout)). No warranty.

## Screenshots

![Rules: one row per application with Incoming and Outgoing columns](docs/screenshots/rules.png)

| Data usage per app | Settings |
|---|---|
| ![Data usage tab with traffic chart](docs/screenshots/data-usage.png) | ![Settings window](docs/screenshots/settings.png) |

## Features

- **Rules** - allow or block programs, Windows services and Microsoft Store apps, incoming and/or outgoing.
  One row per application with separate *Incoming* and *Outgoing* columns; the same program in several folders is grouped.
  Switch a rule between Allow and Block with one click, enable/disable it, make it temporary
  (15 minutes, 1 hour, 24 hours, until the app closes), import/export your rules as JSON, and
  **remove the rules of applications that are no longer installed** ("Remove missing apps").
- **Rule backups** - your rules are saved automatically once a day and before every risky change (import, delete,
  removing missing apps, restore, update). **Backups...** lists them and restores any of them with one click
  (your current rules are backed up first, so a restore can be undone).
- **Connection popups** - a non-modal toast appears when an app without a rule connects. Several new apps that
  appear together are grouped into one toast. Shows the **publisher, Authenticode signature status and SHA-256**
  of the program, with a VirusTotal lookup link.
  - *Notify mode* (default): everything allowed by default, you decide about each new app.
  - *Strict mode*: outgoing blocked by default, you allow what you need.
  - Optional **auto-allow of Microsoft-signed apps** (outgoing only, and only from the Windows and Program Files
    folders; risky tools such as PowerShell or certutil are excluded, also when renamed).
- **Watches allowed programs** - if an allowed program file is replaced, an update signed by the same publisher is
  accepted silently; a different publisher, a missing or broken signature (and, optionally, a changed unsigned
  program) is blocked and you are asked again.
- **Self-healing rules** - if another program deletes or changes the rules Simple Firewall manages, they are put back.
  - Optional timeout with a default action.
- **Connections tab** - live list of connections with reverse-DNS host names and a saved history (CSV export).
  Recording is **off by default**; while it is off nothing is listed or written to `connections.csv`.
- **Data usage tab** - bytes downloaded/uploaded per app (last hour, 7 days, 30 days) with charts.
- **Lockdown** - optionally keep *all* network traffic blocked whenever Simple Firewall is not running
  (boot, crash, shutdown), using a small Windows service as a guard.
- **Tray icon shows the state** - grey with a red slash when the firewall is off, an amber dot while a popup waits.
- **Start with Windows** (minimised to the tray), light / dark / system theme, installer.
- **Updates** - checks the GitHub releases of this repository and can install new versions
  (see [Updates](#updates)).

## How it works (and what it can't do)

Simple Firewall does **not** filter packets itself. It creates, edits and removes rules in the built-in
**Windows Defender Firewall** through its COM API, so your rules keep working even when the app is closed.

- Popups are driven by the Windows *Filtering Platform* audit events (event IDs 5156/5157). Windows reports a
  connection **after** it was allowed or dropped, so the **first connection attempt of a new app is not held**
  while you decide. In Strict mode it fails and works once you click Allow. Holding a connection needs a signed
  kernel driver, which this project does not have.
- Data usage uses ETW kernel network tracing (the `Microsoft.Diagnostics.Tracing.TraceEvent` library).
- It needs **administrator rights** (the app manifest requests them).

## Requirements

- Windows 10 or 11, **64-bit**
- Administrator rights
- To build: [.NET 10 SDK](https://dotnet.microsoft.com/download)
- To build the installer (optional): [Inno Setup](https://jrsoftware.org/isdl.php) 7 or 6

## Install

**Option 1 - installer.** Download `SimpleFirewall-Setup-x.y.z.exe` from the
[Releases](../../releases) page. Installing to *Program Files* is required for *Start with Windows* and *Lockdown*.

**Option 2 - standalone exe.** Download the zip from Releases and run `SimpleFirewall.exe`
(no .NET installation needed). Start with Windows and Lockdown are disabled unless the exe is in
`C:\Program Files\...` (see [Security notes](#security-notes)).

**Option 3 - build from source.**

```bat
git clone https://github.com/polemarxos/Simple-Firewall.git
cd Simple-Firewall
build-installer.bat
```

`build-installer.bat` publishes a self-contained single-file `publish\SimpleFirewall.exe` and, if Inno Setup is
installed, builds `installer-output\SimpleFirewall-Setup-x.y.z.exe`. Options: `fd` (framework-dependent) or
`folder` (not single-file).

Run the tests (they don't need Windows or administrator rights, so they also run on Linux):

```bat
dotnet test tests/SimpleFirewall.Tests/SimpleFirewall.Tests.vbproj
```

To just run it during development (from an **administrator** terminal):

```bat
dotnet run --project SimpleFirewall
```

> Windows SmartScreen or your antivirus may warn about the unsigned exe: it is a program that changes firewall
> rules, registers a service and starts with administrator rights. Review the source and build it yourself if in
> doubt.

## Quick start

1. Start the app (it asks for administrator rights).
2. **Rules** tab: *+ Add rule* to block or allow a program, or use the popups:
3. Leave **Connection popups** on *Notify* and use your PC normally. Allow/Block each app when the toast appears.
   Optionally tick *Auto-allow Microsoft-signed apps* in **Settings**.
4. When your everyday apps have rules, try *Strict* mode.
5. Closing the window hides it to the tray. Use the tray icon -> *Exit* to quit.

## Updates

Simple Firewall checks the [Releases](https://github.com/polemarxos/Simple-Firewall/releases) of this repository
20 seconds after it starts and then every 6 hours (Settings -> *Updates*, or tray icon -> *Check for updates*).
When a newer version exists, a link appears in the status bar.

- **Installed with the setup program:** the setup is downloaded and run silently, then the app restarts.
- **Standalone exe:** the new exe is downloaded and swapped in after the app closes, then it restarts.
- **Verification:** only `https://github.com` downloads are accepted and the file must match the SHA-256 published
  with the release (GitHub's asset digest or `SHA256SUMS.txt`). Without a published checksum the update is never
  installed automatically; you are asked first.
- **Install without asking** is optional (Settings) and off by default.
- Development builds (`dotnet run`) never replace themselves.

### Publishing a release (maintainers)

Releases are made **automatically** by GitHub Actions (`.github/workflows/build.yml`):

1. Change the code and raise `<Version>` in `SimpleFirewall/SimpleFirewall.vbproj`
   (patch for fixes, e.g. 2.1.3 -> 2.1.4; minor for new features). Add a line to `CHANGELOG.md`.
2. Push to `main`. The workflow builds the standalone zip and the installer, writes `SHA256SUMS.txt`, and - because
   that version has no release yet - creates the release `x.y.z` with all three files attached.
3. Installed copies find the new release and update themselves.

Pushes that keep the same `<Version>` only build (nothing is released twice). You can also release by hand from
**Actions -> Build -> Run workflow** (the *create_release* box) or by pushing a tag such as `v2.2.0`.
The version must always be higher than the previous one. Pre-releases are offered to users too.

NuGet package versions are pinned in `SimpleFirewall/packages.lock.json` and CI restores in locked mode. After
changing packages, regenerate it with `dotnet restore SimpleFirewall/SimpleFirewall.vbproj -r win-x64 --force-evaluate`
(the `-r win-x64` matters) and commit it. Dependabot proposes package and action updates.

## Recovering from a lockout

Strict mode and Lockdown can block your network if misconfigured.

- Switch **Connection popups** back to *Notify* (it restores the original outbound default), or in an administrator terminal:

  ```bat
  netsh advfirewall set allprofiles firewallpolicy blockinbound,allowoutbound
  netsh advfirewall firewall delete rule name="VBFW Lockdown (Outbound)"
  netsh advfirewall firewall delete rule name="VBFW Lockdown (Inbound)"
  sc stop SimpleFirewallGuard
  sc delete SimpleFirewallGuard
  ```

- Starting the app lifts the lockdown rules immediately.

## Where data is stored

| What | Where |
|---|---|
| Settings, connection history, usage data, log | `%AppData%\SimpleFirewall\` (`settings.json`, `connections.csv`, `usage.json`, `app.log`) |
| Rule backups (newest 30) | `%ProgramData%\SimpleFirewall\backups\rules-<date>-<reason>.json` |
| Lockdown marker (read by the guard service) | `%ProgramData%\SimpleFirewall\lockdown.on` |
| Firewall rules | Windows Defender Firewall, group `SimpleFirewall (VB)`; lockdown rules: group `SimpleFirewall Lockdown` |

## Command-line switches

| Switch | Purpose |
|---|---|
| `--tray` | start hidden in the tray (used by the sign-in task) |
| `--service` | run as the lockdown guard service (used by the Service Control Manager) |
| `--enable-startup` | create the sign-in task (used by the installer) |
| `--uninstall` | remove task + service + lockdown rules (used by the uninstaller) |
| `--remove-rules` | delete every rule created by Simple Firewall |

## Security notes

See [SECURITY.md](SECURITY.md) for what is and is not protected.

- Settings and downloaded updates are stored in `%ProgramData%\SimpleFirewall` (administrators only).
- Other programs that turn the firewall off or change our rules trigger a warning (Settings -> *Alert me when...*),
  and changed or deleted rules are put back (Settings -> *Undo rule changes made by other programs*).
- Rules follow the program's path. Allowed programs are therefore watched: when the file changes, its publisher and
  signature are compared with what you allowed (records in `%ProgramData%\SimpleFirewall\exe-identities.json`).
- The running process is protected against ordinary termination/injection by administrators (use the tray menu
  -> *Exit*, or Task Manager). Start with `--no-hardening` when debugging.

- The program runs elevated and can install a scheduled task and a service. To prevent privilege escalation,
  those features are only set up when the exe lives in **Program Files** or **Windows** (folders that standard users
  cannot modify).
- The Microsoft-signed auto-allow relies on a *valid* Authenticode signature whose certificate names
  "Microsoft Corporation" (checked with Windows' WinVerifyTrust). Someone who can install their own trusted root
  certificate could fake that. Windows tools that malware abuses are recognised by the original name stored inside
  the file, so a renamed copy (for example `certutil.exe` saved as `update.exe`) still asks, and a Microsoft-signed
  file outside Windows / Program Files always asks.
- **Checking a download:** every release file has GitHub build provenance, a signed record that it was built by this
  repository's workflow from a specific commit. With the [GitHub CLI](https://cli.github.com/):
  `gh attestation verify SimpleFirewall-Setup-x.y.z.exe -R polemarxos/Simple-Firewall`
- The build uses GitHub Actions pinned to exact commits, a locked NuGet restore and least-privilege permissions.
- Please report vulnerabilities privately - see [SECURITY.md](SECURITY.md).

## Project layout

```
SimpleFirewall/        VB.NET WinForms project
  FirewallManager.vb     Windows Firewall COM wrapper (rules, lockdown, cache, import/export)
  ConnectionMonitor.vb   Security-log (5156/5157) watcher for popups and history
  ToastForm.vb           grouped, non-modal toast
  FileTrust.vb           publisher / signature / SHA-256 check
  Authenticode.vb        signature check with WinVerifyTrust (embedded and catalog signatures)
  ExeGuard.vb            watches allowed program files for replacement
  UsageTracker.vb        ETW data usage
  GuardService.vb        lockdown guard service
  StartupManager.vb      sign-in task + guard service installation
  RuleBackups.vb         automatic rule backups and restore
  Updater.vb             update check, download, checksum, install
  MainForm.vb, *Page.vb, *Dialog.vb, Ui*.vb   user interface
tests/                 automated tests (xUnit), run by every GitHub build
installer/             Inno Setup script
.github/workflows/     build, tests + automatic release
docs/                  icon and screenshots for this README
tools/make_icons.py    draws app.ico and the tray icons (python, cairocffi, Pillow)
build-installer.bat    publish + installer build
```

## Contributing

Issues and pull requests are welcome. When reporting a bug please include your Windows version, how you installed
the app and the relevant part of `%AppData%\SimpleFirewall\app.log` (Settings -> *Open log folder*).

## License

[MIT](LICENSE). Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
