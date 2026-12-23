// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, XML, and structured script contracts for WebSocket handshake allocation guards, manual-only FFmpeg setup UI, R2FU standalone acceptance, MCAP conformance writer mapping, and early baseline validation hardening.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for WebSocket handshake pre-encoded responses and token
    /// caching, manual-only FFmpeg setup UI, R2FU standalone acceptance ordering, MCAP conformance
    /// writer feature mapping, and baseline validation hardening.
    /// </summary>
    public sealed class HandshakeFfmpegDocsAcceptanceConformanceAndBaselineStructuralContractTests
    {
        private const string RuntimeTestsCsprojRelPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";

        /// <summary>
        /// Verifies pre-encoded handshake rejections, per-thread SHA1 reuse, allocation-free
        /// subprotocol scanning, cached shared-token bytes, connect-retry wait, and csproj entry.
        /// </summary>
        [Fact]
        public void HandshakeAllocationAndSharedTokenCacheContractsHold()
        {
            var handshake = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsHandshakeHandler.cs");
            foreach (var name in new[] { "ForbiddenResponse", "UnauthorizedResponse" })
            {
                var field = FindFieldDeclarator(handshake, name);
                var decl = Assert.IsType<FieldDeclarationSyntax>(field.Parent.Parent);
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
                Assert.Equal("byte[]", decl.Declaration.Type.ToString());
            }

            Assert.True(HasCall(handshake, "WriteResponse", "stream", "ForbiddenResponse"));
            var writeResponse = handshake.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "WriteResponse"
                    && m.ParameterList.Parameters.Count == 2
                    && m.ParameterList.Parameters[1].Type?.ToString() == "byte[]");
            Assert.True(HasCall(writeResponse, "stream.Write", "bytes", "0", "bytes.Length"));

            var sha1Field = FindFieldDeclarator(handshake, "AcceptKeySha1");
            var sha1Decl = Assert.IsType<FieldDeclarationSyntax>(sha1Field.Parent.Parent);
            Assert.Equal("ThreadLocal<SHA1>", sha1Decl.Declaration.Type.ToString());
            var accept = FindMethod(handshake, "ComputeAcceptKey");
            Assert.Contains(accept.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "AcceptKeySha1.Value");

            var select = FindMethod(handshake, "SelectSubprotocol");
            Assert.True(HasCall(select, "clientProtocols.IndexOf", "','", "start"));
            Assert.Contains(select.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "string.Compare"
                    && i.ArgumentList.Arguments.Count >= 3
                    && i.ArgumentList.Arguments[0].ToString() == "clientProtocols"
                    && i.ArgumentList.Arguments[1].ToString() == "start"
                    && i.ArgumentList.Arguments[2].ToString() == "accepted");

            var options = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/ManagedWebSocketOptions.cs");
            var tokenBytes = FindFieldDeclarator(options, "_sharedTokenBytes");
            var tokenBytesDecl = Assert.IsType<FieldDeclarationSyntax>(tokenBytes.Parent.Parent);
            Assert.Contains(tokenBytesDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.DoesNotContain(tokenBytesDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("byte[]", tokenBytesDecl.Declaration.Type.ToString());
            var sharedTokenProp = options.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .First(p => p.Identifier.ValueText == "SharedToken");
            Assert.NotNull(sharedTokenProp.AccessorList);
            var sharedTokenSetter = sharedTokenProp.AccessorList.Accessors
                .First(a => a.IsKind(SyntaxKind.SetAccessorDeclaration));
            Assert.Contains(sharedTokenSetter.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_sharedTokenBytes"
                    && a.Right.ToString() == "Encoding.UTF8.GetBytes(_sharedToken)");
            var isTokenAccepted = FindMethod(options, "IsTokenAccepted");
            Assert.Contains(isTokenAccepted.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null
                    && SyntaxFactory.AreEquivalent(
                        r.Expression,
                        SyntaxFactory.ParseExpression("FixedTimeEqualsUtf8(_sharedTokenBytes, providedToken)")));

            var p50 = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase50Validation.cs");
            var sendRaw = FindMethod(p50, "SendRawHandshake");
            Assert.True(HasCall(sendRaw, "ConnectWithRetry", "client", "\"127.0.0.1\"", "port", "2000"));

            AssertRuntimeProjectIncludes("Phase164_48Validation.cs");
        }

        /// <summary>
        /// Verifies the camera publisher editor and FFmpeg help window expose manual-only setup,
        /// GPL encoder warnings, check/reveal controls, and legal links.
        /// </summary>
        [Fact]
        public void CameraEditorManualFfmpegHelpUxContractsHold()
        {
            var editorStrings = new List<string>();
            var editorCalls = new List<string>();
            var editorMethods = new List<string>();
            foreach (var rel in new[]
            {
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs",
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.Paths.cs",
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs",
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.Windows.cs",
            })
            {
                var tree = ParseTree(rel, "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN");
                editorStrings.AddRange(GatherStringValues(tree));
                editorCalls.AddRange(tree.DescendantNodes().OfType<InvocationExpressionSyntax>().Select(i => i.Expression.ToString()));
                editorMethods.AddRange(tree.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.ValueText));
            }

            Assert.Contains("FFmpeg Help...", editorStrings);
            Assert.Contains("DrawFfmpegHelpAction", editorMethods);
            Assert.Contains("FfmpegHelpWindow.ShowWindow", editorCalls);
            Assert.Contains(editorStrings, s => s.IndexOf("does not bundle, download, install, or modify PATH", StringComparison.Ordinal) >= 0);
            Assert.Contains(editorStrings, s => s.IndexOf("GPL", StringComparison.Ordinal) >= 0);
            Assert.Contains(editorStrings, s => s.IndexOf("libx264", StringComparison.Ordinal) >= 0);
            Assert.Contains(editorStrings, s => s.IndexOf("libx265", StringComparison.Ordinal) >= 0);
            Assert.Contains("Manual Download", editorStrings);
            Assert.Contains("Open FFmpeg Legal", editorStrings);
            Assert.Contains("Check FFmpeg", editorStrings);
            Assert.Contains("Reveal Folder", editorStrings);
            Assert.Contains(editorStrings, s => s.IndexOf("Use ...", StringComparison.Ordinal) >= 0
                && s.IndexOf("FFmpeg Help", StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// Verifies the standalone R2FU acceptance component uses the define guard, creates or
        /// fetches ROS2UnityComponent, calls instance Ok(), and creates subscription before publisher.
        /// </summary>
        [Fact]
        public void R2fuStandaloneAcceptanceComponentContractsHold()
        {
            const string rel = "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase106Ros2ForUnityAcceptance.cs";
            var lines = File.ReadAllLines(ResolveFile(rel));
            Assert.Contains(lines, l => l.IndexOf("UNITY2FOXGLOVE_ROS2_FOR_UNITY", StringComparison.Ordinal) >= 0);

            var tree = ParseTree(rel, "UNITY_5_3_OR_NEWER", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            Assert.True(HasCall(tree, "GetComponent<ROS2UnityComponent>"));
            Assert.True(HasCall(tree, "gameObject.AddComponent<ROS2UnityComponent>"));
            Assert.True(HasCall(tree, "ros2Unity.Ok"));
            Assert.True(HasCall(tree, "ros2Unity.CreateNode", "\"unity2foxglove_phase106\""));

            var ensureEndpoints = FindMethod(tree, "EnsureNodeAndEndpoints");
            var firstSub = ensureEndpoints.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "_ros2Node.CreateSubscription<std_msgs.msg.String>");
            Assert.Contains(firstSub.ArgumentList.Arguments, a => a.ToString() == "\"/unity2foxglove/phase106/in\"");

            var firstPub = ensureEndpoints.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "_ros2Node.CreatePublisher<std_msgs.msg.String>");
            Assert.Contains(ensureEndpoints.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_ros2Node.CreatePublisher<std_msgs.msg.String>"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].ToString() == "\"/unity2foxglove/phase106/out\"");

            Assert.True(firstSub.SpanStart < firstPub.SpanStart);
        }

        /// <summary>
        /// Verifies RecordingController exposes the options overload, CsharpWriterTestRunner only
        /// skips official padding cases in supportsVariant, and McapConformanceWriter maps feature flags.
        /// </summary>
        [Fact]
        public void RecordingOptionsAndConformanceWriterMappingContractsHold()
        {
            var controller = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Recording/RecordingController.cs");
            var enable = controller.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "Enable"
                    && m.ParameterList.Parameters.Count >= 2
                    && m.ParameterList.Parameters[0].Type?.ToString() == "string"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "filePath"
                    && m.ParameterList.Parameters[1].Type?.ToString() == "McapWriterOptions"
                    && m.ParameterList.Parameters[1].Identifier.ValueText == "options");
            Assert.Contains(enable.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));

            var runnerText = File.ReadAllText(ResolveFile("Scripts/mcap/conformance/csharp-runners/CsharpWriterTestRunner.ts"))
                .Replace("\r\n", "\n");
            var supportsStart = runnerText.IndexOf("supportsVariant(", StringComparison.Ordinal);
            Assert.True(supportsStart >= 0);
            var runWriteStart = runnerText.IndexOf("async runWriteTest(", supportsStart, StringComparison.Ordinal);
            Assert.True(runWriteStart > supportsStart);
            var supportsBody = runnerText.Substring(supportsStart, runWriteStart - supportsStart);
            var paddingIdx = supportsBody.IndexOf("TestFeatures.AddExtraDataToRecords", StringComparison.Ordinal);
            var falseIdx = supportsBody.IndexOf("return false;", StringComparison.Ordinal);
            var trueIdx = supportsBody.IndexOf("return true;", StringComparison.Ordinal);
            Assert.True(paddingIdx >= 0 && falseIdx > paddingIdx && trueIdx > falseIdx);
            Assert.Equal(1, CountTextOccurrences(supportsBody, "return false;"));

            var writer = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/McapConformance/McapConformanceWriter.cs");
            Assert.NotNull(FindMethod(writer, "CreateOptionsFromFeatures"));
            Assert.Contains(writer.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "UseChunking"
                    && a.Right.ToString() == "features.Contains(\"ch\")");
            Assert.Contains(writer.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "IndexTypes");
            Assert.True(HasCallAnyArgs(writer, "writer.WriteChunk"));
            Assert.True(HasCallAnyArgs(writer, "writer.WriteMessageIndex"));
            Assert.True(HasCallAnyArgs(writer, "summaryWriter.WriteChunkIndex"));
        }

        /// <summary>
        /// Verifies early baseline validation hardening: Phase13 protocol decoding, repo-root
        /// anchoring, and locked fake-transport snapshots; Phase16 fail-closed git checks and
        /// string-aware Python parsing; and Phase134_33 registry/csproj wiring.
        /// </summary>
        [Fact]
        public void EarlyBaselineValidationHardeningContractsHold()
        {
            AssertRuntimeProjectIncludes("Phase134_33Validation.cs");
            var registry = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Assert.Contains(registry.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ci"
                    && i.ArgumentList.Arguments.Count >= 3
                    && i.ArgumentList.Arguments[0].ToString() == "\"--phase134-33\""
                    && i.ArgumentList.Arguments[1].ToString() == "\"Phase 134-33: regression coverage for early baseline validation hardening\""
                    && i.ArgumentList.Arguments[2].ToString() == "Phase134_33Validation.Validate");

            var p13Count = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Phase13Validation/CountPlaybackStateFrames.cs");
            var p13Client = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Phase13Validation/TestClientPublishMessageIndex.cs");
            var p13Transport = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Phase13Validation/FakeTransport.cs");
            Assert.NotNull(FindMethod(p13Count, "TryDecodePlaybackState"));
            Assert.NotNull(FindMethod(p13Count, "QuaternionRoundtripEquivalent"));
            Assert.Contains(p13Client.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryReadRepoText"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].ToString() == "\"Packages/dev.unity2foxglove.sdk/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs\"");
            Assert.True(HasCall(p13Client, "PhaseValidationSourceHelpers.ReadReplayControllerSources"));
            Assert.Contains(p13Count.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "root"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "FindRepoRoot()");
            var gateField = FindFieldDeclarator(p13Transport, "_gate");
            var gateDecl = Assert.IsType<FieldDeclarationSyntax>(gateField.Parent.Parent);
            Assert.Contains(gateDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(gateDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(gateDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("object", gateDecl.Declaration.Type.ToString());
            Assert.True(HasCall(p13Transport, "frames.ToArray"));

            var p16Main = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase16Validation.cs");
            var p16Git = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Phase16Validation/IsPythonDocstringLine.cs");
            Assert.NotNull(FindMethod(p16Git, "TryRunGitLsFiles"));
            Assert.Contains(p16Git.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Assert"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].ToString() == "false"
                    && i.ArgumentList.Arguments[1].ToString() == "\"git is available for tracked private workspace boundary checks\"");
            Assert.NotNull(FindMethod(p16Main, "CountPythonParensOutsideStrings"));
            Assert.NotNull(FindMethod(p16Main, "PythonLineEndsWithDeclarationColonOutsideStrings"));
        }

        private static int CountTextOccurrences(string text, string value)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }

            return count;
        }

        private static void AssertRuntimeProjectIncludes(string fileName)
        {
            var doc = XDocument.Load(ResolveFile(RuntimeTestsCsprojRelPath));
            var includes = doc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToList();
            Assert.Contains(includes, inc => inc.Replace('\\', '/').EndsWith(fileName, StringComparison.Ordinal));
        }

        private static List<string> GatherStringValues(SyntaxNode root)
        {
            var results = new List<string>();
            foreach (var token in root.DescendantTokens())
            {
                if (token.IsKind(SyntaxKind.StringLiteralToken)
                    || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                {
                    results.Add(token.ValueText);
                }
            }

            return results;
        }

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && i.ArgumentList.Arguments.Count == expectedArgs.Length
                    && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok));
        }

        private static bool HasCallAnyArgs(SyntaxNode root, string expressionText)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText);
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
        }
    }
}
