"""Build the offline x64 MSI with Windows CPython 3.11 (stdlib only)."""
import json
import tempfile
import uuid
from pathlib import Path
import msilib as m
from msilib import schema, sequence

root = Path(__file__).resolve().parents[1]
def guid(name):
    return "{" + str(uuid.uuid5(uuid.NAMESPACE_URL, "local.ariadock/" + name)).upper() + "}"

def build(stage):
    db = m.init_database(str(root / "AriaDock-Setup-x64.msi"), schema, "AriaDock",
                         guid("product/1.0.0"), "1.0.0", "Mageesh Aravind S")
    def add(table, *rows):
        m.add_data(db, table, list(rows))
    summary = db.GetSummaryInformation(20)
    summary.SetProperty(m.PID_WORDCOUNT, 10)  # compressed, per-user, no elevation
    summary.Persist()
    add("Property", ("UpgradeCode", guid("upgrade")), ("INSTALLLEVEL", "1"))
    add("Directory", ("TARGETDIR", None, "SourceDir"), ("LocalAppDataFolder", "TARGETDIR", "."),
        ("ProgramsDir", "LocalAppDataFolder", "Programs"), ("APP", "ProgramsDir", "AriaDock"),
        ("EXT", "APP", "EDGEEX~1|EdgeExtension"), ("ProgramMenuFolder", "TARGETDIR", "."))
    add("Feature", ("App", None, "AriaDock", None, 1, 1, "APP", 0))
    host = json.loads((root / "edge-host.json").read_text(encoding="utf-8-sig"))
    host["path"] = "DownloadManager.exe"
    (stage / "edge-host.json").write_text(json.dumps(host, indent=2), encoding="utf-8")
    cab = m.CAB("AriaDock.cab")
    for i, source in enumerate([root / name for name in (
        "DownloadManager.exe", "DownloadManager.exe.config", "aria2c.exe", "COPYING",
        "LICENSE.OpenSSL", "AUTHORS", "EdgeExtension/manifest.json", "EdgeExtension/downloads.js"
    )] + [stage / "edge-host.json"]):
        directory = "EXT" if source.parent.name == "EdgeExtension" else "APP"
        key = "File" + str(i)
        comp = "Comp" + str(i)
        seq, _ = cab.append(str(source), source.name, key)
        add("Component", (comp, guid(directory+"/"+source.name), directory, 256, None, key))
        add("FeatureComponents", ("App", comp))
        add("File", (key, comp, "F%04d.DAT|%s" % (i, source.name), source.stat().st_size, None, None, 512, seq))
    add("Component", ("Bridge", guid("bridge"), "APP", 260, None, "NativeHost"))
    add("FeatureComponents", ("App", "Bridge"))
    add("Registry", ("NativeHost", 1, r"Software\Microsoft\Edge\NativeMessagingHosts\local.aria2.manager",
                     None, "[APP]edge-host.json", "Bridge"))
    icon_path = root / "icons" / "app" / "AriaDock.ico"
    add("Icon", ("AriaDock.ico", m.Binary(str(icon_path))))
    add("Property", ("ARPPRODUCTICON", "AriaDock.ico"))
    add("Shortcut", ("Launch", "ProgramMenuFolder", "AriaDock", "Comp0", "[#File0]",
                     None, "AriaDock download manager", None, "AriaDock.ico", 0, 1, "APP"))
    for table in ("AdminExecuteSequence", "InstallExecuteSequence"):
        add(table, *getattr(sequence, table))
    add("InstallUISequence", ("CostInitialize", None, 800), ("FileCost", None, 900),
        ("CostFinalize", None, 1000), ("ExecuteAction", None, 1300), ("Finished", 'NOT REMOVE', -1))
    add("TextStyle", ("Body", "Segoe UI", 9, None, 0))
    add("Property", ("DefaultUIFont", "Body"))
    dlg = m.Dialog(db, "Finished", 50, 50, 370, 150, 3, "AriaDock setup", "Close", "Close", "Close")
    dlg.text("Instructions", 14, 12, 342, 75, 3,
             "AriaDock is ready in the Start menu. For a new Edge profile, open edge://extensions, turn on Developer mode, then choose Load unpacked and select the folder below.")
    dlg.control("Folder", "Edit", 14, 86, 342, 16, 3, "EXT", None, "Close", None)
    dlg.pushbutton("Close", 284, 120, 72, 18, 3, "Done", "Folder").event("EndDialog", "Return")
    cab.commit(db)
    db.Commit()

if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as temp:
        build(Path(temp))

