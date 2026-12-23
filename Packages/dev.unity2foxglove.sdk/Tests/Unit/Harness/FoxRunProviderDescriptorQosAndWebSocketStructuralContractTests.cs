// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, JSON, XML, and structured script contracts for the optional FoxRun R2FU Provider boundary, semantic descriptor metadata, point-cloud QoS sampling reuse, WebSocket send batching, and core smoke module caching.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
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
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                        && a.Left.ToString() == "copy.Points.Capacity"
                        && a.Right.ToString() == capExpr);
            }

            Assert.Contains(prepare.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "packedLayout"
                    && a.Right.ToString() == "sourceLayout");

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
            var batchLoop = Assert.Single(sendLoop.DescendantNodes().OfType<WhileStatementSyntax>(),
                w => SyntaxFactory.AreEquivalent(
                    w.Condition,
                    SyntaxFactory.ParseExpression("_sendBatch.Count < MaxSendBatchFrames && _sendQueue.TryDequeueForSend(out var nextFrame)")));
            Assert.True(HasCall(batchLoop.Statement, "_sendBatch.Add", "nextFrame"));
            Assert.Contains(sendLoop.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.SpanStart > batchLoop.Span.End
                    && i.Expression.ToString() == "WriteFrameBatch"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].ToString() == "_sendBatch");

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
            var foundationPath = ResolveFile("Scripts/smoke/test_core_smoke_scripts/foundation.py");
            var testPath = ResolveFile("Scripts/smoke/test_core_smoke_scripts/phase110_fetch_tests.py");
            const string smokeCacheProbe = @"
import ast, pathlib, sys
foundation_tree = ast.parse(pathlib.Path(sys.argv[1]).read_text(encoding='utf-8'))
module_assigns = {
    (ast.unparse(n.targets[0]), ast.unparse(n.value))
    for n in foundation_tree.body
    if isinstance(n, ast.Assign) and len(n.targets) == 1
}
assert ('_MODULE_CACHE', '{}') in module_assigns, 'missing _MODULE_CACHE = {}'
assert ('_SOURCE_CACHE', '{}') in module_assigns, 'missing _SOURCE_CACHE = {}'
fns = {n.name: n for n in foundation_tree.body if isinstance(n, ast.FunctionDef)}
assert 'read_source' in fns and 'read_repo_source' in fns, 'missing read_source/read_repo_source'
loader_fn = fns['load_smoke_module']
loader_stmts = {ast.unparse(n) for n in ast.walk(loader_fn) if isinstance(n, ast.Assign)}
assert 'cached = _MODULE_CACHE.get(path)' in loader_stmts, 'missing cache lookup in load_smoke_module'
assert 'sys.modules[name] = cached' in loader_stmts, 'missing cache hit registration in load_smoke_module'
assert '_MODULE_CACHE[path] = module' in loader_stmts, 'missing cache store in load_smoke_module'

test_tree = ast.parse(pathlib.Path(sys.argv[2]).read_text(encoding='utf-8'))
target_fn = next(
    (
        n for n in ast.walk(test_tree)
        if isinstance(n, ast.FunctionDef)
        and n.name == 'test_phase110_import_does_not_exit_when_ros2_env_helper_is_missing'
    ),
    None,
)
assert target_fn is not None, 'missing test_phase110_import_does_not_exit_when_ros2_env_helper_is_missing'
calls = [
    n for n in ast.walk(target_fn)
    if isinstance(n, ast.Call)
    and isinstance(n.func, ast.Name)
    and n.func.id == 'load_smoke_module'
]
assert any(
    {kw.arg: ast.unparse(kw.value) for kw in c.keywords if kw.arg is not None}.get('include_sibling_path') == 'False'
    and {kw.arg: ast.unparse(kw.value) for kw in c.keywords if kw.arg is not None}.get('excluded_paths') == ""(SMOKE / 'ros2',)""
    for c in calls
), f'missing expected load_smoke_module exclusions inside target test function: {[ast.unparse(c) for c in calls]}'
print('OK')
";
            var (probeExit, probeOut, probeErr) = RunPythonProbe(smokeCacheProbe, foundationPath, testPath);
            Assert.True(
                probeExit == 0 && probeOut.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"Core smoke loader AST probe failed (exit={probeExit}): stdout={probeOut} stderr={probeErr}");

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

        private static (int ExitCode, string Stdout, string Stderr) RunPythonProbe(string code, params string[] scriptPaths)
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            (int ExitCode, string Stdout, string Stderr)? lastResult = null;
            Exception lastError = null;
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("-I");
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add(code);
                    foreach (var path in scriptPaths)
                        psi.ArgumentList.Add(path);
                    using var proc = Process.Start(psi);
                    if (proc == null)
                        continue;
                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(30000))
                    {
                        try { proc.Kill(entireProcessTree: true); } catch { }
                        Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                        return (-1, stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty,
                            "Timed out waiting for " + candidate);
                    }

                    Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                    var stdout = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty;
                    var stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
                    if (proc.ExitCode == 9009)
                    {
                        lastResult = (proc.ExitCode, stdout, stderr);
                        continue;
                    }

                    return (proc.ExitCode, stdout, stderr);
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            if (lastResult.HasValue)
                return lastResult.Value;
            throw new InvalidOperationException("Could not launch python/python3 for structural contract probe.", lastError);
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
