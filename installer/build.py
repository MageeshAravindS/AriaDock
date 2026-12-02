"""Build the offline per-user x64 MSI with Windows CPython 3.11/3.12 (stdlib only).

AriaDock is installed under %LOCALAPPDATA%\\Programs\\AriaDock. The native messaging
manifest is written by the application on first run because it needs the absolute
executable path; the installer only places the files.
"""
import os
import tempfile
import uuid
from pathlib import Path

import msilib as m
from msilib import schema, sequence

root = Path(__file__).resolve().parents[1]
VERSION = os.environ.get("ARIADOCK_VERSION", "1.1.0")
if not all(part.isdigit() for part in VERSION.split(".")) or len(VERSION.split(".")) != 3:
    raise SystemExit("ARIADOCK_VERSION must be a numeric major.minor.patch version")

# Defaults describe the shipping product. The overrides exist so a build can be installed
# side by side for testing without touching an existing AriaDock installation.
PRODUCT_NAME = os.environ.get("ARIADOCK_PRODUCT_NAME", "AriaDock")
INSTALL_DIR = os.environ.get("ARIADOCK_INSTALL_DIR", "AriaDock")
GUID_NAMESPACE = os.environ.get("ARIADOCK_GUID_NAMESPACE", "local.ariadock/")
MSI_NAME = os.environ.get("ARIADOCK_MSI_NAME", "AriaDock-Setup-x64.msi")

# Source file (relative to the repository root) and the Directory table entry it lands in.
FILES = [
    ("DownloadManager.exe", "APP"),
    ("DownloadManager.exe.config", "APP"),
    ("aria2c.exe", "APP"),
    ("COPYING", "APP"),
    ("LICENSE.OpenSSL", "APP"),
    ("AUTHORS", "APP"),
    ("EdgeExtension/manifest.json", "EXT"),
    ("EdgeExtension/downloads.js", "EXT"),
    ("EdgeExtension/popup.html", "EXT"),
    ("EdgeExtension/popup.css", "EXT"),
    ("EdgeExtension/popup.js", "EXT"),
    ("EdgeExtension/lib/policy.js", "EXT_LIB"),
    ("EdgeExtension/icons/icon16.png", "EXT_ICONS"),
    ("EdgeExtension/icons/icon32.png", "EXT_ICONS"),
    ("EdgeExtension/icons/icon48.png", "EXT_ICONS"),
    ("EdgeExtension/icons/icon128.png", "EXT_ICONS"),
]


def guid(name):
    return "{" + str(uuid.uuid5(uuid.NAMESPACE_URL, GUID_NAMESPACE + name)).upper() + "}"


def build(stage):
    msi_path = root / MSI_NAME
    db = m.init_database(str(msi_path), schema, PRODUCT_NAME,
                         guid("product/" + VERSION), VERSION, "Mageesh Aravind S")

    def add(table, *rows):
        m.add_data(db, table, list(rows))

    summary = db.GetSummaryInformation(20)
    # Bit 1 marks a compressed package. Bit 3 (privileged installation) is deliberately
    # clear: AriaDock installs per user under %LOCALAPPDATA% and must not prompt for UAC.
    summary.SetProperty(m.PID_WORDCOUNT, 2)
    summary.SetProperty(m.PID_TEMPLATE, "x64;1033")
    summary.SetProperty(m.PID_SECURITY, 2)  # read-only recommended
    summary.Persist()

    add("Property",
        ("UpgradeCode", guid("upgrade")),
        ("INSTALLLEVEL", "1"),
        # Force a per-user installation even when msiexec runs from an elevated context:
        # files, shortcuts, ARP entries and the browser host all belong to one user.
        ("ALLUSERS", "2"),
        ("MSIINSTALLPERUSER", "1"),
        ("DisplayName", PRODUCT_NAME),
        ("DisplayVersion", VERSION),
        ("Publisher", "Mageesh Aravind S"),
        ("ARPCOMMENTS", "Lightweight download manager built on aria2"),
        ("ARPNOMODIFY", "1"),
        ("ARPNOREPAIR", "1"),
        ("DefaultUIFont", "Body"))

    # Major upgrades: versions strictly older than this one are replaced. The current
    # version is excluded (VersionMaxInclusive is not set) so a repair/reinstall of the
    # same package does not try to remove itself.
    add("Upgrade", (guid("upgrade"), None, VERSION, None, 1, None, "ARIADOCK_OLDVERSION"))

    add("Directory",
        ("TARGETDIR", None, "SourceDir"),
        ("LocalAppDataFolder", "TARGETDIR", "."),
        ("ProgramsDir", "LocalAppDataFolder", "Programs"),
        ("APP", "ProgramsDir", INSTALL_DIR),
        ("EXT", "APP", "EDGEEX~1|EdgeExtension"),
        ("EXT_LIB", "EXT", "lib"),
        ("EXT_ICONS", "EXT", "icons"),
        ("ProgramMenuFolder", "TARGETDIR", "."))
    add("Feature", ("App", None, PRODUCT_NAME, None, 1, 1, "APP", 0))

    cab = m.CAB(PRODUCT_NAME.replace(" ", "") + ".cab")
    for index, (relative, directory) in enumerate(FILES):
        source = root / relative
        if not source.is_file():
            raise SystemExit("Missing installer input: " + relative)
        key = "File" + str(index)
        component = "Comp" + str(index)
        sequence_number, _ = cab.append(str(source), "%04d_%s" % (index, source.name), key)
        # Component identities include the version. RemoveExistingProducts runs before
        # InstallFiles, so the old component must not be mistaken for one this package
        # already owns; otherwise the old product's removal deletes the file that the new
        # package then declines to copy.
        add("Component", (component, guid(directory + "/" + relative + "/" + VERSION), directory, 256, None, key))
        add("FeatureComponents", ("App", component))
        add("File", (key, component, "F%04d.DAT|%s" % (index, source.name),
                     source.stat().st_size, None, None, 512, sequence_number))

    icon_path = root / "icons" / "app" / "AriaDock.ico"
    add("Icon", ("AriaDock.ico", m.Binary(str(icon_path))))
    add("Property", ("ARPPRODUCTICON", "AriaDock.ico"))
    add("Shortcut", ("Launch", "ProgramMenuFolder", PRODUCT_NAME, "Comp0", "[#File0]",
                     None, PRODUCT_NAME + " download manager", None, "AriaDock.ico", 0, 1, "APP"))

    # Remove an older copy after validation but before the new files are installed, so the
    # old product cannot delete files that the new one just installed.
    for table in ("AdminExecuteSequence", "InstallExecuteSequence"):
        rows = [row for row in getattr(sequence, table) if row[0] != "RemoveExistingProducts"]
        rows.append(("RemoveExistingProducts", None, 1401))
        add(table, *rows)
    add("InstallUISequence",
        ("CostInitialize", None, 800),
        ("FileCost", None, 900),
        ("CostFinalize", None, 1000),
        ("ExecuteAction", None, 1300),
        ("Finished", "NOT REMOVE", -1))

    add("TextStyle", ("Body", "Segoe UI", 9, None, 0))
    dialog = m.Dialog(db, "Finished", 50, 50, 380, 160, 3, PRODUCT_NAME + " setup", "Close", "Close", "Close")
    dialog.text("Instructions", 14, 12, 352, 82, 3,
                PRODUCT_NAME + " is ready in the Start menu. Open it once before using the browser "
                "integration: it registers the Edge native messaging host for this Windows account. "
                "For a new Edge profile, open edge://extensions, turn on Developer mode, choose "
                "Load unpacked, and select the folder below.")
    dialog.control("Folder", "Edit", 14, 100, 352, 16, 3, "EXT", None, "Close", None)
    dialog.pushbutton("Close", 294, 130, 72, 18, 3, "Done", "Folder").event("EndDialog", "Return")

    cab.commit(db)
    db.Commit()


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as temp:
        build(Path(temp))
