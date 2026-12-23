<p align="center"><img src="docs/icon.png" alt="Simple Firewall icon" width="128"></p>

# Simple Firewall

[![Build](https://github.com/polemarxos/Simple-Firewall/actions/workflows/build.yml/badge.svg)](https://github.com/polemarxos/Simple-Firewall/actions/workflows/build.yml)
[![Latest release](https://img.shields.io/github/v/release/polemarxos/Simple-Firewall)](https://github.com/polemarxos/Simple-Firewall/releases/latest)

Simple Firewall is a small Windows app that makes the built-in Windows Firewall easier to live with. You decide per
program what may go online, you get a popup when something new tries to connect, and you can see which apps use your
connection and how much. It can also show the devices on your home network and tell you when a new one joins.
Written in VB.NET (.NET 10, WinForms) for Windows 10 and 11.

It's still young. Try it on a spare PC or a VM first: a wrong rule can cut you off from the network (see
[Recovering from a lockout](#recovering-from-a-lockout)). No warranty.

## Screenshots

![Rules tab](docs/screenshots/rules.png)

| Data usage | Settings |
|---|---|
| ![Data usage tab](docs/screenshots/data-usage.png) | ![Settings window](docs/screenshots/settings.png) |

![LAN tab](docs/screenshots/lan.png)

## What it does

### Rules

Allow or block programs, Windows services and Store apps, for incoming and outgoing traffic separately. Each program
gets one row with an Incoming and an Outgoing column, and the same program found in several folders is grouped under
one row. Double-click a cell to switch it between Allow and Block. Rules can be temporary (15 minutes, 1 hour,
24 hours, or until you close the app), and you can export them to a JSON file and import them on another PC.

*Remove missing apps* finds rules for programs that are no longer installed and lets you clean them up.

### Popups

When a program without a rule connects, a small popup appears in the corner. It doesn't steal focus, and several new
programs that show up at once share one popup. It shows the publisher, whether the file is properly signed, its
SHA-256 and a VirusTotal link, so you can make an informed choice.

There are two modes:

- **Notify** (default): everything is allowed until you decide otherwise.
- **Strict**: outgoing traffic is blocked unless you allowed it.

You can set what happens when you don't answer a popup in time, and you can let Microsoft-signed programs through
automatically (outgoing only). That auto-allow is careful on purpose: it only applies to programs inside the Windows
and Program Files folders, and tools that malware likes to abuse (PowerShell, cmd, certutil, mshta, rundll32 and
others) always ask, even when someone renames them.

Some Microsoft programs run from a new Temp folder every time (Visual Studio's BackgroundDownload.exe, for example),
so they would ask on every run. When you allow one of these with *Always*, Simple Firewall remembers it and lets later
copies through, as long as they have the same name and a valid Microsoft signature (the popup says so for these
apps). Their rules expire after a day so
the list doesn't fill up with old Temp folders. *Forget remembered apps* in Settings clears the list.

*Block risky tools...* (next to *+ Add rule*) blocks internet access for the Windows tools malware likes
to use: PowerShell, certutil, mshta, regsvr32, rundll32, the script hosts and a few more. It only lists the ones on
your PC, and tools people use on purpose (curl, ssh, msiexec) start unticked.

### Allowed programs are watched

Rules in Windows Firewall follow the program's path. If something replaces an allowed program with another file,
the new file would get the same access. Simple Firewall remembers who signed each allowed program, and when the file
changes it compares:

- Same publisher (a normal update of Chrome, Discord, Steam and so on): accepted, no popup.
- A different publisher, or a signature that is missing or broken: the program is blocked and you are asked again.
- Unsigned programs can't be told apart from a swapped file, so you are asked about those too. You can turn this
  off in Settings if one of your unsigned tools updates often.
- The block covers both directions the program was allowed in, and your answer to the popup applies to both, so
  a program that accepts incoming connections (a server, a phone app's PC side) works again once you allow it.

### Protection against other programs

If another program turns the firewall off or touches the rules Simple Firewall manages, you get a warning, and the
rules are put back the way they were. If you edit these rules yourself in the Windows Firewall console, turn off
*Undo rule changes made by other programs* in Settings first.

Simple Firewall always lets itself online, so update checks work even in Strict mode. That rule is kept out of the
list, and it's tied to the app's own file. Two checks keep it from being abused: shortly after starting, the app
compares its own exe with the checksum published for that version on GitHub, and it keeps an eye on connections
coming from its own file. If the exe doesn't match the release, or another program runs from the same file location
and goes online, the rule is removed and you're warned.

Ending Simple Firewall doesn't get an attacker far either. Normal programs can't stop it at all (it runs as
administrator), and even administrator tools like `taskkill /F` are refused. Tools that use Windows' debug privilege,
such as Task Manager run as administrator, can still end it; nothing outside a Microsoft-signed antivirus driver can
prevent that. So if it is closed any way other than *Exit*, a small background service starts it again within a few
seconds and you're told when it happened (*Restart Simple Firewall if something else closes it* in Settings, on by
default, needs *Start with Windows*). It gives up after 5 restarts in 10 minutes, so a crash can't loop forever.
The two watch each other: if the background service is stopped or ended, the app starts it again and tells you.
Neither one polls: each asks Windows to wake it only when the other one's process ends, so they use no CPU while
everything is running.
Your rules stay in Windows Firewall the whole time, so they keep working while it restarts.

The settings and the list of allowed apps are protected too. Only administrators can change them in the first place
(see [Where things are stored](#where-things-are-stored)), and on top of that:

- While the app runs, Windows tells it when one of these files changes. If it wasn't Simple Firewall that changed
  it, the file is put back right away and you get a warning. If something keeps changing it (more than 5 times in
  10 minutes), the app stops fighting and tells you to scan your PC.
- Every time the app saves one of them, it also keeps a copy and a fingerprint (in a registry key only
  administrators can read). At the next start it compares them. If a file was changed or deleted while the app
  wasn't running, it asks whether to undo that or keep it.

None of this keeps writing to the disk. Watching costs nothing, and the copy and fingerprint are written only when
the app saves a file anyway (a few KB). A program with administrator rights could still get around all of it, but
it would have to go after Simple Firewall specifically, and it would most likely be noticed.

The tray icon also shows the state at a glance: grey with a red line when the firewall is off, an amber dot
while a popup is waiting for you, and a green up arrow when a new version is available. Its menu can also turn the firewall off and on, and has a panic button:
*Block all internet now* cuts every connection in and out until you choose *Restore internet*. The block stays in
place even if the app is closed, killed or restarted, and the tray icon turns red while it's on.

### Backups

Your rules are saved once a day and before anything risky: imports, deleting rules, removing missing apps,
restoring, updating, and putting back rules another program changed. *Backups...* lists the saved copies and
restores one with a click. Your current rules are saved first, so a restore can be undone too. The last 30 different
backups are kept.

### Lockdown

Optionally, all traffic stays blocked whenever Simple Firewall isn't running: during boot, after a crash, or while
shutting down. The same background service as the restart feature takes care of this. Lockdown needs *Start with Windows*, which is why that box
is locked on while Lockdown is on.

### Connections and data usage

The Connections tab lists live connections with host names and can keep a history (CSV export). Recording is off by
default, and while it's off nothing is written to disk. The Data usage tab shows how much each program downloaded
and uploaded in the last hour, 7 days or 30 days.

### LAN: the devices on your network

The LAN tab lists everything on your home network: phones, PCs, TVs, printers, cameras, smart plugs. For each one it
shows the name, the maker, the model (when the device says it), the IP and MAC address, a guess at the system and the
type of device, and when it was first and last seen. *Check services* tries about 20 common ports (web page, file
sharing, remote desktop, printer, camera stream...) and lists the ones that answer.

- **Off until you turn it on.** Scans run about every 10 minutes, and soon after you change network.
- **Home networks only.** It scans only when Windows has the network set to *Private*. On public Wi-Fi or at work
  it does nothing, because scanning other people's devices can set off alarms there. If your home network is set to
  Public, click *Scan this network anyway*: that's remembered for that router only, and *Stop scanning it* undoes it.
- **New devices.** You get a notification when something new joins (you can turn that off).
- **Block from this PC.** Adds two Windows Firewall rules that stop all traffic between this PC and that device. The
  device stays on the network and keeps its internet; to remove it from the network you need your router. If the
  router gives the device a new address, the rules move with it. The router and this PC can't be blocked.
- **Rename** a device to your own name, or **Forget** it.
- Known device names also show up in the Connections tab instead of bare addresses.

How it finds things, using only what Windows has: an ARP request to each address of the network (up to 1,022), a
ping, reverse DNS, Windows (NetBIOS) and Bonjour names, and UPnP descriptions. The maker comes from IEEE's public list
of MAC prefixes, built into the app (`tools/make_oui.py` makes it). It only asks; it never changes anything on the
network. A scan is a few hundred small packets and takes about 10-20 seconds.

Things to know:
- Phones (and some PCs) use a made-up "private" MAC address for each Wi-Fi network, so their maker can't be known.
  When such a phone changes its private address, it's matched again by the name it announces, so it doesn't show up
  as new each time. Two phones with the same name stay separate.
- Devices that are asleep or that don't answer pings may show less information.
- Nothing is written while it watches: the device list is saved only when a device is new or its details change, plus
  once when the app closes.

### The rest

Start with Windows (minimised to the tray), English and Greek, light and dark theme, an installer, and automatic updates from this
repository's releases (see [Updates](#updates)).

## How it works, and its limits

Simple Firewall doesn't filter any traffic itself. It creates and edits rules in the normal Windows Defender
Firewall through its COM API, so your rules keep working when the app is closed.

- Popups come from the Windows Filtering Platform audit events (5156/5157). Windows reports a connection after it
  has already been allowed or dropped, so the first attempt of a new program can't be held while you decide. In
  Strict mode that first attempt fails and the next one works once you click Allow. Holding connections would need a
  signed kernel driver, which this project doesn't have.
- Signatures are checked with Windows' own WinVerifyTrust, including Windows files that are signed through catalogs.
- Data usage comes from ETW kernel network tracing (the `Microsoft.Diagnostics.Tracing.TraceEvent` library).
- The LAN tab uses ARP, ping, DNS, NetBIOS, Bonjour and UPnP, all built into Windows; no packet capture driver. Whether
  a network is Private or Public is read from Windows' own network profiles. Blocking a device is a normal firewall
  rule for its address, so it only affects this PC.
- It needs administrator rights.

## Requirements

- Windows 10 or 11, 64-bit
- Administrator rights
- To build: [.NET 10 SDK](https://dotnet.microsoft.com/download)
- To build the installer (optional): [Inno Setup](https://jrsoftware.org/isdl.php) 6 or 7

## Install

**Installer (recommended).** Download `SimpleFirewall-Setup-x.y.z.exe` from [Releases](../../releases). Start with
Windows and Lockdown only work when the app is installed in Program Files.

**Standalone.** Download `SimpleFirewall-win-x64.zip`, unzip it and run `SimpleFirewall.exe`. No .NET install
needed. Start with Windows and Lockdown stay disabled unless the exe is under `C:\Program Files` (see
[Security notes](#security-notes) for why).

**From source.**

```bat
git clone https://github.com/polemarxos/Simple-Firewall.git
cd Simple-Firewall
build-installer.bat
```

This publishes a single-file `publish\SimpleFirewall.exe` and, if Inno Setup is installed, builds the setup in
`installer-output`. Add `fd` for a framework-dependent build or `folder` for a normal folder build.

To run it while developing (from an administrator terminal):

```bat
dotnet run --project SimpleFirewall
```

The tests don't need Windows or admin rights, so they run anywhere:

```bat
dotnet test tests/SimpleFirewall.Tests/SimpleFirewall.Tests.vbproj
```

The exe isn't code-signed yet, so SmartScreen or your antivirus may complain. It is a program that changes firewall
rules, installs a service and runs as administrator, so that's understandable. If you're unsure, read the code and
build it yourself, or check the download as described in [Security notes](#security-notes).

## Quick start

1. Start the app and accept the administrator prompt.
2. Leave popups on *Notify* and use your PC as usual. Allow or block each program when its popup appears. In Settings
   you can let Microsoft-signed programs through automatically.
3. Use *+ Add rule* for programs you want to block or allow up front.
4. Once your everyday programs have rules, switch to *Strict*.
5. To see the devices on your home network, open the *LAN* tab and click *Turn on LAN watch*. If Windows has your
   home network as Public, click *Scan this network anyway* (or set it to Private in Windows).
6. Closing the window keeps the app running in the tray. To quit, right-click the tray icon and choose *Exit*.
7. *About* (top right, or in the tray menu) shows the version, who made it and links to this page.

## Updates

The app checks this repository's [releases](https://github.com/polemarxos/Simple-Firewall/releases) 20 seconds after
it starts and then every 6 hours. You can also check from Settings or the tray menu. When there's a new version, an
orange badge appears at the bottom right of the window. It flashes orange and yellow for about 15 seconds when the
update is found and again each time you open the window, then stays orange. Click it to see a short list of what
changed and install.

It asks GitHub's API first. That API allows 60 requests an hour per internet address, and every program on your PC
(and sometimes other customers of your provider) shares them. If they run out, the app reads the normal release
page instead, which has no such limit, so you don't get "rate limit exceeded" errors.

- Installed with the setup: the new setup is downloaded and run silently, then the app restarts.
- Standalone: the new exe replaces the old one after the app closes. If the file is still in use (an antivirus scan,
  for example), it keeps trying for up to a minute, and if it still can't, you're told at the next start.
- Downloads are only accepted from github.com and must match the SHA-256 published with the release. An update
  without a published checksum is never installed automatically.
- Releases are signed: `SHA256SUMS.txt` comes with `SHA256SUMS.txt.sig`, made with the developer's key. Since
  2.6.2 the app has that key built in and refuses any update whose checksums aren't signed with it. The self check
  uses the signed checksums too.
- The release's `SHA256SUMS.txt` also lists `SimpleFirewall.exe` itself, which the app uses to check that the copy
  you're running is the official one (Settings shows the result next to the version).
- Installing without asking is optional and off by default.
- Development builds never replace themselves.

### Releasing (for maintainers)

Releases are made by GitHub Actions (`.github/workflows/build.yml`). To publish one:

1. Make the change, raise `<Version>` in `SimpleFirewall/SimpleFirewall.vbproj` (patch for fixes, minor for new
   features) and add a section for it to `CHANGELOG.md`.
2. Push to `main`.

The workflow runs the tests, builds the zip and the installer, writes `SHA256SUMS.txt`, records build provenance, and
creates the release with that version's CHANGELOG section as its text. A failing test stops everything, and a push
that keeps the same version only builds. You can also start a release from *Actions > Build > Run workflow*, or by
pushing a tag like `v2.5.0`.

The checksums are signed with the key in the repository secret `UPDATE_SIGNING_KEY`. Only the release step can read
it, not the build step. To set it up (or replace it):

1. Run `dotnet run tools/NewSigningKey.cs`. It saves a new private key to your Desktop and prints the public key.
2. Add the private key as the secret `UPDATE_SIGNING_KEY` (Settings > Secrets and variables > Actions), keep a copy
   somewhere safe and offline, and delete it from the Desktop.
3. Put the public key in `UpdateSigningKey` in `SimpleFirewall/Updater.vb` and release.

If the secret is missing, or doesn't match the key in `Updater.vb`, the release step stops and nothing is published.
Don't lose the key: installed copies only accept updates signed with it, so a new key means everyone has to download
the next version by hand once.

NuGet versions are locked in `SimpleFirewall/packages.lock.json`. After changing packages, regenerate it with
`dotnet restore SimpleFirewall/SimpleFirewall.vbproj -r win-x64 --force-evaluate` (don't leave out `-r win-x64`) and
commit it. Dependabot suggests package and action updates every week.

## Recovering from a lockout

Strict mode and Lockdown can leave you without network access if something goes wrong. Starting the app lifts the
lockdown rules right away, and switching popups back to *Notify* restores the normal outbound setting. If the app
won't start, run this in an administrator terminal:

```bat
netsh advfirewall set allprofiles firewallpolicy blockinbound,allowoutbound
netsh advfirewall firewall delete rule name="VBFW Lockdown (Outbound)"
netsh advfirewall firewall delete rule name="VBFW Lockdown (Inbound)"
sc stop SimpleFirewallGuard
sc delete SimpleFirewallGuard
```

## Where things are stored

| What | Where |
|---|---|
| Connection history, usage data, log | `%AppData%\SimpleFirewall\` (`connections.csv`, `usage.json`, `app.log`) |
| Settings | `%ProgramData%\SimpleFirewall\settings.json` |
| Rule backups (last 30) | `%ProgramData%\SimpleFirewall\backups\` |
| Who signed each allowed program | `%ProgramData%\SimpleFirewall\exe-identities.json` |
| Devices seen on your networks (LAN tab) | `%ProgramData%\SimpleFirewall\lan-devices.json` |
| Last good copy of those two files | `%ProgramData%\SimpleFirewall\protected\` |
| Their fingerprints | `HKEY_LOCAL_MACHINE\SOFTWARE\SimpleFirewall\Integrity` (administrators only) |
| Lockdown and restart switches, update downloads | `%ProgramData%\SimpleFirewall\` |
| The rules themselves | Windows Defender Firewall, group `SimpleFirewall (VB)` (lockdown: `SimpleFirewall Lockdown`, the app's own rule: `SimpleFirewall Self`, devices blocked from the LAN tab: `SimpleFirewall LAN`) |

Only administrators can change `%ProgramData%\SimpleFirewall`, so a normal program can't tamper with your settings,
backups or update files.

## Command-line switches

| Switch | What it's for |
|---|---|
| `--tray` | start hidden in the tray (used at sign-in) |
| `--service` | run as the lockdown guard service |
| `--enable-startup` | create the sign-in task (used by the installer) |
| `--uninstall` | remove the task, the service and the lockdown rules (used by the uninstaller) |
| `--remove-rules` | delete every rule Simple Firewall created |
| `--no-hardening` | skip the process protection, for debugging |
| `--ui-shot <folder>` | draw the LAN tab with made-up devices and save screenshots there (layout checks; touches nothing else) |

## Security notes

[SECURITY.md](SECURITY.md) explains what is and isn't protected. In short:

- The app runs as administrator and can install a scheduled task and a service. To avoid giving other users a way
  to gain admin rights, those are only set up when the exe is in Program Files or Windows, which normal users can't
  modify.
- The running process is protected against being killed or injected into by ordinary tools, including the trick of
  an administrator program rewriting the process's permissions first. Use *Exit* in the tray menu to close it, or
  start it with `--no-hardening` while debugging.
- Every Windows tool the app starts is called by its full System32 path, and DLLs are only loaded from System32.
- Signed updates protect against changed release files and against a hijacked build tool. They don't protect
  against someone who takes over the GitHub account, because the signing key is stored there so releases can stay
  automatic. Two-factor login on GitHub is what protects against that.
- The self check catches a damaged, repackaged or patched copy of the exe. An exe that was changed on purpose could
  also be changed to skip that check, so if you want to be sure about a download, verify it as shown below.
- Auto-allow trusts a valid Authenticode signature from "Microsoft Corporation". Someone who can install their own
  trusted root certificate on your PC could fake that, but at that point they already control the machine.

### Checking a download

Every release file comes with GitHub build provenance, a signed record that it was built by this repository's
workflow from a specific commit and not uploaded by hand. With the [GitHub CLI](https://cli.github.com/):

```bat
gh attestation verify SimpleFirewall-Setup-2.6.0.exe -R polemarxos/Simple-Firewall
```

The build itself uses GitHub Actions pinned to exact commits, a locked NuGet restore and the minimum permissions
each step needs.

Found a security problem? Please report it privately as described in [SECURITY.md](SECURITY.md).

## Project layout

```
SimpleFirewall/          the app (VB.NET, WinForms)
  FirewallManager.vb       Windows Firewall rules through COM
  ConnectionMonitor.vb     reads connection events for popups and history
  ToastForm.vb             the popup
  FileTrust.vb             publisher, signature, SHA-256, auto-allow rules
  Authenticode.vb          signature check with WinVerifyTrust
  ExeGuard.vb              watches allowed programs for replaced files
  RuleBackups.vb           backups and restore
  UsageTracker.vb          data usage per program
  GuardService.vb          background service: lockdown and restart-if-closed
  StartupManager.vb        sign-in task and service setup
  Updater.vb               update check, download, checksum, install
  SelfCheck.vb             checks the running exe against the published checksum
  SettingsGuard.vb         puts back settings files changed by other programs
  LanWatch.vb              LAN tab: devices, makers, device types, merging scans, the saved list
  LanScanner.vb            LAN tab: ARP, ping, names (DNS, NetBIOS, Bonjour), UPnP, service check
  RiskyTools.vb            the list of risky Windows tools
  MainForm.vb, *Page.vb, *Dialog.vb, Ui*.vb   the windows
tests/                   automated tests, run on every build
installer/               Inno Setup script (English and Greek; Greek.isl from Inno Setup's translations)
tools/make_icons.py      draws the app and tray icons: python tools/make_icons.py SimpleFirewall (needs cairocffi and Pillow)
tools/NewSigningKey.cs   creates the release signing key
tools/make_oui.py        builds the MAC maker list (SimpleFirewall/oui.txt.gz) from IEEE's oui.csv
docs/                    icon and screenshots used here
build-installer.bat      local build of the exe and the setup
```

## Contributing

Issues and pull requests are welcome. If you report a bug, please mention your Windows version, whether you used
the installer or the standalone exe, and the relevant lines from `%AppData%\SimpleFirewall\app.log` (Settings >
*Open log folder*).

## License

[MIT](LICENSE). Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
