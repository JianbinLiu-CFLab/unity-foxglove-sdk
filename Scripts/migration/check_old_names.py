# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
"""List the tracked files that still hold a FoxRun name, in their path, their text or their binary content."""

import argparse
import re
import subprocess
from pathlib import Path

OLD_NAME = re.compile(rb"fox_?run|foxdt|foxservice", re.IGNORECASE)
WIDE_OLD_NAME = re.compile(b"|".join(name.encode("utf-16-le") for name in ("foxrun", "foxdt", "foxservice")), re.IGNORECASE)

ALLOWED_FILES = re.compile(
    # Published history.
    r"(^|/)CHANGELOG\.md$|^PAPER\.md$|^CITATION\.cff$|^docs/releases/|^docs/research-workstream-g-closure\.md$"
    # Recordings and settings of version 1.9 stay readable.
    r"|/Runtime/Components/Terun/OldRecordings/TerunOldNames\.cs$|/Editor/Shared/TerunManifest/TerunContractIdentity\.cs$"
    r"|/analyzers/dotnet/cs/FoxgloveLogSourceGenerator\.dll$|/Tests/Unit/Terun/OldNames/|/FoxRunSerializedNamesTests\.cs(\.meta)?$"
    # The migration tools and their guides name both sides.
    r"|^Scripts/migration/|/foxrun_to_terun(_tests)?\.py$|/Documentation~/[a-z]+/16_[^/]*FoxRun[^/]*\.md$"
)
ALLOWED_LINE = re.compile(rb'^\s*(\[FormerlySerializedAs\()?"_\w+"\)\]\s*$|\([a-z/]*16_[^)]*FoxRun[^)]*\.md\)|test_foxrun_to_terun"'
                          rb'|/?FoxRun(Descriptor)?/(FoxRun|\*)Ros2\*\.cs\*",?\s*$')


def old_names(root: Path) -> list[str]:
    """Return one line for every place that may not hold an old name."""

    listing = subprocess.run(["git", "-C", str(root), "ls-files", "-z"], check=True, stdout=subprocess.PIPE).stdout
    found = []
    for path in filter(None, listing.decode("utf-8").split("\0")):
        if ALLOWED_FILES.search(path):
            continue
        if OLD_NAME.search(path.encode("utf-8")):
            found.append(f"{path}: the path")
        file = root / path
        data = file.read_bytes() if file.is_file() else b""
        if b"\0" in data[:8192]:
            count = len(OLD_NAME.findall(data)) + len(WIDE_OLD_NAME.findall(data))
            if count:
                found.append(f"{path}: {count} places in the binary content")
            continue
        for number, line in enumerate(data.splitlines(), 1):
            if OLD_NAME.search(line) and not ALLOWED_LINE.search(line):
                found.append(f"{path}:{number}: {line.decode('utf-8', 'replace').strip()[:160]}")
    return found


def main() -> int:
    """Run the command line."""

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path("."))
    found = old_names(parser.parse_args().root)
    print("\n".join(found) if found else "No old names left.")
    return 1 if found else 0


if __name__ == "__main__":
    raise SystemExit(main())
