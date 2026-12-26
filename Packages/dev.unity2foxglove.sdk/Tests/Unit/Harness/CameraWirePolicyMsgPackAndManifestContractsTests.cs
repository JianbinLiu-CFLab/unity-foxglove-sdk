// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R3 (Camera health, FoxRun wire policy/MessagePack/Subscribe panel, schema sidecar, replay adapter, lowering, and MCAP decode boundaries).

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
    /// Enforces multi-profile Roslyn AST, JSON, and TypeScript lexer contracts replacing
    /// source-text assertions in CameraHealthCaptureAdmissionValidation,
    /// FoxRunManagerWirePolicyValidation, FoxRunMessagePack*Validation,
    /// FoxRunSubscribeDataValidation, MessagePackRawChannelEncodingValidation,
    /// Phase115C/D/FValidation, Phase122Validation, and Phase125Validation (Wave 233-R3).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class CameraWirePolicyMsgPackAndManifestContractsTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";
        private const string R2fuRoot = "Packages/dev.unity2foxglove.ros2forunity";
        private const string BridgeRoot = "Packages/dev.unity2foxglove.ros2bridge";

        /// <summary>
        /// Verifies Camera health policy decoupling, FoxRun Manager wire policy/migration boundaries,
        /// MessagePack raw/bounded contracts, and Subscribe Data / Publish panel guards.
        /// </summary>
        [Fact]
        public void CameraHealthFoxRunWirePolicyAndSubscribePanelContractsHold()
        {
            var healthRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Utilities/CameraPipelineHealthPolicy.cs");
            foreach (var forbidden in new[]
            {
                "CadenceAllowed", "CadenceBudget", "TotalDroppedDataFrames", "CameraBackpressurePolicy",
            })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(healthRoots, forbidden);
                R3CwmAssertNoTokenOrLiteral(healthRoots, forbidden, StringComparison.Ordinal);
            }

            var camVideoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                camVideoRoots,
                "Log",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "Debug", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "message", StringComparison.Ordinal));

            var subPolicyRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/FoxRun/FoxRunSubscriptionSessionPolicy.cs");
            foreach (var root in subPolicyRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                    c => c.Condition.ToString().IndexOf("ulong.MaxValue", StringComparison.Ordinal) >= 0
                         && string.Equals(c.WhenTrue.ToString(), "1UL", StringComparison.Ordinal));
            }

            var subSessionRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.FoxRunSubscriptionSession.cs");
            foreach (var root in subSessionRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                    ca => string.Equals(ca.Expression.ToString(), "FoxRunSubscriptionSessionChanged", StringComparison.Ordinal)
                          && ca.WhenNotNull is InvocationExpressionSyntax inv
                          && inv.Expression is MemberBindingExpressionSyntax mb
                          && string.Equals(mb.Name.Identifier.ValueText, "Invoke", StringComparison.Ordinal));
            }
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(subSessionRoots, "SerializeField");
            R3CwmAssertNoTokenOrLiteral(subSessionRoots, "SerializeField", StringComparison.Ordinal);

            var serverRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var stopServerMethods = serverRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "StopServer"))
                .ToArray();
            Assert.NotEmpty(stopServerMethods);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(stopServerMethods, "EndFoxRunPublishSession");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(stopServerMethods, "EndFoxRunSubscriptionSession");

            var inboundRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            foreach (var root in inboundRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                    p => string.Equals(p.Identifier.ValueText, "DefaultFoxRunEncoding", StringComparison.Ordinal)
                         || string.Equals(p.Identifier.ValueText, "ActiveFoxRunDefaultWireEncoding", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => string.Equals(m.Identifier.ValueText, "ResolveFoxRunEncoding", StringComparison.Ordinal)
                         && m.ParameterList.Parameters.Count == 1);
                R3CwmAssertNoHeaderAttribute(root, "FoxRun Subscription Control");
            }
            R3CwmAssertNoTokenOrLiteral(inboundRoots, "Ros2", StringComparison.Ordinal);

            var providersRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            R3CwmAssertNoTokenOrLiteral(providersRoots, "Ros2", StringComparison.Ordinal);

            var managerMainRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.cs");
            var onValidateMethods = managerMainRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "OnValidate"))
                .ToArray();
            Assert.NotEmpty(onValidateMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                onValidateMethods,
                "Migrate",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "FoxRunEncodingPolicyMigration", StringComparison.Ordinal));

            var migrationRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.FoxRunPolicyMigration.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(migrationRoots, "BeginFoxRunSubscriptionSession");

            var editorMainRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.cs");
            foreach (var retiredSection in new[] { "Publish Data", "Subscribe Data", "FoxRun" })
            {
                RoslynNegativeContractAssert.AssertNoInvocation(
                    editorMainRoots,
                    "DrawSection",
                    inv => inv.ArgumentList.Arguments.Count > 0
                           && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                           && lit.IsKind(SyntaxKind.StringLiteralExpression)
                           && string.Equals(lit.Token.ValueText, retiredSection, StringComparison.Ordinal));
            }

            var foxRunLabelsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Shared/FoxRunEncodingEditorLabels.cs");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                foxRunLabelsRoots,
                "enumValueIndex",
                node => node is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "property", StringComparison.Ordinal));
            R3CwmAssertNoTokenOrLiteral(foxRunLabelsRoots, "ROS2", StringComparison.Ordinal);

            var ros2InputRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Editor/Native/FoxRun/Ros2InputDispatchEmitter.cs");
            R3CwmAssertNoTokenOrLiteral(ros2InputRoots, "msgpack", StringComparison.OrdinalIgnoreCase);

            var ros2PublishRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Editor/Native/FoxRun/Ros2CustomPublishEmitter.cs");
            R3CwmAssertNoTokenOrLiteral(ros2PublishRoots, "msgpack", StringComparison.OrdinalIgnoreCase);

            using (var sdkPkg = StructuredConfigContract.LoadJsonDocument(CoreRoot + "/package.json"))
                R3CwmAssertJsonTreeContainsNoFragment(sdkPkg.RootElement, "MessagePack-CSharp", StringComparison.OrdinalIgnoreCase);

            using (var panelPkg = StructuredConfigContract.LoadJsonDocument(
                       "Tools/foxglove-extensions/foxrun-publish-panel/package.json"))
            {
                foreach (var forbidden in new[] { "@msgpack", "msgpackr", "notepack" })
                    R3CwmAssertJsonTreeContainsNoFragment(panelPkg.RootElement, forbidden, StringComparison.OrdinalIgnoreCase);
            }

            var subCatalogRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.FoxRunSubscriptionCatalog.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(subCatalogRoots, "_sharedToken");
            R3CwmAssertNoTokenOrLiteral(subCatalogRoots, "_sharedToken", StringComparison.Ordinal);

            var servicesEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.FoxServices.cs");
            R3CwmAssertNoTokenOrLiteral(servicesEditorRoots, "Publish And Subscribe Topics", StringComparison.Ordinal);

            R3CwmAssertPublishPanelTypeScriptContracts(
                "Tools/foxglove-extensions/foxrun-publish-panel/src/index.ts");

            var publishingRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            var publishMsgPackMethods = publishingRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "PublishMsgPackCore"))
                .ToArray();
            Assert.NotEmpty(publishMsgPackMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(publishMsgPackMethods, "GetOrRegisterSchemaChannel");

            var pubLabelsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Shared/PublisherEncodingEditorLabels.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(pubLabelsRoots, "Ros2BridgeOutputOverride");
            R3CwmAssertNoTokenOrLiteral(pubLabelsRoots, "Ros2BridgeOutputOverride", StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies Phase115C/D/F schema sidecar, canonical float formatting, debug overlay,
        /// replay object adapter, single-lowering/emitter, Phase122 writer conformance runner,
        /// and Phase125 MCAP decode registry / CDR reader contracts.
        /// </summary>
        [Fact]
        public void SchemaSidecarReplayAdapterLoweringAndMcapDecodeContractsHold()
        {
            var setupRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            foreach (var root in setupRoots)
            {
                var publishPending = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .FirstOrDefault(m => string.Equals(m.Identifier.ValueText, "PublishPendingRecordingSidecar", StringComparison.Ordinal));
                Assert.NotNull(publishPending);
                var earlierNodes = root.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(inv => inv.Span.End <= publishPending.SpanStart)
                    .ToArray();
                Assert.DoesNotContain(
                    earlierNodes,
                    inv => inv.Expression is MemberAccessExpressionSyntax ma
                           && string.Equals(ma.Expression.ToString(), "SchemaEvidenceSidecarWriter", StringComparison.Ordinal)
                           && string.Equals(ma.Name.Identifier.ValueText, "PublishStagedSidecar", StringComparison.Ordinal));
            }

            foreach (var writerPath in new[]
            {
                CoreRoot + "/Editor/Shared/FoxRunManifest/FoxRunManifestJsonWriter.cs",
                CoreRoot + "/Editor/FoxRun/FoxRunSchemaInfoWriter.cs",
                CoreRoot + "/Editor/Shared/FoxgloveSourceEmitter/TypeExprEmitter.cs",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(writerPath);
                RoslynNegativeContractAssert.AssertNoInvocation(
                    roots,
                    "ToString",
                    inv => inv.ArgumentList.Arguments.Count > 0
                           && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                           && lit.IsKind(SyntaxKind.StringLiteralExpression)
                           && string.Equals(lit.Token.ValueText, "R", StringComparison.Ordinal));
            }

            var overlayRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/FoxRun/FoxgloveDebugOverlay.cs");
            foreach (var forbidden in new[] { "FoxRunManifest", "Mcap", "ROS2" })
                R3CwmAssertNoTokenOrLiteral(overlayRoots, forbidden, StringComparison.Ordinal);
            R3CwmAssertNoTokenOrLiteral(overlayRoots, "protobuf", StringComparison.OrdinalIgnoreCase);

            var manifestBuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestBuilder.cs");
            R3CwmAssertNoTokenOrLiteral(manifestBuilderRoots, "Ros2", StringComparison.Ordinal);
            R3CwmAssertNoTokenOrLiteral(manifestBuilderRoots, "cdr", StringComparison.OrdinalIgnoreCase);

            var manifestModelRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestModel.cs");
            R3CwmAssertNoTokenOrLiteral(manifestModelRoots, "Ros2", StringComparison.Ordinal);

            var managerEditorRoots = R3CwmParseWithPartials(CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.cs");
            foreach (var retiredField in new[]
            {
                "_dataTransportNativeRuntimeExpanded",
                "_dataTransportRos2BridgeExpanded",
                "_publishDataExpanded",
                "_subscribeDataExpanded",
            })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(managerEditorRoots, retiredField);
            }

            var managerAllRoots = R3CwmParseWithPartials(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.cs");
            foreach (var root in managerAllRoots)
                R3CwmAssertNoHeaderAttribute(root, "Schema Evidence");

            var adapterRoots = R3CwmParseWithPartials(
                CoreRoot + "/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            foreach (var retired in new[] { "ReplayHasTopic", "ReplayPoseOwnershipPolicy", "ShouldApplyScenePose" })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(adapterRoots, retired);
                R3CwmAssertNoTokenOrLiteral(adapterRoots, retired, StringComparison.Ordinal);
            }
            foreach (var root in adapterRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => string.Equals(a.Left.ToString(), "ReplayPoseTraceEnabled", StringComparison.Ordinal)
                         && a.Right is LiteralExpressionSyntax lit
                         && lit.IsKind(SyntaxKind.TrueLiteralExpression));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, "ReplayPoseTraceEnabled", StringComparison.Ordinal)
                         && v.Initializer?.Value is LiteralExpressionSyntax lit
                         && lit.IsKind(SyntaxKind.TrueLiteralExpression));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                    p => string.Equals(p.Identifier.ValueText, "ReplayPoseTraceEnabled", StringComparison.Ordinal)
                         && p.Initializer?.Value is LiteralExpressionSyntax lit
                         && lit.IsKind(SyntaxKind.TrueLiteralExpression));
            }

            var genModelRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Shared/FoxRunDescriptor/FoxRunGenerationModel.cs");
            foreach (var root in genModelRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ArgumentListSyntax>(),
                    al =>
                    {
                        for (var i = 0; i + 1 < al.Arguments.Count; i++)
                        {
                            if (string.Equals(al.Arguments[i].Expression.ToString(), "RawTypeName", StringComparison.Ordinal)
                                && string.Equals(al.Arguments[i + 1].Expression.ToString(), "Topic", StringComparison.Ordinal))
                            {
                                return true;
                            }
                        }
                        return false;
                    });
            }

            var emitterRoots = R3CwmParseWithPartials(
                CoreRoot + "/Editor/Shared/FoxgloveSourceEmitter/FoxgloveSourceEmitter.cs");
            foreach (var root in emitterRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                         && string.Equals(m.Identifier.ValueText, "EmitClass", StringComparison.Ordinal)
                         && m.ParameterList.Parameters.Count == 3
                         && string.Equals(m.ParameterList.Parameters[2].Type?.ToString(), "IReadOnlyList<TopicMember>", StringComparison.Ordinal));
            }
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(emitterRoots, "RawObservedTypeName");
            R3CwmAssertNoTokenOrLiteral(emitterRoots, "RawObservedTypeName", StringComparison.Ordinal);

            R3CwmAssertCsharpWriterRunnerSupportsChunks(
                "Scripts/mcap/conformance/csharp-runners/CsharpWriterTestRunner.ts");

            var decodeRegistryRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs");
            R3CwmAssertNoTokenOrLiteral(decodeRegistryRoots, "Ros2", StringComparison.Ordinal);

            var cdrReaderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                BridgeRoot + "/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrReader.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(cdrReaderRoots, "CopyEndianBytes");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(cdrReaderRoots, "CopyReversedBytes");
        }

        private static IReadOnlyList<CompilationUnitSyntax> R3CwmParseWithPartials(string primaryRelativePath)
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

        private static void R3CwmAssertNoHeaderAttribute(CompilationUnitSyntax root, string headerText)
        {
            Assert.DoesNotContain(
                root.DescendantNodes().OfType<AttributeSyntax>(),
                attr =>
                {
                    var name = attr.Name.ToString();
                    return (string.Equals(name, "Header", StringComparison.Ordinal)
                            || name.EndsWith(".Header", StringComparison.Ordinal)
                            || string.Equals(name, "HeaderAttribute", StringComparison.Ordinal))
                           && attr.ArgumentList != null
                           && attr.ArgumentList.Arguments.Any(a =>
                               a.Expression is LiteralExpressionSyntax lit
                               && lit.IsKind(SyntaxKind.StringLiteralExpression)
                               && string.Equals(lit.Token.ValueText, headerText, StringComparison.Ordinal));
                });
        }

        private static void R3CwmAssertNoTokenOrLiteral(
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

        private static void R3CwmAssertJsonTreeContainsNoFragment(
            JsonElement element,
            string fragment,
            StringComparison comparison)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.False(
                            prop.Name.IndexOf(fragment, comparison) >= 0,
                            "Forbidden JSON key fragment '" + fragment + "': " + prop.Name);
                        R3CwmAssertJsonTreeContainsNoFragment(prop.Value, fragment, comparison);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        R3CwmAssertJsonTreeContainsNoFragment(item, fragment, comparison);
                    break;
                case JsonValueKind.String:
                    var val = element.GetString() ?? string.Empty;
                    Assert.False(
                        val.IndexOf(fragment, comparison) >= 0,
                        "Forbidden JSON string fragment '" + fragment + "': " + val);
                    break;
            }
        }

        private static void R3CwmAssertPublishPanelTypeScriptContracts(string relativeTsPath)
        {
            const string script =
                "import pathlib, sys\n"
                + "src = pathlib.Path(sys.argv[1]).read_text(encoding='utf-8').replace('\\r\\n', '\\n')\n"
                + "i, n = 0, len(src)\n"
                + "lits = []\n"
                + "def lex_range(s):\n"
                + "    out, k, m = [], 0, len(s)\n"
                + "    while k < m:\n"
                + "        c = s[k]\n"
                + "        if c == '/' and k + 1 < m and s[k + 1] == '/':\n"
                + "            j = s.find('\\n', k + 2); k = m if j < 0 else j + 1\n"
                + "        elif c == '/' and k + 1 < m and s[k + 1] == '*':\n"
                + "            j = s.find('*/', k + 2); k = m if j < 0 else j + 2\n"
                + "        elif c in ('\"', \"'\", '`'):\n"
                + "            q = c; k += 1; buf = []\n"
                + "            while k < m:\n"
                + "                ch = s[k]\n"
                + "                if ch == '\\\\' and k + 1 < m: buf.append(s[k + 1]); k += 2\n"
                + "                elif ch == q: k += 1; break\n"
                + "                else: buf.append(ch); k += 1\n"
                + "            out.append(('STR', ''.join(buf)))\n"
                + "        elif c.isalpha() or c in ('_', '$'):\n"
                + "            j = k + 1\n"
                + "            while j < m and (s[j].isalnum() or s[j] in ('_', '$')): j += 1\n"
                + "            out.append(('ID', s[k:j])); k = j\n"
                + "        else:\n"
                + "            if not c.isspace(): out.append(('SYM', c))\n"
                + "            k += 1\n"
                + "    return out\n"
                + "toks = lex_range(src)\n"
                + "for kind, val in toks:\n"
                + "    if kind == 'STR' and '<textarea id=\"payload\"' in val:\n"
                + "        sys.exit('FORBIDDEN_TEXTAREA_PAYLOAD')\n"
                + "fn_idx = None\n"
                + "for idx in range(len(toks) - 1):\n"
                + "    if toks[idx] == ('ID', 'function') and toks[idx + 1] == ('ID', 'saveState'):\n"
                + "        fn_idx = idx; break\n"
                + "if fn_idx is None: sys.exit('MISSING_SAVE_STATE')\n"
                + "brace = next((j for j in range(fn_idx, len(toks)) if toks[j] == ('SYM', '{')), None)\n"
                + "if brace is None: sys.exit('MISSING_SAVE_STATE_BODY')\n"
                + "depth, end = 0, brace\n"
                + "for j in range(brace, len(toks)):\n"
                + "    if toks[j] == ('SYM', '{'): depth += 1\n"
                + "    elif toks[j] == ('SYM', '}'):\n"
                + "        depth -= 1\n"
                + "        if depth == 0: end = j; break\n"
                + "body = toks[brace:end + 1]\n"
                + "for j in range(len(body) - 1):\n"
                + "    if body[j] == ('ID', 'token') and body[j + 1] == ('SYM', ':'):\n"
                + "        sys.exit('FORBIDDEN_TOKEN_IN_SAVE_STATE')\n";

            R3CwmRunPythonProbe(script, RoslynNegativeContractAssert.ResolveRepositoryFile(relativeTsPath));
        }

        private static void R3CwmAssertCsharpWriterRunnerSupportsChunks(string relativeTsPath)
        {
            const string script =
                "import pathlib, sys\n"
                + "src = pathlib.Path(sys.argv[1]).read_text(encoding='utf-8').replace('\\r\\n', '\\n')\n"
                + "def lex(s):\n"
                + "    out, k, m = [], 0, len(s)\n"
                + "    while k < m:\n"
                + "        c = s[k]\n"
                + "        if c == '/' and k + 1 < m and s[k + 1] == '/':\n"
                + "            j = s.find('\\n', k + 2); k = m if j < 0 else j + 1\n"
                + "        elif c == '/' and k + 1 < m and s[k + 1] == '*':\n"
                + "            j = s.find('*/', k + 2); k = m if j < 0 else j + 2\n"
                + "        elif c in ('\"', \"'\", '`'):\n"
                + "            q = c; k += 1; buf = []\n"
                + "            while k < m:\n"
                + "                ch = s[k]\n"
                + "                if ch == '\\\\' and k + 1 < m: buf.append(s[k + 1]); k += 2\n"
                + "                elif ch == q: k += 1; break\n"
                + "                else: buf.append(ch); k += 1\n"
                + "            out.append(('STR', ''.join(buf)))\n"
                + "        elif c.isalpha() or c in ('_', '$'):\n"
                + "            j = k + 1\n"
                + "            while j < m and (s[j].isalnum() or s[j] in ('_', '$')): j += 1\n"
                + "            out.append(('ID', s[k:j])); k = j\n"
                + "        else:\n"
                + "            if not c.isspace(): out.append(('SYM', c))\n"
                + "            k += 1\n"
                + "    return out\n"
                + "toks = lex(src)\n"
                + "idx = next((j for j in range(len(toks)) if toks[j] == ('ID', 'supportsVariant')), None)\n"
                + "if idx is None: sys.exit('MISSING_SUPPORTS_VARIANT')\n"
                + "brace = next((j for j in range(idx, len(toks)) if toks[j] == ('SYM', '{')), None)\n"
                + "if brace is None: sys.exit('MISSING_SUPPORTS_VARIANT_BODY')\n"
                + "depth, end = 0, brace\n"
                + "for j in range(brace, len(toks)):\n"
                + "    if toks[j] == ('SYM', '{'): depth += 1\n"
                + "    elif toks[j] == ('SYM', '}'):\n"
                + "        depth -= 1\n"
                + "        if depth == 0: end = j; break\n"
                + "body = toks[brace:end + 1]\n"
                + "for j in range(len(body) - 2):\n"
                + "    if body[j] == ('ID', 'TestFeatures') and body[j + 1] == ('SYM', '.') and body[j + 2] == ('ID', 'UseChunks'):\n"
                + "        sys.exit('FORBIDDEN_USE_CHUNKS_IN_SUPPORTS_VARIANT')\n";

            R3CwmRunPythonProbe(script, RoslynNegativeContractAssert.ResolveRepositoryFile(relativeTsPath));
        }

        private static void R3CwmRunPythonProbe(string script, params string[] args)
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
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for TS lexer probe.");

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
                Assert.True(proc.WaitForExit(30000), "TS lexer probe timed out.");
                Assert.True(proc.ExitCode == 0, "TS lexer probe failed: " + stderr + stdout);
            }
        }
    }
}
