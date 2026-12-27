// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R2 (Phases 139D, 140_3, 52, 98, and 99 replay cursor, WSS cert/backpressure, and ROS2 bridge sample gates).

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// Enforces Roslyn AST, JSON, YAML, Markdown, Python AST, TypeScript/shell lexer, and Phase Registry
    /// contracts replacing source-text assertions in Phase139DValidation, Phase140_3Validation,
    /// Phase52Validation, Phase98Validation, and Phase99Validation (Wave 233-R2).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class ReplayCursorBridgeTlsAndBridgeSampleContractsTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";
        private const string BridgeRoot = "Packages/dev.unity2foxglove.ros2bridge";

        /// <summary>
        /// Verifies Phase139D cursor-bridge extension scaffold/TypeScript/smoke/Inspector/registry
        /// and Phase140_3 replay cursor status, CORS wildcard, JSON Escape, and session publish lock guards.
        /// </summary>
        [Fact]
        public void ReplayCursorBridgeExtensionAndSessionLockContractsHold()
        {
            using (var pkg = StructuredConfigContract.LoadJsonDocument(
                       "Tools/foxglove-extensions/unity-cursor-bridge/package.json"))
            {
                Assert.Equal("unity-cursor-bridge", pkg.RootElement.GetProperty("name").GetString());
                Assert.Equal("Unity Replay Sync", pkg.RootElement.GetProperty("displayName").GetString());
                Assert.Contains("foxglove-extension build", pkg.RootElement.GetProperty("scripts").GetRawText(), StringComparison.Ordinal);
            }

            var extReadmeLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                "Tools/foxglove-extensions/unity-cursor-bridge/README.md"));
            Assert.Contains(extReadmeLines, l => l.IndexOf("sync switch is enabled by default", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(extReadmeLines, l => l.IndexOf("/v1/data", StringComparison.Ordinal) >= 0);
            Assert.Contains(extReadmeLines, l => l.IndexOf("playhead signal", StringComparison.OrdinalIgnoreCase) >= 0);

            R2RcbAssertCursorBridgeSourcesForbiddenTokens(
                Path.Combine(RoslynNegativeContractAssert.LocateRepositoryRoot(), "Tools", "foxglove-extensions", "unity-cursor-bridge", "src"),
                new[] { "/v1/data", "Current time", "Sent sequence", "Unity rejected sequence" },
                new[] { "fetchUnityState", "suppressForwardUntilMs" });

            var smokeMod = StructuredConfigContract.InspectPythonModule(
                "Scripts/smoke/replay/phase139d_unity_cursor_bridge_acceptance.py");
            foreach (var forbidden in new[] { "supports_unity_to_foxglove_follow", "polls_unity_state_without_echo" })
            {
                Assert.DoesNotContain(smokeMod.Functions, f => string.Equals(f.Name, forbidden, StringComparison.Ordinal));
                Assert.DoesNotContain(smokeMod.AllStringLiterals, s => s.IndexOf(forbidden, StringComparison.Ordinal) >= 0);
                Assert.DoesNotContain(smokeMod.Calls, c => c.Callee.IndexOf(forbidden, StringComparison.Ordinal) >= 0);
            }

            var mcapEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            R2RcbAssertNoTokenOrLiteral(mcapEditorRoots, "Cursor Bridge (Advanced)", StringComparison.Ordinal);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(mcapEditorRoots, "_enableReplayCursorBridge");
            R2RcbAssertNoTokenOrLiteral(mcapEditorRoots, "_enableReplayCursorBridge", StringComparison.Ordinal);

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var p139d = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase139d");
            Assert.Equal("Ci", p139d.Kind);
            Assert.Equal("Phase139DValidation.Validate", p139d.TargetMethodExpression);

            var cursorReqRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Replay/ReplayCursorRequest.cs");
            foreach (var root in cursorReqRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.EqualsExpression)
                         && string.Equals(b.Left.ToString(), "snapshot.Status", StringComparison.Ordinal)
                         && b.Right is LiteralExpressionSyntax lit
                         && lit.IsKind(SyntaxKind.NumericLiteralExpression)
                         && (string.Equals(lit.Token.ValueText, "0", StringComparison.Ordinal)
                             || string.Equals(lit.Token.ValueText, "3", StringComparison.Ordinal)));
            }

            var endpointRoots = R2RcbParseWithPartials(
                CoreRoot + "/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            foreach (var root in endpointRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left is ElementAccessExpressionSyntax ea
                         && ea.ArgumentList.Arguments.Any(arg =>
                             arg.Expression is LiteralExpressionSyntax keyLit
                             && keyLit.IsKind(SyntaxKind.StringLiteralExpression)
                             && string.Equals(keyLit.Token.ValueText, "Access-Control-Allow-Origin", StringComparison.Ordinal))
                         && a.Right is LiteralExpressionSyntax valLit
                         && valLit.IsKind(SyntaxKind.StringLiteralExpression)
                         && string.Equals(valLit.Token.ValueText, "*", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => string.Equals(m.Identifier.ValueText, "Escape", StringComparison.Ordinal)
                         && m.ExpressionBody != null
                         && m.ExpressionBody.DescendantNodes().OfType<InvocationExpressionSyntax>()
                             .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                                         && string.Equals(ma.Name.Identifier.ValueText, "Replace", StringComparison.Ordinal)));
            }

            var sessionPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Session/Decomposed/FoxgloveSession/FoxgloveSession.Publishing.cs");
            var copySubs = sessionPubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "CopySubscribersForPublish"))
                .ToArray();
            Assert.NotEmpty(copySubs);
            R2RcbAssertCopySubscribersNoTransportSend(copySubs);
        }

        /// <summary>
        /// Verifies Phase52 FoxgloveSession backpressure decoupling, WSS loopback documentation,
        /// and local-development certificate generator safety guards.
        /// </summary>
        [Fact]
        public void SecureWssCertGeneratorAndSessionBackpressureContractsHold()
        {
            var sessionRoots = R2RcbParseWithPartials(CoreRoot + "/Runtime/Core/Session/FoxgloveSession.cs");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                sessionRoots,
                "MaxQueuedFrames",
                node => node is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "ManagedWsBackend", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                sessionRoots,
                "MaxQueuedBytes",
                node => node is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "ManagedWsBackend", StringComparison.Ordinal));

            var wssDocLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                CoreRoot + "/Documentation~/en/15_Secure_WSS.md"));
            Assert.Contains(wssDocLines, l => l.IndexOf("official Foxglove SDK", StringComparison.Ordinal) >= 0);
            Assert.Contains(wssDocLines, l => l.IndexOf("WSS is not required for hosted Foxglove Web on local loopback", StringComparison.Ordinal) >= 0);

            var certGenRoots = R2RcbParseWithPartials(
                CoreRoot + "/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs");
            foreach (var forbiddenOrdinal in new[] { "certutil", "security add-trusted-cert", "update-ca-certificates" })
                R2RcbAssertNoTokenOrLiteral(certGenRoots, forbiddenOrdinal, StringComparison.Ordinal);
            foreach (var forbiddenIgnoreCase in new[] { "winget", "choco", "brew install", "apt install" })
                R2RcbAssertNoTokenOrLiteral(certGenRoots, forbiddenIgnoreCase, StringComparison.OrdinalIgnoreCase);

            RoslynNegativeContractAssert.AssertNoObjectCreation(certGenRoots, "CertificateRequest");
            foreach (var root in certGenRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv =>
                    {
                        var args = inv.ArgumentList.Arguments;
                        for (var i = 0; i + 1 < args.Count; i++)
                        {
                            if (SyntaxFactory.AreEquivalent(args[i].Expression, SyntaxFactory.ParseExpression("Array.Empty<string>()"))
                                && SyntaxFactory.AreEquivalent(args[i + 1].Expression, SyntaxFactory.ParseExpression("ToArray(context.IpAddresses)")))
                            {
                                return true;
                            }
                        }
                        return false;
                    });
            }
        }

        /// <summary>
        /// Verifies Phase98/Phase99 ROS2 Bridge sample Unity scene YAML, Foxglove layout JSON,
        /// sidecar shell/PowerShell launch scripts, companion docs, and registry command wiring.
        /// </summary>
        [Fact]
        public void Ros2BridgeSampleSceneLayoutScriptsAndDocsContractsHold()
        {
            R2RcbAssertUnitySceneNoRetiredBridgeFields(
                BridgeRoot + "/Samples~/Ros2BridgeSample/Scenes/Ros2BridgeSample.unity");

            using (var layout = StructuredConfigContract.LoadJsonDocument(
                       BridgeRoot + "/Samples~/Ros2BridgeSample/FoxgloveRos2BridgeLayout.json"))
            {
                R2RcbAssertJsonTreeContainsNoFragment(layout.RootElement, "/unity2foxglove/");
                R2RcbAssertJsonTreeContainsNoFragment(layout.RootElement, "foxglove_msgs/msg/");
            }

            foreach (var scriptPath in new[]
            {
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.sh",
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.ps1",
            })
            {
                R2RcbAssertLaunchScriptSafe(scriptPath);
            }

            var sampleReadmeLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                BridgeRoot + "/Samples~/Ros2BridgeSample/README.md"));
            foreach (var token in new[]
            {
                "ros2 launch",
                "## Ordinary Publisher Topics",
                "Foxglove WebSocket topics",
                "Bridge CDR",
                "/tf", "/scene", "/camera", "/camera_calibration", "/laser_scan", "/point_cloud",
                "optional `/point_cloud_draco`",
            })
            {
                Assert.Contains(sampleReadmeLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }

            var bridgeGuideLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                BridgeRoot + "/Documentation~/en/16_ROS2_Bridge_Sample.md"));
            foreach (var token in new[]
            {
                "# ROS2 Bridge Provider and Sample",
                "## Lifecycle and diagnostics",
                "health/provenance probes",
                "RViz2-native",
                "outside this sample",
                "ros2 launch unity2foxglove_ros2_bridge unity2foxglove_bridge.launch.py",
            })
            {
                Assert.Contains(bridgeGuideLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }

            var samplesDocLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                CoreRoot + "/Documentation~/en/03_Samples_and_Demo_Project.md"));
            Assert.Contains(samplesDocLines, l => l.IndexOf("dev.unity2foxglove.ros2bridge", StringComparison.Ordinal) >= 0);
            Assert.Contains(samplesDocLines, l => l.IndexOf("companion package", StringComparison.OrdinalIgnoreCase) >= 0);

            var sidecarReadmeLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/README.md"));
            foreach (var token in new[]
            {
                "ros2 launch unity2foxglove_ros2_bridge unity2foxglove_bridge.launch.py",
                "ros2 topic list",
                "ros2 topic echo",
                "ros2 bag record",
            })
            {
                Assert.Contains(sidecarReadmeLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }

            var docsIndexLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                CoreRoot + "/Documentation~/README.md"));
            Assert.Contains(docsIndexLines, l => l.IndexOf(
                "ROS-specific setup and sample guides are shipped by the relevant companion package.",
                StringComparison.Ordinal) >= 0);
            Assert.Contains(docsIndexLines, l => l.IndexOf(
                "Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample",
                StringComparison.Ordinal) >= 0);

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var p98 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase98");
            Assert.Equal("Phase98Validation.Validate", p98.TargetMethodExpression);
            var p99 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase99");
            Assert.Equal("Phase99Validation.Validate", p99.TargetMethodExpression);
            foreach (var flag in new[]
            {
                "--phase90", "--phase91", "--phase92", "--phase93", "--phase94",
                "--phase95", "--phase96", "--phase97", "--phase98",
            })
            {
                PhaseRegistryReflectionContract.RequireFlagEntry(entries, flag);
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> R2RcbParseWithPartials(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }

        private static void R2RcbAssertNoTokenOrLiteral(
            IEnumerable<SyntaxNode> nodes,
            string fragment,
            StringComparison comparison)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, comparison) >= 0,
                            "Forbidden AST token/literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
        }

        private static IReadOnlyList<string> R2RcbAllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void R2RcbAssertJsonTreeContainsNoFragment(JsonElement element, string fragment)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.False(
                            prop.Name.IndexOf(fragment, StringComparison.Ordinal) >= 0,
                            "Forbidden JSON key fragment '" + fragment + "': " + prop.Name);
                        R2RcbAssertJsonTreeContainsNoFragment(prop.Value, fragment);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        R2RcbAssertJsonTreeContainsNoFragment(item, fragment);
                    break;
                case JsonValueKind.String:
                    var val = element.GetString() ?? string.Empty;
                    Assert.False(
                        val.IndexOf(fragment, StringComparison.Ordinal) >= 0,
                        "Forbidden JSON string fragment '" + fragment + "': " + val);
                    break;
            }
        }

        /// <summary>
        /// Verifies that the cursor-bridge 4-file source manifest covers all implementation files and fails closed
        /// on missing/extra files, and that CopySubscribersForPublish rejects both direct calls and delegate bindings
        /// to SendBinary / SendDataBinary.
        /// </summary>
        [Fact]
        public void Phase139DCursorBridgeAllFilesAndPhase140LockSendDelegateContractsCatchMutations()
        {
            var tempSrc = Path.Combine(Path.GetTempPath(), "r2rcb_ts_guard_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempSrc);
            try
            {
                File.WriteAllText(Path.Combine(tempSrc, "index.ts"), "export const ok = 1;\n");
                File.WriteAllText(Path.Combine(tempSrc, "helpers.ts"), "export function helper() { return 1; }\n");
                File.WriteAllText(Path.Combine(tempSrc, "panel.ts"), "export function initPanel() {}\n");
                File.WriteAllText(Path.Combine(tempSrc, "panel_dom.ts"), "export const label = 'Sync';\n");
                File.WriteAllText(Path.Combine(tempSrc, "index.test.ts"), "export const testOnly = 'Sent sequence';\n");

                R2RcbAssertCursorBridgeSourcesForbiddenTokens(
                    tempSrc,
                    new[] { "/v1/data", "Current time", "Sent sequence", "Unity rejected sequence" },
                    new[] { "fetchUnityState", "suppressForwardUntilMs" });

                File.WriteAllText(Path.Combine(tempSrc, "panel_dom.ts"), "export const label = 'Sent sequence';\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R2RcbAssertCursorBridgeSourcesForbiddenTokens(
                        tempSrc,
                        new[] { "/v1/data", "Current time", "Sent sequence", "Unity rejected sequence" },
                        new[] { "fetchUnityState", "suppressForwardUntilMs" }));

                File.WriteAllText(Path.Combine(tempSrc, "panel_dom.ts"), "export const label = 'Sync';\n");
                File.WriteAllText(Path.Combine(tempSrc, "helpers.ts"), "export function fetchUnityState() { return 1; }\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R2RcbAssertCursorBridgeSourcesForbiddenTokens(
                        tempSrc,
                        new[] { "/v1/data", "Current time", "Sent sequence", "Unity rejected sequence" },
                        new[] { "fetchUnityState", "suppressForwardUntilMs" }));

                File.WriteAllText(Path.Combine(tempSrc, "helpers.ts"), "export function helper() { return 1; }\n");
                File.WriteAllText(Path.Combine(tempSrc, "extra.ts"), "export const extra = 1;\n");
                Assert.Throws<InvalidDataException>(() =>
                    R2RcbAssertCursorBridgeSourcesForbiddenTokens(
                        tempSrc,
                        new[] { "Sent sequence" },
                        new[] { "fetchUnityState" }));
            }
            finally
            {
                if (Directory.Exists(tempSrc))
                    Directory.Delete(tempSrc, recursive: true);
            }

            var cleanLock = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class S { void CopySubscribersForPublish() { lock (_lock) { _scratch.Add(1); } } }",
                "SyntheticCleanLock.cs");
            R2RcbAssertCopySubscribersNoTransportSend(
                cleanLock.SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "CopySubscribersForPublish")));

            foreach (var badLock in new[]
            {
                "class S { void CopySubscribersForPublish(uint c, byte[] p) { lock (_lock) { _transport.SendBinary(c, p); } } }",
                "class S { void CopySubscribersForPublish(uint c, byte[] p) { lock (_lock) { System.Action<uint, byte[]> send = _transport.SendBinary; send(c, p); } } }",
                "class S { void CopySubscribersForPublish(uint c, byte[] p) { lock (_lock) { System.Action<uint, byte[]> send = _transport.SendDataBinary; send(c, p); } } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badLock, "SyntheticBadLockSend.cs");
                var methods = roots.SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "CopySubscribersForPublish"));
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R2RcbAssertCopySubscribersNoTransportSend(methods));
            }
        }

        private static void R2RcbAssertCopySubscribersNoTransportSend(IEnumerable<MethodDeclarationSyntax> copySubs)
        {
            var methods = copySubs.ToArray();
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(methods, "SendBinary");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(methods, "SendDataBinary");
        }

        private static void R2RcbAssertCursorBridgeSourcesForbiddenTokens(
            string srcDirectory,
            string[] forbiddenLiterals,
            string[] forbiddenIdentifiers)
        {
            if (!Directory.Exists(srcDirectory))
                throw new DirectoryNotFoundException("Cursor bridge src directory was not found: " + srcDirectory);

            var expectedSources = new[] { "helpers.ts", "index.ts", "panel.ts", "panel_dom.ts" };
            var knownTestFiles = new HashSet<string>(new[] { "index.test.ts" }, StringComparer.Ordinal);
            var actualAll = Directory.GetFiles(srcDirectory, "*.ts", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(srcDirectory, p).Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);
            var unexpectedTests = actualAll
                .Where(name => name.EndsWith(".test.ts", StringComparison.OrdinalIgnoreCase) && !knownTestFiles.Contains(name))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (unexpectedTests.Length > 0)
            {
                throw new InvalidDataException(
                    "Cursor bridge source set contains unknown test files: " + string.Join(", ", unexpectedTests));
            }

            var actualSources = actualAll
                .Except(knownTestFiles, StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (!expectedSources.SequenceEqual(actualSources, StringComparer.Ordinal))
            {
                throw new InvalidDataException(
                    "Cursor bridge source set mismatch. Expected: " + string.Join(", ", expectedSources)
                    + "; actual: " + string.Join(", ", actualSources));
            }

            var fullPaths = expectedSources.Select(name => Path.Combine(srcDirectory, name)).ToArray();
            R2RcbAssertTypeScriptFilesForbiddenTokens(fullPaths, forbiddenLiterals, forbiddenIdentifiers);
        }

        private static void R2RcbAssertTypeScriptFilesForbiddenTokens(
            string[] fullTsPaths,
            string[] forbiddenLiterals,
            string[] forbiddenIdentifiers)
        {
            const string script =
                "import json, pathlib, sys\n"
                + "forb_lits = json.loads(sys.argv[1])\n"
                + "forb_ids = set(json.loads(sys.argv[2]))\n"
                + "for fp in sys.argv[3:]:\n"
                + "    src = pathlib.Path(fp).read_text(encoding='utf-8')\n"
                + "    i, n = 0, len(src)\n"
                + "    lits, ids = [], []\n"
                + "    while i < n:\n"
                + "        c = src[i]\n"
                + "        if c == '/' and i + 1 < n and src[i + 1] == '/':\n"
                + "            j = src.find('\\n', i + 2)\n"
                + "            i = n if j < 0 else j + 1\n"
                + "        elif c == '/' and i + 1 < n and src[i + 1] == '*':\n"
                + "            j = src.find('*/', i + 2)\n"
                + "            i = n if j < 0 else j + 2\n"
                + "        elif c in ('\"', \"'\", '`'):\n"
                + "            q = c; i += 1; buf = []\n"
                + "            while i < n:\n"
                + "                ch = src[i]\n"
                + "                if ch == '\\\\' and i + 1 < n: buf.append(src[i + 1]); i += 2\n"
                + "                elif ch == q: i += 1; break\n"
                + "                else: buf.append(ch); i += 1\n"
                + "            lits.append(''.join(buf))\n"
                + "        elif c.isalpha() or c in ('_', '$'):\n"
                + "            j = i + 1\n"
                + "            while j < n and (src[j].isalnum() or src[j] in ('_', '$')): j += 1\n"
                + "            ids.append(src[i:j]); i = j\n"
                + "        else:\n"
                + "            i += 1\n"
                + "    for f in forb_lits:\n"
                + "        if any(f in lit for lit in lits): sys.exit('FORBIDDEN_TS_LITERAL:' + f + ':' + fp)\n"
                + "    for fid in forb_ids:\n"
                + "        if fid in ids or any(fid in lit for lit in lits): sys.exit('FORBIDDEN_TS_ID:' + fid + ':' + fp)\n";

            var args = new List<string>(fullTsPaths.Length + 2)
            {
                JsonSerializer.Serialize(forbiddenLiterals),
                JsonSerializer.Serialize(forbiddenIdentifiers),
            };
            args.AddRange(fullTsPaths);
            R2RcbRunPythonProbe(script, args.ToArray());
        }

        private static void R2RcbAssertUnitySceneNoRetiredBridgeFields(string relativeScenePath)
        {
            const string script =
                "import pathlib, sys\n"
                + "text = pathlib.Path(sys.argv[1]).read_text(encoding='utf-8').replace('\\r\\n', '\\n')\n"
                + "if not text.startswith('%YAML'): sys.exit('NOT_UNITY_YAML')\n"
                + "docs = text.split('--- !u!')\n"
                + "ctrl = None\n"
                + "for d in docs:\n"
                + "    lines = [l.strip() for l in d.splitlines()]\n"
                + "    for l in lines:\n"
                + "        if l.startswith('_ros2BridgeEnabled:') or l.startswith('_ros2BridgeOutput:'):\n"
                + "            sys.exit('FORBIDDEN_LEGACY_SCENE_FIELD:' + l)\n"
                + "    if 'm_EditorClassIdentifier: Assembly-CSharp::Ros2BridgeSampleController' in lines:\n"
                + "        ctrl = lines\n"
                + "if ctrl is None: sys.exit('MISSING_BRIDGE_CONTROLLER')\n"
                + "for l in ctrl:\n"
                + "    if l.startswith('_manager: {fileID:'): sys.exit('FORBIDDEN_CONTROLLER_MANAGER_FIELD')\n";

            R2RcbRunPythonProbe(script, RoslynNegativeContractAssert.ResolveRepositoryFile(relativeScenePath));
        }

        private static void R2RcbAssertLaunchScriptSafe(string relativeScriptPath)
        {
            const string script =
                "import pathlib, sys\n"
                + "text = pathlib.Path(sys.argv[1]).read_text(encoding='utf-8').replace('\\r\\n', '\\n')\n"
                + "forb = ['apt install', 'sudo ', 'setx ', '>> ~/.', 'PATH=']\n"
                + "for raw in text.splitlines():\n"
                + "    line = raw.strip()\n"
                + "    if not line or line.startswith('#'): continue\n"
                + "    for f in forb:\n"
                + "        if f in line: sys.exit('FORBIDDEN_SCRIPT_OP:' + f)\n";

            R2RcbRunPythonProbe(script, RoslynNegativeContractAssert.ResolveRepositoryFile(relativeScriptPath));
        }

        private static void R2RcbRunPythonProbe(string script, params string[] args)
        {
            string pythonExe = null;
            foreach (var candidate in new[] { "python3", "python" })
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
                    using (var p = Process.Start(probe))
                    {
                        if (p != null && p.WaitForExit(5000) && p.ExitCode == 0)
                        {
                            pythonExe = candidate;
                            break;
                        }
                    }
                }
                catch
                {
                }
            }
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for structured probe.");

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
            foreach (var a in args)
                psi.ArgumentList.Add(a);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                Assert.True(proc.WaitForExit(30000), "Structured probe timed out.");
                Assert.True(proc.ExitCode == 0, "Structured probe failed: " + stderr + stdout);
            }
        }
    }
}
