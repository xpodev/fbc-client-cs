"""Unity needs a .meta file next to every file and folder of a package installed from git.

    python3 "Tests~/meta_files.py"           # create missing .meta files
    python3 "Tests~/meta_files.py" --check   # fail if any are missing or orphaned (CI)

Folders ending in "~" (Tests~) are ignored by Unity and skipped, except Samples~, whose
files are copied into projects with their .meta files so GUIDs stay stable.
"""

from __future__ import annotations

import sys
import uuid
from pathlib import Path

PACKAGE = Path(__file__).resolve().parent.parent

FOLDER = """fileFormatVersion: 2
guid: {guid}
folderAsset: yes
DefaultImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""

SCRIPT = """fileFormatVersion: 2
guid: {guid}
MonoImporter:
  externalObjects: {{}}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {{instanceID: 0}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""

IMPORTERS = {
    ".asmdef": "AssemblyDefinitionImporter",
    ".json": "TextScriptImporter",
    ".md": "TextScriptImporter",
    ".txt": "TextScriptImporter",
}

GENERIC = """fileFormatVersion: 2
guid: {guid}
{importer}:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def assets() -> list[Path]:
    found = []
    for path in sorted(PACKAGE.rglob("*")):
        rel = path.relative_to(PACKAGE)
        if any(p.startswith(".") for p in rel.parts):
            continue
        if any(p.endswith("~") and p != "Samples~" for p in rel.parts):
            continue
        if path.suffix == ".meta" or rel.parts[0] == "Samples~" and len(rel.parts) == 1:
            continue
        found.append(path)
    return found


def meta_for(path: Path) -> str:
    guid = uuid.uuid4().hex
    if path.is_dir():
        return FOLDER.format(guid=guid)
    if path.suffix == ".cs":
        return SCRIPT.format(guid=guid)
    importer = "PackageManifestImporter" if path.name == "package.json" else IMPORTERS.get(path.suffix, "DefaultImporter")
    return GENERIC.format(guid=guid, importer=importer)


def main() -> int:
    check = "--check" in sys.argv
    wanted = {p.with_name(p.name + ".meta") for p in assets()}
    missing = sorted(m for m in wanted if not m.exists())
    existing = {
        m for m in PACKAGE.rglob("*.meta")
        if not any(p.endswith("~") and p != "Samples~" for p in m.relative_to(PACKAGE).parts)
    }
    orphaned = sorted(existing - wanted)
    if check:
        for m in missing:
            print(f"missing: {m.relative_to(PACKAGE)}")
        for m in orphaned:
            print(f"orphaned: {m.relative_to(PACKAGE)}")
        if missing or orphaned:
            print('Run: python3 "Tests~/meta_files.py"')
            return 1
        print(f"meta files OK ({len(wanted)})")
        return 0
    for m in missing:
        m.write_text(meta_for(m.with_name(m.name[: -len(".meta")])))
        print(f"created {m.relative_to(PACKAGE)}")
    for m in orphaned:
        print(f"orphaned (delete it if the asset is gone): {m.relative_to(PACKAGE)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
