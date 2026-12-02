# Changelog

All notable changes to AriaDock are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses semantic versions for the app, installer and extension.

## [Unreleased]

### Added

- OTA updates via GitHub Releases (`AriaDock.Core.AppUpdater` and `UpdateManager`): background startup check (throttled to every 12 hours, toggleable in **Options**), manual **Check for updates** in **Options** and **About**, a header update badge when a newer stable release is found, release-notes dialog, **Skip version**, and in-place MSI download with OLE header and optional SHA-256 verification before launching `msiexec`.
- Right-click context menu on the activity log (**Copy log**, **Clear log**) and a styled **About** dialog.

### Changed

- Polished the main window UI: bordered white input cards for **Source** and **Save to** with focus highlight, a bordered card frame and double-buffering (`BufferedListView`) for the queue, hover/press button states, and a subtle version label in the header.

## [1.1.0] - 2026-12-02

### Added

- Persistent settings: download folder, window size and state, log visibility, IPv4-only mode, speed limits and every option from the options dialog are restored on the next launch. Passwords are stored with Windows DPAPI for the current account.
- Download and upload speed limits in the toolbar, with matching controls in **Options → Limits**.
- Pause all and resume all actions in the queue menu, tray menu and keyboard shortcuts, plus clear completed in the queue menu.
- Drag and drop for links, `.torrent`, `.metalink` and URL-list files, plus one-time clipboard link detection.
- A unified queue context menu (open file, open folder, copy link, copy path, pause/resume, torrent details, remove) that also works for non-torrent entries.
- Tray icon with notifications when a transfer completes or fails.
- Duplicate detection when adding a link or file.
- Expanded options: retries, retry delay, socket and connect timeouts, remote file time, auto-renaming and overwrite control.
- About dialog and visible version number.
- Edge extension settings popup: interception on/off, minimum size, ignored hosts. Extension icons, a description and Node tests for the interception policy.
- Automatic browser host registration with the extension ID derived from the bundled public key, plus a **Repair Edge integration** action.
- A dependency-free C# test suite covering quoting, URL and magnet parsing, aria2 output and receipts, redaction, option validation, torrent paths and piece math, settings encryption and the native host manifest.
- CI workflow that builds, tests, packages and checks the MSI on every push and pull request.
- `--screenshot` developer switch used to verify the window layout without interaction.

### Changed

- The C# sources now live under `src/` with a reusable `AriaDock.Core` assembly-level namespace boundary; the UI and Edge endpoint are separate.
- The options dialog validates through a shared catalog, preserves settings it does not own (such as speed limits), and writes changes immediately.
- Activity log lines are redacted and capped by line count instead of being truncated mid-line.
- The Edge extension is now a module service worker that shares its policy with Node tests.
- The installer builds a per-user package (`ALLUSERS=2`, `MSIINSTALLPERUSER=1`) with no elevation prompt, proper Add/Remove Programs metadata, a versioned product code and major-upgrade support.
- The icon-only log toggle, toolbar and status bar were reorganized to fit narrow windows and high-DPI displays.
- The build script auto-detects the compiler and Python, cross-checks the version, runs both test suites and validates the MSI tables.

### Fixed

- Command-line arguments are quoted with the Windows rules, so file names containing quotes or trailing backslashes no longer break aria2.
- Percentage and speed parsing handles aria2's real console format, including missing ETA and seeding lines; error receipts now mark a transfer as failed instead of leaving it "Downloading".
- Duplicate `out`/`file-allocation` options can no longer be written to an aria2 configuration file.
- Restored jobs no longer crash on a missing configuration or lease entry, and duplicate saved jobs are ignored.
- The old installer's hard-coded extension ID and relative native host path are gone; the manifest is generated with an absolute path for the installed executable.
- The MSI no longer asks for elevation, and upgrading from 1.0.0 no longer removes the new executable, shortcut or Start menu entry.
- The settings-save flag was never enabled, so preferences were silently discarded; window size is stored in logical units to avoid growing on high-DPI launches.
- A development build no longer overwrites the browser registration of an installed build.
- Clipboard hints are offered once per distinct link rather than once per session.

### Security

- Queue and settings files are encrypted with DPAPI; the extension host only allows the origin derived from the bundled key.
- Native messaging input is length-limited and validated (URLs, user agent, referrer, size).
- Torrent paths are validated against traversal, reserved device names, invalid characters and reparse points before deletion.
- Downloaded ZIP files from Edge hand-offs are checked for a readable archive, and the expected size is verified when the browser provides one.

## [1.0.0]

- Initial public release: HTTP/FTP downloads, torrent selection, Edge native messaging, pause/resume, resume data, per-user MSI.
