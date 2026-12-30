// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class PackageToolingAstContractsTests
    {
        [Fact]
        public void UnitTestsProjectAvoidsWildcardNativeCompileStubs()
        {
            var unitCsproj = StructuredConfigContract.LoadXmlDocument(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/FoxgloveSdk.UnitTests.csproj");
            var unitCompiles = StructuredConfigContract.ExtractMsBuildCompileItems(unitCsproj);
            Assert.DoesNotContain(unitCompiles, item =>
                item.Include.Replace('\\', '/').IndexOf("NativeCompileStubs", StringComparison.Ordinal) >= 0
                && item.Include.IndexOf('*') >= 0);
        }

        [Fact]
        public void SmokeScriptSurfaceAndValidationNamingGuardrailsHold()
        {
            var smokePath = RoslynNegativeContractAssert.ResolveRepositoryFile("Scripts/smoke/replay/phase139_e2e_integration_smoke.py");
            var smokeReport = RunPythonAstReport(
                "import ast, pathlib, sys\n"
                + "facade = pathlib.Path(sys.argv[2])\n"
                + "pkg_dir = facade.with_suffix('')\n"
                + "init_tree = ast.parse((pkg_dir / '__init__.py').read_text(encoding='utf-8'))\n"
                + "secs, seen = [], set()\n"
                + "for n in init_tree.body:\n"
                + "    if isinstance(n, ast.ImportFrom) and n.level == 1 and n.module is None:\n"
                + "        for a in n.names:\n"
                + "            p = pkg_dir / f'{a.name}.py'\n"
                + "            assert p.is_file(), f'missing {p}'\n"
                + "            if p not in seen:\n"
                + "                seen.add(p); secs.append(p)\n"
                + "combined = '\\n'.join([facade.read_text(encoding='utf-8')] + [p.read_text(encoding='utf-8') for p in secs])\n"
                + "for k in ('foxglove.sdk.v1','\"--mode\"','\"websocket-core\"','\"ros2-native\"','\"--scenario\"','maze-websocket-default','\"--json-out\"','\"--self-test\"','/imu/data','/unity/point_cloud2','/unity/point_cloud2_deskewed','/unity/sensor/camera/image','_ros2_windows_env','rclpy'):\n"
                + "    assert k in combined, f'missing {k}'\n"
                + "assert ('not SLAM input' in combined) or ('not a SLAM input' in combined)\n"
                + "print('OK')\n",
                smokePath);
            Assert.Equal("OK", smokeReport);

            var namingReport = RunPythonAstReport(
                "import ast, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "f_src = (root / 'Scripts/package/validate_unity_package/foundation.py').read_text(encoding='utf-8')\n"
                + "assert 'VALIDATION_PHASE_FILENAME_RE =' in f_src and 'LEGACY_VALIDATION_FILENAME_CUTOFF_PHASE = 164' in f_src and 'LEGACY_VALIDATION_FILENAME_CUTOFF_INDEX = 58' in f_src\n"
                + "c_tree = ast.parse((root / 'Scripts/package/validate_unity_package/content_contracts.py').read_text(encoding='utf-8'))\n"
                + "fn = next(n for n in c_tree.body if isinstance(n, ast.FunctionDef) and n.name == 'check_validation_naming')\n"
                + "assert any(isinstance(n, ast.Constant) and n.value == 'runtime validation source filenames are descriptive' for n in ast.walk(fn))\n"
                + "cli_tree = ast.parse((root / 'Scripts/package/validate_unity_package/cli.py').read_text(encoding='utf-8'))\n"
                + "main_fn = next(n for n in cli_tree.body if isinstance(n, ast.FunctionDef) and n.name == 'main')\n"
                + "assert any(isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id == 'check_validation_naming' for n in ast.walk(main_fn))\n"
                + "print('OK')\n");
            Assert.Equal("OK", namingReport);
        }

        [Fact]
        public void SourceGeneratorPackagingAndRunCiPythonContractsHold()
        {
            var report = RunPythonAstReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "sg_files = [root / 'Scripts/package/validate_source_generator_dll.py'] + sorted((root / 'Scripts/package/validate_source_generator_dll').glob('*.py'))\n"
                + "def is_rb(n): return isinstance(n, ast.Call) and isinstance(n.func, ast.Attribute) and n.func.attr == 'read_bytes'\n"
                + "bad_neq, bad_raw, has_sha = [], [], False\n"
                + "for f in sg_files:\n"
                + "    t = ast.parse(f.read_text(encoding='utf-8'), filename=str(f))\n"
                + "    for n in ast.walk(t):\n"
                + "        if isinstance(n, ast.Compare) and any(isinstance(o, ast.NotEq) for o in n.ops) and (is_rb(n.left) or any(is_rb(c) for c in n.comparators)): bad_neq.append(f.name)\n"
                + "        if isinstance(n, ast.Compare) and is_rb(n.left) and any(is_rb(c) for c in n.comparators): bad_raw.append(f.name)\n"
                + "        if isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id == 'sha256': has_sha = True\n"
                + "ci_files = [root / 'Scripts/release/run_ci.py'] + sorted((root / 'Scripts/release/run_ci').glob('*.py'))\n"
                + "lits = {n.value for f in ci_files for n in ast.walk(ast.parse(f.read_text(encoding='utf-8'))) if isinstance(n, ast.Constant) and isinstance(n.value, str)}\n"
                + "v_tree = ast.parse((root / 'Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package/sections/checks_runtime.py').read_text(encoding='utf-8'))\n"
                + "has_lock = any(isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id == 'add' and len(n.args) >= 2 and isinstance(n.args[1], ast.JoinedStr) and any(isinstance(v, ast.Constant) and 'locks lazy ROS clock access' in str(v.value) for v in n.args[1].values) for n in ast.walk(v_tree))\n"
                + "b_tree = ast.parse((root / 'Scripts/ros2forunity/windows/jazzy/Decomposed/build_r2fu_runtime_package/03_runtime_extraction_and_patching.py').read_text(encoding='utf-8'))\n"
                + "has_sec = any(isinstance(n, ast.Raise) and isinstance(n.exc, ast.Call) and isinstance(n.exc.func, ast.Name) and n.exc.func.id == 'ValueError' and any(isinstance(a, ast.Constant) and 'hardened seconds validation guards' in str(a.value) for a in n.exc.args) for n in ast.walk(b_tree))\n"
                + "l_tree = ast.parse((root / 'Scripts/architecture/test_architecture_tooling.py').read_text(encoding='utf-8'))\n"
                + "has_pop = any(isinstance(h, ast.ExceptHandler) and any(isinstance(c, ast.Call) and ast.unparse(c) == 'sys.modules.pop(spec.name, None)' for s in h.body for c in ast.walk(s)) for h in ast.walk(l_tree))\n"
                + "print(json.dumps({'bad_neq': bad_neq, 'bad_raw': bad_raw, 'has_sha': has_sha, 'has_schema': 'Scripts/schema/validate_schema_generated_outputs.py' in lits, 'has_key': 'validate-schema-generated' in lits, 'has_lock': has_lock, 'has_sec': has_sec, 'has_pop': has_pop}))\n");
            Assert.Contains("\"bad_neq\": []", report, StringComparison.Ordinal);
            Assert.Contains("\"bad_raw\": []", report, StringComparison.Ordinal);
            Assert.Contains("\"has_sha\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"has_schema\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"has_key\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"has_lock\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"has_sec\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"has_pop\": true", report, StringComparison.Ordinal);
        }

        [Fact]
        public void HumblePackagingPythonFastPathsHold()
        {
            var report = RunPythonAstReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "def qname(n): return n.id if isinstance(n, ast.Name) else ((qname(n.value) + '.' + n.attr) if isinstance(n, ast.Attribute) and qname(n.value) else '')\n"
                + "def find_fn(paths, name):\n"
                + "    for p in paths:\n"
                + "        for n in ast.walk(ast.parse(p.read_text(encoding='utf-8'), filename=str(p))):\n"
                + "            if isinstance(n, ast.FunctionDef) and n.name == name: return n\n"
                + "    return None\n"
                + "fn_bounds = find_fn([root / 'Scripts/ros2forunity/windows/humble/validate_r2fu_runtime_package_sections/checks_runtime.py'], 'check_package_boundaries')\n"
                + "no_nl_join = fn_bounds is not None and not any(isinstance(n, ast.Call) and isinstance(n.func, ast.Attribute) and n.func.attr == 'join' and isinstance(n.func.value, ast.Constant) and n.func.value.value == '\\n' for n in ast.walk(fn_bounds))\n"
                + "fn_meta = find_fn([root / 'Scripts/ros2forunity/windows/humble/build_r2fu_runtime_package.py'] + sorted((root / 'Scripts/ros2forunity/windows/humble/Decomposed/build_r2fu_runtime_package').glob('*.py')), 'ensure_generated_meta')\n"
                + "no_pe = fn_meta is not None and not any(isinstance(n, ast.Call) and qname(n.func) == 'path_exists' and len(n.args) == 1 and qname(n.args[0]) == 'meta' for n in ast.walk(fn_meta))\n"
                + "fn_cache = find_fn([root / 'Scripts/ros2forunity/windows/humble/inspect_r2fu_runtime_artifact.py'], 'read_cached_inventory')\n"
                + "no_be = fn_cache is not None and not any(isinstance(n, ast.ExceptHandler) and (n.type is None or qname(n.type) == 'Exception') for n in ast.walk(fn_cache))\n"
                + "print(json.dumps({'no_nl_join': no_nl_join, 'no_pe': no_pe, 'no_be': no_be}))\n");
            Assert.Contains("\"no_nl_join\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"no_pe\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"no_be\": true", report, StringComparison.Ordinal);
        }

        [Fact]
        public void CursorBridgeAndPublishPanelTypeScriptContractsHold()
        {
            var helpers = TokenizeTs(File.ReadAllText(RoslynNegativeContractAssert.ResolveRepositoryFile("Tools/foxglove-extensions/unity-cursor-bridge/src/helpers.ts")));
            Assert.True(HasSeq(helpers, "const", "NO_TOKEN_HEADERS", ":"));
            Assert.True(HasSeq(helpers, "startTime", ","));
            Assert.True(HasSeq(helpers, "endTime", ","));
            Assert.False(HasSeq(helpers, "...", "startTime"));
            Assert.False(HasSeq(helpers, "...", "endTime"));

            var panel = TokenizeTs(File.ReadAllText(RoslynNegativeContractAssert.ResolveRepositoryFile("Tools/foxglove-extensions/terun-publish-panel/src/index.ts")));
            Assert.NotEmpty(panel);
            EnforcePublishPanelNoLegacyContractFields();
        }

        internal static void EnforcePublishPanelNoLegacyContractFields()
        {
            var probe = TokenizeTs("option.textContent = `${contract.topic} (${contract.flowMode} / ${`${contract.rateHz}`})`;");
            Assert.True(HasLegacyField(probe, "flowMode"));
            Assert.True(HasLegacyField(probe, "rateHz"));

            var panel = TokenizeTs(File.ReadAllText(RoslynNegativeContractAssert.ResolveRepositoryFile("Tools/foxglove-extensions/terun-publish-panel/src/index.ts")));
            Assert.NotEmpty(panel);
            Assert.False(HasLegacyField(panel, "flowMode"));
            Assert.False(HasLegacyField(panel, "rateHz"));
        }

        internal static string RunPythonAstReport(string script, params string[] extraArgs)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var candidates = OperatingSystem.IsWindows() ? new[] { "python", "python3" } : new[] { "python3", "python" };
            foreach (var exe in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo(exe)
                    {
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
                    foreach (var arg in extraArgs)
                        psi.ArgumentList.Add(arg);
                    using var proc = Process.Start(psi);
                    if (proc == null) continue;
                    var outTask = proc.StandardOutput.ReadToEndAsync();
                    var errTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(30000))
                    {
                        try { proc.Kill(entireProcessTree: true); } catch { }
                        throw new TimeoutException("Python AST probe timed out.");
                    }
                    var stdout = outTask.GetAwaiter().GetResult();
                    var stderr = errTask.GetAwaiter().GetResult();
                    if (proc.ExitCode != 0)
                        throw new InvalidOperationException($"Python AST probe failed ({proc.ExitCode}): {stderr}");
                    return stdout.Trim();
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
            }
            throw new InvalidOperationException("Unable to locate Python interpreter.");
        }

        private static bool HasLegacyField(IReadOnlyList<string> tokens, string field)
        {
            var quoted = "\"" + field + "\"";
            return HasSeq(tokens, "contract", ".", field)
                || HasSeq(tokens, "contract", "?", ".", field)
                || HasSeq(tokens, "contract", "[", quoted, "]")
                || HasSeq(tokens, "contract", "?", ".", "[", quoted, "]");
        }

        private static bool HasSeq(IReadOnlyList<string> tokens, params string[] pattern)
        {
            for (var i = 0; i <= tokens.Count - pattern.Length; i++)
            {
                var ok = true;
                for (var j = 0; j < pattern.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], pattern[j], StringComparison.Ordinal))
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok) return true;
            }
            return false;
        }

        private static List<string> TokenizeTs(string text)
        {
            var tokens = new List<string>();
            var i = 0;
            LexRange(text, ref i, tokens, stopAtBrace: false);
            return tokens;
        }

        private static void LexRange(string text, ref int i, List<string> tokens, bool stopAtBrace)
        {
            var depth = 0;
            var canStartRegex = true;
            var prevWasDot = false;
            var prevIsConditionKeyword = false;
            var parenIsCondition = new Stack<bool>();
            while (i < text.Length)
            {
                var c = text[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/') { while (i < text.Length && text[i] != '\n') i++; continue; }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '*') { i += 2; while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/')) i++; i = Math.Min(text.Length, i + 2); continue; }
                if (c == '/' && canStartRegex)
                {
                    var scan = i + 1;
                    var inClass = false;
                    var closed = false;
                    while (scan < text.Length && text[scan] != '\n' && text[scan] != '\r')
                    {
                        if (text[scan] == '\\' && scan + 1 < text.Length) { scan += 2; continue; }
                        if (text[scan] == '[') { inClass = true; scan++; continue; }
                        if (text[scan] == ']' && inClass) { inClass = false; scan++; continue; }
                        if (text[scan] == '/' && !inClass) { scan++; closed = true; break; }
                        scan++;
                    }
                    if (closed)
                    {
                        while (scan < text.Length && char.IsLetter(text[scan])) scan++;
                        i = scan;
                        tokens.Add("<regex>");
                        canStartRegex = false;
                        prevWasDot = false;
                        prevIsConditionKeyword = false;
                        continue;
                    }
                }
                if (c == '"' || c == '\'')
                {
                    var q = c;
                    var sb = new StringBuilder("\"");
                    i++;
                    while (i < text.Length && text[i] != q) { if (text[i] == '\\' && i + 1 < text.Length) { sb.Append(text[i + 1]); i += 2; continue; } sb.Append(text[i++]); }
                    if (i < text.Length) i++;
                    sb.Append('"');
                    tokens.Add(sb.ToString());
                    canStartRegex = false;
                    prevWasDot = false;
                    prevIsConditionKeyword = false;
                    continue;
                }
                if (c == '`')
                {
                    var sb = new StringBuilder("\"");
                    i++;
                    while (i < text.Length && text[i] != '`')
                    {
                        if (text[i] == '\\' && i + 1 < text.Length) { sb.Append(text[i + 1]); i += 2; continue; }
                        if (text[i] == '$' && i + 1 < text.Length && text[i + 1] == '{')
                        {
                            sb.Append('"'); tokens.Add(sb.ToString()); sb.Clear(); sb.Append('"'); tokens.Add("${"); i += 2;
                            LexRange(text, ref i, tokens, stopAtBrace: true); tokens.Add("}"); continue;
                        }
                        sb.Append(text[i++]);
                    }
                    if (i < text.Length) i++;
                    sb.Append('"'); tokens.Add(sb.ToString());
                    canStartRegex = false;
                    prevWasDot = false;
                    prevIsConditionKeyword = false;
                    continue;
                }
                if (c == '{') { if (stopAtBrace) depth++; tokens.Add("{"); canStartRegex = true; prevWasDot = false; prevIsConditionKeyword = false; i++; continue; }
                if (c == '}') { if (stopAtBrace) { if (depth == 0) { i++; return; } depth--; } tokens.Add("}"); canStartRegex = false; prevWasDot = false; prevIsConditionKeyword = false; i++; continue; }
                if (c == '(') { parenIsCondition.Push(prevIsConditionKeyword); tokens.Add("("); canStartRegex = true; prevWasDot = false; prevIsConditionKeyword = false; i++; continue; }
                if (c == ')') { var cc = parenIsCondition.Count > 0 && parenIsCondition.Pop(); tokens.Add(")"); canStartRegex = cc; prevWasDot = false; prevIsConditionKeyword = false; i++; continue; }
                if (text.AsSpan(i).StartsWith("...".AsSpan(), StringComparison.Ordinal)) { tokens.Add("..."); canStartRegex = true; prevWasDot = false; prevIsConditionKeyword = false; i += 3; continue; }
                if (char.IsLetterOrDigit(c) || c == '_' || c == '$')
                {
                    var start = i++;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_' || text[i] == '$')) i++;
                    var ident = text.Substring(start, i - start);
                    tokens.Add(ident);
                    canStartRegex = !prevWasDot && ident is "return" or "throw" or "case" or "delete" or "void" or "typeof" or "yield" or "await" or "in" or "instanceof" or "of" or "new" or "else" or "do";
                    prevIsConditionKeyword = !prevWasDot && ident is "if" or "while" or "for" or "with";
                    prevWasDot = false;
                    continue;
                }
                if (c == '.') { tokens.Add("."); canStartRegex = false; prevWasDot = true; prevIsConditionKeyword = false; i++; continue; }
                tokens.Add(c.ToString());
                canStartRegex = c != ']' && c != '>' && c != '!';
                prevWasDot = false;
                prevIsConditionKeyword = false;
                i++;
            }
        }
    }
}
