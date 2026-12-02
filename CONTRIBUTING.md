# Contributing

Thanks for improving AriaDock. The project deliberately avoids a package manager, NuGet restore and external test frameworks so it can be built with what ships in Windows plus Python and Node for packaging and browser tests.

## Build and test

```powershell
.\build.ps1
```

The default build compiles the executable, runs the C# tests, runs the JavaScript tests, builds the MSI and validates its tables. Use `-SkipInstaller` when Python is not available, or `-SkipTests` for a quick compile.

Run individual suites:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -SkipInstaller -SkipTests
.\artifacts\tests\AriaDock.Tests.exe                 # all C# tests
.\artifacts\tests\AriaDock.Tests.exe status          # tests whose name contains "status"
node --test tests/js/policy.test.mjs                # extension policy tests
```

## C# constraints

The application is compiled by the in-box C# 5 compiler (`csc.exe` from .NET Framework 4.8). Keep new code compatible:

- No string interpolation, `?.`, `nameof`, expression-bodied members, tuples, pattern matching, records or local functions.
- Use `delegate { }` for event handlers, explicit generic types and `out` parameters as the existing code does.
- Target .NET Framework 4.8 APIs only.

Put pure logic in `src/AriaDock.Core` (no `System.Windows.Forms` references) so it can be covered by `tests/AriaDock.Tests`. UI-only code stays in `src/AriaDock`.

## Adding an option

1. Add an `OptionField` to `OptionCatalog.Fields` with a sensible default and presets.
2. Add validation in `OptionCatalog.Validate` (and a test for the valid and invalid cases).
3. The options dialog builds itself from the catalog, so no UI change is usually needed.
4. If the option should be visible in the toolbar as well, read and write it through `settings` and call `SyncLimitCombos` for speed limits.

## Tests

- Every parsing, validation or persistence rule should have a focused test in `tests/AriaDock.Tests/CoreTests.cs`. Tests use a tiny assertion helper and `Check.*` methods; no framework is required.
- Browser interception rules live in `EdgeExtension/lib/policy.js` and are tested by `tests/js/policy.test.mjs` with `node:test`. Keep `policy.js` free of `chrome.*` calls.
- Do not weaken a test to make a build pass. If behavior is intentionally changing, update the test and the changelog together.

## Installer changes

`installer/build.py` writes the MSI directly with `msilib` (Python 3.11/3.12). Keep these invariants:

- Per-user install: `ALLUSERS=2`, `MSIINSTALLPERUSER=1`, files under `LocalAppDataFolder`.
- `RemoveExistingProducts` at sequence 1401 and a single `Upgrade` row for older versions.
- Every file added to the CAB also needs a `Component`, `FeatureComponents` and `File` row; component GUIDs include the version so an upgrade never deletes a file the new package then skips.
- Run `installer/verify.py` (the build does this automatically) after changing tables.

Test installer changes in a throwaway product before touching a real installation. The builder accepts `ARIADOCK_PRODUCT_NAME`, `ARIADOCK_INSTALL_DIR`, `ARIADOCK_GUID_NAMESPACE` and `ARIADOCK_MSI_NAME` overrides for side-by-side test packages; delete the test product afterwards with `msiexec /x`.

## Browser extension

The extension is Manifest V3 with a module service worker. Keep the request payload to the native host unchanged unless the C# endpoint is updated at the same time:

```json
{ "url": "https://…", "userAgent": "…", "size": "12345", "referrer": "https://…" }
```

The host replies once with `{"result":"manager"}` or `{"result":"edge"}`. The Edge copy must stay paused until that reply, and must resume on disconnects and unexpected errors.

## Commit and review checklist

- `.\build.ps1` passes without warnings.
- New or changed behavior has tests and a changelog entry.
- No credentials, tokens, personal paths or generated binaries are committed.
- UI strings are concise, in sentence case and accessible (set `AccessibleName` for icon-only controls).
- The screenshot in `docs/screenshot.png` still represents the window when the layout changes.
