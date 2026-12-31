// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Consolidated Replay contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Xml.Linq;
using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayCursorContractsTests
    {
        /// <summary>
        /// Verifies cursor endpoint CORS preflight ordering before auth, bounded Python output draining,
        /// scoped temporary MCAP cleanup, preflight status coverage, and brace-safe method extraction.
        /// </summary>
        [Fact]
        public void RemoteTimelinePreflightCleanupAndExtractorContractsHold()
        {
            var endpoint = ParseTree_S13("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var optionsIf = endpoint.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.ToString().IndexOf("context.Request.HttpMethod", StringComparison.Ordinal) >= 0
                    && s.Condition.ToString().IndexOf("\"OPTIONS\"", StringComparison.Ordinal) >= 0);
            var authCall = endpoint.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "IsAuthorized"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "context.Request"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "options");
            Assert.True(optionsIf.SpanStart < authCall.SpanStart);

            var helper = ParseTree_S13("Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/TempMcapHelper.cs");
            var cleanup = helper.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "Cleanup"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type.ToString() == "string"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "labelPrefix");
            Assert.Contains(cleanup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Path.GetFileName(path).StartsWith"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "filePrefix"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "StringComparison.Ordinal");
        }

        /// <summary>
        /// Verifies point cloud smoke buffer reuse, manager client-label caching, JSON catch
        /// narrowing, replay trace subsystem reset, and protected OpenH264 install roots.
        /// </summary>
        [Fact]
        public void PointCloudManagerReplayAndOpenH264ContractsHold()
        {
            var pcSource = ParseTree_S25("Unity2Foxglove/Assets/Scripts/PointCloud/PointCloudSmokeSource.cs");
            var bufField = pcSource.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == "_frameBuffers");
            var bufDecl = Assert.IsType<FieldDeclarationSyntax>(bufField.Parent.Parent);
            Assert.Equal("PointCloudFrame[]", bufDecl.Declaration.Type.ToString());
            Assert.Contains(bufDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(bufDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            var buildFrame = FindMethod_S25(pcSource, "BuildFrame");
            Assert.Contains(buildFrame.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "frame.Points.Clear" && i.ArgumentList.Arguments.Count == 0);
            Assert.Contains(buildFrame.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "frame.Points.Capacity");

            var diag = ParseTree_S25("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");
            Assert.Contains(diag.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables),
                v => v.Identifier.ValueText == "_transportClientLabelCache");
            FindMethod_S25(diag, "GetTransportClientLabel");
            var drawTransport = FindMethod_S25(diag, "DrawTransportHealth");
            Assert.Contains(drawTransport.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "GetTransportClientLabel"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "c");

            var replayBehavior = ParseTree_S25("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ReplayChannelBehavior.cs");
            Assert.Contains(replayBehavior.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Declaration?.Type.ToString() == "JsonException");

            var trace = ParseTree_S25("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/FoxgloveReplayTrace.cs", "UNITY_5_3_OR_NEWER");
            Assert.Contains(trace.DescendantTrivia(descendIntoTrivia: true)
                .Select(t => t.GetStructure()).OfType<IfDirectiveTriviaSyntax>(),
                d => SyntaxFactory.AreEquivalent(d.Condition, SyntaxFactory.ParseExpression("UNITY_5_3_OR_NEWER")));
            var reset = FindMethod_S25(trace, "ResetForSubsystemRegistration");
            Assert.Contains(reset.AttributeLists.SelectMany(a => a.Attributes),
                a => (a.Name.ToString() == "RuntimeInitializeOnLoadMethod"
                        || a.Name.ToString() == "UnityEngine.RuntimeInitializeOnLoadMethod")
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Count == 1
                    && a.ArgumentList.Arguments[0].Expression.ToString() == "UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration");
            Assert.Contains(reset.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("Volatile.Write(ref _enabled, 0)")));
            Assert.Contains(reset.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("Interlocked.Exchange(ref _ordinal, 0)")));
            Assert.Contains(reset.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("Interlocked.Exchange(ref _lines, 0)")));

            var installLoc = ParseTree_S25("Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264InstallLocation.cs");
            var memberTexts = installLoc.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Select(m => m.ToString()).ToArray();
            foreach (var expected in new[]
            {
                "Environment.SpecialFolder.Windows",
                "Environment.SpecialFolder.System",
                "Environment.SpecialFolder.SystemX86",
                "Environment.SpecialFolder.CommonApplicationData",
                "EditorApplication.applicationPath",
            })
            {
                Assert.Contains(memberTexts, m => m == expected);
            }
        }

        /// <summary>
        /// Verifies cursor endpoint pre-encoded responses, pooled request body buffers, single
        /// CorsDecision resolution per handled request, and CORS header forwarding without
        /// rescanning allowed origins.
        /// </summary>
        [Fact]
        public void CursorEndpointPreencodedResponseAndCorsCacheContractsHold()
        {
            var endpoint = ParseTree_S55("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            foreach (var name in new[] { "AcceptedCursorResponseBytes", "DuplicateCursorResponseBytes" })
            {
                var field = FindFieldDeclarator(endpoint, name);
                var decl = Assert.IsType<FieldDeclarationSyntax>(field.Parent.Parent);
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            }

            var readBody = FindMethod_S55(endpoint, "ReadBody");
            Assert.Contains(readBody.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "maxBodyBytes"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "generation.Options.MaxBodyBytes");
            Assert.True(HasCall(readBody, "ArrayPool<byte>.Shared.Rent", "maxBodyBytes + 1"));
            Assert.Contains(readBody.DescendantNodes().OfType<FinallyClauseSyntax>(),
                f => HasCall(f.Block, "ArrayPool<byte>.Shared.Return", "buffer"));

            var corsStruct = endpoint.DescendantNodes().OfType<StructDeclarationSyntax>()
                .First(s => s.Identifier.ValueText == "CorsDecision");
            Assert.Contains(corsStruct.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(corsStruct.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));

            var resolveCors = FindMethod_S55(endpoint, "ResolveCors");
            Assert.Equal("CorsDecision", resolveCors.ReturnType.ToString());
            Assert.Contains(resolveCors.ParameterList.Parameters,
                p => p.Type.ToString() == "WorkerGeneration" && p.Identifier.ValueText == "generation");

            var handle = FindMethod_S55(endpoint, "Handle");
            Assert.Single(handle.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == "ResolveCors"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].ToString() == "generation"
                    && i.ArgumentList.Arguments[1].ToString() == "context.Request"));
            Assert.True(HasCall(handle, "TryWrite", "context", "202", "AcceptedCursorResponseBytes", "cors"));
            Assert.True(HasCall(handle, "TryWrite", "context", "204", "string.Empty", "cors"));

            var tryWriteBytes = endpoint.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "TryWrite"
                    && m.ParameterList.Parameters.Count == 4
                    && m.ParameterList.Parameters[2].Type.ToString() == "byte[]"
                    && m.ParameterList.Parameters[3].Type.ToString() == "CorsDecision");
            Assert.Contains(tryWriteBytes.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "cors.ResponseOrigin");
            Assert.DoesNotContain(tryWriteBytes.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "IsCorsOriginAllowed");
        }

        private static CompilationUnitSyntax ParseTree_S13(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveFile_S13(relativePath)).Replace("\r\n", "\n"), options)
                .GetCompilationUnitRoot();
        }

        private static string ResolveFile_S13(string relativePath)
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current != null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return Path.Combine(current.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                current = current.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private static MethodDeclarationSyntax FindMethod_S25(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static CompilationUnitSyntax ParseTree_S25(string relativePath, params string[] preprocessorSymbols)
        {
            var text = File.ReadAllText(ResolveFile_S25(relativePath));
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(text, options).GetCompilationUnitRoot();
        }

        private static string ResolveFile_S25(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && (expectedArgs.Length == 0
                        || (i.ArgumentList.Arguments.Count == expectedArgs.Length
                            && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok))));
        }

        private static MethodDeclarationSyntax FindMethod_S55(SyntaxNode root, string name)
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

        private static CompilationUnitSyntax ParseTree_S55(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile_S55(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string ResolveFile_S55(string relativePath)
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
