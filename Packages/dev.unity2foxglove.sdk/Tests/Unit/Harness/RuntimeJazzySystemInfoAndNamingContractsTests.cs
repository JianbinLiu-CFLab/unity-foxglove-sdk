// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-B1d Roslyn AST, JSON, C++ lexical, MSBuild XML, and registry contracts for Phase 93, 97, 161, 145, and 164-59.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies Plan 233-B1d Roslyn AST, JSON, C++ lexical, MSBuild XML, and reflection registry contracts
    /// migrated from Phase93, Phase97, R2fuJazzyRuntimeRefresh, SystemInfoPublisher, and ValidationNamingGuards validations.
    /// </summary>
    public sealed class RuntimeJazzySystemInfoAndNamingContractsTests
    {
        private const string ManagerPublishingPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.cs";
        private const string ManagerServerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs";
        private const string BridgePackageJsonPath = "Packages/dev.unity2foxglove.ros2bridge/package.json";
        private const string BridgeHealthOptionsPath = "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeHealthOptions.cs";
        private const string JazzyPackageJsonPath = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/package.json";
        private const string JazzyAsmdefPath = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.JazzyWin64.asmdef";
        private const string JazzyInventoryPath = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/RuntimeSupport/r2fu-jazzy-win64-runtime-inventory.json";
        private const string AdoptionManifestPath = "Packages/dev.unity2foxglove.ros2forunity/Compliance/ros2-for-unity-adoption-manifest.json";
        private const string SystemInfoPublisherPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxgloveSystemInfoPublisher.cs";
        private const string RegistryPath = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs";
        private const string RuntimeTestsCsprojPath = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";

        /// <summary>
        /// Verifies Phase 93 Manager/Bridge separation and Phase 97 C++ health-ping / options immutability contracts.
        /// </summary>
        [Fact]
        public void Phase93And97BridgeBoundaryAndHealthContractsHold()
        {
            var pubRoots = B1dJsParseAcrossProfiles(ManagerPublishingPath);
            foreach (var root in pubRoots)
            {
                var protoRos2Methods = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "PublishRos2", StringComparison.Ordinal)
                                && m.ParameterList.Parameters.Count >= 3
                                && string.Equals(m.ParameterList.Parameters[2].Type?.ToString(), "IMessage", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(protoRos2Methods);
            }

            var srvRoots = B1dJsParseAcrossProfiles(ManagerServerPath);
            foreach (var root in srvRoots)
            {
                Assert.Empty(root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) && string.Equals(t.ValueText, "cdr", StringComparison.Ordinal)));
                Assert.Empty(root.DescendantTokens()
                    .Where(t => (t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                                && t.ValueText.Contains("Ros2Bridge", StringComparison.Ordinal)));
            }

            using (var doc = StructuredConfigContract.LoadJsonDocument(BridgePackageJsonPath))
            {
                var desc = doc.RootElement.GetProperty("description").GetString() ?? string.Empty;
                Assert.Contains("CDR codecs", desc, StringComparison.Ordinal);
                Assert.Contains("ROS schema adapters", desc, StringComparison.Ordinal);
            }

            var cppReport = RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
                B1dJsBuildCppHealthPingProbeScript(useStdin: false));
            Assert.Contains("\"found\": true", cppReport, StringComparison.Ordinal);
            Assert.Contains("\"no_publisher_create\": true", cppReport, StringComparison.Ordinal);

            var optRoots = B1dJsParseAcrossProfiles(BridgeHealthOptionsPath);
            foreach (var root in optRoots)
            {
                var mutableProgress = root.DescendantNodes()
                    .OfType<PropertyDeclarationSyntax>()
                    .Where(p => string.Equals(p.Identifier.ValueText, "Progress", StringComparison.Ordinal)
                                && p.AccessorList != null
                                && p.AccessorList.Accessors.Any(a => a.IsKind(SyntaxKind.SetAccessorDeclaration)
                                                                     && !a.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))))
                    .ToArray();
                Assert.Empty(mutableProgress);
            }
        }

        /// <summary>
        /// Verifies Phase 161 Jazzy package metadata, asmdef, inventory, adoption manifest, and Phase 145 SystemInfo contracts.
        /// </summary>
        [Fact]
        public void Phase161JazzyPackageAndPhase145SystemInfoContractsHold()
        {
            using (var pkgDoc = StructuredConfigContract.LoadJsonDocument(JazzyPackageJsonPath))
            {
                var root = pkgDoc.RootElement;
                Assert.Equal("dev.unity2foxglove.ros2forunity.runtime.jazzy.win64", root.GetProperty("name").GetString());
                Assert.Contains("Jazzy Win64", root.GetProperty("displayName").GetString() ?? string.Empty, StringComparison.Ordinal);
                Assert.Equal("r2fu-jazzy-win64", root.GetProperty("unity2foxgloveRuntimeId").GetString());
            }

            using (var asmdefDoc = StructuredConfigContract.LoadJsonDocument(JazzyAsmdefPath))
            {
                B1dJsAssertJsonDoesNotContain(asmdefDoc.RootElement, "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            }

            using (var invDoc = StructuredConfigContract.LoadJsonDocument(JazzyInventoryPath))
            {
                foreach (var stalePath in new[]
                {
                    "test_msgs_complex_nested_key__rosidl_typesupport_c_native.dll",
                    "test_msgs_keyed_long__rosidl_typesupport_c_native.dll",
                    "test_msgs_keyed_string__rosidl_typesupport_c_native.dll",
                    "test_msgs_non_keyed_with_nested_key__rosidl_typesupport_c_native.dll",
                })
                {
                    B1dJsAssertJsonDoesNotContain(invDoc.RootElement, stalePath);
                }
            }

            using (var adoptionDoc = StructuredConfigContract.LoadJsonDocument(AdoptionManifestPath))
            {
                B1dJsAssertJsonDoesNotContain(
                    adoptionDoc.RootElement,
                    "709c7c5ecb693402ab0d3dbb3ec0268e1b7a6db0e18cb694e922278e10cbcb7a");
            }

            var sysInfoRoots = B1dJsParseAcrossProfiles(SystemInfoPublisherPath);
            foreach (var root in sysInfoRoots)
            {
                Assert.Empty(root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Where(t => t.ValueText.Contains("SupportsRos2Encoding", StringComparison.Ordinal)
                                || t.ValueText.Contains("Ros2", StringComparison.Ordinal)
                                || t.ValueText.Contains("ROS2", StringComparison.Ordinal)
                                || t.ValueText.Contains("foxglove.Log", StringComparison.Ordinal)));
            }
        }

        /// <summary>
        /// Verifies Phase 164-59 validation naming guardrails in PhaseValidationRegistry and FoxgloveSdk.Tests.csproj.
        /// </summary>
        [Fact]
        public void Phase16459ValidationNamingGuardrailsAndRegistryContractsHold()
        {
            var regRoots = B1dJsParseAcrossProfiles(RegistryPath);
            var patternFields = regRoots
                .SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .Where(f => string.Equals(f.Declaration.Type.ToString(), "Regex", StringComparison.Ordinal)
                            && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "PhaseOnlyNamePattern", StringComparison.Ordinal)))
                .ToArray();
            Assert.NotEmpty(patternFields);
            Assert.Contains(patternFields.SelectMany(f => f.DescendantTokens()),
                t => t.IsKind(SyntaxKind.StringLiteralToken) && string.Equals(t.ValueText, @"^Phase \d+[A-Za-z]*(?:-\d+)?$", StringComparison.Ordinal));

            var legacyFields = regRoots
                .SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .Where(f => string.Equals(f.Declaration.Type.ToString(), "HashSet<string>", StringComparison.Ordinal)
                            && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "LegacyPhaseOnlyNames", StringComparison.Ordinal)))
                .ToArray();
            Assert.NotEmpty(legacyFields);
            var legacyLiterals = legacyFields
                .SelectMany(f => f.DescendantTokens())
                .Where(t => t.IsKind(SyntaxKind.StringLiteralToken))
                .Select(t => t.ValueText)
                .ToArray();
            Assert.Contains("Phase 164-54", legacyLiterals);
            Assert.DoesNotContain("Phase 164-59", legacyLiterals);

            var staticCtors = regRoots
                .SelectMany(r => r.DescendantNodes().OfType<ConstructorDeclarationSyntax>())
                .Where(c => c.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)))
                .ToArray();
            Assert.NotEmpty(staticCtors);
            Assert.Contains(staticCtors.SelectMany(c => c.DescendantTokens()),
                t => t.IsKind(SyntaxKind.StringLiteralToken)
                     && t.ValueText.Contains("Validation name must be descriptive, not just a phase number", StringComparison.Ordinal));
            Assert.Contains(staticCtors.SelectMany(c => c.DescendantNodes().OfType<BinaryExpressionSyntax>()),
                b => b.IsKind(SyntaxKind.LogicalAndExpression)
                     && SyntaxFactory.AreEquivalent(b.Right, SyntaxFactory.ParseExpression("!LegacyPhaseOnlyNames.Contains(item.Name)")));

            var csproj = StructuredConfigContract.LoadXmlDocument(RuntimeTestsCsprojPath);
            var compileItems = StructuredConfigContract.ExtractMsBuildCompileItems(csproj);
            Assert.DoesNotContain(compileItems,
                item => item.Include.Contains("Phase164_59Validation.cs", StringComparison.Ordinal));

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(entries);

            var p97 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase97");
            Assert.Equal("Ci", p97.Kind);
            Assert.Equal("Phase97Validation.Validate", p97.TargetMethodExpression);

            var p161 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase161");
            Assert.Equal("Ci", p161.Kind);
            Assert.Equal("R2fuJazzyRuntimeRefreshValidation.Validate", p161.TargetMethodExpression);
            Assert.Equal("Phase 161: validation for the R2FU Jazzy Win64 runtime refresh", p161.Description);

            var p145 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase145");
            Assert.Equal("Ci", p145.Kind);
            Assert.Equal("SystemInfoPublisherValidation.Validate", p145.TargetMethodExpression);
            Assert.Equal("Phase 145: validation for the structured System Info publisher", p145.Description);
        }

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
            var regReport = RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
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
            var cleanReport = RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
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
            var encodedCleanReport = RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
                B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                stdinText: encodedRawStringsClean);
            Assert.Contains("\"no_publisher_create\": true", encodedCleanReport, StringComparison.Ordinal);

            const string encodedRawStringWithRegression =
                "void handle_health_ping(int fd)\n"
                + "{\n"
                + "  auto a = u8R\"(a \" } b)\";\n"
                + "  create_generic_publisher();\n"
                + "}\n";
            var encodedRegReport = RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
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
            var splicedCommentReport = RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
                B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                stdinText: lineSplicedCommentRegression);
            Assert.Contains("\"no_publisher_create\": false", splicedCommentReport, StringComparison.Ordinal);

            const string lineSplicedIdentifierRegression =
                "void handle_health_ping(int fd)\n"
                + "{\n"
                + "  create_generic_\\\n"
                + "publisher();\n"
                + "}\n";
            var splicedIdentReport = RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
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
            var outerPpReport = RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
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
                RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
                    B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                    stdinText: unbalancedPreprocessorInsideBody));

            const string conditionalSignatureInsideIf =
                "#if 0\n"
                + "void handle_health_ping(int fd) {}\n"
                + "#endif\n"
                + "void handle_health_ping(int fd) { write_health_pong_ok(fd); }\n";
            Assert.Throws<InvalidOperationException>(() =>
                RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
                    B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                    stdinText: conditionalSignatureInsideIf));

            const string macroBraceDefine =
                "#define CLOSE_BRACE }\n"
                + "void handle_health_ping(int fd) { CLOSE_BRACE create_generic_publisher(); }\n";
            Assert.Throws<InvalidOperationException>(() =>
                RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
                    B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                    stdinText: macroBraceDefine));

            const string duplicateDef =
                "void handle_health_ping(int fd) {}\n"
                + "void handle_health_ping(int fd) {}\n";
            Assert.Throws<InvalidOperationException>(() =>
                RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
                    B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                    stdinText: duplicateDef));

            const string unterminatedDef =
                "void handle_health_ping(int fd) {\n  write_health_pong_ok(fd);\n";
            Assert.Throws<InvalidOperationException>(() =>
                RuntimeTransformCursorAndCoreContractsTests.B1dRunPythonReport(
                    B1dJsBuildCppHealthPingProbeScript(useStdin: true),
                    stdinText: unterminatedDef));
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

        private static void B1dJsAssertJsonDoesNotContain(JsonElement element, string forbidden)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.DoesNotContain(forbidden, prop.Name, StringComparison.Ordinal);
                        B1dJsAssertJsonDoesNotContain(prop.Value, forbidden);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        B1dJsAssertJsonDoesNotContain(item, forbidden);
                    break;
                case JsonValueKind.String:
                    Assert.DoesNotContain(forbidden, element.GetString() ?? string.Empty, StringComparison.Ordinal);
                    break;
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1dJsParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var files = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var decomposedDir = Path.Combine(Path.GetDirectoryName(fullPath), "Decomposed", Path.GetFileNameWithoutExtension(fullPath));
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }

            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }
    }
}
