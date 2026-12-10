# Security policy

Simple Firewall runs with administrator rights, changes firewall rules and can install a scheduled task and a
Windows service, so security reports are taken seriously.

## Reporting a vulnerability

Please **do not open a public issue** for security problems. Use GitHub's private reporting instead:
**Security -> Report a vulnerability** on this repository.

Include what you found, how to reproduce it, and the Windows version. You will get a reply as soon as possible.

## Update safety

The in-app updater only downloads from `https://github.com` and only runs a file whose SHA-256 matches the checksum
published with the release. If you notice a release without a checksum, or a download that does not match, please
report it.

## Supported versions

Only the latest release receives fixes.
