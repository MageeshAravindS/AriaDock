<p align="center"><img src="icons/app/AriaDock.svg" width="72" alt="AriaDock download icon"></p>

# AriaDock

A lightweight Windows download manager built around **aria2**. Paste a link, drop a torrent, or hand a download over from Microsoft Edge.

![The AriaDock window](docs/screenshot.png)

## Highlights

- **Queue that survives restarts.** Jobs are saved as they run; pause or close the app and resume later.
- **Web, FTP, Metalink and BitTorrent.** Magnet links and `.torrent` files open a file picker with per-file progress, seeding limits and a stop ratio.
- **Browser hand-off.** The bundled Edge extension pauses an eligible download, lets AriaDock take it, and only cancels the browser copy after the file is verified.
- **Comfort features.** Drag and drop, clipboard link detection, speed limits, IPv4-only mode, duplicate detection, tray notifications, keyboard shortcuts and an activity log that redacts credentials.
- **Predictable install.** A per-user MSI with no elevation prompt, Start menu shortcut, and in-place upgrades.
- **No telemetry.** Settings never leave the machine.

## Install

1. Download **AriaDock-Setup-x64.msi** from [Releases](https://github.com/MageeshAravindS/AriaDock/releases) and run it.
2. Open **AriaDock** from Start. The first run registers the Edge native messaging host for your Windows account.
3. For browser integration, open `edge://extensions`, enable **Developer mode**, choose **Load unpacked**, and select:

   ```text
   %LOCALAPPDATA%\Programs\AriaDock\EdgeExtension
   ```

The app and installer target **Windows 10/11 x64** and **.NET Framework 4.8** (included in Windows 10 and 11). The MSI installs per user under `%LOCALAPPDATA%\Programs\AriaDock`; no administrator rights are required.

## Use it

### Files

Paste an HTTP, HTTPS or FTP address, choose a folder, then select **Add download**. Alternatively, drop a link or a supported file anywhere on the window. A link already on the clipboard is offered in the source box when the window is activated.

The queue runs one transfer at a time. Pause, resume, open the file or folder, copy the link, or remove entries from the context menu. **Pause all** and **Resume all** are available from the queue menu, the tray menu and the keyboard.

### Torrents

Open a `.torrent` file or paste a magnet link, wait for metadata, then choose the files, how long to seed and the stop ratio. Double-click a torrent for per-file progress; right-click for removal, including an option that also deletes the downloaded files.

### Speed limits

The `↓` and `↑` lists in the toolbar set total download and upload limits. Limits are saved and apply from the next transfer on. Custom sizes can be entered in **Options → Limits**.

### Microsoft Edge

The extension hands over downloads that are at least the configured size, except for hosts you exclude. Click the toolbar icon to turn interception off, change the minimum size, or add ignored hosts. If the manager fails or the window is closed, the original Edge download resumes.

Use **Options → Repair Edge integration** if the browser cannot reach the app after moving or reinstalling it. The app derives the extension ID from the bundled public key and writes an absolute-path host manifest, so no manual registry editing is needed.

### Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+L` | Focus the source box |
| `Enter` | Add the current source |
| `Ctrl+O` | Choose a torrent, Metalink or URL list |
| `Ctrl+P` / `Ctrl+R` | Pause / resume the selected transfer |
| `Ctrl+Shift+P` / `Ctrl+Shift+R` | Pause all / resume all |
| `Delete` | Remove the selected entry |
| `F5` | Retry or resume the selected entry |

### Where things live

| Data | Location |
| --- | --- |
| Saved queue and resume data | `%LOCALAPPDATA%\Aria2DownloadManager\Queue` |
| Settings (DPAPI-encrypted) | `%LOCALAPPDATA%\AriaDock\settings.bin` |
| Generated Edge host manifest | `%LOCALAPPDATA%\AriaDock\edge-host.json` |
| Installed application | `%LOCALAPPDATA%\Programs\AriaDock` |

Passwords entered in **Options → Authentication** are stored inside the encrypted settings file. The activity log redacts cookies, authorization headers, URL query strings and password options before displaying aria2 output.

## Build from source

Requirements: Windows 10/11 x64, Windows PowerShell 5.1 or PowerShell 7, .NET Framework 4.8, Python 3.11 or 3.12 (the MSI uses `msilib`, which Python 3.13 removed), and optionally Node.js 18+ for the extension tests.

```powershell
.\build.ps1
```

If script execution is disabled on your machine, run:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

The script compiles `DownloadManager.exe` with the in-box C# 5 compiler, runs the C# and JavaScript test suites, builds the MSI, and validates its tables. Outputs:

```text
DownloadManager.exe
AriaDock-Setup-x64.msi
artifacts\tests\AriaDock.Tests.exe
```

Useful switches:

```powershell
.\build.ps1 -Clean                 # remove previous output first
.\build.ps1 -SkipTests             # compile only
.\build.ps1 -SkipInstaller         # no MSI (no Python needed)
.\build.ps1 -Python py -Node node  # explicit interpreters
```

Run the tests without packaging:

```powershell
.\build.ps1 -SkipInstaller -SkipTests
.\artifacts\tests\AriaDock.Tests.exe
node --test tests/js/policy.test.mjs
```

The version lives in two places that the build cross-checks: `src\AriaDock\AssemblyInfo.cs` and `AppInfo.Version` in `src\AriaDock.Core\AppPaths.cs`. The MSI version and file versions are derived from it.

### Project layout

```text
src/AriaDock.Core   Pure logic shared by the app and tests: argument quoting, source and
                    progress parsing, settings storage, option validation, native host.
src/AriaDock        WinForms UI, Edge native messaging endpoint, browser registration.
tests/AriaDock.Tests  Dependency-free console test runner and C# tests.
tests/js            Node test runner for the extension's interception policy.
EdgeExtension       Manifest V3 extension: service worker, popup, icons.
installer           MSI builder and table validator (Python stdlib only).
icons               SVG artwork and generated button/application icons.
```

See [docs/architecture.md](docs/architecture.md) for the process model, native messaging protocol and queue persistence design.

## Continuous integration

`.github/workflows/build.yml` builds, tests, packages and uploads the executable and MSI on every push and pull request. The C# and JavaScript tests gate the build; a table validator checks that the MSI still contains the expected files, per-user properties and major-upgrade rows.

## Troubleshooting

| Symptom | What to try |
| --- | --- |
| Edge says the native host is missing | Open AriaDock once, then use **Options → Repair Edge integration**. Reload the extension in `edge://extensions`. |
| Downloads stall on some sites | Enable **IPv4 only** in the toolbar and retry. |
| A resumed job downloads from the start | The server did not support range requests; aria2 restarts the transfer. |
| The window asks to pause before closing | A transfer is active. Choose **Yes** to pause and save the queue, or **No** to keep it running. |
| SmartScreen warns about the installer | The release is not code-signed; choose **More info → Run anyway** only if you trust the build. |

## License and third-party notices

AriaDock bundles **aria2 1.37.0**, which is licensed under the GNU General Public License v2; see [COPYING](COPYING), [AUTHORS](AUTHORS) and [NEWS](NEWS) for its distribution notices. The TLS/OpenSSL notices are in [LICENSE.OpenSSL](LICENSE.OpenSSL), and the aria2 manual rendered as HTML is [README.html](README.html).

The AriaDock application source itself does not currently declare a license in this repository. Choose and add one before distributing modified builds.

The SVG artwork in `icons/` comes from SVG Repo. See [CHANGELOG.md](CHANGELOG.md) for release notes and [CONTRIBUTING.md](CONTRIBUTING.md) for the development workflow.
