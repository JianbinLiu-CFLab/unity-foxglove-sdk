# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Module: Scripts/smoke/ros2/regression_checks
# Purpose: AST and workflow contract checks for Phase 163-31 Jazzy builder/validator and Phase 163-26 CI wiring.

from __future__ import annotations

import ast
import pathlib
import re
import shlex
import tempfile
import unittest

REPO_ROOT = pathlib.Path(__file__).resolve().parents[4]
JAZZY_DIR = REPO_ROOT / "Scripts/ros2forunity/windows/jazzy"
VAL_SECTIONS_DIR = JAZZY_DIR / "validate_r2fu_runtime_package/sections"
RUN_CI_DIR = REPO_ROOT / "Scripts/release/run_ci"


def _parse_ast(path: pathlib.Path) -> ast.Module:
    """Parse a Python source file as UTF-8 into an AST module."""
    return ast.parse(path.read_text(encoding="utf-8"), filename=str(path))


def _string_constants(tree: ast.AST) -> set[str]:
    """Collect all string literal constant values within an AST subtree."""
    return {
        node.value
        for node in ast.walk(tree)
        if isinstance(node, ast.Constant) and isinstance(node.value, str)
    }


def _assign_targets(tree: ast.AST) -> dict[str, ast.expr]:
    """Map simple assigned names to their RHS AST expressions."""
    result: dict[str, ast.expr] = {}
    for node in ast.walk(tree):
        if isinstance(node, ast.Assign):
            for target in node.targets:
                if isinstance(target, ast.Name):
                    result[target.id] = node.value
        elif isinstance(node, ast.AnnAssign) and isinstance(node.target, ast.Name) and node.value is not None:
            result[node.target.id] = node.value
    return result


def _get_func(tree: ast.Module, name: str) -> ast.FunctionDef:
    """Return the unique top-level function definition with the requested name."""
    matches = [n for n in tree.body if isinstance(n, ast.FunctionDef) and n.name == name]
    if len(matches) != 1:
        raise AssertionError(f"Expected 1 top-level function {name}, found {len(matches)}")
    return matches[0]


def _strip_comment(text: str) -> str:
    """Strip an unquoted trailing YAML or shell comment from a single line."""
    in_single = False
    in_double = False
    escaped = False
    for idx, ch in enumerate(text):
        if escaped:
            escaped = False
            continue
        if ch == "\\" and in_double:
            escaped = True
            continue
        if ch == "'" and not in_double:
            in_single = not in_single
        elif ch == '"' and not in_single:
            in_double = not in_double
        elif ch == "#" and not in_single and not in_double and (idx == 0 or text[idx - 1].isspace()):
            return text[:idx].rstrip()
    return text.rstrip()


def _is_unconditional_if(expr: str | None) -> bool:
    """Return True only when an if expression is absent or explicitly unconditional."""
    if expr is None:
        return True
    value = _strip_comment(expr).strip()
    if len(value) >= 2 and value[0] == value[-1] and value[0] in {"'", '"'}:
        value = value[1:-1].strip()
    if value.startswith("${{") and value.endswith("}}"):
        value = value[3:-2].strip()
    return " ".join(value.lower().split()) in {"true", "always()"}


_SHELL_CONTROL_RE = re.compile(r"<<|&&|\|\||[;&|<>`]|\$\(")
_PYTHON_EXE_RE = re.compile(r"python(?:\d+(?:\.\d+)*)?(?:\.exe)?")
_PYTHON_FLAGS = frozenset({"-B", "-E", "-I", "-O", "-OO", "-s", "-S", "-u"})


def _parse_direct_python_script(command: str) -> str | None:
    """Return the script path when command is a direct Python script call, else None."""
    if _SHELL_CONTROL_RE.search(command):
        return None
    try:
        tokens = shlex.split(command, posix=True)
    except ValueError:
        return None
    if len(tokens) < 2:
        return None
    if not _PYTHON_EXE_RE.fullmatch(pathlib.PurePosixPath(tokens[0]).name.lower()):
        return None
    arg_idx = 1
    while arg_idx < len(tokens) and tokens[arg_idx] in _PYTHON_FLAGS:
        arg_idx += 1
    if arg_idx >= len(tokens) or tokens[arg_idx].startswith("-"):
        return None
    return tokens[arg_idx].replace("\\", "/")


def _split_yaml_key_value(line: str) -> tuple[str, str] | None:
    """Split a YAML mapping line into a normalized key name and value scalar."""
    text = _strip_comment(line).strip()
    if not text:
        return None
    if text[0] in {"'", '"'}:
        quote = text[0]
        end = 1
        while end < len(text):
            if text[end] == "\\" and quote == '"' and end + 1 < len(text):
                end += 2
                continue
            if text[end] == quote:
                if quote == "'" and end + 1 < len(text) and text[end + 1] == "'":
                    end += 2
                    continue
                break
            end += 1
        if end >= len(text) or text[end] != quote:
            return None
        key = text[1:end]
        if quote == "'" and "''" in key:
            key = key.replace("''", "'")
        rest = text[end + 1:].lstrip()
        if not rest.startswith(":"):
            return None
        if len(rest) > 1 and not rest[1].isspace():
            return None
        return key, rest[1:].strip()
    colon = text.find(":")
    if colon <= 0:
        return None
    if colon + 1 < len(text) and not text[colon + 1].isspace():
        return None
    return text[:colon].strip(), text[colon + 1:].strip()


def _read_yaml_scalar(lines: list[str], idx: int, base_indent: int, rest: str) -> tuple[str, int]:
    """Read a single-line or block YAML scalar starting at idx."""
    if rest not in {"|", ">", "|-", ">-", "|+", ">+"}:
        return rest, idx + 1
    parts: list[str] = []
    idx += 1
    while idx < len(lines):
        blk = lines[idx]
        blk_stripped = blk.strip()
        if not blk_stripped:
            idx += 1
            continue
        if len(blk) - len(blk.lstrip()) <= base_indent:
            break
        parts.append(blk_stripped)
        idx += 1
    return " ".join(parts), idx


def _workflow_direct_python_scripts(path: pathlib.Path) -> set[str]:
    """Return Python scripts directly and unconditionally invoked by workflow jobs and steps."""
    scripts: set[str] = set()
    lines = path.read_text(encoding="utf-8").splitlines()
    in_jobs = False
    job_indent: int | None = None
    job_prop_indent: int | None = None
    job_ifs: list[str] = []
    job_scripts: set[str] = set()
    in_steps = False
    steps_indent: int | None = None
    step_indent: int | None = None
    step_ifs: list[str] = []
    step_lines: list[str] = []

    def _flush_step() -> None:
        """Record direct Python script calls when every step line is unconditional and direct."""
        nonlocal step_ifs, step_lines
        if (
            step_lines
            and all(_is_unconditional_if(cond) for cond in step_ifs)
            and all(_parse_direct_python_script(line) is not None for line in step_lines)
        ):
            for line in step_lines:
                parsed = _parse_direct_python_script(line)
                if parsed is not None:
                    job_scripts.add(parsed)
        step_ifs = []
        step_lines = []

    def _flush_job() -> None:
        """Promote buffered job script calls only when every job-level if is unconditional."""
        nonlocal job_ifs, job_scripts
        _flush_step()
        if all(_is_unconditional_if(cond) for cond in job_ifs):
            scripts.update(job_scripts)
        job_ifs = []
        job_scripts = set()

    def _read_run_block(start_idx: int, base_indent: int, rest: str) -> tuple[list[str], int]:
        """Collect comment-stripped command lines from a YAML run scalar."""
        if rest and rest not in {"|", ">", "|-", ">-", "|+", ">+"}:
            cleaned = _strip_comment(rest).strip()
            if len(cleaned) >= 2 and cleaned[0] == cleaned[-1] and cleaned[0] in {"'", '"'}:
                cleaned = _strip_comment(cleaned[1:-1]).strip()
            return ([cleaned] if cleaned else []), start_idx + 1
        collected: list[str] = []
        cursor = start_idx + 1
        while cursor < len(lines):
            blk = lines[cursor]
            blk_stripped = blk.strip()
            if not blk_stripped:
                cursor += 1
                continue
            if len(blk) - len(blk.lstrip()) <= base_indent:
                break
            cleaned = _strip_comment(blk_stripped).strip()
            if cleaned:
                collected.append(cleaned)
            cursor += 1
        return collected, cursor

    idx = 0
    while idx < len(lines):
        raw = lines[idx]
        stripped = raw.strip()
        if not stripped or stripped.startswith("#"):
            idx += 1
            continue
        indent = len(raw) - len(raw.lstrip())
        if indent == 0:
            _flush_job()
            kv = _split_yaml_key_value(stripped)
            in_jobs = kv is not None and kv[0] == "jobs" and kv[1] == ""
            job_indent = None
            job_prop_indent = None
            in_steps = False
            steps_indent = None
            step_indent = None
            idx += 1
            continue
        if not in_jobs:
            idx += 1
            continue

        if job_indent is None or indent <= job_indent:
            if _split_yaml_key_value(stripped) is not None:
                _flush_job()
                job_indent = indent
                job_prop_indent = None
                in_steps = False
                steps_indent = None
                step_indent = None
            idx += 1
            continue

        if job_prop_indent is None:
            job_prop_indent = indent

        if in_steps and steps_indent is not None and indent <= steps_indent:
            if not (indent == steps_indent and stripped.startswith("-")):
                _flush_step()
                in_steps = False
                steps_indent = None
                step_indent = None

        if not in_steps:
            if indent == job_prop_indent:
                if _strip_comment(stripped).startswith("?"):
                    job_ifs.append("?")
                    idx += 1
                    continue
                kv = _split_yaml_key_value(stripped)
                if kv is not None and kv[0] == "steps" and kv[1] == "":
                    in_steps = True
                    steps_indent = indent
                    step_indent = None
                    idx += 1
                    continue
                if kv is not None and kv[0] == "if":
                    expr, idx = _read_yaml_scalar(lines, idx, indent, kv[1])
                    job_ifs.append(expr)
                    continue
            idx += 1
            continue

        if stripped.startswith("-") and (len(stripped) == 1 or stripped[1].isspace()):
            if step_indent is None or indent <= step_indent:
                _flush_step()
                step_indent = indent
                item_rest = stripped[1:].lstrip()
                item_indent = indent + (len(stripped) - len(stripped[1:].lstrip()))
                if _strip_comment(item_rest).startswith("?"):
                    step_ifs.append("?")
                    idx += 1
                    continue
                item_kv = _split_yaml_key_value(item_rest)
                if item_kv is not None and item_kv[0] == "if":
                    expr, idx = _read_yaml_scalar(lines, idx, item_indent, item_kv[1])
                    step_ifs.append(expr)
                    continue
                if item_kv is not None and item_kv[0] == "run":
                    cmds, idx = _read_run_block(idx, item_indent, item_kv[1])
                    step_lines.extend(cmds)
                    continue
            idx += 1
            continue

        if step_indent is not None and indent > step_indent:
            if _strip_comment(stripped).startswith("?"):
                step_ifs.append("?")
                idx += 1
                continue
            step_kv = _split_yaml_key_value(stripped)
            if step_kv is not None and step_kv[0] == "if":
                expr, idx = _read_yaml_scalar(lines, idx, indent, step_kv[1])
                step_ifs.append(expr)
                continue
            if step_kv is not None and step_kv[0] == "run":
                cmds, idx = _read_run_block(idx, indent, step_kv[1])
                step_lines.extend(cmds)
                continue

        idx += 1

    _flush_job()
    return scripts


class R2fuBuilderAndCiContractTests(unittest.TestCase):
    """AST and workflow contract tests covering Phase 163-31 and Phase 163-26 script rules."""

    def test_phase163_31_jazzy_builder_and_validator_contracts(self) -> None:
        """Verify Jazzy builder section loading and validator lifecycle/path-guard checks."""
        builder = _parse_ast(JAZZY_DIR / "build_r2fu_runtime_package.py")
        b_assigns = _assign_targets(builder)
        self.assertIn("PACKAGE_PATH_BLOCK", b_assigns)
        self.assertEqual(ast.unparse(b_assigns["LOCAL_PATCH_OVERLAY_FILES"]), "set()")
        loader = _get_func(builder, "_load_source_sections")
        l_assigns = _assign_targets(loader)
        self.assertEqual(ast.unparse(l_assigns["section_dir"]), "Path(__file__).with_name('Decomposed') / 'build_r2fu_runtime_package'")
        self.assertIn("sections.manifest", _string_constants(loader))

        foundation = _parse_ast(VAL_SECTIONS_DIR / "checks_foundation.py")
        runtime = _parse_ast(VAL_SECTIONS_DIR / "checks_runtime.py")
        self.assertIn("unity_editor_using_is_guarded", {n.name for n in foundation.body if isinstance(n, ast.FunctionDef)})
        self.assertTrue(
            any(
                isinstance(n, ast.BinOp) and ast.unparse(n) == "RUNTIME_ROOT / 'Scripts' / 'ROS2UnityCore.cs'"
                for n in ast.walk(foundation)
            ),
            "checks_foundation must explicitly require RUNTIME_ROOT / 'Scripts' / 'ROS2UnityCore.cs'",
        )

        pkg_patch = _get_func(runtime, "check_package_path_patch")
        pkg_patch_lits = _string_constants(pkg_patch)
        self.assertIn("PackageInfo.FindForAssetPath", pkg_patch_lits)
        self.assertTrue(
            any(
                isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id == "unity_editor_using_is_guarded"
                for n in ast.walk(pkg_patch)
            ),
            "check_package_path_patch must call unity_editor_using_is_guarded",
        )

        src_patches = _get_func(runtime, "check_runtime_source_patches")
        src_lits = _string_constants(src_patches)
        for required in (
            "ROS2UnityComponent uses the RC executor and snapshot contract",
            "ROS2UnityCore uses the RC executor and snapshot contract",
            "ROS2ForUnity uses RC lifecycle ownership",
            "SetStandaloneRmwImplementation",
        ):
            self.assertIn(required, src_lits)

    def test_phase163_26_package_validator_ci_wiring(self) -> None:
        """Verify release package, entrypoint, and analyzer validators stay wired unconditionally."""
        pkg_scripts = _workflow_direct_python_scripts(REPO_ROOT / ".github/workflows/package-check.yml")
        dotnet_scripts = _workflow_direct_python_scripts(REPO_ROOT / ".github/workflows/dotnet-tests.yml")
        self.assertIn("Scripts/package/validate_unity_package.py", pkg_scripts)
        self.assertIn("Scripts/package/validate_local_entrypoints.py", pkg_scripts)
        self.assertIn("Scripts/package/validate_source_generator_dll.py", dotnet_scripts)

        cli_tree = _parse_ast(RUN_CI_DIR / "cli.py")
        found_tree = _parse_ast(RUN_CI_DIR / "foundation.py")
        cli_lits = _string_constants(cli_tree)
        self.assertIn("Scripts/package/validate_unity_package.py", cli_lits)
        self.assertIn("Scripts/package/validate_local_entrypoints.py", cli_lits)
        f_assigns = _assign_targets(found_tree)
        self.assertEqual(
            ast.literal_eval(f_assigns["SOURCE_GENERATOR_VALIDATOR"]),
            "Scripts/package/validate_source_generator_dll.py",
        )

    def test_workflow_direct_python_scripts_is_fail_closed(self) -> None:
        """Verify conditional jobs/steps, shell control syntax, heredocs, and comments are rejected."""
        workflow_yaml = "\n".join([
            "name: sample",
            "on: [push]",
            "jobs:",
            "  enabled_job:",
            "    runs-on: ubuntu-latest",
            "    steps:",
            "      - name: Unconditional step",
            "        run: python3 unconditional.py # trailing comment",
            "      - name: Always step",
            "        if: always()",
            "        run: python always_step.py",
            "      - name: True step",
            "        if: ${{ true }}",
            "        run: python3 -B true_step.py",
            "      - name: Disabled false",
            "        if: false",
            "        run: python3 disabled_false.py",
            "      - name: Disabled after run",
            "        run: python3 disabled_after.py",
            "        if: ${{ false }}",
            "      - name: Disabled comparison",
            "        if: ${{ 1 == 0 }}",
            "        run: python3 disabled_cmp.py",
            "      - name: Unknown condition rejected",
            "        if: true || false && false",
            "        run: python3 conditional_step.py",
            "      - name: Short-circuited or rejected",
            "        run: true || python3 short_circuited.py",
            "      - name: Heredoc rejected",
            "        run: |",
            "          cat <<'EOF'",
            "          python3 heredoc.py",
            "          EOF",
            "      - name: Early exit rejected",
            "        run: |",
            "          exit 0",
            "          python3 after_exit.py",
            "      - name: Commented validator rejected",
            "        run: echo skipped # Scripts/package/validate_unity_package.py",
            "      - name: Echo validator rejected",
            "        run: echo Scripts/package/validate_unity_package.py",
            "      - name: Double-quoted step if rejected",
            "        \"if\": false",
            "        run: python3 dq_step_if.py",
            "      - name: Single-quoted step if rejected",
            "        'if': false",
            "        run: python3 sq_step_if.py",
            "      - name: Spaced step if rejected",
            "        if : false",
            "        run: python3 spaced_step_if.py",
            "  gated_job_before:",
            "    if: ${{ 1 == 0 }}",
            "    runs-on: ubuntu-latest",
            "    steps:",
            "      - run: python3 gated_before.py",
            "  gated_job_quoted_if:",
            "    \"if\": false",
            "    runs-on: ubuntu-latest",
            "    steps:",
            "      - run: python3 gated_quoted_job.py",
            "  gated_job_single_quoted_if:",
            "    'if': false",
            "    runs-on: ubuntu-latest",
            "    steps:",
            "      - run: python3 gated_sq_job.py",
            "  gated_job_after:",
            "    runs-on: ubuntu-latest",
            "    steps:",
            "      - run: python3 gated_after.py",
            "    if: false",
            "  enabled_after_gated:",
            "    runs-on: ubuntu-latest",
            "    steps:",
            "      - run: python3 active_after.py",
        ]) + "\n"
        with tempfile.TemporaryDirectory() as tmp:
            wf = pathlib.Path(tmp) / "wf.yml"
            wf.write_text(workflow_yaml, encoding="utf-8")
            scripts = _workflow_direct_python_scripts(wf)
        self.assertEqual(scripts, {"unconditional.py", "always_step.py", "true_step.py", "active_after.py"})


if __name__ == "__main__":
    unittest.main()
