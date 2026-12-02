"""Validate the tables of the built MSI. Run after installer/build.py.

This does not install anything; it catches packaging regressions that the C# tests
cannot see, such as a file dropping out of the CAB, a missing upgrade row, or a
package that would ask for elevation.
"""
import os
import sys
from pathlib import Path

import msilib

from build import FILES, PRODUCT_NAME, VERSION

ROOT = Path(__file__).resolve().parents[1]
MSI_NAME = os.environ.get("ARIADOCK_MSI_NAME", "AriaDock-Setup-x64.msi")
MSI = ROOT / MSI_NAME


def fail(message):
    print("FAIL: " + message)
    sys.exit(1)


if not MSI.is_file():
    fail("missing " + MSI.name)

db = msilib.OpenDatabase(str(MSI), msilib.MSIDBOPEN_READONLY)


def query(sql):
    view = db.OpenView(sql)
    view.Execute(None)
    rows = []
    while True:
        record = view.Fetch()
        if not record:
            break
        rows.append([record.GetString(i) for i in range(1, record.GetFieldCount() + 1)])
    view.Close()
    return rows


props = dict((row[0], row[1]) for row in query("SELECT `Property`,`Value` FROM `Property`"))
required = {
    "ProductName": PRODUCT_NAME,
    "ProductVersion": VERSION,
    "DisplayVersion": VERSION,
    "UpgradeCode": props.get("UpgradeCode"),
    "ALLUSERS": "2",
    "MSIINSTALLPERUSER": "1",
    "ARPPRODUCTICON": "AriaDock.ico",
}
for key, expected in required.items():
    if props.get(key) != expected:
        fail("property %s is %r, expected %r" % (key, props.get(key), expected))
for key in ("ProductCode", "UpgradeCode", "Manufacturer"):
    if not props.get(key):
        fail("missing property " + key)

files = query("SELECT `FileName` FROM `File`")
if len(files) != len(FILES):
    fail("File table has %d rows, expected %d" % (len(files), len(FILES)))
long_names = sorted((row[0] or "").split("|")[-1] for row in files)
expected_names = sorted(Path(relative).name for relative, _ in FILES)
if long_names != expected_names:
    fail("installed file names do not match the manifest: %r" % long_names)

components = query("SELECT `Component` FROM `Component`")
if len(components) != len(FILES):
    fail("Component table has %d rows, expected %d" % (len(components), len(FILES)))
if len(query("SELECT * FROM `FeatureComponents`")) != len(FILES):
    fail("FeatureComponents does not map every component")

upgrades = query("SELECT `VersionMin`,`VersionMax`,`Attributes`,`ActionProperty` FROM `Upgrade`")
if not upgrades:
    fail("no Upgrade row; major upgrades would not remove older versions")
if upgrades[0][2] != "1":
    fail("Upgrade attributes should be 1 (older versions only), got %r" % upgrades[0][2])

sequence = query("SELECT `Sequence` FROM `InstallExecuteSequence` "
                 "WHERE `Action`='RemoveExistingProducts'")
if sequence != [["1401"]]:
    fail("RemoveExistingProducts should run once at 1401, got %r" % sequence)
if not query("SELECT `Action` FROM `InstallExecuteSequence` WHERE `Action`='FindRelatedProducts'"):
    fail("FindRelatedProducts is missing")

directories = [row[0] for row in query("SELECT `Directory` FROM `Directory`")]
for directory in ("APP", "EXT", "EXT_LIB", "EXT_ICONS", "ProgramMenuFolder"):
    if directory not in directories:
        fail("missing directory " + directory)

shortcuts = query("SELECT `Target`,`Directory_` FROM `Shortcut`")
if not shortcuts or shortcuts[0][0] != "[#File0]" or shortcuts[0][1] != "ProgramMenuFolder":
    fail("Start menu shortcut does not target the executable: %r" % shortcuts)

print("MSI OK: %s %s, %d files, %d components, major upgrade at 1401"
      % (PRODUCT_NAME, VERSION, len(files), len(components)))
