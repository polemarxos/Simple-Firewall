# Security policy

Simple Firewall runs with administrator rights, changes firewall rules and can install a scheduled task and a
Windows service, so security reports are taken seriously.

## Reporting a vulnerability

Please **do not open a public issue** for security problems. Use GitHub's private reporting instead:
**Security -> Report a vulnerability** on this repository.

Include what you found, how to reproduce it, and the Windows version. You will get a reply as soon as possible.

## What the program defends against (and what it does not)

Simple Firewall is a front-end for the Windows Firewall, not a security boundary of its own.

**Hardened:**
- Standard (non-administrator) programs cannot stop it, change its settings, or feed it files it trusts
  (its settings live in a folder only administrators can write to).
- Helper tools are started by full path, so planted `sc.exe` / `powershell.exe` copies are not run.
- The lockdown guard service restarts the block-everything rules if the app is killed.
- You are alerted when other programs turn the firewall off, delete all rules or edit our rules.

**Not defended:** malware that already runs as SYSTEM or administrator with debug privilege can still kill the
process, switch the firewall off or delete the rules, and can also tamper with this program's files if it is not
installed in Program Files. Protecting against that needs a signed kernel driver / protected process, which this
project does not have. Alerts and the guard service make such tampering visible and shorten its effect.

## Update safety

The in-app updater only downloads from `https://github.com` and only runs a file whose SHA-256 matches the checksum
published with the release. If you notice a release without a checksum, or a download that does not match, please
report it.

## Supported versions

Only the latest release receives fixes.
