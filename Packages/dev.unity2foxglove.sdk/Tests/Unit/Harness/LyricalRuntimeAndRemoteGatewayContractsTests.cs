// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row Roslyn AST, JSON, Markdown, and registry contracts for Plan 233-B4 (Phases 94, 95, 146B, 171).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies Plan 233-B4 contracts covering Phase94/95 ROS2 Bridge boundaries and docs,
    /// Phase146B Lyrical Win64 runtime package metadata/docs/selector boundaries,
    /// and Phase171 Remote Access Gateway package isolation and security boundaries.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class LyricalRuntimeAndRemoteGatewayContractsTests
    {
        /// <summary>
        /// Verifies Phase94 and Phase95 ROS2 Bridge Provider boundaries, package metadata, and protocol/README docs.
        /// </summary>
        [Fact]
        public void Phase94And95BridgeBoundaryAndDocsContractsHold()
        {
            var sidecarReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/README.md");
            var sidecarLines = B4B2AllDocLines(sidecarReadme);
            foreach (var token in new[]
            {
                "Phase 94 Gate B",
                "/unity/tf",
                "/unity/laser_scan",
                "/unity/point_cloud",
                "ros2 interface show",
                "nlohmann-json3-dev",
                "Phase 95",
            })
            {
                B4B2AssertContainsLine(sidecarLines, token, StringComparison.Ordinal);
            }

            var rootReadme = MarkdownContractDocument.LoadRepositoryFile("README.md");
            var rootReadmeLines = B4B2AllDocLines(rootReadme);
            B4B2AssertContainsLine(rootReadmeLines, "does not require ROS", StringComparison.Ordinal);
            B4B2AssertContainsLine(rootReadmeLines, "ROS2 Bridge routing is independent from WebSocket routing", StringComparison.Ordinal);
            B4B2AssertContainsLine(rootReadmeLines, "unselected by default", StringComparison.Ordinal);

            var managerRoots = B4B2ParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            B4B2AssertNoSymbolOrLiteralContaining(managerRoots, "Ros2Bridge", StringComparison.Ordinal);

            var managerProviderRoots = B4B2ParseSingleAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            var demandProps = managerProviderRoots
                .SelectMany(r => r.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Where(p => string.Equals(p.Identifier.ValueText, "HasOrdinaryTransportDemand", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(demandProps);
            foreach (var prop in demandProps)
            {
                var idents = prop.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken))
                    .Select(t => t.ValueText)
                    .ToArray();
                Assert.DoesNotContain("IsRunning", idents);
            }

            var publisherBaseRoots = B4B2ParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            B4B2AssertNoSymbolOrLiteralContaining(publisherBaseRoots, "_ros2BridgeOutput", StringComparison.Ordinal);

            var cameraEditorRoots = B4B2ParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var pointCloudEditorRoots = B4B2ParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            B4B2AssertNoSymbolOrLiteralContaining(cameraEditorRoots, "ROS2 Bridge", StringComparison.Ordinal);
            B4B2AssertNoSymbolOrLiteralContaining(pointCloudEditorRoots, "ROS2 Bridge", StringComparison.Ordinal);

            var managerEditorRoots = B4B2ParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var bridgeDrawerRoots = B4B2ParseWithPartials(
                "Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2BridgeProviderDrawer.cs");
            foreach (var forbidden in new[] { "payload-format", "ros2msg" })
            {
                B4B2AssertNoSymbolOrLiteralContaining(managerEditorRoots, forbidden, StringComparison.Ordinal);
                B4B2AssertNoSymbolOrLiteralContaining(bridgeDrawerRoots, forbidden, StringComparison.Ordinal);
            }

            using (var bridgePkg = StructuredConfigContract.LoadJsonDocument(
                "Packages/dev.unity2foxglove.ros2bridge/package.json"))
            {
                var description = bridgePkg.RootElement.GetProperty("description").GetString() ?? string.Empty;
                Assert.Contains("Optional ROS 2 Bridge transport Provider", description, StringComparison.Ordinal);
                Assert.Contains("Owns U2R2, CDR codecs, ROS schema adapters", description, StringComparison.Ordinal);
            }

            var protocolDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2bridge/Documentation~/en/U2R2_PROTOCOL.md");
            var protocolLines = B4B2AllDocLines(protocolDoc);
            foreach (var token in new[]
            {
                "ROS 2 Bridge package and its standalone sidecar",
                "protocol authority",
                "prepare_publisher",
                "publisher_ready",
            })
            {
                B4B2AssertContainsLine(protocolLines, token, StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// Verifies Phase146B Lyrical Win64 runtime package metadata, asmdef constraints, README docs,
        /// selector convention, and registry wiring.
        /// </summary>
        [Fact]
        public void Phase146BLyricalRuntimePackageDocsAndSelectorContractsHold()
        {
            using (var lyricalPkg = StructuredConfigContract.LoadJsonDocument(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/package.json"))
            {
                var root = lyricalPkg.RootElement;
                Assert.Equal("dev.unity2foxglove.ros2forunity.runtime.lyrical.win64", root.GetProperty("name").GetString());
                Assert.Contains("Lyrical Win64", root.GetProperty("displayName").GetString() ?? string.Empty, StringComparison.Ordinal);
                Assert.Equal("r2fu-lyrical-win64", root.GetProperty("unity2foxgloveRuntimeId").GetString());
                Assert.Empty(root.GetProperty("dependencies").EnumerateObject());
            }

            using (var lyricalAsmdef = StructuredConfigContract.LoadJsonDocument(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.LyricalWin64.asmdef"))
            {
                var raw = lyricalAsmdef.RootElement.GetRawText();
                Assert.DoesNotContain("UNITY2FOXGLOVE_ROS2_FOR_UNITY", raw, StringComparison.Ordinal);
                var constraints = lyricalAsmdef.RootElement.GetProperty("defineConstraints")
                    .EnumerateArray()
                    .Select(e => e.GetString())
                    .ToArray();
                Assert.Equal(new[] { "UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN" }, constraints);
            }

            var r2fuReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/README.md");
            var r2fuLines = B4B2AllDocLines(r2fuReadme);
            B4B2AssertContainsLine(r2fuLines, "dev.unity2foxglove.ros2forunity.runtime.lyrical.win64", StringComparison.Ordinal);
            B4B2AssertContainsLine(r2fuLines, "active runtime dropdown", StringComparison.Ordinal);
            B4B2AssertContainsLine(r2fuLines, "After an Editor session has loaded one ROS2 runtime", StringComparison.Ordinal);

            var adapterSampleReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 For Unity External Adapter/README.md");
            var adapterSampleLines = B4B2AllDocLines(adapterSampleReadme);
            B4B2AssertContainsLine(adapterSampleLines, "dev.unity2foxglove.ros2forunity.runtime.lyrical.win64", StringComparison.Ordinal);
            B4B2AssertContainsLine(adapterSampleLines, "active runtime dropdown", StringComparison.Ordinal);
            B4B2AssertContainsLine(adapterSampleLines, "If this Editor session already entered Play Mode", StringComparison.Ordinal);

            var selectorRoots = B4B2ParseWithPartials(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");
            B4B2AssertNoExactStringLiteral(selectorRoots, "Lyrical Win64");
            B4B2AssertNoEditorApplicationOpenProject(selectorRoots);

            using (var nativeAsmdef = StructuredConfigContract.LoadJsonDocument(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef"))
            {
                var raw = nativeAsmdef.RootElement.GetRawText();
                Assert.DoesNotContain("UNITY2FOXGLOVE_ROS2_FOR_UNITY_JAZZY_WIN64_PACKAGE", raw, StringComparison.Ordinal);
                Assert.DoesNotContain("UNITY2FOXGLOVE_ROS2_FOR_UNITY_LYRICAL_WIN64_PACKAGE", raw, StringComparison.Ordinal);
            }

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var p146b = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase146b");
            Assert.Equal("Ci", p146b.Kind);
            Assert.Equal("Phase 146B: validation for the R2FU Lyrical Win64 runtime package", p146b.Description);
            Assert.Equal("R2fuLyricalRuntimePackageValidation.Validate", p146b.TargetMethodExpression);
        }

        /// <summary>
        /// Verifies Phase171 Remote Access Gateway package metadata, docs/notices, core dependency isolation,
        /// mirror/controller/capability/callback AST boundaries, and registry wiring.
        /// </summary>
        [Fact]
        public void Phase171RemoteGatewayPackageBoundaryAndSecurityContractsHold()
        {
            using (var gwPkg = StructuredConfigContract.LoadJsonDocument(
                "Packages/dev.unity2foxglove.remotegateway.win64/package.json"))
            {
                var root = gwPkg.RootElement;
                Assert.Equal("dev.unity2foxglove.remotegateway.win64", root.GetProperty("name").GetString());
                Assert.True(root.GetProperty("dependencies").TryGetProperty("dev.unity2foxglove.sdk", out _));
                Assert.Contains("Windows x64", root.GetProperty("description").GetString() ?? string.Empty, StringComparison.Ordinal);
            }

            var gwReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.remotegateway.win64/README.md");
            var gwReadmeLines = B4B2AllDocLines(gwReadme);
            B4B2AssertContainsLine(gwReadmeLines, "disabled by default", StringComparison.OrdinalIgnoreCase);
            B4B2AssertContainsLine(gwReadmeLines, "Foxglove Cloud", StringComparison.Ordinal);
            B4B2AssertContainsLine(gwReadmeLines, "Windows x64", StringComparison.Ordinal);

            var gwNotices = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.remotegateway.win64/THIRD_PARTY_NOTICES.md");
            var gwNoticeLines = B4B2AllDocLines(gwNotices);
            B4B2AssertContainsLine(gwNoticeLines, "foxglove-sdk", StringComparison.OrdinalIgnoreCase);
            B4B2AssertContainsLine(gwNoticeLines, "LiveKit", StringComparison.OrdinalIgnoreCase);

            using (var coreAsmdef = StructuredConfigContract.LoadJsonDocument(
                "Packages/dev.unity2foxglove.sdk/Runtime/Unity.FoxgloveSDK.asmdef"))
            {
                Assert.DoesNotContain("RemoteGateway", coreAsmdef.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            foreach (var corePath in new[]
            {
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.cs",
            })
            {
                var coreRoots = B4B2ParseWithPartials(corePath);
                B4B2AssertNoSymbolOrLiteralContaining(coreRoots, "RemoteGateway", StringComparison.Ordinal);
            }

            var mirrorRoots = B4B2ParseWithPartials(
                "Packages/dev.unity2foxglove.remotegateway.win64/Runtime/RemoteGatewayMirrorSink.cs");
            B4B2AssertNoSymbolOrLiteralContaining(mirrorRoots, "IFoxgloveTransport", StringComparison.Ordinal);

            var handleRoots = B4B2ParseWithPartials(
                "Packages/dev.unity2foxglove.remotegateway.win64/Runtime/Native/RemoteGatewayHandle.cs");
            foreach (var root in handleRoots)
            {
                var legacyUnqualifiedProp = root.DescendantNodes()
                    .OfType<PropertyDeclarationSyntax>()
                    .Where(p => string.Equals(p.Identifier.ValueText, "ConnectionStatus", StringComparison.Ordinal)
                                && string.Equals(p.Type.ToString(), "FoxgloveConnectionStatus", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(legacyUnqualifiedProp);
            }

            var eventQueueRoots = B4B2ParseWithPartials(
                "Packages/dev.unity2foxglove.remotegateway.win64/Runtime/RemoteGatewayEventQueue.cs");
            foreach (var root in eventQueueRoots)
            {
                var legacyFactory = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "ConnectionStatus", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(legacyFactory);
            }

            var controllerRoots = B4B2ParseWithPartials(
                "Packages/dev.unity2foxglove.remotegateway.win64/Runtime/FoxgloveRemoteGatewayController.cs");
            B4B2AssertNoSymbolOrLiteralContaining(controllerRoots, "_deviceToken", StringComparison.Ordinal);
            B4B2AssertNoThreadPoolQueueUserWorkItem(controllerRoots);

            var policyRoots = B4B2ParseWithPartials(
                "Packages/dev.unity2foxglove.remotegateway.win64/Runtime/RemoteGatewayCapabilityPolicy.cs");
            B4B2AssertNoSymbolOrLiteralContaining(policyRoots, "FOXGLOVE_GATEWAY_CAPABILITY_CLIENT_PUBLISH", StringComparison.Ordinal);

            var callbackRoots = B4B2ParseWithPartials(
                "Packages/dev.unity2foxglove.remotegateway.win64/Runtime/Native/RemoteGatewayCallbacks.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(callbackRoots, "UnityEngine");
            B4B2AssertNoSymbolOrLiteralContaining(callbackRoots, "UnityEngine", StringComparison.Ordinal);

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var p171 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase171");
            Assert.Equal("Ci", p171.Kind);
            Assert.Equal("Phase 171: optional Remote Access Gateway package boundary", p171.Description);
            Assert.Equal("RemoteGatewayBoundaryValidation.Validate", p171.TargetMethodExpression);
            Assert.False(p171.IncludeInDefault);
        }

        /// <summary>
        /// Verifies that EditorApplication.OpenProject and ThreadPool.QueueUserWorkItem guards catch
        /// simple, namespace-qualified, global::-qualified, and using-static forms.
        /// </summary>
        [Fact]
        public void Phase146BAnd171QualifiedTypeReceiverContractsCatchMutations()
        {
            var clean = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class C { void Run() { var ok = 1; } }",
                "SyntheticCleanB4B2.cs");
            B4B2AssertNoEditorApplicationOpenProject(clean);
            B4B2AssertNoThreadPoolQueueUserWorkItem(clean);

            foreach (var badOpen in new[]
            {
                "class C { void Run() { EditorApplication.OpenProject(\"p\"); } }",
                "class C { void Run() { UnityEditor.EditorApplication.OpenProject(\"p\"); } }",
                "class C { void Run() { global::UnityEditor.EditorApplication.OpenProject(\"p\"); } }",
                "using static UnityEditor.EditorApplication; class C { void Run() { OpenProject(\"p\"); } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badOpen, "SyntheticBadOpenProject.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B4B2AssertNoEditorApplicationOpenProject(roots));
            }

            foreach (var badQueue in new[]
            {
                "class C { void Run() { ThreadPool.QueueUserWorkItem(_ => {}); } }",
                "class C { void Run() { System.Threading.ThreadPool.QueueUserWorkItem(_ => {}); } }",
                "class C { void Run() { global::System.Threading.ThreadPool.QueueUserWorkItem(_ => {}); } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badQueue, "SyntheticBadQueue.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B4B2AssertNoThreadPoolQueueUserWorkItem(roots));
            }
        }

        private static void B4B2AssertNoEditorApplicationOpenProject(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            foreach (var root in roots)
            {
                var staticUsing = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .FirstOrDefault(u => u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)
                                         && B4B2IsTypeReceiver(u.Name, "EditorApplication"));
                Assert.Null(staticUsing);
            }

            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, "OpenProject",
                node => node is MemberAccessExpressionSyntax ma
                        && B4B2IsTypeReceiver(ma.Expression, "EditorApplication"));
        }

        private static void B4B2AssertNoThreadPoolQueueUserWorkItem(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, "QueueUserWorkItem",
                node => node is MemberAccessExpressionSyntax ma
                        && B4B2IsTypeReceiver(ma.Expression, "ThreadPool"));
        }

        private static bool B4B2IsTypeReceiver(ExpressionSyntax expr, string simpleTypeName)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            string terminal = null;
            if (expr is IdentifierNameSyntax id)
                terminal = id.Identifier.ValueText;
            else if (expr is GenericNameSyntax gen)
                terminal = gen.Identifier.ValueText;
            else if (expr is MemberAccessExpressionSyntax ma)
                terminal = ma.Name.Identifier.ValueText;
            else if (expr is AliasQualifiedNameSyntax aq)
                terminal = aq.Name.Identifier.ValueText;
            else if (expr is QualifiedNameSyntax qn)
                terminal = qn.Right.Identifier.ValueText;

            return string.Equals(terminal, simpleTypeName, StringComparison.Ordinal);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B4B2ParseSingleAcrossProfiles(string relativePath)
        {
            return RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(relativePath);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B4B2ParseWithPartials(string primaryRelativePath)
        {
            var rootDir = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                    .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(rootDir, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                        .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(rootDir, part).Replace('\\', '/');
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

        private static void B4B2AssertNoExactStringLiteral(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string exactValue)
        {
            foreach (var root in roots)
            {
                var hit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && string.Equals(l.Token.ValueText, exactValue, StringComparison.Ordinal));
                Assert.Null(hit);
            }
        }

        private static void B4B2AssertNoSymbolOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var identHit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(identHit == default,
                    "Forbidden identifier containing '" + fragment + "' found: " + identHit.ValueText);

                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(literalHit);

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(interpHit);
            }
        }

        private static IReadOnlyList<string> B4B2AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void B4B2AssertContainsLine(
            IReadOnlyList<string> lines,
            string expectedFragment,
            StringComparison comparison)
        {
            Assert.Contains(lines, l => l.IndexOf(expectedFragment, comparison) >= 0);
        }
    }
}
