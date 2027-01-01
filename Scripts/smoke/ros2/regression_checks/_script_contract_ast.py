# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Module: Scripts/smoke/ros2/regression_checks
# Purpose: Shared AST inspection helpers for sample and RViz v1 script contract tests.

"""Shared AST inspection helpers for sample and RViz v1 script contract tests."""

from __future__ import annotations

import ast
import pathlib


def _parse_ast(path: pathlib.Path) -> ast.Module:
    """Read a Python file as UTF-8 and parse it into an AST module."""
    return ast.parse(path.read_text(encoding="utf-8"), filename=str(path))


def _string_constants(tree: ast.AST) -> set[str]:
    """Collect all string literal constant values from an AST subtree."""
    return {
        node.value
        for node in ast.walk(tree)
        if isinstance(node, ast.Constant) and isinstance(node.value, str)
    }


def _imported_names(tree: ast.AST) -> set[str]:
    """Collect imported module names and aliases from an AST subtree."""
    names: set[str] = set()
    for node in ast.walk(tree):
        if isinstance(node, ast.Import):
            for alias in node.names:
                names.add(alias.name)
                if alias.asname:
                    names.add(alias.asname)
        elif isinstance(node, ast.ImportFrom) and node.module:
            names.add(node.module)
    return names


def _func_defs(tree: ast.AST) -> set[str]:
    """Collect all function definition names in an AST subtree."""
    return {node.name for node in ast.walk(tree) if isinstance(node, ast.FunctionDef)}


def _get_func(tree: ast.Module, name: str) -> ast.FunctionDef:
    """Return the unique top-level function definition with the given name."""
    matches = [n for n in tree.body if isinstance(n, ast.FunctionDef) and n.name == name]
    if len(matches) != 1:
        raise AssertionError(f"Expected 1 top-level function {name}, found {len(matches)}")
    return matches[0]


def _call_names(tree: ast.AST) -> set[str]:
    """Collect invoked function and attribute names from an AST subtree."""
    names: set[str] = set()
    for node in ast.walk(tree):
        if isinstance(node, ast.Call):
            if isinstance(node.func, ast.Name):
                names.add(node.func.id)
            elif isinstance(node.func, ast.Attribute):
                names.add(node.func.attr)
    return names


def _assign_targets(tree: ast.AST) -> dict[str, ast.expr]:
    """Map simple assigned variable names to their RHS expressions."""
    assigns: dict[str, ast.expr] = {}
    for node in ast.walk(tree):
        if isinstance(node, ast.Assign):
            for target in node.targets:
                if isinstance(target, ast.Name):
                    assigns[target.id] = node.value
    return assigns


def _dict_string_to_name_map(node: ast.expr) -> dict[str, str]:
    """Extract a literal string-to-identifier mapping from a dict AST node."""
    if not isinstance(node, ast.Dict):
        raise AssertionError("Expected a dict literal mapping topics to validator names")
    mapping: dict[str, str] = {}
    for key, value in zip(node.keys, node.values):
        if (
            isinstance(key, ast.Constant)
            and isinstance(key.value, str)
            and isinstance(value, ast.Name)
        ):
            mapping[key.value] = value.id
        else:
            raise AssertionError("Expected string keys mapped to validator function names")
    return mapping


def _every_if_raises_runtime_error(fn: ast.FunctionDef) -> bool:
    """Return whether a function has at least one if-guard and every if-guard raises RuntimeError."""
    if_nodes = [n for n in ast.walk(fn) if isinstance(n, ast.If)]
    if not if_nodes:
        return False
    return all(
        len(n.body) == 1
        and isinstance(n.body[0], ast.Raise)
        and isinstance(n.body[0].exc, ast.Call)
        and isinstance(n.body[0].exc.func, ast.Name)
        and n.body[0].exc.func.id == "RuntimeError"
        for n in if_nodes
    )


def _stmt_calls(stmt: ast.stmt) -> list[ast.Call]:
    """Return calls performed directly by an expression or simple assignment statement."""
    if isinstance(stmt, ast.Expr) and isinstance(stmt.value, ast.Call):
        return [stmt.value]
    if isinstance(stmt, ast.Assign) and isinstance(stmt.value, ast.Call):
        return [stmt.value]
    return []
