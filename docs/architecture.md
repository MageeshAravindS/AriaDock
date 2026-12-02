# Architecture

AriaDock is a single WinForms process that supervises one `aria2c.exe` child at a time, plus a small native-messaging endpoint used by the browser extension.

```text
Edge extension ──native messaging (stdin/stdout)──> DownloadManager.exe (Edge mode)
                                                          │  user chooses
                                                          ▼
Microsoft Edge ──HTTP──> aria2c.exe <──args + temporary .conf── AriaDock (queue)
                             │  console output
                             ▼
                     parsed status / receipts
```

## Projects and boundaries

| Path | Responsibility |
| --- | --- |
| `src/AriaDock.Core` | Pure logic with no WinForms dependency: command-line quoting, source classification, aria2 output parsing, receipts, log redaction, option catalog and validation, torrent path/piece math, DPAPI settings storage, native host manifest generation. |
| `src/AriaDock` | The `DownloadManager` form (split across partial files), queue interaction, options dialog, torrent selection/details, browser registration, tray integration, screenshot helper and the native messaging endpoint. |
| `tests/AriaDock.Tests` | Console test runner that compiles against `AriaDock.Core` only. |
| `tests/js` | `node:test` suite for the extension's policy module. |
| `EdgeExtension` | Manifest V3 extension: service worker, settings popup, icons. |
| `installer` | `build.py` writes the MSI with `msilib`; `verify.py` asserts the tables after building. |

The app targets .NET Framework 4.8 and is compiled as C# 5, so the language features in the UI are intentionally conservative.

## Download lifecycle

1. **Add.** `DownloadSource.TryCreate` validates and normalizes the input (HTTP/HTTPS/FTP URL, magnet link, or an existing `.torrent`/`.metalink`/`.txt`/`.list`). Duplicates are rejected by normalized identity. A `ListViewItem` is added with the destination folder and an option snapshot in `configurations`.
2. **Persist.** `SaveJob` writes a DPAPI-protected job file plus a `.lock` lease under `%LOCALAPPDATA%\Aria2DownloadManager\Queue`. The lease stops two instances from restoring the same job.
3. **Torrent metadata.** For torrents, `PrepareTorrent` runs `aria2c --show-files` (fetching magnet metadata into a temporary folder first), shows the file picker, and records selected indices, byte offsets and lengths for per-file progress.
4. **Start.** `StartNext` writes an aria2 configuration file to `%TEMP%`, prepends `--stop-with-process=<sentinel>`, and starts `aria2c` with output redirection. Those options are deliberately on the command line, while user-editable options go through the `.conf` file:
   - fixed: `--auto-save-interval=1`, `--console-log-level=info`, `--enable-color=false`, `--summary-interval=0`, `--download-result=full`, `--auto-file-renaming=true`, `--dir=…`, `--conf-path=…`;
   - per transfer: `--disable-ipv6`, `--user-agent`, `--referer`, `--seed-time`, `--seed-ratio`, `--select-file`;
   - input: `-- <source>` or `--input-file=<list>`.
5. **Observe.** Console lines are parsed by `TransferStatus` (percent, rates, connections, ETA, seeding, `errorCode=`), redacted by `Redactor`, and posted to the UI thread. `DownloadReceipt` recognizes the `--download-result=full` table so a failed transfer is reported as failed and successful outputs are known by path.
6. **Finish.** When the child exits, the sentinel is released, the temporary configuration is deleted, and the result is `Complete`, `Paused` or `Failed`. `expectedBytes` is verified for Edge hand-offs; ZIP files from Edge are also opened to prove the archive is readable. A completed job releases its resume files; failed or paused jobs keep them for a retry.
7. **Pause.** Closing the sentinel's stdin makes the sentinel process exit; aria2 notices through `--stop-with-process`, flushes its control file and exits. Resuming restarts aria2 with `continue`/`out` pointing at the existing control file so completed segments are reused.

The queue runs strictly one aria2 process at a time. A URL list still downloads its entries concurrently inside aria2, bounded by `max-concurrent-downloads`.

## Settings

`SettingsStore` serializes `AppSettings` with `JavaScriptSerializer` and encrypts the bytes with `ProtectedData` (current user). Corrupt files fall back to defaults. Values are length-checked and control characters rejected before they reach a configuration file. Window size is stored in logical units (96 DPI base) so per-monitor scaling does not change the window on each launch.

Speed limits use the same aria2 keys as the options dialog (`max-overall-download-limit`, `max-overall-upload-limit`), so toolbar and dialog stay consistent.

## Browser integration

### Registration

Chrome and Edge require a native messaging manifest on disk with an **absolute** executable path and the extension's ID in `allowed_origins`. The installer cannot know the final path, so `BrowserIntegration` writes the manifest on first run to `%LOCALAPPDATA%\AriaDock\edge-host.json` and points the per-user registry key

```text
HKCU\Software\Microsoft\Edge\NativeMessagingHosts\local.aria2.manager
```

at it. The extension ID is computed from the `key` field in `EdgeExtension/manifest.json`: SHA-256 over the DER public key, first 16 bytes, each nibble mapped to `a`–`p`. Nothing is hard-coded, so rebuilding the extension with a different key keeps working.

If the registry points at a different existing executable (for example a development build running beside an installed copy), the app logs the conflict and leaves the other registration alone. **Options → Repair Edge integration** forces the switch.

### Protocol

Edge launches `DownloadManager.exe chrome-extension://<extension-id>/` and writes one little-endian length-prefixed UTF-8 JSON request to stdin (maximum 64 KiB):

```json
{
  "url": "https://example.com/file.zip",
  "userAgent": "Mozilla/5.0 …",
  "size": "12345",
  "referrer": "https://example.com/"
}
```

The app validates the URL scheme, the size, and that the user agent and referrer are printable ASCII within limits. It opens a small window with **Use manager** / **Continue in Edge**, then writes one length-prefixed reply:

```json
{ "result": "manager" }
```

`manager` means the file was verified and the extension may cancel the Edge copy. `edge` means the user declined, the transfer failed, the window was closed, or parsing failed; the extension resumes its download. The reply is only produced after the window closes, which is why the extension waits on the port instead of using a timer. If the host crashes, the port disconnects and the extension resumes the original download.

### Extension policy

`EdgeExtension/lib/policy.js` is pure and shared with Node tests. A download is intercepted when interception is enabled, the item is an in-progress HTTP(S) download, it was not started by another extension, it is not incognito, the host is not ignored, and its size is unknown or at least the configured minimum. Everything else stays in Edge.

## Failure modes and recovery

| Event | Behavior |
| --- | --- |
| App closed during a transfer | Prompts once, pauses the job and saves the queue; the sentinel stops aria2. |
| App or machine crashes | The queue job files remain; on next launch jobs are restored as **Paused** with a resume hint. |
| aria2 crashes | The exit code and last error line mark the job **Failed**; retry re-runs it. |
| Browser hand-off abandoned | The extension resumes the original Edge download when the port closes. |
| Settings or queue file corrupted | Settings fall back to defaults; unreadable jobs are skipped and logged. |
| A torrent destination already exists | A new `Torrent <timestamp>-<suffix>` folder is used so unrelated files are not overwritten. |

## Testing strategy

- Core logic is exercised by a framework-free console runner (27 test groups, ~230 assertions) so the same tests run in CI without NuGet.
- The MSI is built and then inspected with `installer/verify.py`; install, upgrade and uninstall were also exercised against a throwaway side-by-side product during development.
- The window can be rendered headlessly with `DownloadManager.exe --screenshot <path> [--demo]`, which constructs the real form, lays it out and paints it to a PNG. This catches layout and constructor regressions that unit tests cannot see.
- The Edge endpoint can be exercised with a redirected stdin/stdout harness; the window title and reply are deterministic.

## Known limitations

- One UI instance per transfer; there is no single-instance hand-off, so two browser hand-offs open two windows.
- Speed limit changes apply to the next transfer, because the app uses aria2's console mode rather than its RPC interface.
- No scheduler, proxy UI, or per-download authentication fields (global credentials are available in Options).
- The extension is distributed unpacked; store packaging and code signing are outside this repository.
