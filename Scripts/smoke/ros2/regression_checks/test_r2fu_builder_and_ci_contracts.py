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


_GHA_TOKEN_RE = re.compile(
    r"""\s*(?:
        (?P<op>&&|\|\||==|!=|<=|>=|[()!<>])
        | (?P<sq>'(?:''|[^'])*')
        | (?P<dq>"(?:\\.|[^"])*")
        | (?P<word>[^\s()!&|<>=,'"]+)
    )""",
    re.VERBOSE,
)


def _eval_gha_if(expr: str) -> bool | None:
    """Evaluate a GitHub Actions boolean if expression with Kleene 3-valued logic."""
    tokens = [(m.lastgroup or "", m.group(m.lastgroup or "")) for m in _GHA_TOKEN_RE.finditer(expr)]
    if not tokens:
        return None
    pos = 0

    def _peek() -> tuple[str, str] | None:
        """Return the current token without advancing."""
        return tokens[pos] if pos < len(tokens) else None

    def _consume() -> tuple[str, str]:
        """Consume and return the current token."""
        nonlocal pos
        tok = tokens[pos]
        pos += 1
        return tok

    def _parse_or() -> bool | None:
        """Parse logical OR expressions with lowest precedence."""
        left = _parse_and()
        while (tok := _peek()) is not None and tok == ("op", "||"):
            _consume()
            right = _parse_and()
            if left is True or right is True:
                left = True
            elif left is False and right is False:
                left = False
            else:
                left = None
        return left

    def _parse_and() -> bool | None:
        """Parse logical AND expressions with higher precedence than OR."""
        left = _parse_unary()
        while (tok := _peek()) is not None and tok == ("op", "&&"):
            _consume()
            right = _parse_unary()
            if left is False or right is False:
                left = False
            elif left is True and right is True:
                left = True
            else:
                left = None
        return left

    def _parse_unary() -> bool | None:
        """Parse unary logical negation."""
        if (tok := _peek()) is not None and tok == ("op", "!"):
            _consume()
            val = _parse_unary()
            return None if val is None else not val
        return _parse_comparison()

    def _parse_atom() -> bool | None:
        """Parse a parenthesized expression, literal, function call, or identifier."""
        tok = _peek()
        if tok is None:
            return None
        kind, text = _consume()
        if kind == "op" and text == "(":
            val = _parse_or()
            if _peek() == ("op", ")"):
                _consume()
            return val
        if kind == "word" and _peek() == ("op", "("):
            depth = 0
            while (nxt := _peek()) is not None:
                _, ntext = _consume()
                if ntext == "(":
                    depth += 1
                elif ntext == ")":
                    depth -= 1
                    if depth == 0:
                        break
            return None
        if kind == "sq":
            return len(text[1:-1]) > 0
        if kind == "dq":
            return len(text[1:-1]) > 0
        low = text.lower()
        if low == "true":
            return True
        if low in {"false", "null"}:
            return False
        if re.fullmatch(r"[+-]?(?:\d+(?:\.\d+)?|\.\d+)", text):
            return float(text) != 0.0
        return None

    def _parse_comparison() -> bool | None:
        """Treat relational comparisons as unknown rather than evaluating left-hand literals."""
        val = _parse_atom()
        if (tok := _peek()) is not None and tok[0] == "op" and tok[1] in {"==", "!=", "<", "<=", ">", ">="}:
            _consume()
            _parse_atom()
            return None
        return val

    result = _parse_or()
    return result if pos == len(tokens) else None


def _is_disabled_if_condition(expr: str) -> bool:
    """Return True when a GitHub Actions if expression evaluates statically to False."""
    value = _strip_comment(expr).strip()
    if len(value) >= 2 and value[0] == value[-1] and value[0] in {"'", '"'}:
        value = value[1:-1].strip()
    if value.startswith("${{") and value.endswith("}}"):
        value = value[3:-2].strip()
    return _eval_gha_if(value) is False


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


def _invokes_python_script(commands: list[str], script_path: str) -> bool:
    """Return True when any active command line actually invokes the given Python script."""
    allowed_flags = {"-B", "-E", "-I", "-O", "-OO", "-s", "-S", "-u"}
    for command in commands:
        lexer = shlex.shlex(command, posix=True, punctuation_chars=";&|")
        lexer.commenters = "#"
        lexer.whitespace_split = True
        try:
            tokens = list(lexer)
        except ValueError:
            continue
        segments: list[list[str]] = [[]]
        for tok in tokens:
            if tok in {";", "&&", "||", "|"}:
                segments.append([])
            else:
                segments[-1].append(tok)
        for seg in segments:
            if len(seg) < 2:
                continue
            exe = pathlib.PurePosixPath(seg[0]).name.lower()
            if not re.fullmatch(r"python(?:\d+(?:\.\d+)*)?(?:\.exe)?", exe):
                continue
            arg_idx = 1
            while arg_idx < len(seg) and seg[arg_idx] in allowed_flags:
                arg_idx += 1
            if arg_idx < len(seg) and seg[arg_idx].replace("\\", "/") == script_path:
                return True
    return False


def _workflow_run_commands(path: pathlib.Path) -> list[str]:
    """Extract active run command lines from enabled jobs and steps in a workflow file."""
    commands: list[str] = []
    lines = path.read_text(encoding="utf-8").splitlines()
    in_jobs = False
    job_indent: int | None = None
    job_prop_indent: int | None = None
    job_disabled = False
    job_commands: list[str] = []
    in_steps = False
    steps_indent: int | None = None
    step_indent: int | None = None
    step_disabled = False
    step_commands: list[str] = []

    def _flush_step() -> None:
        """Buffer run commands for the current step inside the current job when the step is enabled."""
        nonlocal step_commands, step_disabled
        if not step_disabled:
            job_commands.extend(step_commands)
        step_commands = []
        step_disabled = False

    def _flush_job() -> None:
        """Emit buffered commands for the current job only when the job is enabled."""
        nonlocal job_commands, job_disabled
        _flush_step()
        if not job_disabled:
            commands.extend(job_commands)
        job_commands = []
        job_disabled = False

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
            in_jobs = _strip_comment(stripped) == "jobs:"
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
            if _strip_comment(stripped).endswith(":"):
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
                if _strip_comment(stripped) == "steps:":
                    in_steps = True
                    steps_indent = indent
                    step_indent = None
                    idx += 1
                    continue
                if stripped.startswith("if:"):
                    expr, idx = _read_yaml_scalar(lines, idx, indent, stripped[len("if:"):].strip())
                    if _is_disabled_if_condition(expr):
                        job_disabled = True
                    continue
            idx += 1
            continue

        if stripped.startswith("-") and (len(stripped) == 1 or stripped[1].isspace()):
            if step_indent is None or indent <= step_indent:
                _flush_step()
                step_indent = indent
                item_rest = stripped[1:].lstrip()
                item_indent = indent + (len(stripped) - len(stripped[1:].lstrip()))
                if item_rest.startswith("if:"):
                    expr, idx = _read_yaml_scalar(lines, idx, item_indent, item_rest[len("if:"):].strip())
                    if _is_disabled_if_condition(expr):
                        step_disabled = True
                    continue
                if item_rest.startswith("run:"):
                    cmds, idx = _read_run_block(idx, item_indent, item_rest[len("run:"):].strip())
                    step_commands.extend(cmds)
                    continue
            idx += 1
            continue

        if step_indent is not None and indent > step_indent:
            if stripped.startswith("if:"):
                expr, idx = _read_yaml_scalar(lines, idx, indent, stripped[len("if:"):].strip())
                if _is_disabled_if_condition(expr):
                    step_disabled = True
                continue
            if stripped.startswith("run:"):
                cmds, idx = _read_run_block(idx, indent, stripped[len("run:"):].strip())
                step_commands.extend(cmds)
                continue

        idx += 1

    _flush_job()
    return commands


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
        """Verify release package, entrypoint, and analyzer validators stay wired in CI and run_ci."""
        pkg_cmds = _workflow_run_commands(REPO_ROOT / ".github/workflows/package-check.yml")
        dotnet_cmds = _workflow_run_commands(REPO_ROOT / ".github/workflows/dotnet-tests.yml")
        self.assertTrue(_invokes_python_script(pkg_cmds, "Scripts/package/validate_unity_package.py"))
        self.assertTrue(_invokes_python_script(pkg_cmds, "Scripts/package/validate_local_entrypoints.py"))
        self.assertTrue(_invokes_python_script(dotnet_cmds, "Scripts/package/validate_source_generator_dll.py"))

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

    def test_workflow_run_commands_ignores_disabled_jobs_and_steps(self) -> None:
        """Verify disabled jobs, boolean precedence, and inline comments are handled safely."""
        workflow_yaml = "\n".join([
            "name: sample",
            "on: [push]",
            "jobs:",
            "  enabled_job:",
            "    runs-on: ubuntu-latest",
            "    steps:",
            "      - name: Active step",
            "        if: always()",
            "        run: python3 active_cmd.py # trailing comment",
            "      - name: Enabled precedence",
            "        if: true || false && false",
            "        run: python3 enabled_precedence.py",
            "      - name: Disabled before run",
            "        if: false",
            "        run: python3 disabled_before.py",
            "      - name: Disabled after run",
            "        run: |",
            "          python3 disabled_after.py",
            "        if: ${{ false }}",
            "      - name: Disabled compound if",
            "        if: always() && false",
            "        run: python3 disabled_compound.py",
            "      - name: Disabled or false",
            "        if: false || false",
            "        run: python3 disabled_or_false.py",
            "      - name: Disabled multiline if",
            "        if: >-",
            "          false",
            "        run: python3 disabled_multiline.py",
            "      - run: python3 inline_disabled.py",
            "        if: false",
            "      - name: Commented validator",
            "        run: echo skipped # Scripts/package/validate_unity_package.py",
            "  disabled_job_before:",
            "    if: false",
            "    runs-on: ubuntu-latest",
            "    steps:",
            "      - name: Under disabled job",
            "        run: python3 under_disabled_job.py",
            "  disabled_job_after:",
            "    runs-on: ubuntu-latest",
            "    steps:",
            "      - name: Under trailing disabled job",
            "        run: python3 under_trailing_disabled_job.py",
            "    if: false",
            "  enabled_after_disabled:",
            "    runs-on: ubuntu-latest",
            "    steps:",
            "      - name: Active after disabled job",
            "        run: python3 active_after.py",
        ]) + "\n"
        with tempfile.TemporaryDirectory() as tmp:
            wf = pathlib.Path(tmp) / "wf.yml"
            wf.write_text(workflow_yaml, encoding="utf-8")
            cmds = _workflow_run_commands(wf)
        self.assertEqual(
            cmds,
            ["python3 active_cmd.py", "python3 enabled_precedence.py", "echo skipped", "python3 active_after.py"],
        )
        self.assertFalse(_invokes_python_script(cmds, "Scripts/package/validate_unity_package.py"))
        self.assertTrue(_invokes_python_script(cmds, "active_cmd.py"))
        self.assertTrue(_invokes_python_script(cmds, "enabled_precedence.py"))
        self.assertTrue(_is_disabled_if_condition("false || false"))
        self.assertFalse(_is_disabled_if_condition("true || false && false"))
        self.assertTrue(_is_disabled_if_condition("!(true || false)"))
        self.assertFalse(_is_disabled_if_condition("!(false && true)"))
        self.assertFalse(_is_disabled_if_condition("foo == 'false'"))


if __name__ == "__main__":
    unittest.main()
