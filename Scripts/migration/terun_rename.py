# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Rename FoxRun to Terun in all tracked files and paths of one checkout.

The result depends only on the commit, so a reviewer can run it again on the
same base and compare the trees. Without ``--apply`` it only reports.

``ros2`` changes the names that reach ROS 2: the interface packages, messages,
fields, nodes and digests. ``all`` changes everything that is left.
"""

from __future__ import annotations

import argparse
import os
from pathlib import Path
import re
import subprocess
import sys

# The first rule that matches wins, so the special names come before the general ones.
ROS2_RULES = (
    (rb"dev\.unity2foxglove\.foxrun\.ros2\.interfaces", b"dev.terun.ros2.interfaces"),
    (rb"unity2foxglove_foxrun_", b"terun_"),
    (rb"unity2foxglove:foxrun-ros2-interface-digest", b"terun:ros2-interface-digest"),
    (rb"foxrun-ros2-(interface-lock|interface-settings|subscription)", rb"terun-ros2-\1"),
    (rb"((?<![A-Za-z0-9_])|(?<=\\n))foxrun_(?=origin_id|sequence|stamp|has_|reserved|[\"' ])", b"terun_"),
    (rb"(?<![A-Za-z0-9_])Foxrun_(?=origin_id|sequence|stamp|has_)", b"Terun_"),
    (rb"(NamingPolicyVersion = )2;", rb"\g<1>3;"),
    # The interface digest also covers these texts.
    (rb"Unity2Foxglove FoxRun(?= (?:Custom )?ROS2| interface| custom ROS2)", b"Terun"),
    (rb"(from|Static) FoxRun custom DTO", rb"\1 Terun custom DTO"),
    # The hash in these message names comes from the namespace of the sample type.
    (rb"Unity\.FoxgloveSDK\.Tests\.FoxRun\.Fixtures", b"Unity.FoxgloveSDK.Tests.Terun.Fixtures"),
    (rb"Phase181State48D288ED82F1", b"Phase181State295C529AC988"),
    (rb"Phase181NestedState3281D0E21244", b"Phase181NestedState52A71D0FF7A2"),
    (rb"state48_d288_ed82_f1", b"state295_c529_ac988"),
    (rb"state3281_d0_e21244", b"state52_a71_d0_ff7_a2"),
)
ALL_RULES = ROS2_RULES + (
    (rb"unity2foxglove\.foxrun", b"terun"),
    (rb"UNITY2FOXGLOVE_FOXRUN_", b"TERUN_"),
    (rb"Unity2Foxglove\.FoxRun\.CustomRos2Typesupport", b"Terun.CustomRos2Typesupport"),
    (rb"FoxService", b"TerunService"),
    (rb"FOXDT", b"TERUNDT"),
    (rb"FOXRUN", b"TERUN"),
    (rb"FoxRun|Foxrun", b"Terun"),
    (rb"foxRun|foxrun|fox_run", b"terun"),
)
STAGES = {"ros2": ROS2_RULES, "all": ALL_RULES}

# Published history keeps the old name, and so do the tools that know both names.
KEEP = re.compile(
    r"(^|/)CHANGELOG\.md$|^PAPER\.md$|^CITATION\.cff$|^docs/releases/|^docs/research-|^ROADMAP\.md$"
    r"|^Scripts/migration/"
)


def git(root: Path, *arguments: str) -> bytes:
    """Run one Git command in the checkout and return its output."""

    return subprocess.run(["git", "-C", str(root), *arguments], check=True, stdout=subprocess.PIPE).stdout


def substitute(rules: tuple, data: bytes) -> bytes:
    """Apply the rules in their order."""

    for pattern, replacement in rules:
        data = re.sub(pattern, replacement, data)
    return data


def on_disk(root: Path, path: str) -> str:
    """Return a path that also works beyond the old limit of 260 characters."""

    full = os.path.abspath(os.path.join(root, path))
    return "\\\\?\\" + full if os.name == "nt" else full


def plan(root: Path, rules: tuple) -> tuple[dict[str, bytes], dict[str, str]]:
    """Return the new contents and the new paths, both by old path."""

    tracked = [name for name in git(root, "ls-files", "-z").decode("utf-8").split("\0") if name]
    contents: dict[str, bytes] = {}
    moves: dict[str, str] = {}
    for path in tracked:
        if KEEP.search(path):
            continue
        target = substitute(rules, path.encode("utf-8")).decode("utf-8")
        if target != path:
            moves[path] = target
        with open(on_disk(root, path), "rb") as stream:
            data = stream.read()
        if b"\0" in data[:8192]:
            continue
        changed = substitute(rules, data)
        if changed != data:
            contents[path] = changed
    if len({moves.get(path, path).lower() for path in tracked}) != len(tracked):
        raise SystemExit("Two files would get the same path.")
    return contents, moves


def apply(root: Path, contents: dict[str, bytes], moves: dict[str, str]) -> None:
    """Write the new contents, move the files and stage both."""

    for path, data in contents.items():
        with open(on_disk(root, path), "wb") as stream:
            stream.write(data)
    folders = set()
    for source, target in moves.items():
        os.makedirs(os.path.dirname(on_disk(root, target)), exist_ok=True)
        os.replace(on_disk(root, source), on_disk(root, target))
        folders.add(os.path.dirname(source))
    for folder in sorted(folders, key=len, reverse=True):
        while folder and os.path.isdir(on_disk(root, folder)) and not os.listdir(on_disk(root, folder)):
            os.rmdir(on_disk(root, folder))
            folder = os.path.dirname(folder)
    touched = sorted({*contents, *moves, *moves.values()})
    subprocess.run(
        ["git", "-C", str(root), "add", "-A", "--pathspec-from-file=-", "--pathspec-file-nul"],
        input="\0".join(touched).encode("utf-8"), check=True)


def main() -> int:
    """Run the command line."""

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path("."))
    parser.add_argument("--stage", choices=sorted(STAGES), default="all")
    parser.add_argument("--apply", action="store_true")
    arguments = parser.parse_args()
    if arguments.apply and git(arguments.root, "status", "--porcelain", "--untracked-files=no"):
        raise SystemExit("The checkout has changes. Commit them first.")
    contents, moves = plan(arguments.root, STAGES[arguments.stage])
    print(f"{len(contents)} files change, {len(moves)} files move")
    if arguments.apply:
        apply(arguments.root, contents, moves)
    return 0


if __name__ == "__main__":
    sys.exit(main())
