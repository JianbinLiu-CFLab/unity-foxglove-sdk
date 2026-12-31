// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST contract tests for FoxgloveManager Remote MCAP caching and Manager Editor repaint/boundary isolation.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    public sealed class FoxgloveManagerInspectorContractsTests
    {
        [Fact]
        public void RemoteMcapRefreshReusesCachedReplayPathAndBearerToken()
        {
            var serverDir = Path.Combine(TestSources.RepoRoot,
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager");
            var serverFiles = Directory.GetFiles(serverDir, "FoxgloveManager.Server*.cs", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            Assert.NotEmpty(serverFiles);

            var parseOptions = CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR");
            var serverNodes = serverFiles
                .SelectMany(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), parseOptions, file)
                    .GetRoot().DescendantNodes())
                .ToArray();

            var resolveCached = Assert.Single(serverNodes.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ResolveReplayFilePathCached");
            Assert.True(resolveCached.Modifiers.Any(SyntaxKind.PrivateKeyword));

            var refresh = Assert.Single(serverNodes.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "RefreshRemoteMcapFileServerIfNeeded");
            Assert.Contains(refresh.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("ResolveReplayFilePathCached()")));
            Assert.DoesNotContain(refresh.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("ResolveProjectPath(_replayFilePath)")));

            Assert.Contains(serverNodes.OfType<AssignmentExpressionSyntax>(),
                assign => SyntaxFactory.AreEquivalent(assign,
                    SyntaxFactory.ParseExpression("RequiredBearerToken = ResolveRemoteMcapFileServerToken()")));
            Assert.Contains(serverNodes.OfType<AssignmentExpressionSyntax>(),
                assign => SyntaxFactory.AreEquivalent(assign,
                    SyntaxFactory.ParseExpression("_remoteMcapFileServerKnownToken = ResolveRemoteMcapFileServerToken()")));
            Assert.Contains(refresh.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                variable => variable.Identifier.ValueText == "token"
                    && variable.Initializer != null
                    && SyntaxFactory.AreEquivalent(variable.Initializer.Value,
                        SyntaxFactory.ParseExpression("ResolveRemoteMcapFileServerToken()")));
            Assert.Contains(refresh.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression(
                    "string.Equals(_remoteMcapFileServerKnownToken, token, System.StringComparison.Ordinal)")));
        }

        [Fact]
        public void ManagerEditorCachesTransportAndServiceSnapshotsPerRepaintFrame()
        {
            var editorDir = Path.Combine(TestSources.RepoRoot,
                "Packages/backends/dev.terun.foxglove/Editor/Manager");
            var editorFiles = Directory.GetFiles(editorDir, "FoxgloveManagerEditor*.cs", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            Assert.NotEmpty(editorFiles);

            var parseOptions = CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR");
            var methods = editorFiles
                .SelectMany(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), parseOptions, file)
                    .GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                .ToArray();

            var refreshStats = Assert.Single(methods, m => m.Identifier.ValueText == "RefreshTransportStatsForRepaint");
            Assert.Contains(refreshStats.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                assign => SyntaxFactory.AreEquivalent(assign, SyntaxFactory.ParseExpression("_transportStatsFrame = Time.frameCount")));
            Assert.Contains(refreshStats.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("manager.GetTransportStatsSnapshot()")));

            var getStats = Assert.Single(methods, m => m.Identifier.ValueText == "GetTransportStatsForRepaint");
            Assert.Contains(getStats.DescendantNodes().OfType<IfStatementSyntax>(),
                branch => SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression("_transportStatsFrame != Time.frameCount")));
            Assert.Contains(getStats.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("RefreshTransportStatsForRepaint()")));

            var drawServices = Assert.Single(methods, m => m.Identifier.ValueText == "DrawTerunServicesSection");
            Assert.Contains(drawServices.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                variable => variable.Identifier.ValueText == "snapshots"
                    && variable.Initializer != null
                    && SyntaxFactory.AreEquivalent(variable.Initializer.Value,
                        SyntaxFactory.ParseExpression("GetServiceSnapshotsForRepaint(hub)")));

            var getServices = Assert.Single(methods, m => m.Identifier.ValueText == "GetServiceSnapshotsForRepaint");
            Assert.Contains(getServices.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                assign => SyntaxFactory.AreEquivalent(assign, SyntaxFactory.ParseExpression("_cachedServiceSnapshotFrame = frame")));
            Assert.Contains(getServices.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("hub.GetRegisteredServiceSnapshots()")));
        }

        [Fact]
        public void CoreManagerEditorStaysFreeOfOptionalRos2AndBridgeDrawers()
        {
            var editorDir = Path.Combine(TestSources.RepoRoot,
                "Packages/backends/dev.terun.foxglove/Editor/Manager");
            var csFiles = Directory.GetFiles(editorDir, "*.cs", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            Assert.NotEmpty(csFiles);

            var parseModes = new[]
            {
                CSharpParseOptions.Default.WithPreprocessorSymbols(Array.Empty<string>()),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR", "UNITY2FOXGLOVE_ROS2_FOR_UNITY")
            };

            var r2fuNamespacePattern = new Regex(@"Unity2Foxglove\.Ros2ForUnity", RegexOptions.CultureInvariant);
            foreach (var file in csFiles)
            {
                var source = File.ReadAllText(file);
                foreach (var options in parseModes)
                {
                    var root = CSharpSyntaxTree.ParseText(source, options, file).GetRoot();
                    Assert.DoesNotContain(root.DescendantTokens(), token =>
                        token.ValueText is "Ros2ForUnity"
                            or "_r2fuRuntimeSelectorDrawMethod"
                            or "ResolveR2fuRuntimeSelectorDrawMethod"
                            or "Ros2BridgeHealthDrawer");
                    Assert.DoesNotContain(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                        literal => literal.IsKind(SyntaxKind.StringLiteralExpression)
                            && r2fuNamespacePattern.IsMatch(literal.Token.ValueText));
                    Assert.DoesNotContain(root.DescendantNodes().OfType<InterpolatedStringTextSyntax>(),
                        text => r2fuNamespacePattern.IsMatch(text.TextToken.ValueText));
                }
            }
        }
    }
}
