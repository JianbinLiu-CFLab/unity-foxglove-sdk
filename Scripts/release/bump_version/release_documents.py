# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Release document, install URL, changelog, and release-note synchronization."""

from __future__ import annotations

from .foundation import *

_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "bump_version.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE


class ReleaseDocumentUpdatesMixin:
    """Provides README, install URL, citation, changelog, and release-note updates."""

    # README exposes only the current release; historical notes remain in docs/releases.
    KEEP_RELEASE_NOTES = 1

    def update_readme(self, old_version: str) -> None:
        """Update root README badges and release-note links for the target version."""
        path = self.root / "README.md"
        text = self.read(path)
        old = re.escape(old_version)
        text = self.sub_exactly_once(
            path,
            text,
            rf"(?m)^(\[!\[Release\]\(https://img\.shields\.io/badge/release-)v{old}(-green\)\]\([^)]+\))$",
            rf"\g<1>v{self.version}\g<2>",
            "README release badge",
        )
        text = self.sub_exactly_once(
            path,
            text,
            rf"(?m)^(.*Windows is verified for )v{old}(;.*)$",
            rf"\g<1>v{self.version}\g<2>",
            "README verified Windows version note",
        )

        release_note_link = (
            r"\[v(?P<ver>\d+\.\d+\.\d+) release notes\]"
            r"\(docs/releases/RELEASE_NOTES_v(?P=ver)\.md\)"
        )
        release_note_re = re.compile(release_note_link)
        current_release_note = (
            f"[v{self.version} release notes]"
            f"(docs/releases/RELEASE_NOTES_v{self.version}.md)"
        )
        text = self.sub_exactly_once(
            path,
            text,
            rf"\[v{old} release notes\]"
            rf"\(docs/releases/RELEASE_NOTES_v{old}\.md\)",
            current_release_note,
            "README current release-note link",
        )

        # Keep the first link in place (inline navigation or a legacy bullet) and
        # remove only historical standalone bullets. Ambiguous inline duplicates
        # fail closed instead of silently corrupting prose.
        hits = list(release_note_re.finditer(text))
        if len(hits) > self.KEEP_RELEASE_NOTES:
            for hit in reversed(hits[self.KEEP_RELEASE_NOTES :]):
                line_start = text.rfind("\n", 0, hit.start()) + 1
                line_end = text.find("\n", hit.end())
                if line_end < 0:
                    line_end = len(text)
                line = text[line_start:line_end].rstrip("\r")
                if line != "- " + hit.group(0):
                    raise ValueError(
                        "Historical README release-note links must be standalone bullets "
                        f"in {self.rel(path)}."
                    )
                remove_end = line_end + (1 if line_end < len(text) else 0)
                text = text[:line_start] + text[remove_end:]

        text = re.sub(
            r"(?m)^- \[Release notes archive\]\(docs/releases/\)\r?\n?",
            "",
            text,
        )

        self.write_if_changed(path, text, f"update README version references to {self.version}")

    def update_install_doc_urls(self) -> None:
        """Pin SDK Git install URLs in README and localized quick-start docs to #v<version>."""
        pattern = rf"(?:{re.escape(SDK_GIT_URL_BASE)}|{re.escape(FORMER_SDK_GIT_URL_BASE)})(?:#v\d+\.\d+\.\d+)?(?=\s|$)"
        for relative in SDK_INSTALL_URL_DOC_PATHS:
            path = self.root / relative
            if not path.is_file():
                continue
            text = self.read(path)
            if f"{FORMER_SDK_GIT_URL_BASE}#v{self.version}" in text:
                continue
            updated = self.sub_exactly_once(
                path,
                text,
                pattern,
                f"{SDK_GIT_URL_BASE}#v{self.version}",
                "SDK Git install URL",
            )
            self.write_if_changed(
                path,
                updated,
                f"pin SDK Git install URL to #v{self.version}",
            )

    def update_package_readme(self, old_version: str) -> None:
        """Update the package README verified-version note."""
        path = self.root / SDK_PACKAGE / "README.md"
        text = self.read(path)
        text = self.sub_exactly_once(
            path,
            text,
            rf"(?m)^(- Editor \+ Standalone Player\. Windows is verified for )v{re.escape(old_version)}(;.*)$",
            rf"\g<1>v{self.version}\g<2>",
            "package README verified Windows version note",
        )
        self.write_if_changed(path, text, f"update package README verified version to {self.version}")

    def update_citation(self) -> None:
        """Update software citation release metadata."""
        path = self.root / "CITATION.cff"
        text = self.read(path)
        text = self.sub_exactly_once(
            path,
            text,
            r'(?m)^version:\s*"[0-9]+\.[0-9]+\.[0-9]+"\s*$',
            f'version: "{self.version}"',
            "CITATION.cff version",
        )
        text = self.sub_exactly_once(
            path,
            text,
            r'(?m)^date-released:\s*"[0-9]{4}-[0-9]{2}-[0-9]{2}"\s*$',
            f'date-released: "{self.release_date}"',
            "CITATION.cff release date",
        )
        self.write_if_changed(path, text, f"update CITATION.cff metadata to {self.version}")

    def _extract_existing_changelog_section(self, text: str) -> str:
        """Return the body of an already-released changelog section when present."""
        match = re.search(
            rf"(?ms)^## {re.escape(self.version)} - [^\n]*\r?\n(?P<body>.*?)(?=^## \d+\.\d+\.\d+ - |\Z)",
            text,
        )
        return match.group("body").strip() if match is not None else ""

    def update_changelog(self) -> None:
        """Promote Unreleased notes or insert a stub for the target version."""
        path = self.root / "CHANGELOG.md"
        text = self.read(path)
        heading = f"## {self.version} - "
        if heading in text:
            self._promoted_changelog_body = self._extract_existing_changelog_section(text)
            return

        stub_entry = (
            f"## {self.version} - {self.release_date}\n\n"
            "### Added\n\n"
            "- Version prepared for the next Unity2Foxglove package release.\n\n"
            "### Changed\n\n"
            "- Release notes and package metadata are synchronized for this version.\n\n"
            "### Verified\n\n"
            "- Runtime validation suite should be run before tagging this release.\n"
            "- Release package validation should be run before tagging this release.\n\n"
        )

        unreleased = re.search(
            r"(?ms)^## Unreleased[ \t]*\r?\n(?P<body>.*?)(?=^## \d+\.\d+\.\d+ - )",
            text,
        )
        if unreleased is not None:
            body = unreleased.group("body").strip()
            self._promoted_changelog_body = body
            entry = (
                f"## {self.version} - {self.release_date}\n\n{body}\n\n"
                if body
                else stub_entry
            )
            replacement = "## Unreleased\n\n" + entry
            text = text[: unreleased.start()] + replacement + text[unreleased.end() :]
            self.write_if_changed(path, text, f"promote Unreleased notes to {self.version}")
            return

        insertion = re.search(r"(?m)^---\n\n(?=## \d+\.\d+\.\d+ - )", text)
        if insertion is None:
            raise ValueError(f"Cannot find changelog insertion point in {self.rel(path)}")
        self._promoted_changelog_body = ""
        text = text[: insertion.end()] + stub_entry + text[insertion.end() :]
        self.write_if_changed(path, text, f"insert changelog section for {self.version}")

    @staticmethod
    def _unwrap_markdown_list_items(text: str) -> str:
        """Join hard-wrapped list continuation lines while preserving all other Markdown blocks."""
        list_item_re = re.compile(r"^([ ]*)(?:[-*+]|\d+[.)])[ ]{1,4}(?=\S)")
        fence_re = re.compile(r"^([ ]*)(`{3,}|~{3,})(.*)$")
        thematic_break_re = re.compile(r"^([-*_])(?:[ \t]*\1){2,}$")
        ref_link_re = re.compile(r"^[ \t]*\[[^\]]+\]:[ \t]*\S")
        table_sep_re = re.compile(
            r"^[ \t]*\|?[ \t]*:?-{1,}:?[ \t]*(?:\|[ \t]*:?-{1,}:?[ \t]*)+\|?[ \t]*$"
        )
        lines = [raw.rstrip("\r") for raw in text.splitlines()]
        output: list[str] = []
        in_fence = False
        fence_char = ""
        fence_len = 0
        list_content_indent: int | None = None

        for idx, clean_line in enumerate(lines):
            stripped = clean_line.strip()
            fence_match = fence_re.match(clean_line)
            if in_fence:
                if (
                    fence_match
                    and fence_match.group(2)[0] == fence_char
                    and len(fence_match.group(2)) >= fence_len
                    and not fence_match.group(3).strip()
                ):
                    in_fence = False
                    fence_char = ""
                    fence_len = 0
                list_content_indent = None
                output.append(clean_line)
                continue

            if not stripped:
                list_content_indent = None
                output.append("")
                continue

            if clean_line.startswith("\t"):
                list_content_indent = None
                output.append(clean_line)
                continue

            lead = len(clean_line) - len(clean_line.lstrip(" "))
            max_structural_indent = (
                3 if list_content_indent is None else list_content_indent + 3
            )

            if (
                fence_match
                and lead <= max_structural_indent
                and not (fence_match.group(2)[0] == "`" and "`" in fence_match.group(3))
            ):
                in_fence = True
                fence_char = fence_match.group(2)[0]
                fence_len = len(fence_match.group(2))
                list_content_indent = None
                output.append(clean_line)
                continue

            if (
                stripped.startswith("#")
                or stripped.startswith(">")
                or stripped.startswith("|")
                or thematic_break_re.match(stripped)
                or ref_link_re.match(clean_line)
                or (
                    "|" in stripped
                    and idx + 1 < len(lines)
                    and table_sep_re.match(lines[idx + 1]) is not None
                )
            ):
                list_content_indent = None
                output.append(clean_line)
                continue

            item_match = list_item_re.match(clean_line)
            if item_match and lead <= max_structural_indent:
                item_fence = fence_re.match(clean_line[item_match.end() :])
                if item_fence and not (
                    item_fence.group(2)[0] == "`" and "`" in item_fence.group(3)
                ):
                    in_fence = True
                    fence_char = item_fence.group(2)[0]
                    fence_len = len(item_fence.group(2))
                    list_content_indent = None
                else:
                    list_content_indent = item_match.end()
                output.append(clean_line)
                continue

            if list_content_indent is not None and lead == list_content_indent and output:
                prev = output[-1]
                trailing_backslashes = len(prev) - len(prev.rstrip("\\"))
                if not prev.endswith("  ") and trailing_backslashes % 2 == 0:
                    output[-1] = f"{prev.rstrip(' \t')} {stripped}"
                    continue

            list_content_indent = None
            output.append(clean_line)

        return "\n".join(output)

    def create_release_notes(self) -> None:
        """Create release notes populated from promoted changelog notes, or a stub when empty."""
        path = self.root / "docs/releases" / f"RELEASE_NOTES_v{self.version}.md"
        if path.exists():
            return

        promoted = self._unwrap_markdown_list_items(
            getattr(self, "_promoted_changelog_body", "").strip()
        )
        if promoted:
            content = (
                f"# Unity2Foxglove v{self.version} Release Notes\n\n"
                f"Release date: {self.release_date}\n\n"
                "## Install\n\n"
                "Install this release in Unity Package Manager via Git URL:\n\n"
                "```text\n"
                f"{SDK_GIT_URL_BASE}#v{self.version}\n"
                "```\n\n"
                "## Changes\n\n"
                f"{promoted}\n\n"
                "## Verification\n\n"
                "```bash\n"
                f"dotnet test --no-restore {SDK_PACKAGE}/Tests/Unit/FoxgloveSdk.UnitTests.csproj\n"
                "python Scripts/package/validate_unity_package.py\n"
                "python Scripts/package/validate_phase186_package_matrix.py\n"
                "```\n"
            )
        else:
            content = (
                f"# Unity2Foxglove v{self.version} Release Notes\n\n"
                f"Release date: {self.release_date}\n\n"
                f"Unity2Foxglove v{self.version} prepares the next package release. Replace this summary "
                "with the final user-facing release description before publishing.\n\n"
                "## Highlights\n\n"
                "- Version metadata and release documents have been prepared.\n\n"
                "## Compatibility Notes\n\n"
                "- Existing Unity scenes keep serialized Inspector values unless changed manually.\n\n"
                "## Verification\n\n"
                "Run before publishing the release:\n\n"
                "```bash\n"
                f"dotnet test --no-restore {SDK_PACKAGE}/Tests/Unit/FoxgloveSdk.UnitTests.csproj\n"
                "python Scripts/package/validate_unity_package.py\n"
                "python Scripts/performance/run_baseline.py --quick --output build/performance/release\n"
                "```\n"
            )
        self.write_if_changed(path, content, f"create release notes for {self.version}")


__all__ = [name for name in globals() if not name.startswith("__")]
