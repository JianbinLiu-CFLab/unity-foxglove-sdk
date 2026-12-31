// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Consolidated Harness contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class PythonProbeGuardTests
    {
        /// <summary>
        /// Verifies the C++ health-ping lexical probe ignores commented signatures, handles C++20 literals, and fails closed on ambiguity or truncation.
        /// </summary>
        [Fact]
        public void CppHealthPingProbeIgnoresCommentsAndFailsClosed()
        {
            const string commentedDecoyWithRegression =
                "// void handle_health_ping(SocketHandle fd, const RawFrame & raw) { }\n"
                + "void handle_health_ping(SocketHandle fd, const RawFrame & raw)\n"
                + "{\n"
                + "  constexpr int limit = 1'000;\n"
                + "  const char * decoy = R\"(})\";\n"
                + "  create_generic_publisher();\n"
                + "}\n";
            var regReport = PythonAstProbeHelpers.B1dRunPythonReport(
                B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                stdinText: commentedDecoyWithRegression);
            Assert.Contains("\"no_publisher_create\": false", regReport, StringComparison.Ordinal);

            const string blockCommentIgnored =
                "/* void handle_health_ping(int fd) { create_generic_publisher(); } */\n"
                + "void handle_health_ping(int fd);\n"
                + "void handle_health_ping(int fd)\n"
                + "{\n"
                + "  write_health_pong_ok(fd);\n"
                + "}\n";
            var cleanReport = PythonAstProbeHelpers.B1dRunPythonReport(
                B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                stdinText: blockCommentIgnored);
            Assert.Contains("\"no_publisher_create\": true", cleanReport, StringComparison.Ordinal);

            const string encodedRawStringsClean =
                "void handle_health_ping(int fd)\n"
                + "{\n"
                + "  auto a = u8R\"(a \" } b)\";\n"
                + "  auto b = uR\"tag(a \" } ) b)tag\";\n"
                + "  auto c = UR\"(a \" } b)\";\n"
                + "  auto d = LR\"(a \" } b)\";\n"
                + "  auto e = u8\"escaped \\\" }\";\n"
                + "  auto f = u'x';\n"
                + "  write_health_pong_ok(fd);\n"
                + "}\n";
            var encodedCleanReport = PythonAstProbeHelpers.B1dRunPythonReport(
                B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                stdinText: encodedRawStringsClean);
            Assert.Contains("\"no_publisher_create\": true", encodedCleanReport, StringComparison.Ordinal);

            const string encodedRawStringWithRegression =
                "void handle_health_ping(int fd)\n"
                + "{\n"
                + "  auto a = u8R\"(a \" } b)\";\n"
                + "  create_generic_publisher();\n"
                + "}\n";
            var encodedRegReport = PythonAstProbeHelpers.B1dRunPythonReport(
                B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                stdinText: encodedRawStringWithRegression);
            Assert.Contains("\"no_publisher_create\": false", encodedRegReport, StringComparison.Ordinal);

            const string lineSplicedCommentRegression =
                "void handle_health_ping(int fd)\n"
                + "{\n"
                + "  // spliced comment \\\n"
                + "  }\n"
                + "  create_generic_publisher();\n"
                + "}\n";
            var splicedCommentReport = PythonAstProbeHelpers.B1dRunPythonReport(
                B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                stdinText: lineSplicedCommentRegression);
            Assert.Contains("\"no_publisher_create\": false", splicedCommentReport, StringComparison.Ordinal);

            const string lineSplicedIdentifierRegression =
                "void handle_health_ping(int fd)\n"
                + "{\n"
                + "  create_generic_\\\n"
                + "publisher();\n"
                + "}\n";
            var splicedIdentReport = PythonAstProbeHelpers.B1dRunPythonReport(
                B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                stdinText: lineSplicedIdentifierRegression);
            Assert.Contains("\"no_publisher_create\": false", splicedIdentReport, StringComparison.Ordinal);

            const string balancedOuterPreprocessorClean =
                "void handle_health_ping(int fd)\n"
                + "{\n"
                + "  write_health_pong_ok(fd);\n"
                + "}\n"
                + "#if RCLCPP_VERSION_MAJOR < 20\n"
                + "void other_helper() { }\n"
                + "#else\n"
                + "void other_helper() { }\n"
                + "#endif\n";
            var outerPpReport = PythonAstProbeHelpers.B1dRunPythonReport(
                B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                stdinText: balancedOuterPreprocessorClean);
            Assert.Contains("\"no_publisher_create\": true", outerPpReport, StringComparison.Ordinal);

            const string unbalancedPreprocessorInsideBody =
                "void handle_health_ping(int fd)\n"
                + "{\n"
                + "#if 0\n"
                + "  }\n"
                + "#endif\n"
                + "  create_generic_publisher();\n"
                + "}\n";
            Assert.Throws<InvalidOperationException>(() =>
                PythonAstProbeHelpers.B1dRunPythonReport(
                    B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                    stdinText: unbalancedPreprocessorInsideBody));

            const string conditionalSignatureInsideIf =
                "#if 0\n"
                + "void handle_health_ping(int fd) {}\n"
                + "#endif\n"
                + "void handle_health_ping(int fd) { write_health_pong_ok(fd); }\n";
            Assert.Throws<InvalidOperationException>(() =>
                PythonAstProbeHelpers.B1dRunPythonReport(
                    B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                    stdinText: conditionalSignatureInsideIf));

            const string macroBraceDefine =
                "#define CLOSE_BRACE }\n"
                + "void handle_health_ping(int fd) { CLOSE_BRACE create_generic_publisher(); }\n";
            Assert.Throws<InvalidOperationException>(() =>
                PythonAstProbeHelpers.B1dRunPythonReport(
                    B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                    stdinText: macroBraceDefine));

            const string duplicateDef =
                "void handle_health_ping(int fd) {}\n"
                + "void handle_health_ping(int fd) {}\n";
            Assert.Throws<InvalidOperationException>(() =>
                PythonAstProbeHelpers.B1dRunPythonReport(
                    B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                    stdinText: duplicateDef));

            const string unterminatedDef =
                "void handle_health_ping(int fd) {\n  write_health_pong_ok(fd);\n";
            Assert.Throws<InvalidOperationException>(() =>
                PythonAstProbeHelpers.B1dRunPythonReport(
                    B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                    stdinText: unterminatedDef));
        }

        /// <summary>
        /// Verifies the Python AST facade resolver validates static and dynamic __all__ exports and rejects duplicate, unexported, or rebound definitions.
        /// </summary>
        [Fact]
        public void PythonFacadeAstProbeRejectsDuplicateUnexportedAndReboundDefinitions()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "u2f-b1d-pyast-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var duplicateWaitFile = Path.Combine(tempRoot, "dup_wait.py");
                File.WriteAllText(duplicateWaitFile,
                    "import time\n"
                    + "def wait_for_subscription(remaining):\n"
                    + "    time.sleep(min(2.0, remaining))\n"
                    + "def wait_for_subscription(remaining):\n"
                    + "    time.sleep(2)\n");

                var checkDupScript =
                    "import ast, json, pathlib, sys\n"
                    + "root = pathlib.Path(sys.argv[1])\n"
                    + PythonAstProbeHelpers.B1dBuildPythonFacadeAstHelpers()
                    + "fn = find_unique_func([root / 'dup_wait.py'], 'wait_for_subscription')\n"
                    + "print(json.dumps({'ok': fn is not None}))\n";
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(checkDupScript, rootOverride: tempRoot));

                var pkgDir = Path.Combine(tempRoot, "my_facade");
                Directory.CreateDirectory(pkgDir);
                File.WriteAllText(Path.Combine(tempRoot, "my_facade.py"),
                    "from my_facade import *\n");
                File.WriteAllText(Path.Combine(pkgDir, "__init__.py"),
                    "from . import exported_mod as _m0\n");
                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__')]\n");
                File.WriteAllText(Path.Combine(pkgDir, "unimported_decoy.py"),
                    "__all__ = ['check_text_boundaries']\n"
                    + "def check_text_boundaries():\n"
                    + "    combined = 'bad'\n");

                var facadeScript =
                    "import ast, json, pathlib, sys\n"
                    + "root = pathlib.Path(sys.argv[1])\n"
                    + PythonAstProbeHelpers.B1dBuildPythonFacadeAstHelpers()
                    + "files = resolve_facade_files(root / 'my_facade.py')\n"
                    + "fn = find_unique_func(files, 'check_text_boundaries', require_exported_in_all=True)\n"
                    + "print(json.dumps({'name': fn.name, 'file_count': len(files)}))\n";
                var cleanDynReport = PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot);
                Assert.Contains("\"name\": \"check_text_boundaries\"", cleanDynReport, StringComparison.Ordinal);

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__') and name != 'check_text_boundaries']\n");
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "def _unoptimized_check_text_boundaries():\n"
                    + "    combined = MANIFEST.read_text(encoding='utf-8')\n"
                    + "    return combined\n"
                    + "check_text_boundaries = _unoptimized_check_text_boundaries\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__')]\n");
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "def _unoptimized_check_text_boundaries():\n"
                    + "    combined = MANIFEST.read_text(encoding='utf-8')\n"
                    + "    return combined\n"
                    + "if True:\n"
                    + "    check_text_boundaries = _unoptimized_check_text_boundaries\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__')]\n");
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "def _unoptimized_check_text_boundaries():\n"
                    + "    return ''\n"
                    + "try:\n"
                    + "    check_text_boundaries = _unoptimized_check_text_boundaries\n"
                    + "except Exception:\n"
                    + "    pass\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__')]\n");
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "def check_text_boundaries():\n"
                    + "    return True\n"
                    + "__all__ = [name for name in globals() if not name.startswith('__')]\n"
                    + "if True:\n"
                    + "    __all__ = ['other_fn']\n");
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "__all__ = ['other_fn']\n"
                    + "def check_text_boundaries():\n"
                    + "    return True\n");
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "__all__ = ['other_fn']\n"
                    + "def other_fn():\n"
                    + "    return True\n");
                Assert.Throws<InvalidOperationException>(() =>
                    PythonAstProbeHelpers.B1dRunPythonReport(facadeScript, rootOverride: tempRoot));
            }
            finally
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }

        /// <summary>
        /// Verifies the shared Python AST probe drains noisy stderr concurrently without deadlocking and enforces timeouts.
        /// </summary>
        [Fact]
        public void PythonAstProbeDrainsNoisyStderrAndEnforcesTimeout()
        {
            var drained = PythonAstProbeHelpers.B1cRunPythonAstReport(
                "import sys\n"
                + "sys.stderr.write('E' * 262144)\n"
                + "sys.stderr.flush()\n"
                + "sys.stdout.write('DRAINED_OK')\n"
                + "sys.stdout.flush()\n");
            Assert.Equal("DRAINED_OK", drained);

            Assert.Throws<TimeoutException>(() => PythonAstProbeHelpers.B1cRunPythonAstReport(
                "import time\n"
                + "time.sleep(30)\n",
                timeoutMs: 500));
        }

        private static string B1dJsBuildCppHealthPingProbeScript(bool useStdin)
        {
            var sourceExpr = useStdin
                ? "src = sys.stdin.read().replace('\\r\\n', '\\n')\n"
                : "root = pathlib.Path(sys.argv[1])\n"
                  + "src = (root / 'Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/PublisherRuntime.inl').read_text(encoding='utf-8').replace('\\r\\n', '\\n')\n";

            return "import json, pathlib, sys\n"
                + sourceExpr
                + "QUALIFIERS = {'const', 'noexcept', 'override', 'final'}\n"
                + "def splice_cpp_outside_raw_strings(s):\n"
                + "    out, i, n = [], 0, len(s)\n"
                + "    while i < n:\n"
                + "        raw_prefix = None\n"
                + "        for pfx in ('u8R\"', 'uR\"', 'UR\"', 'LR\"', 'R\"'):\n"
                + "            if s.startswith(pfx, i):\n"
                + "                raw_prefix = pfx; break\n"
                + "        if raw_prefix is not None:\n"
                + "            qpos = i + len(raw_prefix)\n"
                + "            lp = s.find('(', qpos)\n"
                + "            if lp < 0: raise ValueError('unterminated raw string delimiter')\n"
                + "            delim = s[qpos:lp]\n"
                + "            if len(delim) > 16 or any(ch in ' ()\\\\\\t\\v\\f\\n\\r' for ch in delim):\n"
                + "                raise ValueError('invalid raw string delimiter')\n"
                + "            end = s.find(')' + delim + '\"', lp + 1)\n"
                + "            if end < 0: raise ValueError('unterminated raw string literal')\n"
                + "            nxt_i = end + len(delim) + 2\n"
                + "            out.append(s[i:nxt_i]); i = nxt_i; continue\n"
                + "        if s[i] == '\\\\' and i + 1 < n and s[i+1] == '\\n':\n"
                + "            i += 2; continue\n"
                + "        out.append(s[i]); i += 1\n"
                + "    return ''.join(out)\n"
                + "def tokenize_cpp(raw_s):\n"
                + "    s = splice_cpp_outside_raw_strings(raw_s)\n"
                + "    toks, i, n = [], 0, len(s)\n"
                + "    at_line_start = True\n"
                + "    while i < n:\n"
                + "        c = s[i]\n"
                + "        nxt = s[i+1] if i+1 < n else ''\n"
                + "        if c == '\\n': at_line_start = True; i += 1; continue\n"
                + "        if c.isspace(): i += 1; continue\n"
                + "        if c == '/' and nxt == '/':\n"
                + "            i += 2\n"
                + "            while i < n and s[i] != '\\n': i += 1\n"
                + "            continue\n"
                + "        if c == '/' and nxt == '*':\n"
                + "            end = s.find('*/', i + 2)\n"
                + "            if end < 0: raise ValueError('unterminated block comment')\n"
                + "            i = end + 2; continue\n"
                + "        if c == '#' and at_line_start:\n"
                + "            st = i; i += 1\n"
                + "            while i < n and s[i] != '\\n': i += 1\n"
                + "            line = s[st:i]\n"
                + "            rest = line[1:].lstrip()\n"
                + "            kw = ''\n"
                + "            for ch in rest:\n"
                + "                if ch.isalnum() or ch == '_': kw += ch\n"
                + "                else: break\n"
                + "            toks.append(('pp', kw, line)); at_line_start = False; continue\n"
                + "        at_line_start = False\n"
                + "        raw_prefix = None\n"
                + "        for pfx in ('u8R\"', 'uR\"', 'UR\"', 'LR\"', 'R\"'):\n"
                + "            if s.startswith(pfx, i):\n"
                + "                raw_prefix = pfx; break\n"
                + "        if raw_prefix is not None:\n"
                + "            qpos = i + len(raw_prefix)\n"
                + "            lp = s.find('(', qpos)\n"
                + "            if lp < 0: raise ValueError('unterminated raw string delimiter')\n"
                + "            delim = s[qpos:lp]\n"
                + "            if len(delim) > 16 or any(ch in ' ()\\\\\\t\\v\\f\\n\\r' for ch in delim):\n"
                + "                raise ValueError('invalid raw string delimiter')\n"
                + "            end = s.find(')' + delim + '\"', lp + 1)\n"
                + "            if end < 0: raise ValueError('unterminated raw string literal')\n"
                + "            toks.append(('str', s[lp+1:end])); i = end + len(delim) + 2; continue\n"
                + "        str_prefix = None\n"
                + "        for pfx in ('u8\"', 'u\"', 'U\"', 'L\"', '\"'):\n"
                + "            if s.startswith(pfx, i):\n"
                + "                str_prefix = pfx; break\n"
                + "        if str_prefix is not None:\n"
                + "            i += len(str_prefix)\n"
                + "            while i < n and s[i] != '\"':\n"
                + "                if s[i] == '\\n': raise ValueError('unterminated string literal')\n"
                + "                if s[i] == '\\\\':\n"
                + "                    if i + 1 >= n: raise ValueError('unterminated string escape')\n"
                + "                    i += 2\n"
                + "                else: i += 1\n"
                + "            if i >= n: raise ValueError('unterminated string literal')\n"
                + "            toks.append(('str', '')); i += 1; continue\n"
                + "        if c.isdigit():\n"
                + "            i += 1\n"
                + "            while i < n and (s[i].isalnum() or s[i] in ('_', \"'\", '.')): i += 1\n"
                + "            toks.append(('num', '')); continue\n"
                + "        char_prefix = None\n"
                + "        for pfx in (\"u8'\", \"u'\", \"U'\", \"L'\", \"'\"):\n"
                + "            if s.startswith(pfx, i):\n"
                + "                char_prefix = pfx; break\n"
                + "        if char_prefix is not None:\n"
                + "            i += len(char_prefix)\n"
                + "            while i < n and s[i] != \"'\":\n"
                + "                if s[i] == '\\n': raise ValueError('unterminated char literal')\n"
                + "                if s[i] == '\\\\':\n"
                + "                    if i + 1 >= n: raise ValueError('unterminated char escape')\n"
                + "                    i += 2\n"
                + "                else: i += 1\n"
                + "            if i >= n: raise ValueError('unterminated char literal')\n"
                + "            toks.append(('char', '')); i += 1; continue\n"
                + "        if c.isalpha() or c == '_':\n"
                + "            st = i; i += 1\n"
                + "            while i < n and (s[i].isalnum() or s[i] == '_'): i += 1\n"
                + "            toks.append(('ident', s[st:i])); continue\n"
                + "        toks.append(('punct', c)); i += 1\n"
                + "    return toks\n"
                + "def validate_preprocessor_safety(toks):\n"
                + "    pp_braces = []\n"
                + "    pp_depths = []\n"
                + "    for tk in toks:\n"
                + "        pp_depths.append(len(pp_braces))\n"
                + "        if tk[0] == 'pp':\n"
                + "            kw, line = tk[1], tk[2]\n"
                + "            if kw == 'define' and any(x in line for x in ('{', '}', 'handle_health_ping', 'create_generic_publisher')):\n"
                + "                raise ValueError('unsupported #define affecting health ping probe: ' + line)\n"
                + "            if kw in ('if', 'ifdef', 'ifndef'):\n"
                + "                pp_braces.append(0)\n"
                + "            elif kw in ('elif', 'else'):\n"
                + "                if not pp_braces: raise ValueError('unmatched #' + kw)\n"
                + "                if pp_braces[-1] != 0: raise ValueError('unbalanced braces in preprocessor branch before #' + kw)\n"
                + "            elif kw == 'endif':\n"
                + "                if not pp_braces: raise ValueError('unmatched #endif')\n"
                + "                if pp_braces.pop() != 0: raise ValueError('unbalanced braces in preprocessor branch before #endif')\n"
                + "        elif pp_braces:\n"
                + "            if tk == ('punct', '{'): pp_braces[-1] += 1\n"
                + "            elif tk == ('punct', '}'):\n"
                + "                pp_braces[-1] -= 1\n"
                + "                if pp_braces[-1] < 0: raise ValueError('closing brace escapes preprocessor conditional branch')\n"
                + "    if pp_braces: raise ValueError('unterminated preprocessor conditional block')\n"
                + "    return pp_depths\n"
                + "def match_balanced(toks, open_idx, op, cl):\n"
                + "    depth, j = 0, open_idx\n"
                + "    while j < len(toks):\n"
                + "        if toks[j] == ('punct', op): depth += 1\n"
                + "        elif toks[j] == ('punct', cl):\n"
                + "            depth -= 1\n"
                + "            if depth == 0: return j\n"
                + "        j += 1\n"
                + "    raise ValueError('unterminated ' + op + cl)\n"
                + "toks = tokenize_cpp(src)\n"
                + "pp_depths = validate_preprocessor_safety(toks)\n"
                + "defs = []\n"
                + "sig = [('ident', 'void'), ('ident', 'handle_health_ping'), ('punct', '(')]\n"
                + "for idx in range(len(toks) - len(sig) + 1):\n"
                + "    if toks[idx:idx+len(sig)] == sig:\n"
                + "        if pp_depths[idx] > 0:\n"
                + "            raise ValueError('handle_health_ping appears inside conditional compilation')\n"
                + "        end_p = match_balanced(toks, idx + 2, '(', ')')\n"
                + "        k = end_p + 1\n"
                + "        while k < len(toks) and toks[k][0] == 'ident' and toks[k][1] in QUALIFIERS:\n"
                + "            k += 1\n"
                + "        if k < len(toks) and toks[k] == ('punct', ';'):\n"
                + "            continue\n"
                + "        if k < len(toks) and toks[k] == ('punct', '{'):\n"
                + "            end_b = match_balanced(toks, k, '{', '}')\n"
                + "            body_toks = toks[k+1:end_b]\n"
                + "            if any(t[0] == 'pp' for t in body_toks):\n"
                + "                raise ValueError('preprocessor directive inside handle_health_ping body')\n"
                + "            defs.append(body_toks)\n"
                + "        else:\n"
                + "            raise ValueError('unexpected handle_health_ping syntax')\n"
                + "if len(defs) != 1:\n"
                + "    raise ValueError(f'expected unique handle_health_ping definition, found {len(defs)}')\n"
                + "body = defs[0]\n"
                + "print(json.dumps({'found': True, 'no_publisher_create': not any(t == ('ident', 'create_generic_publisher') for t in body)}))\n";
        }
    }
}
