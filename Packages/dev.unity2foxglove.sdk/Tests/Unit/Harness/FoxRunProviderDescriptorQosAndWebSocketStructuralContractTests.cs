// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, JSON, XML, and structured script contracts for the optional FoxRun R2FU Provider boundary, semantic descriptor metadata, point-cloud QoS sampling reuse, WebSocket send batching, and core smoke module caching.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for the optional FoxRun R2FU Provider boundary, descriptor
    /// semantic fields and registry diagnostics, point-cloud sampling reuse and LaserScan copy
    /// isolation, WebSocket send batching and monotonic clock scaling, and core smoke caching.
    /// </summary>
    public sealed class FoxRunProviderDescriptorQosAndWebSocketStructuralContractTests
    {
        private const string RuntimeTestsCsprojRelPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";

        /// <summary>
        /// Verifies one-way optional package dependency direction, same-GameObject Manager
        /// attachment, neutral registry lifecycle, typed-binding dispatch, and fail-closed
        /// rejection of untyped publish/subscribe routes.
        /// </summary>
        [Fact]
        public void R2fuTransportProviderBoundaryAndTypedBindingContractsHold()
        {
            using (var doc = JsonDocument.Parse(File.ReadAllText(ResolveFile("Packages/dev.unity2foxglove.ros2forunity/Runtime/Unity2Foxglove.Ros2ForUnity.asmdef"))))
            {
                var refs = doc.RootElement.GetProperty("references").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("Unity.FoxgloveSDK", refs);
            }

            var provider = ParseTree(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2TransportProvider.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var providerClass = provider.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxRunRos2TransportProvider");
            Assert.NotNull(providerClass.BaseList);
            Assert.Contains(providerClass.BaseList.Types, t => t.ToString() == "IFoxRunTransportProvider");
            Assert.Contains(provider.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "FoxRunRos2CustomPublisherHub");
            Assert.True(HasCall(provider, "GetComponent<FoxgloveManager>"));
            Assert.True(HasCall(provider, "_manager.RegisterFoxRunTransportProvider", "this"));
            Assert.True(HasCall(provider, "manager.UnregisterFoxRunTransportProvider", "this"));
            var onDisable = FindMethod(provider, "OnDisable");
            Assert.NotNull(onDisable.ExpressionBody);
            Assert.Equal("Detach()", onDisable.ExpressionBody.Expression.ToString());

            var providerStrings = GatherStringValues(provider);
            Assert.Contains("The R2FU Provider must share a GameObject with one FoxgloveManager.", providerStrings);
            Assert.Contains("R2FU routes are emitted as generated typed ROS2 bindings, not untyped byte payloads.", providerStrings);
            Assert.Contains("R2FU subscriptions are emitted as generated typed ROS2 bindings.", providerStrings);
            Assert.True(HasCallAnyArgs(provider, "FoxRunTransportPublishResult.Rejected"));
            Assert.True(HasCallAnyArgs(provider, "FoxRunTransportSubscribeResult.Rejected"));

            var binding = ParseTree(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2CustomPublisherBinding.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            Assert.Contains(binding.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "IFoxRunRos2NativePublisherBackend");
            Assert.True(HasCall(binding, "_backend.TryPublish", "token", "mapped"));
        }

        /// <summary>
        /// Verifies descriptor semantic fields, comparer keys, recoverable schema registration
        /// isolation, topic metadata emission, channel overwrite diagnostics, and csproj entry.
        /// </summary>
        [Fact]
        public void DescriptorSemanticFieldsRegistryAndChannelDiagnosticsContractsHold()
        {
            var writerStrings = GatherStringValues(ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationDescriptorJsonWriter.cs"));
            foreach (var key in new[] { "onlyIf", "onlyIfMemberKind", "isAggregateMember", "isStream", "jsonFieldName" })
                Assert.Contains(key, writerStrings);

            var comparer = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationDescriptorComparer.cs");
            Assert.Contains(comparer.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "member.CanonicalType");
            Assert.Contains("jsonFieldName", GatherStringValues(comparer));

            var schemaReg = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunSchemaInfoRegistry.cs");
            Assert.Contains(schemaReg.DescendantNodes().OfType<EventFieldDeclarationSyntax>(),
                e => e.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && e.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && e.Declaration.Variables.Any(v => v.Identifier.ValueText == "GeneratedSchemaRegistrationFailed"));
            Assert.NotNull(FindMethod(schemaReg, "IsRecoverableSchemaException"));

            var topicEmitter = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/TopicMetadataEmitter.cs");
            Assert.Contains(topicEmitter.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "field.CanonicalType");
            Assert.Contains(topicEmitter.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "field.JsonFieldName");

            var channelReg = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Registries/ChannelRegistry.cs");
            Assert.Contains(channelReg.DescendantNodes().OfType<EventFieldDeclarationSyntax>(),
                e => e.Declaration.Variables.Any(v => v.Identifier.ValueText == "ChannelOverwritten"));
            Assert.NotNull(FindMethod(channelReg, "IsConflictingDescriptor"));

            AssertRuntimeProjectIncludes("Phase163_22Validation.cs");
        }

        /// <summary>
        /// Verifies point-cloud layout early exit, reusable uniform sampling buffers, post-branch
        /// capacity sizing, source-layout reuse, capacity-hinted LaserScan copies, and csproj entry.
        /// </summary>
        [Fact]
        public void PointCloudSamplingReuseAndLaserScanCopyContractsHold()
        {
            var packed = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");
            var fromMethod = FindMethod(packed, "From");
            Assert.Contains(fromMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "layout.HasIntensity && layout.HasReflectivity && layout.HasRing && layout.HasTimeOffset"
                    && s.Statement.DescendantNodesAndSelf().OfType<BreakStatementSyntax>().Any());

            var qos = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Utilities/PointCloudQoS.cs");
            var buildUniform = qos.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "BuildUniformSampleIndices"
                    && m.ParameterList.Parameters.Count == 3);
            Assert.Contains(buildUniform.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            Assert.Contains(buildUniform.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("void", buildUniform.ReturnType.ToString());
            Assert.Equal("int", buildUniform.ParameterList.Parameters[0].Type?.ToString());
            Assert.Equal("sourceCount", buildUniform.ParameterList.Parameters[0].Identifier.ValueText);
            Assert.Equal("int", buildUniform.ParameterList.Parameters[1].Type?.ToString());
            Assert.Equal("targetCount", buildUniform.ParameterList.Parameters[1].Identifier.ValueText);
            Assert.Equal("List<int>", buildUniform.ParameterList.Parameters[2].Type?.ToString());
            Assert.Equal("indices", buildUniform.ParameterList.Parameters[2].Identifier.ValueText);
            Assert.True(HasCall(buildUniform, "indices.Clear"));

            var reducer = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudQoSReducer.cs");
            var uniformField = FindFieldDeclarator(reducer, "_uniformSampleIndices");
            var uniformDecl = Assert.IsType<FieldDeclarationSyntax>(uniformField.Parent.Parent);
            Assert.Contains(uniformDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(uniformDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(uniformDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("List<int>", uniformDecl.Declaration.Type.ToString());
            Assert.NotNull(uniformField.Initializer);
            Assert.Equal("new List<int>()", uniformField.Initializer.Value.ToString());

            var prepare = reducer.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "PrepareFrameForQoS"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.InternalKeyword)));
            Assert.True(HasCall(prepare, "PointCloudQoS.BuildUniformSampleIndices", "pointCount", "pointBudget", "_uniformSampleIndices"));
            Assert.True(HasCall(prepare, "PointCloudQoS.BuildUniformSampleIndices", "_voxelSampleIndices.Count", "pointBudget", "_uniformSampleIndices"));
            foreach (var capExpr in new[]
            {
                "Math.Min(_voxelSampleIndices.Count, pointBudget)",
                "Math.Min(pointCount, pointBudget)",
                "count",
            })
            {
                Assert.Contains(prepare.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "copy.Points.Capacity"
                        && a.Right.ToString() == capExpr);
            }

            Assert.Contains(prepare.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "packedLayout" && a.Right.ToString() == "sourceLayout");

            var laser = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Builders/LaserScanMessageBuilder.cs");
            var toMutable = FindMethod(laser, "ToMutableList");
            Assert.Contains(toMutable.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "List<double>"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 1
                    && o.ArgumentList.Arguments[0].ToString() == "values.Count");
            Assert.True(HasCall(toMutable, "list.Add", "values[i]"));

            AssertRuntimeProjectIncludes("Phase164_17Validation.cs");
        }

        /// <summary>
        /// Verifies bounded WebSocket send batching, deferred per-batch flush, maintained data-byte
        /// queue clearing, cached Stopwatch tick scaling, and runtime csproj inclusion.
        /// </summary>
        [Fact]
        public void WebSocketBatchSendQueueClearAndMonotonicClockContractsHold()
        {
            var connection = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsConnection.cs");
            var maxBatch = FindFieldDeclarator(connection, "MaxSendBatchFrames");
            var maxBatchDecl = Assert.IsType<FieldDeclarationSyntax>(maxBatch.Parent.Parent);
            Assert.Contains(maxBatchDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(maxBatchDecl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("int", maxBatchDecl.Declaration.Type.ToString());

            var sendBatch = FindFieldDeclarator(connection, "_sendBatch");
            var sendBatchDecl = Assert.IsType<FieldDeclarationSyntax>(sendBatch.Parent.Parent);
            Assert.Contains(sendBatchDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(sendBatchDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(sendBatchDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("List<QueuedFrame>", sendBatchDecl.Declaration.Type.ToString());

            var sendLoop = FindMethod(connection, "SendLoop");
            Assert.Contains(GatherCommentTrivia(sendLoop),
                c => c.IndexOf("_sendQueue.TryDequeue(out var nextFrame)", StringComparison.Ordinal) >= 0);
            Assert.True(HasCall(sendLoop, "_sendQueue.TryDequeueForSend", "out var nextFrame"));
            Assert.True(HasCall(sendLoop, "WriteFrameBatch", "_sendBatch"));

            var writeBatch = FindMethod(connection, "WriteFrameBatch");
            Assert.True(HasCall(writeBatch, "_stream.Flush"));
            Assert.True(HasCall(writeBatch, "WsFrameCodec.WriteFrame", "_stream", "frame.Opcode", "frame.Payload", "flush: false"));

            var codec = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsFrameCodec.cs");
            var entry = codec.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "WriteFrame" && m.ParameterList.Parameters.Count == 4);
            Assert.NotNull(entry.ExpressionBody);
            Assert.True(SyntaxFactory.AreEquivalent(
                entry.ExpressionBody.Expression,
                SyntaxFactory.ParseExpression("WriteFrame(stream, opcode, Array.Empty<byte>(), payload, flush)")));
            var writeFrame5 = codec.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "WriteFrame" && m.ParameterList.Parameters.Count == 5);
            Assert.Contains(writeFrame5.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "flush");

            var queue = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsSendQueue.cs");
            var dataBytes = FindFieldDeclarator(queue, "_dataQueuedBytes");
            var dataBytesDecl = Assert.IsType<FieldDeclarationSyntax>(dataBytes.Parent.Parent);
            Assert.Contains(dataBytesDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.DoesNotContain(dataBytesDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("int", dataBytesDecl.Declaration.Type.ToString());

            var clear = FindMethod(queue, "ClearDataFrames");
            Assert.Contains(clear.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "_queuedBytes"
                    && a.Right.ToString() == "_dataQueuedBytes");
            Assert.Contains(clear.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_dataQueuedBytes"
                    && a.Right.ToString() == "0");
            Assert.True(HasCall(clear, "_dataFrames.Clear"));

            Assert.NotNull(FindFieldDeclarator(connection, "StopwatchTicksPerMillisecond"));
            var monotonic = FindMethod(connection, "MonotonicMilliseconds");
            Assert.Contains(monotonic.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.DivideExpression)
                    && b.Left.ToString() == "Stopwatch.GetTimestamp()"
                    && b.Right.ToString() == "StopwatchTicksPerMillisecond");

            AssertRuntimeProjectIncludes("Phase164_5Validation.cs");
        }

        /// <summary>
        /// Verifies core smoke loader module and source caching, shared loader exclusion wiring in
        /// the missing-helper test, and runtime csproj inclusion.
        /// </summary>
        [Fact]
        public void CoreSmokeLoaderAndSourceCacheContractsHold()
        {
            var foundationLines = File.ReadAllLines(ResolveFile("Scripts/smoke/test_core_smoke_scripts/foundation.py"));
            Assert.Contains(foundationLines, l => l.Trim() == "_MODULE_CACHE = {}");
            Assert.Contains(foundationLines, l => l.Trim() == "_SOURCE_CACHE = {}");
            Assert.Contains(foundationLines, l => l.Trim() == "cached = _MODULE_CACHE.get(path)");
            Assert.Contains(foundationLines, l => l.Trim() == "sys.modules[name] = cached");
            Assert.Contains(foundationLines, l => l.Trim() == "_MODULE_CACHE[path] = module");
            Assert.Contains(foundationLines, l => l.Trim() == "def read_source(relative: str) -> str:");
            Assert.Contains(foundationLines, l => l.Trim() == "def read_repo_source(relative: str) -> str:");

            var testLines = File.ReadAllLines(ResolveFile("Scripts/smoke/test_core_smoke_scripts/phase110_fetch_tests.py"));
            Assert.Contains(testLines, l => l.IndexOf("load_smoke_module(", StringComparison.Ordinal) >= 0);
            Assert.Contains(testLines, l => l.IndexOf("include_sibling_path=False", StringComparison.Ordinal) >= 0);
            Assert.Contains(testLines, l => l.IndexOf("excluded_paths=(SMOKE / \"ros2\",)", StringComparison.Ordinal) >= 0);

            AssertRuntimeProjectIncludes("Phase164_41Validation.cs");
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

        private static List<string> GatherCommentTrivia(SyntaxNode root)
        {
            return root.DescendantTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                .Select(t => t.ToFullString())
                .ToList();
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
