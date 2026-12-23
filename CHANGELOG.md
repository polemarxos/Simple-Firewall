# Changelog

## 2.14.5

- Faster lists: program icons are read in the background instead of while the list draws, so scrolling no longer
  stalls (or shows white rows) when a program sits on a sleeping or slow drive. Icons are kept ready at the size
  they are shown at, and the icons of the whole list start loading as soon as it fills. Same for the Connections and
  Data usage tabs
- Log: notes it when reading the firewall rules takes more than a second, to find what makes the window slow to load

## 2.14.4

- Fixed: incoming connections of a program you rebuild or update (an unsigned file that changed) stayed blocked
  with no popup. When the file changes, its Allow rules (incoming and outgoing) are blocked until you answer; the
  popup asked only about outgoing, so allowing the new file left incoming blocked. The answer now applies to both,
  and the popup says so
- Log: when Windows blocks a connection that one of your Allow rules covers, the log names the other rule that
  blocks it (for example one Windows made itself)

## 2.14.3

- Data usage: traffic of programs that closed before their name could be read is now one line, "Other (programs
  that closed quickly)", instead of hundreds of "PID 12345" lines. Existing ones are merged once, so usage.json gets
  smaller
- Log: when an incoming connection isn't asked about because one of your rules covers it, the log says which rule
  (Allow or Block, and when it expires)

## 2.14.2

- The log now says why an incoming connection didn't bring up a popup (already covered by a rule, "Later", popup
  already open, or the program file not found), and notes each incoming connection it asks about. To track down
  incoming connections that are blocked without a popup

## 2.14.1

- Fixed: the LAN tab could say a home network is Public when it isn't. The network type and name are now read from
  Windows' own network profiles (matched by the router)
- New: *Scan this network anyway* for a home network that Windows has as Public. It's remembered for that router
  only; *Stop scanning it* undoes it

## 2.14.0

- New LAN tab: every device on your home network with its name, maker, model, type, IP and MAC address, and when it
  was last seen. Off until you turn it on, and it scans only networks set to Private in Windows
- A notification when a new device joins your network
- Block a device from this PC with one click (two firewall rules that follow the device if its address changes)
- Check which common services a device offers (web page, file sharing, remote desktop, printer, camera...)
- Known device names show in the Connections tab

## 2.13.2

- Fixed: apps you had already allowed (like Visual Studio's BackgroundDownload.exe) could still bring up a popup.
  Windows Firewall sometimes refuses a new rule with error 0x80071130 "Fast Cache data not found". The app now
  tries once more, still adds the rule if only the duplicate clean-up fails, and doesn't ask you about an app your
  settings already allow
- Log: error codes are written with each error, the self-check line is always in English, no more "Not remembered"
  lines for normal apps, and "no version" instead of an empty version

## 2.13.1

- Fixed "403 (rate limit exceeded)" when checking for updates. GitHub allows 60 API requests an hour per internet
  address, shared by every app on the PC and sometimes by other customers of the same provider. When that runs
  out, the check now uses the normal GitHub release pages, which have no such limit. The startup self-check no
  longer uses the API at all. Downloads are still only trusted after the signature check

## 2.13.0

- The tray icon gets a green up arrow when a new version is available. A waiting popup, firewall off and the
  internet block still take priority, since they need you first

## 2.12.1

- Fixed: allowing Visual Studio's BackgroundDownload.exe (and similar Temp apps) still wasn't remembered. Visual
  Studio deletes the file as soon as it finishes, so by the time you clicked Allow it was gone, the rule failed and
  the answer was lost. The answer is now remembered from the check made when the popup appeared, and a copy that's
  already deleted no longer brings up a popup or an error

## 2.12.0

- New *About* window (button at the top right, and in the tray menu): version, author, GitHub links and a link to
  report a problem. Links open in your normal browser, not with the app's administrator rights

## 2.11.1

- The popup tells you when one Allow is enough (Microsoft apps that run from a new Temp folder each time)
- Links (*More options* and others) are readable on the dark theme

## 2.11.0

- Settings protection: if another program changes or deletes the settings or the list of allowed apps while
  Simple Firewall runs, they're put back at once and you're warned
- If they were changed or deleted while the app wasn't running, you're asked at the next start whether to undo that

## 2.10.2

- Fixed: clicking the update notice sometimes did nothing. The first click on the status bar only activated the
  window when another window had the focus, and a click during a background update check was ignored. Now the
  first click works, and a click during a check waits for it to finish.

## 2.10.1

- The "update available" notice in the status bar was hard to see on the dark theme. It's now an orange badge that
  flashes for about 15 seconds when an update is found and each time you open the window.

## 2.10.0

- Microsoft apps that run from a new Temp folder each time (like Visual Studio's BackgroundDownload.exe) no longer ask
  on every run. Allow one with *Always* once and later copies with the same name and a valid Microsoft signature go
  through. Risky tools are never remembered. Settings -> *Forget remembered apps* clears the list.

## 2.9.2

- The installer is in Greek on a Greek Windows (English otherwise)
- Fixed: after a power cut or a crash, signing in could show a false "closed by another program" warning, because
  the restart guard raced the normal sign-in start. It now waits a minute after sign-in.
- Fixed: the restart guard could report a restart that didn't happen (for example when the sign-in task was missing)
- Greek: the last English texts translated (Add rule window, Connections tab, durations, tray Exit), and buttons
  widened or texts shortened where Greek didn't fit

## 2.9.1

- While *Block all internet now* is on, the tray shows a red version of the icon

## 2.9.0

- Greek / English: the app follows Windows' display language, or choose one in Settings -> Language (applies at the
  next start). Logs stay in English.
- Fixed: expanding a group in the rules list jumped back to the top of the list

## 2.8.0

- Panic button in the tray menu: *Block all internet now* blocks every connection in and out until you choose
  *Restore internet*. It stays in place if the app is closed, killed or restarted.
- The restart guard no longer checks every 3 seconds: it waits for Windows to report that the app's process ended,
  so it uses no CPU while the app runs, and restarts it faster (about 1 second)
- The app and the background service now guard each other: if the service is stopped or ended, the app starts it
  again and tells you
- Notifications show the Simple Firewall icon instead of Windows' blue "i" (the amber-dot icon for warnings)
- Settings: shorter descriptions, and the *Check now* button no longer covers the version line

## 2.7.1

- Windows notifications and the Start menu showed the old icon: Windows keeps program icons in a cache. The installer
  and, once after each update, the app now ask Windows to refresh it.

## 2.7.0

- If Simple Firewall is ended any way other than *Exit* (Task Manager, taskkill, another program, a crash), the
  background service starts it again within a few seconds, and you're told when it happened. On by default
  (Settings -> *Restart Simple Firewall if something else closes it*, needs *Start with Windows*); at most 5 restarts
  in 10 minutes.
- Closed a loophole in the process protection: an administrator program could rewrite the app's permissions (as the
  process owner) and then end it. The owner now gets no hidden rights.
- Tray menu: *Turn firewall off* / *Turn firewall on*

## 2.6.4

- New icon: a navy shield with a brick wall and a flame inside it, with simpler drawings for the small tray sizes
  (and the grey "off" and amber-dot "popup waiting" tray variants)

## 2.6.3

- Simple Firewall no longer appears in the rules list. Older rules for its own exe (for example one made from a popup
  before 2.5.0) are removed at startup, so only its hidden Allow rule is left and a Block rule can't override it.
- *Block risky tools...* moved next to *+ Add rule*

## 2.6.2

- Updates must now be signed: the developer's public key is built in, and an update is only installed when the
  release's checksums carry a valid signature from it. The self check also trusts only signed checksums.

## 2.6.1

- First signed release: `SHA256SUMS.txt` now comes with `SHA256SUMS.txt.sig`, signed with the developer's key

## 2.6.0

- New: *Block risky Windows tools...* blocks internet access for the Windows tools malware likes to use
  (PowerShell, certutil, mshta, regsvr32, rundll32, script hosts and more). Tools people use on purpose
  (curl, ssh, msiexec) start unticked.
- Signed releases: `SHA256SUMS.txt` is signed with the developer's key (`SHA256SUMS.txt.sig`). As soon as the key is
  built into the app, updates and the self check only trust signed checksums.
- Releases are created as a draft and published once all files are attached, so they also work with GitHub's
  immutable releases

## 2.5.0

- Simple Firewall now always allows itself to go online (so update checks also work in Strict mode). The rule is
  hidden from the list, popups and backups.
- Self check: shortly after starting, the app compares its own exe with the `SimpleFirewall.exe` checksum published
  in the release's `SHA256SUMS.txt`. If it doesn't match, it stops allowing itself and warns you. Settings shows the
  result next to the version.
- If another process goes online from Simple Firewall's own file location, the app's rule is removed and you are
  warned (the file there was probably replaced)
- Releases list `SimpleFirewall.exe` in `SHA256SUMS.txt` and in the build provenance

## 2.4.1

- Fewer disk writes: the list of allowed programs (`exe-identities.json`) is saved at most once a minute and at exit,
  instead of after every program that is recorded

## 2.4.0 - security

- Fixed: a renamed copy of a risky Windows tool (for example `certutil.exe` saved as `update.exe`) was auto-allowed as a
  Microsoft-signed app. The original name stored inside the file is now checked too, and auto-allow only applies to
  programs in the Windows and Program Files folders.
- Allowed programs are watched: if the file is replaced, an update signed by the same publisher is accepted silently;
  a different publisher or a missing or broken signature is blocked and you are asked again (also for changed unsigned
  programs, optional in Settings). A copy of a Windows tool placed over an allowed program is always blocked.
- Self-healing rules: if another program deletes or changes the rules Simple Firewall manages, they are put back
  (Settings -> *Undo rule changes made by other programs*, on by default; a backup is made first)
- Build: GitHub Actions pinned to exact commits; every release file has GitHub build provenance
  (`gh attestation verify <file> -R polemarxos/Simple-Firewall`)

## 2.3.0

- New icon: a simpler shield with a brick wall that stays clear at small sizes
- The tray icon shows the state: grey with a red slash when the firewall is off, an amber dot while a popup is waiting
- Fixed: programs started from a network share or mapped network drive never got a popup (in Strict mode they were blocked silently)
- Faster signature check: Windows' own check is used instead of starting PowerShell for every new app (PowerShell is only the fallback)
- Standalone updates: if the exe is still in use (for example during an antivirus scan) the update keeps trying for up to a minute
  instead of failing silently; if it still can't, you are told at the next start
- Settings explains why "Start with Windows" is locked on while Lockdown is on

## 2.2.0

- **Rule backups**: your rules are saved automatically once a day and before imports, deleting rules, removing missing
  apps, restoring and updating. The new **Backups...** button lists them and restores one with a click
  (the current rules are backed up first). Kept in `%ProgramData%\SimpleFirewall\backups`, newest 30.
- Fixed: after a restart, switching an app between Allow and Block could leave the old rule in place
  (and Block always wins). Rule names now stay the same between runs, and older duplicate rules are cleaned up
  when a rule is changed.
- Import refuses files that are not Simple Firewall rules files
- Automated tests (37) run on every build; a failing test stops the release
- README: screenshots

## 2.1.5

- Sharper, larger tray icon: the icon is cropped tightly, small sizes show just the shield, and the tray uses the exact size for your screen scaling

## 2.1.4

- The update window shows a short, plain list of what's new instead of the raw release text

## 2.1.3

- New application icon (shield with brick wall and flame) for the program, windows, tray and installer
- Releases are now created automatically: every push to `main` with a new `<Version>` in `SimpleFirewall.vbproj` builds,
  checksums and publishes a GitHub release (manual runs from the Actions tab still work)

## 2.1.2

- Rules list reorganised: one row per application with separate **Incoming** and **Outgoing** columns (Allow / Block / Mixed),
  instead of one row per rule. The same program found in several folders (for example the temporary copies of
  `backgrounddownload.exe`) is grouped under one expandable row.
- Double-click an Incoming or Outgoing cell to switch just that direction; the right-click menu can set incoming or outgoing
  for the selected applications (and creates the rule if there is none)
- Far fewer disk writes: `usage.json` is saved every 30 minutes (and at exit) instead of every 30 seconds, written atomically;
  `connections.csv` is flushed every 30 seconds with larger buffers (and nothing is written while recording is off)

## 2.1.1 - security hardening

- All Windows tools we start (`sc`, `schtasks`, `auditpol`, `icacls`, `tasklist`, `powershell`, `cmd`, `explorer`, `wevtutil`) are run by full System32 path with System32 as working directory, and every DLL import looks only in System32
- Settings, the lockdown marker, the audit baseline and update downloads moved to `%ProgramData%\SimpleFirewall`, which only SYSTEM and Administrators can change (old user-writable settings are migrated, with auto-allow and auto-install reset to off)
- The guard service now looks for the real app process instead of a named mutex that any program could create
- `KernelTraceControl.dll` next to the exe must match the embedded copy (or carry a Microsoft signature), otherwise it is replaced/refused
- Update files are checked again right before they are run
- Process protection: administrators can no longer terminate, inject into or change the permissions of the running process with ordinary tools; DLLs from network shares are refused. (`--no-hardening` turns this off for debugging)
- Alerts when other programs turn the Windows Firewall off, delete all rules or change rules Simple Firewall manages
- Supply chain: `packages.lock.json` support with locked restore in CI, Dependabot, least-privilege workflow with a separate release job

## 2.1.0

- Connection recording is off by default and really stops writing `connections.csv` while it is off
- Connection popups no longer have an "Off" mode (Notify or Strict); removed "Reset outbound to Allow"
- New button **Remove missing apps**: lists rules of programs/services that are no longer installed and removes the ones you pick
- Updates: checks this repository's GitHub releases, downloads, verifies the SHA-256 and installs (setup or standalone exe)
- Installer: stops the guard service before updating, restarts the app after a silent update

## 2.0.0 - initial public version

- Per-application allow/block rules (programs, Windows services, Microsoft Store apps), incoming and outgoing
- Switch rules between Allow and Block, enable/disable, temporary rules, import/export
- Grouped toast notifications with publisher, signature status and SHA-256; optional auto-allow of Microsoft-signed apps
- Notify and Strict popup modes, optional timeout with default action
- Connections tab with host names and saved history
- Data usage per app with charts
- Lockdown (block everything while the app is not running) with a guard service
- Start with Windows, tray icon, light/dark theme
- Installer (Inno Setup) and standalone single-file build
