// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class CiJobReportBehaviorTests
    {
        /// <summary>
        /// Verifies the CI failed-job comprehension AST predicate against positive/negative mutations
        /// and executes report_ci_job_results behaviorally on all-pass, all-fail, mixed, and empty maps.
        /// </summary>
        [Fact]
        public void ReportCiJobResultsAstAndBehaviorContractsHold()
        {
            const string probeScript =
                "import ast, importlib.util, io, json, pathlib, sys\n"
                + "from contextlib import redirect_stdout\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "def qname(node):\n"
                + "    if isinstance(node, ast.Name): return node.id\n"
                + "    if isinstance(node, ast.Attribute):\n"
                + "        p = qname(node.value)\n"
                + "        return (p + '.' + node.attr) if p else node.attr\n"
                + "    return ''\n"
                + "def is_valid_failed_comp(node):\n"
                + "    if not (isinstance(node, ast.Assign) and any(isinstance(t, ast.Name) and t.id == 'failed' for t in node.targets) and isinstance(node.value, ast.ListComp) and len(node.value.generators) == 1):\n"
                + "        return False\n"
                + "    gen = node.value.generators[0]\n"
                + "    if not (isinstance(gen.iter, ast.Call) and qname(gen.iter.func) == 'results.items' and len(gen.iter.args) == 0 and len(gen.iter.keywords) == 0 and isinstance(gen.target, ast.Tuple) and len(gen.target.elts) == 2 and all(isinstance(e, ast.Name) for e in gen.target.elts)):\n"
                + "        return False\n"
                + "    key_id, ok_id = gen.target.elts[0].id, gen.target.elts[1].id\n"
                + "    if not (isinstance(node.value.elt, ast.Name) and node.value.elt.id == key_id):\n"
                + "        return False\n"
                + "    if len(gen.ifs) != 1:\n"
                + "        return False\n"
                + "    cond = gen.ifs[0]\n"
                + "    return isinstance(cond, ast.UnaryOp) and isinstance(cond.op, ast.Not) and isinstance(cond.operand, ast.Name) and cond.operand.id == ok_id\n"
                + "def check_src(src):\n"
                + "    t = ast.parse(src)\n"
                + "    return any(is_valid_failed_comp(n) for n in ast.walk(t))\n"
                + "sys.path.insert(0, str(root / 'Scripts' / 'release'))\n"
                + "import run_ci.jobs as jobs\n"
                + "buf = io.StringIO()\n"
                + "with redirect_stdout(buf):\n"
                + "    rc_all_pass = jobs.report_ci_job_results({'a': True, 'b': True})\n"
                + "    rc_all_fail = jobs.report_ci_job_results({'a': False, 'b': False})\n"
                + "    rc_mixed = jobs.report_ci_job_results({'a': True, 'b': False})\n"
                + "    rc_empty = jobs.report_ci_job_results({})\n"
                + "print(json.dumps({\n"
                + "    'ast_valid': check_src('failed = [n for n, ok in results.items() if not ok]'),\n"
                + "    'ast_inverted': check_src('failed = [n for n, ok in results.items() if ok]'),\n"
                + "    'ast_len1_bug': check_src('failed = [n for n, ok in results.items() if not ok and len(results) == 1]'),\n"
                + "    'ast_wrong_elt': check_src('failed = [ok for n, ok in results.items() if not ok]'),\n"
                + "    'rc_all_pass': rc_all_pass,\n"
                + "    'rc_all_fail': rc_all_fail,\n"
                + "    'rc_mixed': rc_mixed,\n"
                + "    'rc_empty': rc_empty,\n"
                + "}))\n";

            using (var doc = U3StRunPythonAstReport(probeScript))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("ast_valid").GetBoolean());
                Assert.False(root.GetProperty("ast_inverted").GetBoolean());
                Assert.False(root.GetProperty("ast_len1_bug").GetBoolean());
                Assert.False(root.GetProperty("ast_wrong_elt").GetBoolean());
                Assert.Equal(0, root.GetProperty("rc_all_pass").GetInt32());
                Assert.Equal(1, root.GetProperty("rc_all_fail").GetInt32());
                Assert.Equal(1, root.GetProperty("rc_mixed").GetInt32());
                Assert.Equal(1, root.GetProperty("rc_empty").GetInt32());
            }
        }

        private static JsonDocument U3StRunPythonAstReport(string pythonScript)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = U3StLocatePython();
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
                    throw new TimeoutException("Sample tooling Python AST report timed out.");
                }
                var outputText = stdout.GetAwaiter().GetResult();
                var errorText = stderr.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "Sample tooling Python AST report failed: " + errorText);
                return JsonDocument.Parse(outputText);
            }
        }

        private static string U3StLocatePython()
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
    }
}
