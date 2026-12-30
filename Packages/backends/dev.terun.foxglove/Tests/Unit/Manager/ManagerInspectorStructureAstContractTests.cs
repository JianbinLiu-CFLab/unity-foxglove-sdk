// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Architecture
// Purpose: Roslyn syntax-tree call-order and control-flow contract tests for FoxgloveManagerEditor IMGUI layout and publisher demand-guard ordering.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    public sealed class ManagerInspectorStructureAstContractTests
    {
        [Fact]
        public void ManagerInspectorOnInspectorGuiOrdersDataTransportMcapTerunServicesAndDiagnostics()
        {
            var repoRoot = LocateInspectorAstRepoRoot();
            var editorMain = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            var onInspectorGui = FindSingleMethod(editorMain, "OnInspectorGUI");

            var drawSectionTitles = onInspectorGui.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Where(inv => InvocationTerminalName(inv) == "DrawSection")
                .OrderBy(inv => inv.SpanStart)
                .Select(inv => FirstStringLiteralArgument(inv))
                .ToList();

            Assert.DoesNotContain("Publish Data", drawSectionTitles);
            Assert.DoesNotContain("Subscribe Data", drawSectionTitles);

            var dataTransportIdx = drawSectionTitles.IndexOf("Data Transport");
            var mcapIdx = drawSectionTitles.IndexOf("MCAP Record & Replay");
            var terunServicesIdx = drawSectionTitles.IndexOf("TerunServices");
            var diagnosticsIdx = drawSectionTitles.IndexOf("Diagnostics");

            Assert.True(dataTransportIdx >= 0, "OnInspectorGUI must draw 'Data Transport'.");
            Assert.True(mcapIdx > dataTransportIdx, "'MCAP Record & Replay' must follow 'Data Transport'.");
            Assert.True(terunServicesIdx > mcapIdx, "'TerunServices' must follow 'MCAP Record & Replay'.");
            Assert.True(diagnosticsIdx > terunServicesIdx, "'Diagnostics' must follow 'TerunServices'.");

            // 115C-F1 + 175C-7: Data Transport contains Publish Data & Subscribe Data subsections and Provider extensions.
            var dataTransport = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.DataTransport.cs");
            var drawDataTransport = FindSingleMethod(dataTransport, "DrawDataTransportSection");
            var subsectionTitles = drawDataTransport.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Where(inv => InvocationTerminalName(inv) == "DrawDataTransportSubsection")
                .OrderBy(inv => inv.SpanStart)
                .Select(inv => FirstStringLiteralArgument(inv))
                .ToList();
            Assert.Equal(new[] { "Publish Data", "Subscribe Data" }, subsectionTitles);

            Assert.Contains(
                drawDataTransport.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => InvocationTerminalName(inv) == "DrawTerunTransportProviderExtensions");
        }

        [Fact]
        public void ManagerInspectorSecurityAndWssControlsKeepCertGeneratorUngatedAndExposeRedactedActions()
        {
            var repoRoot = LocateInspectorAstRepoRoot();
            var editorMain = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            var editorSecurity = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Security.cs");

            // 52C-1e + 52C-1i1: DrawConnectionSecuritySection renders "Security / WSS", DrawSecureWebSocketFields, then DrawSecureWebSocketSection.
            var drawConnSecurity = FindSingleMethod(editorMain, "DrawConnectionSecuritySection");
            var connInvocations = drawConnSecurity.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .OrderBy(inv => inv.SpanStart)
                .ToList();

            var securitySubheaderIdx = connInvocations.FindIndex(
                inv => InvocationTerminalName(inv) == "Subheader" && FirstStringLiteralArgument(inv) == "Security / WSS");
            var drawFieldsIdx = connInvocations.FindIndex(
                inv => InvocationTerminalName(inv) == "DrawSecureWebSocketFields");
            var drawSectionIdx = connInvocations.FindIndex(
                inv => InvocationTerminalName(inv) == "DrawSecureWebSocketSection");

            Assert.True(securitySubheaderIdx >= 0, "DrawConnectionSecuritySection must render 'Security / WSS' subheader.");
            Assert.True(drawFieldsIdx > securitySubheaderIdx, "DrawSecureWebSocketFields must follow 'Security / WSS'.");
            Assert.True(drawSectionIdx > drawFieldsIdx, "DrawSecureWebSocketSection must follow DrawSecureWebSocketFields.");

            // 52C-1i3: _allowHostedFoxgloveWeb toggle drawn in Connection & Security section.
            Assert.Contains(
                connInvocations,
                inv => InvocationTerminalName(inv) == "DrawProperty"
                       && FirstStringLiteralArgument(inv) == "_allowHostedFoxgloveWeb");

            // 52C-1i + 52C-1i1: "Generate Local Dev Certificate" button invokes GenerateLocalDevCertificate() and is NOT inside if (isSecure) or DisabledScope(!isSecure).
            var drawSecureSection = FindSingleMethod(editorSecurity, "DrawSecureWebSocketSection");
            var genCertButton = drawSecureSection.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Single(inv => InvocationTerminalName(inv) == "Button"
                               && FirstStringLiteralArgument(inv) == "Generate Local Dev Certificate");

            var enclosingIf = Assert.IsType<IfStatementSyntax>(genCertButton.Parent);
            Assert.Contains(
                enclosingIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => InvocationTerminalName(inv) == "GenerateLocalDevCertificate");

            // Walk ancestors above the button's own if-statement: must NOT be gated by if (isSecure) or DisabledScope(!isSecure).
            var outerAncestors = enclosingIf.Ancestors().TakeWhile(node => node != drawSecureSection).ToList();
            Assert.DoesNotContain(
                outerAncestors.OfType<IfStatementSyntax>(),
                stmt => string.Equals(stmt.Condition.ToString().Trim(), "isSecure", StringComparison.Ordinal));
            Assert.DoesNotContain(
                outerAncestors.OfType<UsingStatementSyntax>(),
                stmt => stmt.Expression != null
                        && stmt.Expression.DescendantNodesAndSelf()
                            .OfType<ObjectCreationExpressionSyntax>()
                            .Any(obj => obj.Type.ToString().EndsWith("DisabledScope", StringComparison.Ordinal)));

            // 52C-1f + 52C-1i2 + 52C-1j: Redacted WSS URL, Foxglove Web URL actions, and certificate helper buttons.
            AssertRootCaDistributorEditorWiring(editorMain);
            var refreshWebUrl = FindSingleMethod(editorMain, "RefreshWebUrlCache");
            Assert.Contains(
                refreshWebUrl.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => InvocationTerminalName(inv) == "BuildHostedWebSocketUrl");
            Assert.Contains(
                refreshWebUrl.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                       && lit.Token.ValueText.IndexOf("REDACTED", StringComparison.Ordinal) >= 0);

            var compactStatus = FindSingleMethod(editorMain, "DrawCompactStatus");
            var compactStringLiterals = compactStatus.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Where(lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(lit => lit.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Copy Web URL", compactStringLiterals);
            Assert.Contains("Open Web", compactStringLiterals);

            var allEditorButtonLabels = Directory.GetFiles(
                    Path.Combine(repoRoot, "Packages", "backends", "dev.terun.foxglove", "Editor", "Manager"),
                    "FoxgloveManagerEditor*.cs",
                    SearchOption.TopDirectoryOnly)
                .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f)).GetRoot())
                .SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(inv => InvocationTerminalName(inv) == "Button")
                .Select(inv => FirstStringLiteralArgument(inv))
                .Where(label => !string.IsNullOrEmpty(label))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Reveal Certificate Folder", allEditorButtonLabels);
            Assert.Contains("Copy Root CA SHA-256", allEditorButtonLabels);
            Assert.Contains("Copy Redacted WSS URL", allEditorButtonLabels);
        }

        private static void AssertRootCaDistributorEditorWiring(SyntaxNode editorMain)
        {
            var initializer = editorMain.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .Single(ctor => ctor.Identifier.ValueText == "FoxgloveManagerEditor" && ctor.Modifiers.Any(SyntaxKind.StaticKeyword));
            foreach (var binding in new[]
                     {
                         "AssemblyReloadEvents.beforeAssemblyReload += StopEditorRootCaDistributor;",
                         "EditorApplication.quitting += StopEditorRootCaDistributor;",
                         "EditorApplication.playModeStateChanged += OnPlayModeStateChanged;"
                     })
            {
                var expected = SyntaxFactory.ParseStatement(binding);
                Assert.Contains(initializer.Body.Statements, statement => SyntaxFactory.AreEquivalent(expected, statement));
            }

            var generate = FindSingleMethod(editorMain, "GenerateLocalDevCertificate");
            var statements = generate.Body.Statements.OfType<TryStatementSyntax>().Single().Block.Statements;
            var certificate = SyntaxFactory.ParseStatement(
                "var result = FoxgloveLocalDevCertificateGenerator.Generate(host, BuildCertificateGeneratorOptions());");
            var start = SyntaxFactory.ParseStatement(
                "var pageStarted = StartEditorRootCaDistributor(result.RootCaPath, LocalRootCaDistributorHost, LocalRootCaDistributorPort, out var pageError);");
            var generated = statements.Single(statement => SyntaxFactory.AreEquivalent(certificate, statement));
            var started = statements.Single(statement => SyntaxFactory.AreEquivalent(start, statement));
            var success = statements.OfType<IfStatementSyntax>().Single(branch =>
                SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.IdentifierName("pageStarted")));
            Assert.True(generated.Span.End <= started.SpanStart && started.Span.End <= success.SpanStart);
            var openPage = SyntaxFactory.ParseStatement("Application.OpenURL(LocalRootCaPageUrl);");
            Assert.Contains(Assert.IsType<BlockSyntax>(success.Statement).Statements,
                statement => SyntaxFactory.AreEquivalent(openPage, statement));
        }

        [Fact]
        public void ManagerInspectorPublishDataAndTerunServicesSectionsPreserveSubheaderAndCopyWiringOrder()
        {
            var repoRoot = LocateInspectorAstRepoRoot();

            // 71A-4: Publish Data keeps _defaultPublishRateHz between "Publish Destinations" and "Component Publishers".
            var publishData = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var drawPublishData = FindSingleMethod(publishData, "DrawPublishDataSection");
            var pubInvocations = drawPublishData.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .OrderBy(inv => inv.SpanStart)
                .ToList();

            var destIdx = pubInvocations.FindIndex(
                inv => InvocationTerminalName(inv) == "Subheader" && FirstStringLiteralArgument(inv) == "Publish Destinations");
            var rateIdx = pubInvocations.FindIndex(
                inv => FirstStringLiteralArgument(inv) == "_defaultPublishRateHz");
            var compIdx = pubInvocations.FindIndex(
                inv => InvocationTerminalName(inv) == "Subheader" && FirstStringLiteralArgument(inv) == "Component Publishers");

            Assert.True(destIdx >= 0, "DrawPublishDataSection must render 'Publish Destinations' subheader.");
            Assert.True(rateIdx > destIdx, "_defaultPublishRateHz must appear after 'Publish Destinations'.");
            Assert.True(compIdx > rateIdx, "'Component Publishers' must appear after _defaultPublishRateHz.");

            // 141E-10a + 141E-11: TerunServices keeps Terun Runtime Topics before Generated Services, reads snapshots, and copies via systemCopyBuffer.
            var terunServices = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.TerunServices.cs");
            var drawTerunServices = FindSingleMethod(terunServices, "DrawTerunServicesSection");
            var svcInvocations = drawTerunServices.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .OrderBy(inv => inv.SpanStart)
                .ToList();

            var topicsIdx = svcInvocations.FindIndex(
                inv => InvocationTerminalName(inv) == "Subheader" && FirstStringLiteralArgument(inv) == "Terun Runtime Topics");
            var genServicesIdx = svcInvocations.FindIndex(
                inv => InvocationTerminalName(inv) == "Subheader" && FirstStringLiteralArgument(inv) == "Generated Services");
            Assert.True(topicsIdx >= 0, "DrawTerunServicesSection must render 'Terun Runtime Topics'.");
            Assert.True(genServicesIdx > topicsIdx, "'Generated Services' must follow 'Terun Runtime Topics'.");

            var copyAssignments = drawTerunServices.DescendantNodes()
                .OfType<AssignmentExpressionSyntax>()
                .Where(a => a.Left.ToString().EndsWith("systemCopyBuffer", StringComparison.Ordinal))
                .ToList();
            Assert.Contains(
                copyAssignments,
                a => a.Right.DescendantNodesAndSelf()
                    .OfType<InvocationExpressionSyntax>()
                    .Any(inv => InvocationTerminalName(inv) == "BuildServiceListText"));

            var allEditorInvocations = Directory.GetFiles(
                    Path.Combine(repoRoot, "Packages", "backends", "dev.terun.foxglove", "Editor", "Manager"),
                    "FoxgloveManagerEditor*.cs",
                    SearchOption.TopDirectoryOnly)
                .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f)).GetRoot())
                .SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Select(inv => InvocationTerminalName(inv))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("GetRegisteredServiceSnapshots", allEditorInvocations);
        }

        [Fact]
        public void ManagerPreflightAndOrdinaryAndHeavyPublishersEnforceCadenceBeforeDemandBeforeWorkOrder()
        {
            var repoRoot = LocateInspectorAstRepoRoot();

            // 73B-9: FoxgloveManager.TryPrepareSchemaPublish registers/advertises channel before checking HasChannelDemand.
            var managerPub = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            var tryPrepare = FindSingleMethod(managerPub, "TryPrepareSchemaPublish");
            AssertInvocationOrderInMethod(
                tryPrepare,
                new[] { "GetOrRegisterSchemaChannel", "GetOrRegisterChannel" },
                new[] { "HasChannelDemand" },
                "TryPrepareSchemaPublish must register channel before checking demand.");

            // 73F-1..2: FoxglovePublisher.Update
            var genericPub = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisher.cs");
            var genericUpdate = FindSingleMethod(genericPub, "Update");
            AssertInvocationOrderInMethod(genericUpdate, new[] { "ShouldPublishNow" }, new[] { "TryPreparePublishPayload" }, "FoxglovePublisher.Update cadence before preflight.");
            AssertInvocationOrderInMethod(genericUpdate, new[] { "TryPreparePublishPayload" }, new[] { "CreateMessage" }, "FoxglovePublisher.Update preflight before CreateMessage.");

            // 73F-3..5: ProtobufPublisher.Update
            var protoPub = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/ProtobufPublisher.cs");
            var protoUpdate = FindSingleMethod(protoPub, "Update");
            AssertInvocationOrderInMethod(protoUpdate, new[] { "ShouldPublishNow" }, new[] { "ShouldPreparePublishPayload" }, "ProtobufPublisher.Update cadence before preflight.");
            AssertInvocationOrderInMethod(protoUpdate, new[] { "ShouldPreparePublishPayload" }, new[] { "CreateMessage" }, "ProtobufPublisher.Update preflight before CreateMessage.");
            AssertInvocationOrderInMethod(protoUpdate, new[] { "ShouldPreparePublishPayload" }, new[] { "ToByteArray" }, "ProtobufPublisher.Update preflight before ToByteArray.");

            // 73F-6..8: FoxgloveTransformPublisher.Update
            var tfPub = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            var tfUpdate = FindSingleMethod(tfPub, "Update");
            AssertInvocationOrderInMethod(tfUpdate, new[] { "ShouldPublishNow" }, new[] { "ShouldPrepareAnyPublishPayload" }, "FoxgloveTransformPublisher.Update cadence before preflight.");
            AssertInvocationOrderInMethod(tfUpdate, new[] { "ShouldPrepareAnyPublishPayload" }, new[] { "CreateProtobufTransform" }, "FoxgloveTransformPublisher.Update preflight before protobuf creation.");
            AssertInvocationOrderInMethod(tfUpdate, new[] { "ShouldPrepareAnyPublishPayload" }, new[] { "CreateMessage" }, "FoxgloveTransformPublisher.Update preflight before JSON creation.");

            // 73F-9..10: FoxgloveCameraCalibrationPublisher.Update
            var calPub = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraCalibrationPublisher.cs");
            var calUpdate = FindSingleMethod(calPub, "Update");
            AssertInvocationOrderInMethod(calUpdate, new[] { "ShouldPublishNow" }, new[] { "ShouldPrepareAnyPublishPayload" }, "FoxgloveCameraCalibrationPublisher.Update cadence before preflight.");
            AssertInvocationOrderInMethod(calUpdate, new[] { "ShouldPrepareAnyPublishPayload" }, new[] { "BuildCalibration" }, "FoxgloveCameraCalibrationPublisher.Update preflight before BuildCalibration.");

            // 73F-11..12: FoxgloveLaserScanPublisher.Update
            var laserPub = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
            var laserUpdate = FindSingleMethod(laserPub, "Update");
            AssertInvocationOrderInMethod(laserUpdate, new[] { "ShouldPublishNow" }, new[] { "ShouldPreparePublishPayload" }, "FoxgloveLaserScanPublisher.Update cadence before preflight.");
            AssertInvocationOrderInMethod(laserUpdate, new[] { "ShouldPreparePublishPayload" }, new[] { "ResolveRanges" }, "FoxgloveLaserScanPublisher.Update preflight before ResolveRanges.");

            // 73G-2..4: FoxgloveCameraPublisher.LateUpdate
            var camPub = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var camLateUpdate = FindSingleMethod(camPub, "LateUpdate");
            AssertInvocationOrderInMethod(camLateUpdate, new[] { "ShouldPublishNow" }, new[] { "ShouldPreparePublishPayload" }, "FoxgloveCameraPublisher.LateUpdate cadence before preflight.");
            AssertInvocationOrderInMethod(camLateUpdate, new[] { "ShouldPreparePublishPayload" }, new[] { "Render" }, "FoxgloveCameraPublisher.LateUpdate preflight before Render.");
            AssertInvocationOrderInMethod(camLateUpdate, new[] { "ShouldPreparePublishPayload" }, new[] { "Request" }, "FoxgloveCameraPublisher.LateUpdate preflight before AsyncGPUReadback.Request.");

            // 73G-5..7: FoxgloveSceneCubePublisher.Update
            var scenePub = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            var sceneUpdate = FindSingleMethod(scenePub, "Update");
            AssertInvocationOrderInMethod(sceneUpdate, new[] { "ShouldPublishNow" }, new[] { "ShouldPrepareAnyPublishPayload" }, "FoxgloveSceneCubePublisher.Update cadence before preflight.");
            AssertInvocationOrderInMethod(sceneUpdate, new[] { "ShouldPrepareAnyPublishPayload" }, new[] { "CreateProtobufSceneUpdate" }, "FoxgloveSceneCubePublisher.Update preflight before protobuf creation.");
            AssertInvocationOrderInMethod(sceneUpdate, new[] { "ShouldPrepareAnyPublishPayload" }, new[] { "CreateMessage" }, "FoxgloveSceneCubePublisher.Update preflight before JSON creation.");

            // 73B-10 + 73G-8..11: FoxglovePointCloudPublisher.Update
            var pcPub = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var pcUpdate = FindSingleMethod(pcPub, "Update");
            AssertInvocationOrderInMethod(pcUpdate, new[] { "ShouldPublishNow" }, new[] { "ShouldPreparePublishPayload" }, "FoxglovePointCloudPublisher.Update cadence before preflight.");
            AssertInvocationOrderInMethod(pcUpdate, new[] { "ShouldPreparePublishPayload" }, new[] { "PrepareFrameForQoS" }, "FoxglovePointCloudPublisher.Update preflight before PrepareFrameForQoS.");
            AssertInvocationOrderInMethod(pcUpdate, new[] { "ShouldPreparePublishPayload" }, new[] { "CreateFrameFromTransforms" }, "FoxglovePointCloudPublisher.Update preflight before CreateFrameFromTransforms.");
            AssertInvocationOrderInMethod(pcUpdate, new[] { "ShouldPreparePublishPayload" }, new[] { "Take" }, "FoxglovePointCloudPublisher.Update preflight before _pendingFrameSlot.Take().");
        }

        /// <summary>
        /// Ensures Data Transport Inspector gates optional Provider creation behind capability/ID demand
        /// and disables implicit companion creation during multi-object editing (migrated from 180F-1/180F-2).
        /// </summary>
        [Fact]
        public void DataTransportInspectorGatesProviderCreationAndMultiObjectEditing()
        {
            var repoRoot = LocateInspectorAstRepoRoot();
            var editorMain = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            var publishData = ParseCSharpFile(repoRoot, "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");

            var editorClass = editorMain.DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .First(c => string.Equals(c.Identifier.ValueText, "FoxgloveManagerEditor", StringComparison.Ordinal));
            Assert.Contains(
                editorClass.AttributeLists.SelectMany(l => l.Attributes),
                attr => attr.Name.ToString().EndsWith("CanEditMultipleObjects", StringComparison.Ordinal));

            var extensions = FindSingleMethod(publishData, "DrawTerunTransportProviderExtensions");
            var shouldEnsure = FindSingleMethod(publishData, "ShouldEnsureProvider");

            var loop = Assert.Single(
                extensions.DescendantNodes().OfType<ForEachStatementSyntax>(),
                l => l.Identifier.ValueText == "drawer"
                     && l.Expression.ToFullString().Contains("TerunTransportProviderDrawerRegistry.Capture", StringComparison.Ordinal));

            var ensureCall = Assert.Single(
                loop.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => InvocationTerminalName(inv) == "EnsureProvider");
            var drawCall = Assert.Single(
                loop.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => InvocationTerminalName(inv) == "Draw");
            Assert.Empty(drawCall.Ancestors().TakeWhile(n => n != loop).OfType<IfStatementSyntax>());

            var ensureGuard = ensureCall.Ancestors().TakeWhile(n => n != loop).OfType<IfStatementSyntax>().FirstOrDefault();
            Assert.NotNull(ensureGuard);
            var guardExpr = ensureGuard.Condition;
            while (guardExpr is ParenthesizedExpressionSyntax paren)
                guardExpr = paren.Expression;
            var guardInvocation = Assert.IsType<InvocationExpressionSyntax>(guardExpr);
            Assert.Equal("ShouldEnsureProvider", InvocationTerminalName(guardInvocation));
            Assert.Equal(
                new[] { "drawer", "publishTransportIds", "subscribeTransportId" },
                guardInvocation.ArgumentList.Arguments
                    .Select(a => a.Expression)
                    .OfType<IdentifierNameSyntax>()
                    .Select(id => id.Identifier.ValueText)
                    .ToArray());

            var multiObjectGate = shouldEnsure.DescendantNodes()
                .OfType<IfStatementSyntax>()
                .Any(s => s.Condition.ToFullString().Contains("serializedObject.isEditingMultipleObjects", StringComparison.Ordinal)
                          && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                              .Any(r => r.Expression is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.FalseLiteralExpression)));
            Assert.True(multiObjectGate);
            Assert.True(shouldEnsure.DescendantNodes()
                .OfType<MemberAccessExpressionSyntax>()
                .Count(ma => string.Equals(ma.Name.Identifier.ValueText, "hasMultipleDifferentValues", StringComparison.Ordinal)) >= 2);

            var selectionReturn = Assert.Single(
                shouldEnsure.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && r.Expression.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>().Any(b => b.IsKind(SyntaxKind.LogicalOrExpression)));
            var helperContext = ExpandLocalInitializers(shouldEnsure, selectionReturn.Expression);
            foreach (var required in new[]
            {
                "drawer.TransportId",
                "TerunTransportCapabilities.Publish",
                "TerunTransportCapabilities.Subscribe",
                "publishTransportIds",
                "subscribeTransportId",
                "publishTransportIds != null",
                "subscribeTransportId != null",
            })
            {
                Assert.Contains(required, helperContext, StringComparison.Ordinal);
            }

            var topLevel = FindSingleMethod(editorMain, "OnInspectorGUI");
            var topMultiObject = topLevel.DescendantNodes()
                .OfType<IfStatementSyntax>()
                .FirstOrDefault(s => s.Condition.ToFullString().Contains("serializedObject.isEditingMultipleObjects", StringComparison.Ordinal));
            Assert.NotNull(topMultiObject);
            Assert.Contains("Multi-object editing", topMultiObject.Statement.ToFullString(), StringComparison.Ordinal);
            Assert.Contains(topMultiObject.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => InvocationTerminalName(i) == "DrawDefaultInspector");
            Assert.NotEmpty(topMultiObject.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>());
            Assert.DoesNotContain(
                topMultiObject.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => InvocationTerminalName(i) == "SyncSerializedManager"
                    || InvocationTerminalName(i) == "DrawSection"
                    || InvocationTerminalName(i) == "DrawRecordingReplayWarning");

            var topText = topLevel.ToFullString();
            var beginChange = topText.IndexOf("EditorGUI.BeginChangeCheck()", StringComparison.Ordinal);
            var endChange = topText.IndexOf("EditorGUI.EndChangeCheck()", beginChange < 0 ? 0 : beginChange, StringComparison.Ordinal);
            var applyProps = topText.IndexOf("serializedObject.ApplyModifiedProperties()", endChange < 0 ? 0 : endChange, StringComparison.Ordinal);
            var discardProps = topText.IndexOf("serializedObject.Update()", endChange < 0 ? 0 : endChange, StringComparison.Ordinal);
            Assert.True(beginChange >= 0 && endChange > beginChange && applyProps > endChange && discardProps > endChange);
            Assert.Contains("if (EditorGUI.EndChangeCheck())", topText, StringComparison.Ordinal);

            var compactStatus = FindSingleMethod(editorMain, "DrawCompactStatus");
            var statusText = compactStatus.ToFullString();
            var unavailablePos = statusText.IndexOf("unavailable", StringComparison.OrdinalIgnoreCase);
            var refreshPos = statusText.IndexOf("RefreshWebUrlCache", StringComparison.Ordinal);
            Assert.Contains("_foxgloveOutputEnabled", statusText, StringComparison.Ordinal);
            Assert.NotEmpty(compactStatus.DescendantNodes().OfType<ReturnStatementSyntax>());
            Assert.True(unavailablePos >= 0 && refreshPos > unavailablePos);

            var transportProp = FindSingleMethod(editorMain, "DrawTransportModeProperty");
            var transportText = transportProp.ToFullString();
            var disabledPos = transportText.IndexOf("if (!GetBool(\"_foxgloveOutputEnabled\"))", StringComparison.Ordinal);
            var popupPos = transportText.IndexOf("EditorGUILayout.Popup", StringComparison.Ordinal);
            var guardedAssignPos = transportText.IndexOf("if (EditorGUI.EndChangeCheck())", StringComparison.Ordinal);
            Assert.True(disabledPos >= 0 && popupPos > disabledPos && guardedAssignPos > popupPos);
            Assert.Contains("prop.intValue", transportText, StringComparison.Ordinal);
            Assert.DoesNotContain("prop.enumValueIndex = selected == 1", transportText, StringComparison.Ordinal);
        }

        private static string ExpandLocalInitializers(MethodDeclarationSyntax method, ExpressionSyntax expression)
        {
            var decls = method.DescendantNodes()
                .OfType<VariableDeclaratorSyntax>()
                .Where(v => v.Initializer != null)
                .GroupBy(v => v.Identifier.ValueText, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Initializer.Value, StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>(expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Select(id => id.Identifier.ValueText));
            var sb = new System.Text.StringBuilder(expression.ToFullString());
            while (queue.Count > 0)
            {
                var name = queue.Dequeue();
                if (!visited.Add(name) || !decls.TryGetValue(name, out var init))
                    continue;
                sb.Append('\n').Append(init.ToFullString());
                foreach (var id in init.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                    queue.Enqueue(id.Identifier.ValueText);
            }
            return sb.ToString();
        }

        private static void AssertInvocationOrderInMethod(
            MethodDeclarationSyntax method,
            string[] beforeNames,
            string[] afterNames,
            string message)
        {
            var invocations = method.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .OrderBy(inv => inv.SpanStart)
                .ToList();

            var beforeSet = new HashSet<string>(beforeNames, StringComparer.Ordinal);
            var afterSet = new HashSet<string>(afterNames, StringComparer.Ordinal);

            var beforeInv = invocations.FirstOrDefault(inv => beforeSet.Contains(InvocationTerminalName(inv)));
            var afterInv = invocations.FirstOrDefault(inv => afterSet.Contains(InvocationTerminalName(inv)));

            Assert.True(beforeInv != null, message + " (missing first invocation)");
            Assert.True(afterInv != null, message + " (missing second invocation)");
            Assert.True(beforeInv.SpanStart < afterInv.SpanStart, message);
        }

        private static SyntaxNode ParseCSharpFile(string repoRoot, string relativePath)
        {
            var fullPath = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing C# file: " + relativePath);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetRoot();
        }

        private static MethodDeclarationSyntax FindSingleMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal));
        }

        private static string InvocationTerminalName(InvocationExpressionSyntax inv)
        {
            if (inv.Expression is IdentifierNameSyntax id)
                return id.Identifier.ValueText;
            if (inv.Expression is MemberAccessExpressionSyntax member)
                return member.Name.Identifier.ValueText;
            return inv.Expression.ToString();
        }

        private static string FirstStringLiteralArgument(InvocationExpressionSyntax inv)
        {
            var arg = inv.ArgumentList.Arguments.FirstOrDefault()?.Expression;
            if (arg is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
                return lit.Token.ValueText;
            return null;
        }

        private static string LocateInspectorAstRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
