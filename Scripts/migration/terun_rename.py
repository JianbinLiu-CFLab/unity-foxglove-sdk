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
from concurrent.futures import ThreadPoolExecutor
import os
from pathlib import Path
import re
import subprocess
import sys

# The first rule that matches wins, so the special names come before the general ones.
ROS2_RULES = (
    (rb"dev\.unity2foxglove\.foxrun\.ros2\.interfaces", b"dev.terun.ros2.interfaces"),
    # The same names inside regular expressions, alone and as one of two choices.
    (rb"dev\\\.unity2foxglove\\\.foxrun\\\.ros2\\\.interfaces", rb"dev\\.terun\\.ros2\\.interfaces"),
    (rb"dev\\\.unity2foxglove\\\.((?:\"\s+r\")?)(\((?:\?:)?)ros2forunity\\\.runtime\|foxrun\\\.ros2\\\.interfaces",
     rb"dev\\.\1\2unity2foxglove\\.ros2forunity\\.runtime|terun\\.ros2\\.interfaces"),
    (rb"unity2foxglove_foxrun_", b"terun_"),
    (rb"unity2foxglove:foxrun-ros2-interface-digest", b"terun:ros2-interface-digest"),
    (rb"foxrun-ros2-(interface-lock|interface-settings|subscription)", rb"terun-ros2-\1"),
    (rb"((?<![A-Za-z0-9_])|(?<=\\n))foxrun_(?=origin_id|sequence|stamp|has_|reserved|[\"' ])", b"terun_"),
    (rb"(?<![A-Za-z0-9_])Foxrun_(?=origin_id|sequence|stamp|has_)", b"Terun_"),
    (rb"(NamingPolicyVersion = )2;", rb"\g<1>3;"),
    (rb"(\"namingPolicyVersion\":)2,", rb"\g<1>3,"),
    # The interface digest also covers these texts.
    (rb"Unity2Foxglove FoxRun(?= (?:Custom )?ROS2| interface| custom ROS2)", b"Terun"),
    (rb"(from|Static) FoxRun custom DTO", rb"\1 Terun custom DTO"),
    # The hash in these message names comes from the namespace of the sample type.
    (rb"Unity\.FoxgloveSDK\.Tests\.FoxRun\.Fixtures", b"Unity.FoxgloveSDK.Tests.Terun.Fixtures"),
    (rb"Phase181State48D288ED82F1", b"Phase181State295C529AC988"),
    (rb"Phase181NestedState3281D0E21244", b"Phase181NestedState52A71D0FF7A2"),
    (rb"04c0e0d39b4c108bdb86e242f44215e394f5f56175e18a8ab60c682987e8b422",
     b"9179004722e5fae15e1f2fd2cc463eb47f3d5d4c4136e82803a0f12e8e926785"),
    (rb"state48_d288_ed82_f1", b"state295_c529_ac988"),
    (rb"state3281_d0_e21244", b"state52_a71_d0_ff7_a2"),
    # The identity of the sample type holds the length of every name.
    (rb"\b202:59:(?=Unity\.FoxgloveSDK\.Tests\.Terun)", b"201:58:"),
    (rb"\b59:(?=Unity\.FoxgloveSDK\.Tests\.Terun)", b"58:"),
    (rb"\b57:(?=Unity\.FoxgloveSDK\.Tests\.Terun)", b"56:"),
    (rb"\b53:(?=Unity\.FoxgloveSDK\.Tests\.Terun)", b"52:"),
    # The digests that the tests of the interface generator expect.
    (rb"518773aa5ba89143600cc1111d371b19bfa54d11bd4874ff3e154e4048de9bdd",
     b"324223d1e43b92d10e92adbeb8fe572b445243b2aa2b3f2aa45dedd720fcd6e0"),
    (rb"120864853239fae290b5199cd02dbf02f107299bccd8972b06d8cf59fc7594fd",
     b"6368297351ba1f539e8953ad129237ceb9de4d23725346579693fed672fb11e1"),
    # The digests of the sample interface, its payload and its envelope.
    (rb"b218c59b845ddf1cc3f23cb0e45f1dceff336a7693cf5648b6851aca3386e7c5",
     b"bab826c255cd954749ce6b04a228cf50cbea87db3cbdd121d6b026b2453bf5e2"),
    (rb"945f87ead6529f70b2b10404f2c249341cd14ef40b5fa1ca805d030ee797401b",
     b"5510485fa4c4bedadd1672a8d9eface5a4f16a5be0f05861910e5231c995819b"),
    (rb"5ea4122fbafab30832e8bdd69472864e8a0cf756489d3c48c147c4d66d4342d8",
     b"e5503558018770869a00c35f1aa36418850ddc776da8aab7335fef1fde649442"),
)
ALL_RULES = ROS2_RULES + (
    (rb"unity2foxglove\.foxrun", b"terun"),
    (rb"UNITY2FOXGLOVE_FOXRUN_", b"TERUN_"),
    (rb"Unity2Foxglove\.FoxRun\.CustomRos2Typesupport", b"Terun.CustomRos2Typesupport"),
    (rb"FoxService", b"TerunService"),
    (rb"foxService", b"terunService"),
    (rb"FOXSERVICE", b"TERUNSERVICE"),
    (rb"FOXDT", b"TERUNDT"),
    (rb"FOXRUN", b"TERUN"),
    # The paths in the inventory of an old commit keep their names.
    (rb"FoxRun(?!(?:Descriptor|/FoxRun)?/?(?:\*Ros2|Ros2)\*\.cs\*)|Foxrun", b"Terun"),
    (rb"foxRun|foxrun|fox_run", b"terun"),
    (rb"foxdt", b"terundt"),
    (rb"Foxdt", b"Terundt"),
)
STAGES = {"ros2": ROS2_RULES, "all": ALL_RULES}

# The types that users write in their own code live in the namespace Terun.
ATTRIBUTES = rb"Terun(?:Message|Field|Service)?"
USER_TYPES = (
    rb"(?:" + ATTRIBUTES + rb"Attribute|Terun(?:Encoding|Flow|Policy|Delivery(?:Reliability|Durability|History)"
    rb"|Stream(?:Sample|Options|OverflowPolicy|Stats)?))\b"
)
USES_USER_TYPE = re.compile(rb"(?<![\w.])" + USER_TYPES + rb"|\[(?:\w+: *)?" + ATTRIBUTES + rb"[ \](,]")
TEXT_IN_CODE = re.compile(
    rb"//[^\r\n]*|/\*.*?\*/|\$?@\$?\"(?:[^\"]|\"\")*\"|\"(?:\\.|[^\"\\\r\n])*\"|'(?:\\.|[^'\\\r\n])+'", re.DOTALL)
OLD_NAMESPACE = rb"Unity\.FoxgloveSDK\.Components\."
IMPORT = re.compile(rb"^(.*?)(using )(?=Unity\.FoxgloveSDK\.Components;(\r?\n)?)", re.MULTILINE)

# Published history keeps the old name, and so does the code that knows both names.
# These files still move with their folder.
KEEP_TEXT = re.compile(
    r"(^|/)CHANGELOG\.md$|^PAPER\.md$|^CITATION\.cff$|^docs/releases/|^docs/research-workstream-g-closure\.md$"
    r"|^Scripts/migration/|/OldNames/|/(TerunOldNames|TerunContractIdentity)\.cs$"
    r"|/Tools~/foxrun_to_terun\.py$|/Documentation~/[a-z]+/16_[^/]*FoxRun[^/]*\.md$"
)


def git(root: Path, *arguments: str) -> bytes:
    """Run one Git command in the checkout and return its output."""

    return subprocess.run(["git", "-C", str(root), *arguments], check=True, stdout=subprocess.PIPE).stdout


def substitute(rules: tuple, data: bytes) -> bytes:
    """Apply the rules in their order."""

    for pattern, replacement in rules:
        data = re.sub(pattern, replacement, data)
    return data


def update_sorted_list(path: str, data: bytes) -> bytes:
    """Keep the list of delegate targets, which the analyzer reads in ordinal order, valid."""

    if path != "Scripts/validation/source_text_delegate_targets.tsv":
        return data
    data = re.sub(OLD_NAMESPACE + rb"(?=" + USER_TYPES + rb")", b"Terun.", data)
    return b"".join(sorted(data.splitlines(keepends=True)))


def import_user_types(path: str, data: bytes) -> bytes:
    """Write the user types with the namespace Terun."""

    if not path.endswith((".cs", ".cs.txt", ".md", ".py")):
        return data
    data = re.sub(rb"(using static |using \w+ = |\")" + OLD_NAMESPACE + rb"(?=" + USER_TYPES + rb")", rb"\1Terun.", data)
    data = re.sub(rb"(?<![\w.])(?:(?:global::)?Unity\.FoxgloveSDK\.)?Components\.(?=" + USER_TYPES + rb")", b"global::Terun.", data)
    # Code can use a type itself, and it can contain a program that uses the type as a text.
    texts = [match.span() for match in TEXT_IN_CODE.finditer(data)] if path.endswith(".cs") else []
    in_code = bool(USES_USER_TYPE.search(TEXT_IN_CODE.sub(b" ", data) if texts else data))
    in_text = bool(USES_USER_TYPE.search(re.sub(rb"(?m)(?<!/)//(?!/).*$", b"", data)))

    def add(match: re.Match) -> bytes:
        """Return the import of the old namespace with the new import before it."""

        inside = any(start < match.start(2) < end for start, end in texts)
        if not (in_text if inside else in_code):
            return match[0]
        if (match.string[:match.start()] + match[1]).rstrip().endswith(b"using Terun;"):
            return match[0]
        indent = match[1] if match[1].isspace() else b""
        return match[1] + b"using Terun;" + (match[3] + indent if match[3] else b" ") + match[2]

    data = IMPORT.sub(add, data)
    if not in_code or not path.endswith(".cs") or re.search(rb"(?m)^\s*using Terun;", TEXT_IN_CODE.sub(b" ", data)):
        return data
    end = b"\r\n" if b"\r\n" in data else b"\n"
    system = list(re.finditer(rb"(?m)^using System[\w.]*;\r?\n", data))
    if system:
        return data[:system[-1].end()] + b"using Terun;" + end + data[system[-1].end():]
    first = re.search(rb"(?m)^(?:using |namespace |\[assembly|public |internal )", data)
    gap = b"" if first[0] == b"using " else end
    return data[:first.start()] + b"using Terun;" + end + gap + data[first.start():]


def on_disk(root: Path, path: str) -> str:
    """Return a path that also works beyond the old limit of 260 characters."""

    full = os.path.abspath(os.path.join(root, path))
    return "\\\\?\\" + full if os.name == "nt" else full


def plan(root: Path, stage: str) -> tuple[dict[str, bytes], dict[str, str]]:
    """Return the new contents and the new paths, both by old path."""

    rules = STAGES[stage]
    tracked = [name for name in git(root, "ls-files", "-z").decode("utf-8").split("\0") if name]
    with ThreadPoolExecutor() as pool:
        texts = dict(zip(tracked, pool.map(lambda path: Path(on_disk(root, path)).read_bytes(), tracked)))
    contents: dict[str, bytes] = {}
    moves: dict[str, str] = {}
    for path in tracked:
        target = substitute(rules, path.encode("utf-8")).decode("utf-8")
        if target != path:
            moves[path] = target
        if KEEP_TEXT.search(path):
            continue
        data = texts[path]
        if b"\0" in data[:8192]:
            continue
        changed = substitute(rules, data)
        if stage == "all" and not path.startswith("Packages/dev.unity2foxglove.rerun/"):
            changed = update_sorted_list(path, import_user_types(path, changed))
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
    contents, moves = plan(arguments.root, arguments.stage)
    print(f"{len(contents)} files change, {len(moves)} files move")
    if arguments.apply:
        apply(arguments.root, contents, moves)
    return 0


if __name__ == "__main__":
    sys.exit(main())
