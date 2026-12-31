// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/TestHelpers
// Purpose: Shared Python AST subprocess probe and decomposed-source profile parsing helpers.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.TestHelpers
{
    /// <summary>
    /// Shared subprocess helpers for Python AST inspection probes and decomposed C# profile parsing.
    /// </summary>
    internal static class PythonAstProbeHelpers
    {
        internal static IReadOnlyList<CompilationUnitSyntax> B1aCiParseDecomposedAcrossProfiles(string relativeFacadePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var facadeFullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativeFacadePath);
            var trees = new List<CompilationUnitSyntax>();
            trees.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(relativeFacadePath));
            var directory = Path.GetDirectoryName(facadeFullPath) ?? string.Empty;
            var stem = Path.GetFileNameWithoutExtension(facadeFullPath);
            foreach (var full in Directory.GetFiles(directory, stem + ".*.cs").OrderBy(p => p, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(repoRoot, full).Replace('\\', '/');
                trees.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(rel));
            }
            var decomposedDir = Path.Combine(directory, "Decomposed", stem);
            if (Directory.Exists(decomposedDir))
            {
                foreach (var full in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                    .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, full).Replace('\\', '/');
                    trees.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(rel));
                }
            }
            return trees;
        }

        internal static JsonDocument B1aCiRunPythonReport(string pythonScript)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = B1aCiLocatePython();
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(pythonScript);
            psi.ArgumentList.Add(repoRoot);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEndAsync();
                var stderr = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python AST inspection timed out.");
                }
                var outputText = stdout.GetAwaiter().GetResult();
                var errorText = stderr.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "Python AST inspection failed: " + errorText);
                return JsonDocument.Parse(outputText);
            }
        }

        private static string B1aCiLocatePython()
        {
            foreach (var candidate in new[] { "python3", "python" })
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("--version");
                    using (var proc = Process.Start(psi))
                    {
                        if (proc != null && proc.WaitForExit(5000) && proc.ExitCode == 0)
                            return candidate;
                    }
                }
                catch
                {
                }
            }
            throw new InvalidOperationException("Neither python3 nor python was found on PATH.");
        }

        internal static string B3RunPythonReport(string script, int timeoutMs = 30000)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = B3LocatePythonExecutable();
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);
            using (var proc = Process.Start(psi))
            {
                if (proc == null)
                    throw new InvalidOperationException("Failed to start Python interpreter for probe.");
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(timeoutMs))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python probe timed out after " + timeoutMs + " ms.");
                }
                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException("Python probe failed (exit " + proc.ExitCode + "): " + stderr + "\n" + stdout);
                return stdout;
            }
        }

        private static string B3LocatePythonExecutable()
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            foreach (var exe in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = exe,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("--version");
                    using (var proc = Process.Start(psi))
                    {
                        if (proc == null)
                            continue;
                        var outTask = proc.StandardOutput.ReadToEndAsync();
                        var errTask = proc.StandardError.ReadToEndAsync();
                        if (!proc.WaitForExit(5000))
                        {
                            try { proc.Kill(entireProcessTree: true); } catch { }
                            continue;
                        }
                        _ = outTask.GetAwaiter().GetResult();
                        _ = errTask.GetAwaiter().GetResult();
                        if (proc.ExitCode == 0)
                            return exe;
                    }
                }
                catch
                {
                }
            }
            throw new InvalidOperationException("No usable python interpreter found.");
        }

        internal static string B1cRunPythonAstReport(string script, int timeoutMs = 30000)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = B1cLocatePythonExecutable();
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);

            using (var proc = Process.Start(psi))
            {
                if (proc == null)
                    throw new InvalidOperationException("Failed to start Python interpreter for AST probe.");
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(timeoutMs))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python AST probe timed out after " + timeoutMs + " ms.");
                }

                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException("Python AST probe failed (exit " + proc.ExitCode + "): " + stderr);
                return stdout.Trim();
            }
        }

        private static string B1cLocatePythonExecutable()
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("--version");
                    using (var proc = Process.Start(psi))
                    {
                        if (proc == null)
                            continue;
                        var outTask = proc.StandardOutput.ReadToEndAsync();
                        var errTask = proc.StandardError.ReadToEndAsync();
                        if (!proc.WaitForExit(5000))
                        {
                            try { proc.Kill(entireProcessTree: true); } catch { }
                            continue;
                        }
                        _ = outTask.GetAwaiter().GetResult();
                        _ = errTask.GetAwaiter().GetResult();
                        if (proc.ExitCode == 0)
                            return candidate;
                    }
                }
                catch
                {
                }
            }

            throw new InvalidOperationException("Unable to locate Python interpreter for AST probe.");
        }

        internal static string B1dRunPythonReport(string script, int timeoutMs = 30000, string stdinText = null, string rootOverride = null)
        {
            var repoRoot = rootOverride ?? RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = B1dLocatePythonExecutable();
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardInput = stdinText != null,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);

            using (var proc = Process.Start(psi))
            {
                if (proc == null)
                    throw new InvalidOperationException("Failed to start Python interpreter for probe.");
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (stdinText != null)
                {
                    proc.StandardInput.Write(stdinText);
                    proc.StandardInput.Close();
                }
                if (!proc.WaitForExit(timeoutMs))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python probe timed out after " + timeoutMs + " ms.");
                }

                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException("Python probe failed (exit " + proc.ExitCode + "): " + stderr);
                return stdout.Trim();
            }
        }

        private static string B1dLocatePythonExecutable()
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("--version");
                    using (var proc = Process.Start(psi))
                    {
                        if (proc == null)
                            continue;
                        var outTask = proc.StandardOutput.ReadToEndAsync();
                        var errTask = proc.StandardError.ReadToEndAsync();
                        if (!proc.WaitForExit(5000))
                        {
                            try { proc.Kill(entireProcessTree: true); } catch { }
                            continue;
                        }
                        _ = outTask.GetAwaiter().GetResult();
                        _ = errTask.GetAwaiter().GetResult();
                        if (proc.ExitCode == 0)
                            return candidate;
                    }
                }
                catch
                {
                }
            }

            throw new InvalidOperationException("Unable to locate Python interpreter for probe.");
        }

        internal static string B1dBuildPythonFacadeAstHelpers()
        {
            return "def qname(n):\n"
                + "    if isinstance(n, ast.Name): return n.id\n"
                + "    if isinstance(n, ast.Attribute):\n"
                + "        p = qname(n.value)\n"
                + "        return (p + '.' + n.attr) if p else n.attr\n"
                + "    return ''\n"
                + "def resolve_facade_files(facade_path):\n"
                + "    facade_path = pathlib.Path(facade_path)\n"
                + "    tree = ast.parse(facade_path.read_text(encoding='utf-8'), filename=str(facade_path))\n"
                + "    pkg_name = facade_path.stem\n"
                + "    pkg_dir = facade_path.with_suffix('')\n"
                + "    init_path = pkg_dir / '__init__.py'\n"
                + "    imports_pkg = any(\n"
                + "        isinstance(node, ast.ImportFrom) and node.module == pkg_name\n"
                + "        for node in ast.walk(tree))\n"
                + "    if not (imports_pkg and init_path.is_file()):\n"
                + "        return [facade_path]\n"
                + "    init_tree = ast.parse(init_path.read_text(encoding='utf-8'), filename=str(init_path))\n"
                + "    resolved = [facade_path, init_path]\n"
                + "    seen = {facade_path.resolve(), init_path.resolve()}\n"
                + "    for node in ast.walk(init_tree):\n"
                + "        if isinstance(node, ast.ImportFrom) and node.level == 1:\n"
                + "            if node.module is None:\n"
                + "                for alias in node.names:\n"
                + "                    if alias.name == '*': raise ValueError(f'wildcard import in {init_path}')\n"
                + "                    cand = pkg_dir / (alias.name + '.py')\n"
                + "                    if not cand.is_file(): raise ValueError(f'missing imported module {cand}')\n"
                + "                    rc = cand.resolve()\n"
                + "                    if rc not in seen: seen.add(rc); resolved.append(cand)\n"
                + "            else:\n"
                + "                cand = pkg_dir / (node.module.split('.')[0] + '.py')\n"
                + "                if not cand.is_file(): raise ValueError(f'missing imported module {cand}')\n"
                + "                rc = cand.resolve()\n"
                + "                if rc not in seen: seen.add(rc); resolved.append(cand)\n"
                + "    return resolved\n"
                + "def _is_globals_non_dunder_comp(expr):\n"
                + "    if not isinstance(expr, ast.ListComp) or len(expr.generators) != 1: return False\n"
                + "    gen = expr.generators[0]\n"
                + "    if not (isinstance(gen.target, ast.Name) and isinstance(expr.elt, ast.Name) and gen.target.id == expr.elt.id): return False\n"
                + "    if not (isinstance(gen.iter, ast.Call) and isinstance(gen.iter.func, ast.Name) and gen.iter.func.id == 'globals' and not gen.iter.args and not gen.iter.keywords): return False\n"
                + "    if len(gen.ifs) != 1: return False\n"
                + "    cond = gen.ifs[0]\n"
                + "    if not (isinstance(cond, ast.UnaryOp) and isinstance(cond.op, ast.Not) and isinstance(cond.operand, ast.Call)): return False\n"
                + "    c = cond.operand\n"
                + "    return (isinstance(c.func, ast.Attribute) and isinstance(c.func.value, ast.Name) and c.func.value.id == gen.target.id\n"
                + "            and c.func.attr == 'startswith' and len(c.args) == 1 and not c.keywords\n"
                + "            and isinstance(c.args[0], ast.Constant) and c.args[0].value == '__')\n"
                + "def _iter_scope_stmts(stmts, nested=False):\n"
                + "    for stmt in stmts:\n"
                + "        yield stmt, nested\n"
                + "        if isinstance(stmt, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)):\n"
                + "            continue\n"
                + "        for attr in ('body', 'orelse', 'finalbody'):\n"
                + "            sub = getattr(stmt, attr, None)\n"
                + "            if isinstance(sub, list):\n"
                + "                yield from _iter_scope_stmts(sub, True)\n"
                + "        for h in getattr(stmt, 'handlers', []) or []:\n"
                + "            yield from _iter_scope_stmts(h.body, True)\n"
                + "        for case in getattr(stmt, 'cases', []) or []:\n"
                + "            yield from _iter_scope_stmts(case.body, True)\n"
                + "def _iter_target_nodes(tgt):\n"
                + "    yield tgt\n"
                + "    if isinstance(tgt, (ast.Tuple, ast.List)):\n"
                + "        for e in tgt.elts:\n"
                + "            yield from _iter_target_nodes(e)\n"
                + "    elif isinstance(tgt, ast.Starred):\n"
                + "        yield from _iter_target_nodes(tgt.value)\n"
                + "def _verify_symbol_exported_in_all(tree, symbol, path):\n"
                + "    # Closed-world whitelist (PASS/FAIL/UNSUPPORTED): exactly one top-level __all__ assignment\n"
                + "    # using either a static string sequence or [v for v in globals() if not v.startswith('__')].\n"
                + "    all_stmts = []\n"
                + "    for node in ast.walk(tree):\n"
                + "        if isinstance(node, ast.Delete) and any(isinstance(t, ast.Name) and t.id == '__all__' for t in node.targets):\n"
                + "            raise ValueError(f'UNSUPPORTED: __all__ deleted in {path}')\n"
                + "        if isinstance(node, ast.AugAssign) and isinstance(node.target, ast.Name) and node.target.id == '__all__':\n"
                + "            raise ValueError(f'UNSUPPORTED: __all__ mutated via AugAssign in {path}')\n"
                + "        if isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute) and isinstance(node.func.value, ast.Name) and node.func.value.id == '__all__':\n"
                + "            raise ValueError(f'UNSUPPORTED: __all__ mutated via method call in {path}')\n"
                + "    for stmt, nested in _iter_scope_stmts(tree.body):\n"
                + "        is_all_assign = False\n"
                + "        val = None\n"
                + "        if isinstance(stmt, ast.Assign) and any(isinstance(t, ast.Name) and t.id == '__all__' for r in stmt.targets for t in _iter_target_nodes(r)):\n"
                + "            is_all_assign, val = True, stmt.value\n"
                + "        elif isinstance(stmt, ast.AnnAssign) and isinstance(stmt.target, ast.Name) and stmt.target.id == '__all__' and stmt.value is not None:\n"
                + "            is_all_assign, val = True, stmt.value\n"
                + "        if is_all_assign:\n"
                + "            if nested:\n"
                + "                raise ValueError(f'UNSUPPORTED: conditional or nested-block __all__ assignment in {path}')\n"
                + "            all_stmts.append(val)\n"
                + "    if len(all_stmts) != 1:\n"
                + "        raise ValueError(f'UNSUPPORTED: expected unique top-level __all__ assignment in {path}, found {len(all_stmts)}')\n"
                + "    expr = all_stmts[0]\n"
                + "    if isinstance(expr, (ast.List, ast.Tuple, ast.Set)) and all(isinstance(e, ast.Constant) and isinstance(e.value, str) for e in expr.elts):\n"
                + "        if symbol not in {e.value for e in expr.elts}:\n"
                + "            raise ValueError(f'FAIL: symbol {symbol} in {path} is not exported via __all__')\n"
                + "        return\n"
                + "    if _is_globals_non_dunder_comp(expr):\n"
                + "        if symbol.startswith('__'):\n"
                + "            raise ValueError(f'FAIL: dunder symbol {symbol} in {path} is excluded by __all__')\n"
                + "        return\n"
                + "    raise ValueError(f'UNSUPPORTED: dynamic __all__ expression outside whitelist in {path}')\n"
                + "def _assert_symbol_not_rebound(trees, def_path, name, export_symbol):\n"
                + "    # Closed-world whitelist (PASS/FAIL/UNSUPPORTED): target symbols must not be rebound, deleted,\n"
                + "    # or shadowed in module/class scope (including if/try/with/for/while/match control-flow blocks).\n"
                + "    watched = {name, export_symbol}\n"
                + "    for p, tree in trees:\n"
                + "        scopes = [tree.body] + [stmt.body for stmt in tree.body if isinstance(stmt, ast.ClassDef) and stmt.name == export_symbol]\n"
                + "        for body in scopes:\n"
                + "            for stmt, nested in _iter_scope_stmts(body):\n"
                + "                targets = []\n"
                + "                if isinstance(stmt, ast.Assign): targets = stmt.targets\n"
                + "                elif isinstance(stmt, (ast.AnnAssign, ast.AugAssign)): targets = [stmt.target]\n"
                + "                elif isinstance(stmt, ast.Delete): targets = stmt.targets\n"
                + "                for root_tgt in targets:\n"
                + "                    for tgt in _iter_target_nodes(root_tgt):\n"
                + "                        if isinstance(tgt, ast.Name) and tgt.id in watched:\n"
                + "                            raise ValueError(f'UNSUPPORTED: symbol {tgt.id} is rebound or deleted in {p}')\n"
                + "                        if isinstance(tgt, ast.Attribute) and tgt.attr == name and isinstance(tgt.value, ast.Name) and tgt.value.id == export_symbol:\n"
                + "                            raise ValueError(f'UNSUPPORTED: attribute {export_symbol}.{name} is rebound or deleted in {p}')\n"
                + "                if isinstance(stmt, (ast.Import, ast.ImportFrom)):\n"
                + "                    for alias in stmt.names:\n"
                + "                        bound = alias.asname or alias.name.split('.')[0]\n"
                + "                        if bound in watched:\n"
                + "                            is_reexport = ((not nested) and p != def_path and isinstance(stmt, ast.ImportFrom) and alias.asname is None and stmt.module is not None and stmt.module.split('.')[-1] == def_path.stem)\n"
                + "                            if not is_reexport:\n"
                + "                                raise ValueError(f'UNSUPPORTED: symbol {bound} is shadowed by import in {p}')\n"
                + "        for node in ast.walk(tree):\n"
                + "            if isinstance(node, ast.Assign):\n"
                + "                for tgt in node.targets:\n"
                + "                    if isinstance(tgt, ast.Subscript) and isinstance(tgt.value, ast.Call) and isinstance(tgt.value.func, ast.Name) and tgt.value.func.id == 'globals':\n"
                + "                        if isinstance(tgt.slice, ast.Constant) and tgt.slice.value in (watched | {'__all__'}):\n"
                + "                            raise ValueError(f'UNSUPPORTED: symbol {tgt.slice.value} is rebound via globals() in {p}')\n"
                + "            if isinstance(node, ast.Call) and isinstance(node.func, ast.Name) and node.func.id in ('setattr', 'delattr') and len(node.args) >= 2:\n"
                + "                if isinstance(node.args[1], ast.Constant) and node.args[1].value in (watched | {'__all__'}):\n"
                + "                    raise ValueError(f'UNSUPPORTED: symbol {node.args[1].value} is mutated via {node.func.id}() in {p}')\n"
                + "def find_unique_func(paths, name, require_exported_in_all=False):\n"
                + "    parsed = [(p, ast.parse(p.read_text(encoding='utf-8'), filename=str(p))) for p in paths]\n"
                + "    matches = []\n"
                + "    for p, tree in parsed:\n"
                + "        parent_map = {}\n"
                + "        for parent in ast.walk(tree):\n"
                + "            for child in ast.iter_child_nodes(parent):\n"
                + "                parent_map[child] = parent\n"
                + "        for n in ast.walk(tree):\n"
                + "            if isinstance(n, (ast.FunctionDef, ast.AsyncFunctionDef)) and n.name == name:\n"
                + "                enclosing = parent_map.get(n)\n"
                + "                export_symbol = enclosing.name if isinstance(enclosing, ast.ClassDef) else name\n"
                + "                matches.append((p, tree, n, export_symbol))\n"
                + "    if len(matches) != 1:\n"
                + "        raise ValueError(f'expected unique function {name}, found {len(matches)} across {[str(p) for p, _, _, _ in matches]}')\n"
                + "    p, tree, fn, export_symbol = matches[0]\n"
                + "    if require_exported_in_all:\n"
                + "        _verify_symbol_exported_in_all(tree, export_symbol, p)\n"
                + "    _assert_symbol_not_rebound(parsed, p, name, export_symbol)\n"
                + "    return fn\n";
        }
    }
}
