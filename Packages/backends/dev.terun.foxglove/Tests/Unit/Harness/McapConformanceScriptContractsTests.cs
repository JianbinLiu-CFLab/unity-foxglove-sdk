// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Isolated Python AST contract and mutation tests for the split MCAP conformance runner script.

using System;
using System.Diagnostics;
using System.IO;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class McapConformanceScriptContractsTests
    {
        [Fact]
        public void ConformanceSplitScriptOverlayIsolationContractsHold()
        {
            AssertConformanceScriptContracts(RoslynNegativeContractAssert.LocateRepositoryRoot());
        }

        [Fact]
        public void ConformanceSplitPackageMutationsAreCaught()
        {
            var tempRepo = Path.Combine(Path.GetTempPath(), "mcap_conf_mut_" + Guid.NewGuid().ToString("N"));
            try
            {
                var confDir = Path.Combine(tempRepo, "Scripts", "mcap", "conformance");
                var pkgDir = Path.Combine(confDir, "run_phase121_conformance");
                Directory.CreateDirectory(pkgDir);
                File.WriteAllText(Path.Combine(confDir, "run_phase121_conformance.py"), "from .run_phase121_conformance import *\n");
                File.WriteAllText(Path.Combine(pkgDir, "__init__.py"), "from . import overlay as _s0\nfrom . import cli as _s1\n");
                var overlayPath = Path.Combine(pkgDir, "overlay.py");
                const string cleanOverlay = "def apply_overlay():\n    return 'build/conformance/overlay'\n";
                File.WriteAllText(overlayPath, cleanOverlay);
                File.WriteAllText(Path.Combine(pkgDir, "cli.py"), "def main():\n    return 0\n");

                AssertConformanceScriptContracts(tempRepo);

                File.WriteAllText(
                    overlayPath,
                    "def apply_overlay():\n    return 'third-party/mcap/regression_checks/conformance/scripts/run-tests/runners/index.ts'\n");
                var litEx = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertConformanceScriptContracts(tempRepo));
                Assert.Contains("FORBIDDEN_CONFORMANCE_OVERLAY_LITERAL", litEx.Message, StringComparison.Ordinal);

                File.Delete(overlayPath);
                var missingEx = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertConformanceScriptContracts(tempRepo));
                Assert.Contains("MISSING_PKG_SECTION", missingEx.Message, StringComparison.Ordinal);
                File.WriteAllText(overlayPath, cleanOverlay);

                var extraPath = Path.Combine(pkgDir, "unlisted.py");
                File.WriteAllText(extraPath, "x = 1\n");
                var extraEx = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertConformanceScriptContracts(tempRepo));
                Assert.Contains("PKG_SECTION_MISMATCH", extraEx.Message, StringComparison.Ordinal);
                File.Delete(extraPath);

                AssertConformanceScriptContracts(tempRepo);
            }
            finally
            {
                if (Directory.Exists(tempRepo))
                    Directory.Delete(tempRepo, recursive: true);
            }
        }

        private static void AssertConformanceScriptContracts(string repoRoot)
        {
            const string script =
                "import ast, pathlib, sys\n"
                + "repo = pathlib.Path(sys.argv[1])\n"
                + "rel = 'Scripts/mcap/conformance/run_phase121_conformance.py'\n"
                + "p = repo / rel\n"
                + "if not p.is_file(): sys.exit('MISSING_PY_FILE:' + rel)\n"
                + "pkg = p.parent / p.stem\n"
                + "if not pkg.is_dir(): sys.exit('MISSING_PKG_DIR:' + rel)\n"
                + "init_py = pkg / '__init__.py'\n"
                + "if not init_py.is_file(): sys.exit('MISSING_PKG_INIT:' + rel)\n"
                + "init_tree = ast.parse(init_py.read_text(encoding='utf-8'), filename=str(init_py))\n"
                + "declared, seen = [], set()\n"
                + "for stmt in init_tree.body:\n"
                + "    if isinstance(stmt, ast.ImportFrom) and stmt.level == 1:\n"
                + "        if stmt.module:\n"
                + "            m = stmt.module.split('.')[0]\n"
                + "            if m != '__init__':\n"
                + "                if m in seen: sys.exit('DUPLICATE_PKG_SECTION:' + m)\n"
                + "                seen.add(m); declared.append(m)\n"
                + "        else:\n"
                + "            for al in stmt.names:\n"
                + "                if al.name == '*': sys.exit('STAR_PKG_SECTION')\n"
                + "                if al.name == '__init__': continue\n"
                + "                if al.name in seen: sys.exit('DUPLICATE_PKG_SECTION:' + al.name)\n"
                + "                seen.add(al.name); declared.append(al.name)\n"
                + "if not declared: sys.exit('EMPTY_PKG_SECTIONS')\n"
                + "files = [p, init_py]\n"
                + "declared_rel = set()\n"
                + "for name in declared:\n"
                + "    sec = pkg / (name + '.py')\n"
                + "    if not sec.is_file(): sys.exit('MISSING_PKG_SECTION:' + name)\n"
                + "    declared_rel.add(name + '.py')\n"
                + "    files.append(sec)\n"
                + "main_py = pkg / '__main__.py'\n"
                + "if main_py.is_file(): files.append(main_py)\n"
                + "actual_rel = {x.relative_to(pkg).as_posix() for x in pkg.rglob('*.py') if x.relative_to(pkg).as_posix() not in ('__init__.py', '__main__.py')}\n"
                + "if actual_rel != declared_rel: sys.exit('PKG_SECTION_MISMATCH')\n"
                + "forbidden = 'third-party/mcap/regression_checks/conformance/scripts/run-tests/runners/index.ts'\n"
                + "for f in files:\n"
                + "    tree = ast.parse(f.read_text(encoding='utf-8'), filename=str(f))\n"
                + "    for n in ast.walk(tree):\n"
                + "        if isinstance(n, ast.Constant) and isinstance(n.value, str) and forbidden in n.value:\n"
                + "            sys.exit('FORBIDDEN_CONFORMANCE_OVERLAY_LITERAL:' + f.name)\n";

            RunPythonScript(script, repoRoot);
        }

        private static void RunPythonScript(string script, string repoRoot)
        {
            string pythonExe = null;
            foreach (var candidate in OperatingSystem.IsWindows() ? new[] { "python", "python3" } : new[] { "python3", "python" })
            {
                try
                {
                    var probe = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    probe.ArgumentList.Add("--version");
                    using var p = Process.Start(probe);
                    if (p == null)
                        continue;
                    var pOut = p.StandardOutput.ReadToEndAsync();
                    var pErr = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(5000))
                    {
                        try { p.Kill(entireProcessTree: true); } catch { }
                        continue;
                    }
                    _ = pOut.GetAwaiter().GetResult();
                    _ = pErr.GetAwaiter().GetResult();
                    if (p.ExitCode == 0)
                    {
                        pythonExe = candidate;
                        break;
                    }
                }
                catch
                {
                }
            }
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for split-module AST check.");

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

            using var proc = Process.Start(psi);
            Assert.NotNull(proc);
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(30000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                Assert.Fail("Python split-module AST check timed out after 30000 ms.");
            }
            var stdout = stdoutTask.GetAwaiter().GetResult();
            var stderr = stderrTask.GetAwaiter().GetResult();
            Assert.True(proc.ExitCode == 0, "Split Python conformance AST check failed: " + stderr + stdout);
        }
    }
}
