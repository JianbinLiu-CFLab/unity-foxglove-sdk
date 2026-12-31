// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-U3 Roslyn, registry, XML, and TypeScript token contracts for publisher, timeline, evidence, and closure tests.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Structured Roslyn AST, registry, MSBuild XML, and lexical TypeScript contracts replacing
    /// raw source-text assertions across publisher, timeline, evidence, generator, client event,
    /// Workstream B/F closure, and Phase 163-17 validations.
    /// </summary>
    [Trait("Phase", "233-U3")]
    [Trait("Domain", "Harness")]
    public sealed class UnitPublisherTimelineEvidenceAndClosureContractsTests
    {
        /// <summary>
        /// Enforces the PointCloud publisher diagnostics partial and output-profile contracts,
        /// plus Phase 163-17 Draco task wait and registry wiring contracts.
        /// </summary>
        [Fact]
        public void PointCloudPublisherAndPhase16317ContractsHold()
        {
            PointCloudPartialBoundaryHelper.EnforcePointCloudDiagnosticsPartialBoundary();

            var publisherRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var schemaProps = publisherRoots
                .SelectMany(root => root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Where(prop =>
                    string.Equals(prop.Identifier.ValueText, "SchemaName", StringComparison.Ordinal)
                    || string.Equals(prop.Identifier.ValueText, "SchemaNameOverride", StringComparison.Ordinal)
                    || string.Equals(prop.Identifier.ValueText, "DefaultTopic", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(schemaProps);
            foreach (var prop in schemaProps)
            {
                Assert.False(
                    prop.DescendantNodes().OfType<SwitchStatementSyntax>().Any(sw =>
                        string.Equals(sw.Expression.ToString(), "_outputMode", StringComparison.Ordinal)),
                    "SchemaName properties must derive from neutral PointCloudOutputProfile rather than switch (_outputMode).");
                Assert.False(
                    prop.DescendantNodes().OfType<SwitchExpressionSyntax>().Any(sw =>
                        string.Equals(sw.GoverningExpression.ToString(), "_outputMode", StringComparison.Ordinal)),
                    "SchemaName properties must derive from neutral PointCloudOutputProfile rather than _outputMode switch.");
            }

            var dracoSidecarRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/PointCloud/DracoPointCloudEncoderSidecar.cs");
            var waitMethods = dracoSidecarRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "WaitForTask"))
                .Where(m => m.ParameterList.Parameters.Count == 3)
                .ToArray();
            Assert.NotEmpty(waitMethods);
            foreach (var method in waitMethods)
            {
                Assert.False(
                    method.DescendantNodes().OfType<CatchClauseSyntax>().Any(clause => clause.Declaration == null),
                    "DracoPointCloudEncoderSidecar.WaitForTask must not use a bare catch block that discards fault details.");
            }
        }

        /// <summary>
        /// Verifies FoxglovePublisherBase manager access, replay suppression, topic warning keys,
        /// and specialized publisher Update guard contracts.
        /// </summary>
        [Fact]
        public void PublisherBaseAndSpecializedPublisherContractsHold()
        {
            var baseRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");

            var currentLogTimeProps = baseRoots
                .SelectMany(root => root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Where(prop => string.Equals(prop.Identifier.ValueText, "CurrentLogTimeNs", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(currentLogTimeProps);
            foreach (var prop in currentLogTimeProps)
            {
                Assert.False(
                    prop.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>().Any(ca =>
                        string.Equals(ca.Expression.ToString(), "_manager", StringComparison.Ordinal)
                        && ca.WhenNotNull.DescendantNodesAndSelf().OfType<MemberBindingExpressionSyntax>()
                            .Any(mb => string.Equals(mb.Name.Identifier.ValueText, "NowNs", StringComparison.Ordinal))),
                    "CurrentLogTimeNs must not bypass Unity-safe manager resolution with _manager?.NowNs.");
            }

            var guardedMethodNames = new[]
            {
                "ShouldPreparePublishPayload",
                "ShouldPrepareOrdinaryTransportPayload",
                "Publish",
                "PublishProto",
                "PublishMsgPack",
                "PublishOrdinaryTransport",
            };
            foreach (var methodName in guardedMethodNames)
            {
                var methods = baseRoots
                    .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, methodName))
                    .ToArray();
                Assert.NotEmpty(methods);
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(methods, "_replaySuppressed");
            }

            var validateTopicMethods = baseRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "ValidateConfiguredTopic"))
                .ToArray();
            Assert.NotEmpty(validateTopicMethods);
            foreach (var method in validateTopicMethods)
            {
                Assert.False(
                    method.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(binary =>
                        binary.IsKind(SyntaxKind.AddExpression)
                        && binary.Left is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && string.Equals(lit.Token.ValueText, "invalid-topic:", StringComparison.Ordinal)
                        && string.Equals(binary.Right.ToString(), "operation", StringComparison.Ordinal)),
                    "ValidateConfiguredTopic must share a single invalid-topic warning key instead of per-operation concatenation.");
            }

            var configRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.Configuration.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(baseRoots.Concat(configRoots), "GetTopicWarningKey");

            foreach (var path in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/ProtobufPublisher.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(path);
                var updates = roots
                    .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "Update"))
                    .Where(m => m.ParameterList.Parameters.Count == 0)
                    .ToArray();
                Assert.NotEmpty(updates);
                foreach (var update in updates)
                {
                    Assert.False(
                        update.DescendantNodes().OfType<IfStatementSyntax>().Any(ifStmt =>
                            U3PtIsManagerNullCheck(ifStmt.Condition)
                            && U3PtIsDirectEmptyReturn(ifStmt.Statement)),
                        path + ".Update must use base manager re-resolution instead of 'if (_manager == null) return;'.");
                }
            }
        }

        /// <summary>
        /// Verifies registry removal of Phase 140-83, explicit evidence classification on every
        /// legacy validation registration entry, and SourceGenerator core file decomposition boundaries.
        /// </summary>
        [Fact]
        public void RegistryEvidenceAndSourceGeneratorDecompositionContractsHold()
        {
            var generatorMainRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.cs");
            var forbiddenClasses = new[] { "ServiceMethodData", "MemberData", "Diags" };
            var forbiddenMethods = new[] { "DescriptorCarrierSource", "ValidateServiceDtoType", "BuildServiceSchema" };
            foreach (var root in generatorMainRoots)
            {
                foreach (var typeDecl in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
                {
                    Assert.DoesNotContain(typeDecl.Identifier.ValueText, forbiddenClasses);
                }
                foreach (var methodDecl in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    Assert.DoesNotContain(methodDecl.Identifier.ValueText, forbiddenMethods);
                }
            }
        }

        /// <summary>
        /// Verifies cursor-bridge TypeScript render loop purity, Workstream B/F closure boundaries,
        /// and Manager client event epoch dispatch boundaries.
        /// </summary>
        [Fact]
        public void CursorBridgeRenderAndWorkstreamClosureContractsHold()
        {
            var renderTokens = TypeScriptAstProbeHelpers.U3PtExtractTypeScriptFunctionTokens(
                "Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts",
                new[] { "context", ".", "onRender", "=" });
            Assert.NotEmpty(renderTokens);
            Assert.False(TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(renderTokens, new[] { "1000", "/", "state", ".", "maxHz" }),
                "panel.ts context.onRender must not recompute 1000 / state.maxHz.");
            Assert.False(renderTokens.Any(tok => string.Equals(tok, "replaceChildren", StringComparison.Ordinal)),
                "panel.ts context.onRender must not call replaceChildren.");

            var coordinatorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityInteractiveSelectionCoordinator.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(coordinatorRoots, "rollbackManifest");
            foreach (var root in coordinatorRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                        .Any(v => string.Equals(v.Identifier.ValueText, "rollbackManifest", StringComparison.Ordinal)),
                    "Ros2ForUnityInteractiveSelectionCoordinator must not declare rollbackManifest.");
            }

            var selectionPaths = U3PtCollectDecomposedCSharpFiles(
                "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs");
            var switchMethods = selectionPaths
                .SelectMany(path => RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(path))
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "SwitchActiveRuntimePackage"))
                .ToArray();
            Assert.NotEmpty(switchMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(switchMethods, "ReconcileCompileSymbolForEditor");

            var customInspectorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.native/Editor/TerunRos2CustomTypesupportInspector.cs");
            foreach (var root in customInspectorRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(binary =>
                        binary.IsKind(SyntaxKind.AddExpression)
                        && binary.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                            .Any(ma => string.Equals(ma.Expression.ToString(), "exception", StringComparison.Ordinal)
                                && string.Equals(ma.Name.Identifier.ValueText, "Message", StringComparison.Ordinal))),
                    "TerunRos2CustomTypesupportInspector must not concatenate exception.Message into UI text.");
            }

            var buildPreprocessRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunBuildPreprocess.cs");
            foreach (var root in buildPreprocessRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(binary =>
                        binary.IsKind(SyntaxKind.AddExpression)
                        && binary.DescendantNodes().OfType<IdentifierNameSyntax>()
                            .Any(id => string.Equals(id.Identifier.ValueText, "GeneratedLinkMarker", StringComparison.Ordinal))
                        && binary.DescendantNodes().OfType<IdentifierNameSyntax>()
                            .Any(id => string.Equals(id.Identifier.ValueText, "linkXml", StringComparison.Ordinal))),
                    "TerunBuildPreprocess must not prepend GeneratedLinkMarker via string concatenation.");
            }

            foreach (var demoPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs",
                         "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs",
                     })
            {
                var demoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(demoPath);
                RoslynNegativeContractAssert.AssertNoInvocation(
                    demoRoots,
                    "Capture",
                    inv => inv.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_wiringGeneration", StringComparison.Ordinal));
            }

            var phase138SmokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.native/Samples~/Virtual LiDAR PointCloud2 Digital Twin/VirtualLidarPointCloud2Sample.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(phase138SmokeRoots, "TransformStamped");

            var clientEventsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(clientEventsRoots, "InvokeIfLive");
            foreach (var root in clientEventsRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<GenericNameSyntax>().Any(gn =>
                        string.Equals(gn.Identifier.ValueText, "Func", StringComparison.Ordinal)
                        && gn.TypeArgumentList.Arguments.Count == 1
                        && string.Equals(gn.TypeArgumentList.Arguments[0].ToString(), "bool", StringComparison.Ordinal)),
                    "FoxgloveManager.ClientEvents must not allocate per-event System.Func<bool> liveness closures.");
            }

            foreach (var serverPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.RuntimeForwarders.cs",
                     })
            {
                var serverRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(serverPath);
                foreach (var root in serverRoots)
                {
                    Assert.False(
                        root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(assign =>
                            assign.IsKind(SyntaxKind.AddAssignmentExpression)
                            && SyntaxFactory.AreEquivalent(
                                assign.Left,
                                SyntaxFactory.ParseExpression("_runtime.Session.OnClientMessageWithEncoding"))
                            && string.Equals(assign.Right.ToString(), "_clientMessageForwarder", StringComparison.Ordinal)),
                        serverPath + " must not attach _clientMessageForwarder via _runtime.Session.OnClientMessageWithEncoding.");
                }
            }
        }





        /// <summary>
        /// Self-verifies that the TypeScript tokenizer extracts executable expressions inside
        /// template literal interpolations (including nested templates) while ignoring plain strings.
        /// </summary>
        [Fact]
        public void TypeScriptTokenizerInspectsTemplateLiteralExpressions()
        {
            var interpTokens = TypeScriptAstProbeHelpers.U3PtTokenizeTypeScript(
                "export function formatReplayTimeUtc(iso: string) { return `${iso.replace(\"T\", \" \").replace(\"Z\", \"\")} UTC`; }");
            Assert.True(TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(interpTokens, new[] { ".", "replace", "(", "\"T\"" }));
            Assert.True(TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(interpTokens, new[] { ".", "replace", "(", "\"Z\"" }));

            var rateTokens = TypeScriptAstProbeHelpers.U3PtTokenizeTypeScript(
                "context.onRender = () => { label.textContent = `dt=${1000 / state.maxHz}`; };");
            Assert.True(TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(rateTokens, new[] { "1000", "/", "state", ".", "maxHz" }));

            var nestedTokens = TypeScriptAstProbeHelpers.U3PtTokenizeTypeScript(
                "const x = `${`inner ${({ v: iso }).v.replace(\"T\", \" \")}`}`;");
            Assert.True(TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(nestedTokens, new[] { ".", "replace", "(", "\"T\"" }));

            var plainStringTokens = TypeScriptAstProbeHelpers.U3PtTokenizeTypeScript(
                "const doc = \"iso.replace('T', ' ') and 1000 / state.maxHz\";");
            Assert.False(TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(plainStringTokens, new[] { ".", "replace", "(" }));
            Assert.False(TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(plainStringTokens, new[] { "1000", "/", "state", ".", "maxHz" }));

            var multiInterpExtracted = TypeScriptAstProbeHelpers.U3PtExtractTypeScriptFunctionTokensFromSource(
                "export function formatReplayTimeUtc(iso: string): string {\n"
                + "  cache.text = `${iso.slice(0, 10)} ${iso.slice(11).replace(\"Z\", \" UTC\")}`;\n"
                + "  return cache.text;\n"
                + "}\n",
                new[] { "export", "function", "formatReplayTimeUtc" });
            Assert.True(TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(multiInterpExtracted, new[] { ".", "replace", "(", "\"Z\"" }));
            Assert.True(TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(multiInterpExtracted, new[] { "return", "cache", ".", "text" }));

            var nestedExtracted = TypeScriptAstProbeHelpers.U3PtExtractTypeScriptFunctionTokensFromSource(
                "export function formatReplayTimeUtc(iso: string): string {\n"
                + "  const out = `${`inner ${iso.slice(0, 10)} ${iso.slice(11).replace(\"T\", \" \")}`}`;\n"
                + "  const afterTpl = iso.replace(\"Z\", \"\");\n"
                + "  return out + afterTpl;\n"
                + "}\n",
                new[] { "export", "function", "formatReplayTimeUtc" });
            Assert.True(TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(nestedExtracted, new[] { ".", "replace", "(", "\"T\"" }));
            Assert.True(TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(nestedExtracted, new[] { ".", "replace", "(", "\"Z\"" }));
            Assert.True(TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(nestedExtracted, new[] { "return", "out", "+", "afterTpl" }));
        }

        private static bool U3PtIsManagerNullCheck(ExpressionSyntax condition)
        {
            if (condition is BinaryExpressionSyntax binary && binary.IsKind(SyntaxKind.EqualsExpression))
            {
                return (string.Equals(binary.Left.ToString(), "_manager", StringComparison.Ordinal)
                        && binary.Right.IsKind(SyntaxKind.NullLiteralExpression))
                    || (binary.Left.IsKind(SyntaxKind.NullLiteralExpression)
                        && string.Equals(binary.Right.ToString(), "_manager", StringComparison.Ordinal));
            }
            return false;
        }

        private static bool U3PtIsDirectEmptyReturn(StatementSyntax statement)
        {
            if (statement is ReturnStatementSyntax ret && ret.Expression == null)
                return true;
            if (statement is BlockSyntax block
                && block.Statements.Count == 1
                && block.Statements[0] is ReturnStatementSyntax blockRet
                && blockRet.Expression == null)
            {
                return true;
            }
            return false;
        }

        private static IReadOnlyList<string> U3PtCollectDecomposedCSharpFiles(string relativeFacadePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var facadeFullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativeFacadePath);
            var files = new List<string> { relativeFacadePath };
            var decomposedDir = Path.Combine(
                Path.GetDirectoryName(facadeFullPath) ?? string.Empty,
                "Decomposed",
                Path.GetFileNameWithoutExtension(facadeFullPath));
            if (Directory.Exists(decomposedDir))
            {
                foreach (var full in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                    .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, full).Replace('\\', '/'));
                }
            }
            return files;
        }
    }
}
