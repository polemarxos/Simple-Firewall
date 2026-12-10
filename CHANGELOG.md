# Changelog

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
