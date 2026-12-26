// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-B1d Roslyn AST, Python AST, TypeScript lexical, and registry contracts covering Phase 164-33 through Phase 164-48.

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// Verifies Plan 233-B1d Roslyn AST, Python AST, TypeScript lexical, and reflection registry contracts
    /// migrated from Phase 164-33 through Phase 164-48 runtime validations.
    /// </summary>
    public sealed class RuntimeTransformCursorAndCoreContractsTests
    {
        private const string TransformPublisherPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs";
        private const string CoordConverterPath = "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/CoordinateConverterFloat3.cs";
        private const string MazeBuilderPath = "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138MazeBuilder.cs";
        private const string LidarSchedulerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs";
        private const string Phase17Path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase17Validation.cs";
        private const string Phase16Path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase16Validation.cs";
        private const string CursorEndpointPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs";
        private const string RegistryPath = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs";
        private const string ReflectionHelpersPath = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationReflectionHelpers.cs";
        private const string SourceHelpersPath = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationSourceHelpers.cs";
        private const string SubscriptionRegistryPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Registries/SubscriptionRegistry.cs";
        private const string ClientPublishHandlerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionClientPublishHandler.cs";
        private const string GraphHandlerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionGraphHandler.cs";
        private const string McapReplayEnginePath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs";
        private const string ReplayPropertyCachePath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayPropertyCache.cs";
        private const string McapReaderIndexingTestsPath = "Packages/dev.unity2foxglove.sdk/Tests/Unit/Mcap/McapReaderIndexingTests.cs";
        private const string WsHandshakeHandlerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsHandshakeHandler.cs";
        private const string Phase50Path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase50Validation.cs";

        /// <summary>
        /// Verifies Phase 164-34 transform/maze, Phase 164-35 LiDAR crossings, and Phase 164-37 validation scan contracts.
        /// </summary>
        [Fact]
        public void Phase16434To16437TransformLidarAndValidationScanContractsHold()
        {
            var tfRoots = B1dTcParseAcrossProfiles(TransformPublisherPath);
            var updateMethods = B1dTcFindMethods(tfRoots, "Update");
            Assert.NotEmpty(updateMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(updateMethods, "CreateMessage",
                call => call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "unixNs", StringComparison.Ordinal));
            foreach (var method in updateMethods)
            {
                var gameObjNames = method.DescendantNodes()
                    .OfType<MemberAccessExpressionSyntax>()
                    .Where(m => string.Equals(m.Expression.ToString(), "gameObject", StringComparison.Ordinal)
                                && string.Equals(m.Name.Identifier.ValueText, "name", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(gameObjNames);
            }

            var createMsgMethods = tfRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "CreateMessage", StringComparison.Ordinal)
                            && m.ParameterList.Parameters.Count == 3)
                .ToArray();
            Assert.NotEmpty(createMsgMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(createMsgMethods, "ResolveTransform");

            var coordRoots = B1dTcParseAcrossProfiles(CoordConverterPath);
            var rigidMethods = B1dTcFindMethods(coordRoots, "RigidWorldToLocal");
            Assert.NotEmpty(rigidMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(rigidMethods, "inverse",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "math", StringComparison.Ordinal));

            var mazeRoots = B1dTcParseAcrossProfiles(MazeBuilderPath);
            var mazeBuildMethods = B1dTcFindMethods(mazeRoots, "Build");
            Assert.NotEmpty(mazeBuildMethods);
            foreach (var method in mazeBuildMethods)
            {
                var stackLoops = method.DescendantNodes()
                    .OfType<WhileStatementSyntax>()
                    .Where(w => SyntaxFactory.AreEquivalent(w.Condition, SyntaxFactory.ParseExpression("stack.Count > 0")))
                    .ToArray();
                Assert.NotEmpty(stackLoops);
                foreach (var loop in stackLoops)
                {
                    var perIterNeighbourLists = loop.Statement.DescendantNodes()
                        .OfType<VariableDeclaratorSyntax>()
                        .Where(v => string.Equals(v.Identifier.ValueText, "neighbours", StringComparison.Ordinal)
                                    && v.Initializer?.Value is ObjectCreationExpressionSyntax)
                        .ToArray();
                    Assert.Empty(perIterNeighbourLists);
                }
            }

            var schedRoots = B1dTcParseAcrossProfiles(LidarSchedulerPath);
            foreach (var root in schedRoots)
            {
                var listFields = root.DescendantNodes()
                    .OfType<FieldDeclarationSyntax>()
                    .Where(f => f.Declaration.Type is GenericNameSyntax gn
                                && string.Equals(gn.Identifier.ValueText, "List", StringComparison.Ordinal)
                                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_scanCrossings", StringComparison.Ordinal)))
                    .ToArray();
                Assert.Empty(listFields);

                var capThrows = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Where(t => t.ValueText.Contains("crossed more revolutions than the fixed crossing buffer supports", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(capThrows);
            }
            RoslynNegativeContractAssert.AssertNoInvocation(schedRoots, "Add",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_scanCrossings", StringComparison.Ordinal));

            var p17Roots = B1dTcParseAcrossProfiles(Phase17Path);
            RoslynNegativeContractAssert.AssertNoInvocation(p17Roots, "GetFiles",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Directory", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 3
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "dir", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax lit
                        && string.Equals(lit.Token.ValueText, "*", StringComparison.Ordinal)
                        && string.Equals(call.ArgumentList.Arguments[2].Expression.ToString(), "SearchOption.AllDirectories", StringComparison.Ordinal));

            var p16Roots = B1dTcParseAcrossProfiles(Phase16Path);
            var pyDocMethods = B1dTcFindMethods(p16Roots, "ValidatePythonDocstrings");
            Assert.NotEmpty(pyDocMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(pyDocMethods, "OrderBy");
        }

        /// <summary>
        /// Verifies Phase 164-38 cursor endpoint/extension and Phase 164-41/43 Python tooling fast-path contracts.
        /// </summary>
        [Fact]
        public void Phase16438To16443CursorExtensionAndPythonToolingContractsHold()
        {
            var cursorRoots = B1dTcParseAcrossProfiles(CursorEndpointPath);
            foreach (var root in cursorRoots)
            {
                var sharedReadBuf = root.DescendantNodes()
                    .OfType<VariableDeclaratorSyntax>()
                    .Where(v => string.Equals(v.Identifier.ValueText, "_readBodyBuffer", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(sharedReadBuf);
            }

            var corsMethods = B1dTcFindMethods(cursorRoots, "IsCorsOriginAllowed");
            Assert.NotEmpty(corsMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(corsMethods, "TrimEnd",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && ma.Expression is InvocationExpressionSyntax inner
                        && inner.Expression is MemberAccessExpressionSyntax innerMa
                        && string.Equals(innerMa.Expression.ToString(), "origin", StringComparison.Ordinal)
                        && string.Equals(innerMa.Name.Identifier.ValueText, "Trim", StringComparison.Ordinal));

            var tsReport = B1dRunPythonReport(B1dTcBuildTypeScriptProbeScript(useStdin: false));
            Assert.Contains("\"no_inline_headers\": true", tsReport, StringComparison.Ordinal);
            Assert.Contains("\"no_start_spread\": true", tsReport, StringComparison.Ordinal);
            Assert.Contains("\"no_end_spread\": true", tsReport, StringComparison.Ordinal);
            Assert.Contains("\"no_render_interval\": true", tsReport, StringComparison.Ordinal);

            var pyReport = B1dRunPythonReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + B1dBuildPythonFacadeAstHelpers()
                + "smoke_files = resolve_facade_files(root / 'Scripts/smoke/test_core_smoke_scripts.py')\n"
                + "fn_loader = find_unique_func(smoke_files, 'load_smoke_module', require_exported_in_all=True)\n"
                + "fn_p110 = find_unique_func(smoke_files, 'test_phase110_import_does_not_exit_when_ros2_env_helper_is_missing', require_exported_in_all=True)\n"
                + "def has_orig_path(fn):\n"
                + "    return any(isinstance(n, ast.Assign) and any(isinstance(t, ast.Name) and t.id == 'original_path' for t in n.targets) for n in ast.walk(fn))\n"
                + "def has_slice_restore(fn):\n"
                + "    return any(isinstance(n, ast.Assign) and any(isinstance(t, ast.Subscript) and qname(t.value) == 'sys.path' for t in n.targets) for n in ast.walk(fn))\n"
                + "def has_sys_path_listcomp(fn):\n"
                + "    return any(isinstance(n, ast.Assign) and any(qname(t) == 'sys.path' for t in n.targets) and isinstance(n.value, ast.ListComp) for n in ast.walk(fn))\n"
                + "fn_gen = find_unique_func([root / 'Scripts/schema/generate_ros2_msg_schema_catalog.py'], 'generate')\n"
                + "has_direct_write = any(\n"
                + "    isinstance(n, ast.Call) and qname(n.func) == 'output.write_text' for n in ast.walk(fn_gen))\n"
                + "print(json.dumps({\n"
                + "    'loader_clean': not has_orig_path(fn_loader) and not has_slice_restore(fn_loader),\n"
                + "    'p110_clean': not has_orig_path(fn_p110) and not has_sys_path_listcomp(fn_p110),\n"
                + "    'catalog_clean': not has_direct_write,\n"
                + "}))\n");
            Assert.Contains("\"loader_clean\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"p110_clean\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"catalog_clean\": true", pyReport, StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies Phase 164-44 registry index and Phase 164-46..48 session/replay/handshake optimization contracts.
        /// </summary>
        [Fact]
        public void Phase16444To16448RegistryIndexSessionReplayAndHandshakeContractsHold()
        {
            var regRoots = B1dTcParseAcrossProfiles(RegistryPath);
            var flagIndexFields = regRoots
                .SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .Where(f => string.Equals(f.Declaration.Type.ToString(), "IReadOnlyDictionary<string, PhaseValidationCase>", StringComparison.Ordinal)
                            && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "FlagIndex", StringComparison.Ordinal)))
                .ToArray();
            Assert.NotEmpty(flagIndexFields);
            Assert.Contains(regRoots.SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("flagIndex.TryAdd(flag, item)")));

            var findMethods = B1dTcFindMethods(regRoots, "Find");
            var findAllMethods = B1dTcFindMethods(regRoots, "FindAll");
            Assert.NotEmpty(findMethods);
            Assert.NotEmpty(findAllMethods);
            Assert.Contains(findMethods.SelectMany(m => m.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("FlagIndex.TryGetValue(arg, out var validation)")));
            RoslynNegativeContractAssert.AssertNoInvocation(findMethods, "FirstOrDefault",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "All", StringComparison.Ordinal));
            Assert.Contains(findAllMethods.SelectMany(m => m.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("FlagIndex.TryGetValue(arg, out var validation)")));
            Assert.Contains(findAllMethods.SelectMany(m => m.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()),
                o => SyntaxFactory.AreEquivalent(o, SyntaxFactory.ParseExpression("new HashSet<PhaseValidationCase>()")));
            RoslynNegativeContractAssert.AssertNoInvocation(findAllMethods, "Where",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "All", StringComparison.Ordinal));

            var reflRoots = B1dTcParseAcrossProfiles(ReflectionHelpersPath);
            RoslynNegativeContractAssert.AssertNoInvocation(reflRoots, "ContainsKey",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "TypeCache", StringComparison.Ordinal));
            foreach (var root in reflRoots)
            {
                var indexedReturns = root.DescendantNodes()
                    .OfType<ReturnStatementSyntax>()
                    .Where(ret => ret.Expression != null
                                  && SyntaxFactory.AreEquivalent(ret.Expression, SyntaxFactory.ParseExpression("TypeCache[fullName]")))
                    .ToArray();
                Assert.Empty(indexedReturns);
            }

            var srcHelperRoots = B1dTcParseAcrossProfiles(SourceHelpersPath);
            var readCamMethods = B1dTcFindMethods(srcHelperRoots, "ReadCameraPublisherSources");
            Assert.NotEmpty(readCamMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(readCamMethods, "Join",
                call => call.ArgumentList.Arguments.Count == 2
                        && call.ArgumentList.Arguments[1].Expression.ToString().Contains("File.ReadAllText", StringComparison.Ordinal));

            var subRegRoots = B1dTcParseAcrossProfiles(SubscriptionRegistryPath);
            var trySingle = subRegRoots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "TryAddSubscription", StringComparison.Ordinal) && m.ParameterList.Parameters.Count == 4)
                .ToArray();
            var addSingle = subRegRoots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "AddSubscription", StringComparison.Ordinal) && m.ParameterList.Parameters.Count == 3)
                .ToArray();
            Assert.NotEmpty(trySingle);
            Assert.NotEmpty(addSingle);
            foreach (var m in trySingle.Concat(addSingle))
                Assert.Empty(m.DescendantNodes().OfType<ImplicitArrayCreationExpressionSyntax>());

            var clientPubRoots = B1dTcParseAcrossProfiles(ClientPublishHandlerPath);
            var removeClientMethods = B1dTcFindMethods(clientPubRoots, "RemoveClient");
            Assert.NotEmpty(removeClientMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(removeClientMethods, "Where");
            RoslynNegativeContractAssert.AssertNoInvocation(removeClientMethods, "ToList");

            var graphRoots = B1dTcParseAcrossProfiles(GraphHandlerPath);
            var broadcastMethods = B1dTcFindMethods(graphRoots, "BroadcastUpdate");
            Assert.NotEmpty(broadcastMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(broadcastMethods, "GetSubscribers",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_graph", StringComparison.Ordinal));

            var replayRoots = B1dTcParseAcrossProfiles(McapReplayEnginePath);
            var tickMethods = replayRoots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "Tick", StringComparison.Ordinal) && m.ParameterList.Parameters.Count == 1)
                .ToArray();
            var snapMethods = B1dTcFindMethods(replayRoots, "Snapshot");
            Assert.NotEmpty(tickMethods);
            Assert.NotEmpty(snapMethods);
            foreach (var m in tickMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax g && string.Equals(g.Identifier.ValueText, "List", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), "McapMessage", StringComparison.Ordinal))));
            }
            foreach (var m in snapMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax g && string.Equals(g.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Count == 2
                                && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "ushort", StringComparison.Ordinal)
                                && string.Equals(g.TypeArgumentList.Arguments[1].ToString(), "McapMessage", StringComparison.Ordinal)));
            }

            var propCacheRoots = B1dTcParseAcrossProfiles(ReplayPropertyCachePath);
            var resolveMethods = B1dTcFindMethods(propCacheRoots, "Resolve");
            Assert.NotEmpty(resolveMethods);
            foreach (var m in resolveMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<LockStatementSyntax>()
                    .Where(l => string.Equals(l.Expression.ToString(), "Gate", StringComparison.Ordinal)));
            }
            foreach (var root in propCacheRoots)
            {
                Assert.Empty(root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax g && string.Equals(g.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Count == 2
                                && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "PropertyCacheKey", StringComparison.Ordinal)
                                && string.Equals(g.TypeArgumentList.Arguments[1].ToString(), "PropertyInfo", StringComparison.Ordinal)));
            }

            var facadeRoots = B1dTcParseAcrossProfiles(McapReaderIndexingTestsPath);
            foreach (var root in facadeRoots)
            {
                Assert.Empty(root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Where(t => t.ValueText.Contains("Decomposed/McapReaderIndexingTests", StringComparison.Ordinal)));
            }

            var wsHandshakeRoots = B1dTcParseAcrossProfiles(WsHandshakeHandlerPath);
            var acceptMethods = B1dTcFindMethods(wsHandshakeRoots, "ComputeAcceptKey");
            var selectMethods = B1dTcFindMethods(wsHandshakeRoots, "SelectSubprotocol");
            Assert.NotEmpty(acceptMethods);
            Assert.NotEmpty(selectMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(acceptMethods, "Create",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "SHA1", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(selectMethods, "Split");
            RoslynNegativeContractAssert.AssertNoInvocation(selectMethods, "Select");

            var p50Roots = B1dTcParseAcrossProfiles(Phase50Path);
            var sendRawMethods = B1dTcFindMethods(p50Roots, "SendRawHandshake");
            Assert.NotEmpty(sendRawMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(sendRawMethods, "Sleep",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Thread", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 1
                        && call.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                        && lit.Token.Value is int ms && ms == 50);
        }

        /// <summary>
        /// Verifies PhaseValidationRegistry wiring for Phase 164-33 through Phase 164-48.
        /// </summary>
        [Fact]
        public void Phase16433To16448RegistryWiringContractsHold()
        {
            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(entries);

            var expected = new[]
            {
                ("--phase164-33", "Phase164_33Validation.Validate"),
                ("--phase164-34", "Phase164_34Validation.Validate"),
                ("--phase164-35", "Phase164_35Validation.Validate"),
                ("--phase164-36", "Phase164_36Validation.Validate"),
                ("--phase164-37", "Phase164_37Validation.Validate"),
                ("--phase164-38", "Phase164_38Validation.Validate"),
                ("--phase164-41", "Phase164_41Validation.Validate"),
                ("--phase164-42", "Phase164_42Validation.Validate"),
                ("--phase164-43", "Phase164_43Validation.Validate"),
                ("--phase164-44", "Phase164_44Validation.Validate"),
                ("--phase164-46", "Phase164_46Validation.Validate"),
                ("--phase164-47", "Phase164_47Validation.Validate"),
                ("--phase164-48", "Phase164_48Validation.Validate"),
            };

            foreach (var item in expected)
            {
                var entry = PhaseRegistryReflectionContract.RequireFlagEntry(entries, item.Item1);
                Assert.Equal("Ci", entry.Kind);
                Assert.Equal(item.Item2, entry.TargetMethodExpression);
            }
        }

        /// <summary>
        /// Verifies the TypeScript cursor probe skips braces in strings, templates, and regexes and fails closed on ambiguity or truncation.
        /// </summary>
        [Fact]
        public void TypeScriptCursorProbeHandlesBracesInStringsAndFailsClosed()
        {
            const string validTail =
                "export function buildFollowPayload(a: number): CursorPayload & { sequence: number } {\n"
                + "  return { startTime, endTime };\n"
                + "}\n"
                + "context.onRender = (renderState, done) => {\n"
                + "  done();\n"
                + "};\n";

            var cleanSource =
                "export async function sendCursor(token: string): Promise<SendStatus> {\n"
                + "  const headers: Record<string, string> = token.length > 0 ? { \"Content-Type\": \"application/json\" } : NO_TOKEN_HEADERS;\n"
                + "  return headers;\n"
                + "}\n" + validTail;
            var cleanReport = B1dRunPythonReport(B1dTcBuildTypeScriptProbeScript(useStdin: true), stdinText: cleanSource);
            Assert.Contains("\"no_inline_headers\": true", cleanReport, StringComparison.Ordinal);
            Assert.Contains("\"no_start_spread\": true", cleanReport, StringComparison.Ordinal);
            Assert.Contains("\"no_end_spread\": true", cleanReport, StringComparison.Ordinal);
            Assert.Contains("\"no_render_interval\": true", cleanReport, StringComparison.Ordinal);

            var braceInStringRegression =
                "export async function sendCursor(token: string): Promise<SendStatus> {\n"
                + "  const decoy = \"}\";\n"
                + "  const headers: Record<string, string> = { \"Content-Type\": \"application/json\" };\n"
                + "  return decoy;\n"
                + "}\n" + validTail;
            var braceInStringReport = B1dRunPythonReport(B1dTcBuildTypeScriptProbeScript(useStdin: true), stdinText: braceInStringRegression);
            Assert.Contains("\"no_inline_headers\": false", braceInStringReport, StringComparison.Ordinal);

            var braceInTemplateAndRegexRegression =
                "export async function sendCursor(token: string): Promise<SendStatus> {\n"
                + "  const tpl = `a } ${token}`;\n"
                + "  if (token) /}/.test(tpl);\n"
                + "  const headers = { \"Content-Type\": \"application/json\", };\n"
                + "  return headers;\n"
                + "}\n" + validTail;
            var tplReport = B1dRunPythonReport(B1dTcBuildTypeScriptProbeScript(useStdin: true), stdinText: braceInTemplateAndRegexRegression);
            Assert.Contains("\"no_inline_headers\": false", tplReport, StringComparison.Ordinal);

            var validPostfixDivision =
                "export async function sendCursor(token: string): Promise<SendStatus> {\n"
                + "  let count = 8;\n"
                + "  const average = count++ / 2;\n"
                + "  const decremented = count-- / 2;\n"
                + "  const asserted = token.length! / 2;\n"
                + "  return average + decremented + asserted > 0 ? NO_TOKEN_HEADERS : NO_TOKEN_HEADERS;\n"
                + "}\n" + validTail;
            var validPostfixReport = B1dRunPythonReport(B1dTcBuildTypeScriptProbeScript(useStdin: true), stdinText: validPostfixDivision);
            Assert.Contains("\"no_inline_headers\": true", validPostfixReport, StringComparison.Ordinal);
            Assert.Contains("\"no_render_interval\": true", validPostfixReport, StringComparison.Ordinal);

            var postfixIncrementBypassRegression =
                "export async function sendCursor(): Promise<void> {}\n"
                + "export function buildFollowPayload(): { a: number } { return { a: 1 }; }\n"
                + "context.onRender = (renderState, done) => {\n"
                + "  let n = 1;\n"
                + "  const ratio = n++ / 2; const minIntervalMs = 1000 / state.maxHz;\n"
                + "  done();\n"
                + "};\n";
            var postfixIncReport = B1dRunPythonReport(B1dTcBuildTypeScriptProbeScript(useStdin: true), stdinText: postfixIncrementBypassRegression);
            Assert.Contains("\"no_render_interval\": false", postfixIncReport, StringComparison.Ordinal);

            var postfixDecrementBypassRegression =
                "export async function sendCursor(): Promise<void> {}\n"
                + "export function buildFollowPayload(): { a: number } { return { a: 1 }; }\n"
                + "context.onRender = (renderState, done) => {\n"
                + "  let n = 2;\n"
                + "  const ratio = n-- / 2; const minIntervalMs = 1000 / state.maxHz;\n"
                + "  done();\n"
                + "};\n";
            var postfixDecReport = B1dRunPythonReport(B1dTcBuildTypeScriptProbeScript(useStdin: true), stdinText: postfixDecrementBypassRegression);
            Assert.Contains("\"no_render_interval\": false", postfixDecReport, StringComparison.Ordinal);

            var postfixNonNullBypassRegression =
                "export async function sendCursor(): Promise<void> {}\n"
                + "export function buildFollowPayload(): { a: number } { return { a: 1 }; }\n"
                + "context.onRender = (renderState, done) => {\n"
                + "  const ratio = value! / 2; const minIntervalMs = 1000 / state.maxHz;\n"
                + "  done();\n"
                + "};\n";
            var postfixNonNullReport = B1dRunPythonReport(B1dTcBuildTypeScriptProbeScript(useStdin: true), stdinText: postfixNonNullBypassRegression);
            Assert.Contains("\"no_render_interval\": false", postfixNonNullReport, StringComparison.Ordinal);

            var prefixBangRegexRegression =
                "export async function sendCursor(): Promise<void> {}\n"
                + "export function buildFollowPayload(): { a: number } { return { a: 1 }; }\n"
                + "context.onRender = (renderState, done) => {\n"
                + "  if (!/}/.test('x')) { const minIntervalMs = 1000 / state.maxHz; }\n"
                + "  done();\n"
                + "};\n";
            var prefixBangReport = B1dRunPythonReport(B1dTcBuildTypeScriptProbeScript(useStdin: true), stdinText: prefixBangRegexRegression);
            Assert.Contains("\"no_render_interval\": false", prefixBangReport, StringComparison.Ordinal);

            var duplicateDefinition =
                "export async function sendCursor(): Promise<void> {}\n"
                + "export async function sendCursor(): Promise<void> {}\n" + validTail;
            Assert.Throws<InvalidOperationException>(() =>
                B1dRunPythonReport(B1dTcBuildTypeScriptProbeScript(useStdin: true), stdinText: duplicateDefinition));

            var unterminatedBlock =
                "export async function sendCursor(): Promise<void> {\n  const x = 1;\n";
            Assert.Throws<InvalidOperationException>(() =>
                B1dRunPythonReport(B1dTcBuildTypeScriptProbeScript(useStdin: true), stdinText: unterminatedBlock));
        }

        /// <summary>
        /// Verifies the Python AST facade resolver rejects shadowed duplicate definitions, unimported decoy modules, and unexported symbols.
        /// </summary>
        [Fact]
        public void PythonFacadeAstProbeRejectsDuplicateAndUnexportedDefinitions()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "u2f-b1d-pyast-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var duplicateWaitFile = Path.Combine(tempRoot, "dup_wait.py");
                File.WriteAllText(duplicateWaitFile,
                    "import time\n"
                    + "def wait_for_subscription(remaining):\n"
                    + "    time.sleep(min(2.0, remaining))\n"
                    + "def wait_for_subscription(remaining):\n"
                    + "    time.sleep(2)\n");

                var checkDupScript =
                    "import ast, json, pathlib, sys\n"
                    + "root = pathlib.Path(sys.argv[1])\n"
                    + B1dBuildPythonFacadeAstHelpers()
                    + "fn = find_unique_func([root / 'dup_wait.py'], 'wait_for_subscription')\n"
                    + "print(json.dumps({'ok': fn is not None}))\n";
                Assert.Throws<InvalidOperationException>(() =>
                    B1dRunPythonReport(checkDupScript, rootOverride: tempRoot));

                var pkgDir = Path.Combine(tempRoot, "my_facade");
                Directory.CreateDirectory(pkgDir);
                File.WriteAllText(Path.Combine(tempRoot, "my_facade.py"),
                    "from my_facade import *\n");
                File.WriteAllText(Path.Combine(pkgDir, "__init__.py"),
                    "from . import exported_mod as _m0\n");
                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "__all__ = ['check_text_boundaries']\n"
                    + "def check_text_boundaries():\n"
                    + "    return True\n");
                File.WriteAllText(Path.Combine(pkgDir, "unimported_decoy.py"),
                    "__all__ = ['check_text_boundaries']\n"
                    + "def check_text_boundaries():\n"
                    + "    combined = 'bad'\n");

                var facadeScript =
                    "import ast, json, pathlib, sys\n"
                    + "root = pathlib.Path(sys.argv[1])\n"
                    + B1dBuildPythonFacadeAstHelpers()
                    + "files = resolve_facade_files(root / 'my_facade.py')\n"
                    + "fn = find_unique_func(files, 'check_text_boundaries', require_exported_in_all=True)\n"
                    + "print(json.dumps({'name': fn.name, 'file_count': len(files)}))\n";
                var cleanFacadeReport = B1dRunPythonReport(facadeScript, rootOverride: tempRoot);
                Assert.Contains("\"name\": \"check_text_boundaries\"", cleanFacadeReport, StringComparison.Ordinal);

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "__all__ = ['other_fn']\n"
                    + "def check_text_boundaries():\n"
                    + "    return True\n");
                Assert.Throws<InvalidOperationException>(() =>
                    B1dRunPythonReport(facadeScript, rootOverride: tempRoot));

                File.WriteAllText(Path.Combine(pkgDir, "exported_mod.py"),
                    "__all__ = ['other_fn']\n"
                    + "def other_fn():\n"
                    + "    return True\n");
                Assert.Throws<InvalidOperationException>(() =>
                    B1dRunPythonReport(facadeScript, rootOverride: tempRoot));
            }
            finally
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }

        internal static string B1dBuildPythonFacadeAstHelpers()
        {
            return "def qname(n):\n"
                + "    if isinstance(n, ast.Name): return n.id\n"
                + "    if isinstance(n, ast.Attribute):\n"
                + "        p = qname(n.value)\n"
                + "        return (p + '.' + n.attr) if p else n.attr\n"
                + "    return ''\n"
                + "def resolve_facade_files(facade_path):\n"
                + "    facade_path = pathlib.Path(facade_path)\n"
                + "    tree = ast.parse(facade_path.read_text(encoding='utf-8'), filename=str(facade_path))\n"
                + "    pkg_name = facade_path.stem\n"
                + "    pkg_dir = facade_path.with_suffix('')\n"
                + "    init_path = pkg_dir / '__init__.py'\n"
                + "    imports_pkg = any(\n"
                + "        isinstance(node, ast.ImportFrom) and node.module == pkg_name\n"
                + "        for node in ast.walk(tree))\n"
                + "    if not (imports_pkg and init_path.is_file()):\n"
                + "        return [facade_path]\n"
                + "    init_tree = ast.parse(init_path.read_text(encoding='utf-8'), filename=str(init_path))\n"
                + "    resolved = [facade_path, init_path]\n"
                + "    seen = {facade_path.resolve(), init_path.resolve()}\n"
                + "    for node in ast.walk(init_tree):\n"
                + "        if isinstance(node, ast.ImportFrom) and node.level == 1:\n"
                + "            if node.module is None:\n"
                + "                for alias in node.names:\n"
                + "                    if alias.name == '*': raise ValueError(f'wildcard import in {init_path}')\n"
                + "                    cand = pkg_dir / (alias.name + '.py')\n"
                + "                    if not cand.is_file(): raise ValueError(f'missing imported module {cand}')\n"
                + "                    rc = cand.resolve()\n"
                + "                    if rc not in seen: seen.add(rc); resolved.append(cand)\n"
                + "            else:\n"
                + "                cand = pkg_dir / (node.module.split('.')[0] + '.py')\n"
                + "                if not cand.is_file(): raise ValueError(f'missing imported module {cand}')\n"
                + "                rc = cand.resolve()\n"
                + "                if rc not in seen: seen.add(rc); resolved.append(cand)\n"
                + "    return resolved\n"
                + "def _extract_all_exports(tree):\n"
                + "    for stmt in tree.body:\n"
                + "        if isinstance(stmt, ast.Assign) and any(isinstance(t, ast.Name) and t.id == '__all__' for t in stmt.targets):\n"
                + "            if isinstance(stmt.value, (ast.List, ast.Tuple, ast.Set)) and all(isinstance(e, ast.Constant) and isinstance(e.value, str) for e in stmt.value.elts):\n"
                + "                return {e.value for e in stmt.value.elts}\n"
                + "    return None\n"
                + "def find_unique_func(paths, name, require_exported_in_all=False):\n"
                + "    matches = []\n"
                + "    for p in paths:\n"
                + "        tree = ast.parse(p.read_text(encoding='utf-8'), filename=str(p))\n"
                + "        exports = _extract_all_exports(tree) if require_exported_in_all else None\n"
                + "        parent_map = {}\n"
                + "        for parent in ast.walk(tree):\n"
                + "            for child in ast.iter_child_nodes(parent):\n"
                + "                parent_map[child] = parent\n"
                + "        for n in ast.walk(tree):\n"
                + "            if isinstance(n, (ast.FunctionDef, ast.AsyncFunctionDef)) and n.name == name:\n"
                + "                enclosing = parent_map.get(n)\n"
                + "                export_symbol = enclosing.name if isinstance(enclosing, ast.ClassDef) else name\n"
                + "                matches.append((p, n, exports, export_symbol))\n"
                + "    if len(matches) != 1:\n"
                + "        raise ValueError(f'expected unique function {name}, found {len(matches)} across {[str(p) for p, _, _, _ in matches]}')\n"
                + "    p, fn, exports, export_symbol = matches[0]\n"
                + "    if require_exported_in_all and exports is not None and export_symbol not in exports:\n"
                + "        raise ValueError(f'symbol {export_symbol} for {name} in {p} is not exported via __all__')\n"
                + "    return fn\n";
        }

        private static string B1dTcBuildTypeScriptProbeScript(bool useStdin)
        {
            var sourceExpr = useStdin
                ? "src = sys.stdin.read().replace('\\r\\n', '\\n')\n"
                : "root = pathlib.Path(sys.argv[1])\n"
                  + "src = '\\n'.join(p.read_text(encoding='utf-8').replace('\\r\\n', '\\n') for p in sorted((root / 'Tools/foxglove-extensions/unity-cursor-bridge/src').rglob('*.ts')))\n";

            return "import json, pathlib, sys\n"
                + sourceExpr
                + "REGEX_PRECEDING_KW = {'return', 'case', 'throw', 'typeof', 'void', 'delete', 'in', 'instanceof', 'of', 'new', 'yield', 'await', 'else', 'do'}\n"
                + "CONTROL_KW = {'if', 'while', 'for', 'with'}\n"
                + "def tokenize_ts(s):\n"
                + "    toks, i, n = [], 0, len(s)\n"
                + "    brace_depth = 0\n"
                + "    tpl_depths = []\n"
                + "    paren_stack = []\n"
                + "    can_regex = True\n"
                + "    def read_tpl_chunk(idx):\n"
                + "        buf = []\n"
                + "        while idx < n:\n"
                + "            ch = s[idx]\n"
                + "            if ch == '\\\\':\n"
                + "                if idx + 1 >= n: raise ValueError('unterminated template escape')\n"
                + "                buf.append(s[idx:idx+2]); idx += 2; continue\n"
                + "            if ch == '`':\n"
                + "                toks.append(('str', ''.join(buf)))\n"
                + "                return idx + 1, False\n"
                + "            if ch == '$' and idx + 1 < n and s[idx + 1] == '{':\n"
                + "                toks.append(('str', ''.join(buf)))\n"
                + "                return idx + 2, True\n"
                + "            buf.append(ch); idx += 1\n"
                + "        raise ValueError('unterminated template literal')\n"
                + "    while i < n:\n"
                + "        c = s[i]\n"
                + "        nxt = s[i+1] if i+1 < n else ''\n"
                + "        if c.isspace(): i += 1; continue\n"
                + "        if c == '/' and nxt == '/':\n"
                + "            i += 2\n"
                + "            while i < n and s[i] != '\\n': i += 1\n"
                + "            continue\n"
                + "        if c == '/' and nxt == '*':\n"
                + "            end = s.find('*/', i + 2)\n"
                + "            if end < 0: raise ValueError('unterminated block comment')\n"
                + "            i = end + 2; continue\n"
                + "        if c in ('\"', \"'\"):\n"
                + "            q = c; i += 1; buf = []\n"
                + "            while i < n and s[i] != q:\n"
                + "                if s[i] == '\\n': raise ValueError('unterminated string literal')\n"
                + "                if s[i] == '\\\\':\n"
                + "                    if i + 1 >= n: raise ValueError('unterminated string escape')\n"
                + "                    buf.append(s[i+1]); i += 2\n"
                + "                else:\n"
                + "                    buf.append(s[i]); i += 1\n"
                + "            if i >= n: raise ValueError('unterminated string literal')\n"
                + "            toks.append(('str', ''.join(buf))); i += 1; can_regex = False; continue\n"
                + "        if c == '`':\n"
                + "            i, opened_expr = read_tpl_chunk(i + 1)\n"
                + "            if opened_expr:\n"
                + "                tpl_depths.append(brace_depth)\n"
                + "                brace_depth += 1\n"
                + "                can_regex = True\n"
                + "            else:\n"
                + "                can_regex = False\n"
                + "            continue\n"
                + "        if c == '/' and can_regex:\n"
                + "            i += 1; in_cls = False; closed = False\n"
                + "            while i < n:\n"
                + "                rc = s[i]\n"
                + "                if rc == '\\n': raise ValueError('unterminated regex literal')\n"
                + "                if rc == '\\\\':\n"
                + "                    if i + 1 >= n: raise ValueError('unterminated regex escape')\n"
                + "                    i += 2; continue\n"
                + "                if rc == '[': in_cls = True; i += 1; continue\n"
                + "                if rc == ']': in_cls = False; i += 1; continue\n"
                + "                if rc == '/' and not in_cls:\n"
                + "                    i += 1; closed = True; break\n"
                + "                i += 1\n"
                + "            if not closed: raise ValueError('unterminated regex literal')\n"
                + "            while i < n and (s[i].isalpha() or s[i] == '_'): i += 1\n"
                + "            toks.append(('regex', '/.../')); can_regex = False; continue\n"
                + "        if c == '/' and nxt == '=':\n"
                + "            toks.append(('op', '/=')); i += 2; can_regex = True; continue\n"
                + "        if (c == '+' and nxt == '+') or (c == '-' and nxt == '-'):\n"
                + "            toks.append(('op', c + nxt)); i += 2; continue\n"
                + "        if c == '!' and s[i:i+3] == '!==':\n"
                + "            toks.append(('op', '!==')); i += 3; can_regex = True; continue\n"
                + "        if c == '!' and nxt == '=':\n"
                + "            toks.append(('op', '!=')); i += 2; can_regex = True; continue\n"
                + "        if c == '!':\n"
                + "            toks.append(('punct', '!')); i += 1; continue\n"
                + "        if c == '?' and nxt == '.':\n"
                + "            toks.append(('op', '?.')); i += 2; can_regex = True; continue\n"
                + "        if c == '.' and s[i:i+3] == '...':\n"
                + "            toks.append(('op', '...')); i += 3; can_regex = True; continue\n"
                + "        if c == '=' and nxt == '>':\n"
                + "            toks.append(('op', '=>')); i += 2; can_regex = True; continue\n"
                + "        if c.isalpha() or c in ('_', '$'):\n"
                + "            st = i; i += 1\n"
                + "            while i < n and (s[i].isalnum() or s[i] in ('_', '$')): i += 1\n"
                + "            w = s[st:i]\n"
                + "            prev_is_dot = bool(toks) and toks[-1] in (('punct', '.'), ('op', '?.'))\n"
                + "            toks.append(('ident', w))\n"
                + "            can_regex = (not prev_is_dot) and (w in REGEX_PRECEDING_KW)\n"
                + "            continue\n"
                + "        if c.isdigit():\n"
                + "            st = i; i += 1\n"
                + "            while i < n and (s[i].isalnum() or s[i] in ('_', '.')):\n"
                + "                if s[i] in ('e', 'E') and i + 1 < n and s[i+1] in ('+', '-'):\n"
                + "                    i += 2; continue\n"
                + "                i += 1\n"
                + "            toks.append(('num', s[st:i])); can_regex = False; continue\n"
                + "        if c == '{':\n"
                + "            brace_depth += 1; toks.append(('punct', '{')); i += 1; can_regex = True; continue\n"
                + "        if c == '}':\n"
                + "            if tpl_depths and brace_depth - 1 == tpl_depths[-1]:\n"
                + "                tpl_depths.pop(); brace_depth -= 1\n"
                + "                i, opened_expr = read_tpl_chunk(i + 1)\n"
                + "                if opened_expr:\n"
                + "                    tpl_depths.append(brace_depth); brace_depth += 1; can_regex = True\n"
                + "                else:\n"
                + "                    can_regex = False\n"
                + "                continue\n"
                + "            brace_depth -= 1; toks.append(('punct', '}')); i += 1; can_regex = True; continue\n"
                + "        if c == '(':\n"
                + "            prev = toks[-1] if toks else ('', '')\n"
                + "            paren_stack.append(prev[0] == 'ident' and prev[1] in CONTROL_KW)\n"
                + "            toks.append(('punct', '(')); i += 1; can_regex = True; continue\n"
                + "        if c == ')':\n"
                + "            is_ctrl = paren_stack.pop() if paren_stack else False\n"
                + "            toks.append(('punct', ')')); i += 1; can_regex = is_ctrl; continue\n"
                + "        if c == ']':\n"
                + "            toks.append(('punct', ']')); i += 1; can_regex = False; continue\n"
                + "        toks.append(('punct', c)); i += 1; can_regex = True\n"
                + "    if tpl_depths: raise ValueError('unterminated template interpolation')\n"
                + "    return toks\n"
                + "def match_balanced(toks, open_idx, op, cl):\n"
                + "    if open_idx >= len(toks) or toks[open_idx] != ('punct', op):\n"
                + "        raise ValueError('expected ' + op)\n"
                + "    depth, j = 0, open_idx\n"
                + "    while j < len(toks):\n"
                + "        if toks[j] == ('punct', op): depth += 1\n"
                + "        elif toks[j] == ('punct', cl):\n"
                + "            depth -= 1\n"
                + "            if depth == 0: return j\n"
                + "        j += 1\n"
                + "    raise ValueError('unterminated ' + op + cl)\n"
                + "def extract_unique_function_body(toks, sig):\n"
                + "    matches = []\n"
                + "    m = len(sig)\n"
                + "    for idx in range(len(toks) - m):\n"
                + "        if toks[idx:idx+m] == sig and toks[idx+m] == ('punct', '('):\n"
                + "            end_p = match_balanced(toks, idx + m, '(', ')')\n"
                + "            k = end_p + 1\n"
                + "            expect_type = False\n"
                + "            body = None\n"
                + "            while k < len(toks):\n"
                + "                tk = toks[k]\n"
                + "                if tk == ('punct', '{'):\n"
                + "                    end_b = match_balanced(toks, k, '{', '}')\n"
                + "                    if not expect_type:\n"
                + "                        body = toks[k:end_b+1]; break\n"
                + "                    k = end_b + 1; expect_type = False; continue\n"
                + "                if tk == ('punct', '<'):\n"
                + "                    k = match_balanced(toks, k, '<', '>') + 1; expect_type = False; continue\n"
                + "                if tk == ('punct', '('):\n"
                + "                    k = match_balanced(toks, k, '(', ')') + 1; expect_type = False; continue\n"
                + "                if tk in (('punct', ':'), ('punct', '&'), ('punct', '|')):\n"
                + "                    expect_type = True; k += 1; continue\n"
                + "                if tk == ('punct', ';'): break\n"
                + "                expect_type = False; k += 1\n"
                + "            if body is None: raise ValueError('missing body for ' + str(sig))\n"
                + "            matches.append(body)\n"
                + "    if len(matches) != 1: raise ValueError(f'expected unique {sig}, found {len(matches)}')\n"
                + "    return matches[0]\n"
                + "def extract_unique_on_render_body(toks):\n"
                + "    sig = [('ident', 'context'), ('punct', '.'), ('ident', 'onRender'), ('punct', '='), ('punct', '(')]\n"
                + "    matches = []\n"
                + "    for idx in range(len(toks) - len(sig)):\n"
                + "        if toks[idx:idx+len(sig)] == sig:\n"
                + "            end_p = match_balanced(toks, idx + len(sig) - 1, '(', ')')\n"
                + "            k = end_p + 1\n"
                + "            if k < len(toks) and toks[k] == ('op', '=>') and k + 1 < len(toks) and toks[k + 1] == ('punct', '{'):\n"
                + "                end_b = match_balanced(toks, k + 1, '{', '}')\n"
                + "                matches.append(toks[k+1:end_b+1])\n"
                + "            else:\n"
                + "                raise ValueError('unsupported context.onRender handler form')\n"
                + "    if len(matches) != 1: raise ValueError(f'expected unique context.onRender, found {len(matches)}')\n"
                + "    return matches[0]\n"
                + "def extract_unique_return_obj(fn_toks):\n"
                + "    matches = []\n"
                + "    for idx in range(len(fn_toks) - 1):\n"
                + "        if fn_toks[idx] == ('ident', 'return') and fn_toks[idx + 1] == ('punct', '{'):\n"
                + "            end_b = match_balanced(fn_toks, idx + 1, '{', '}')\n"
                + "            matches.append(fn_toks[idx+1:end_b+1])\n"
                + "    if len(matches) != 1: raise ValueError(f'expected unique return object, found {len(matches)}')\n"
                + "    return matches[0]\n"
                + "def has_inline_headers_alloc(fn_toks):\n"
                + "    for idx in range(len(fn_toks)):\n"
                + "        if fn_toks[idx] == ('ident', 'headers'):\n"
                + "            k = idx + 1\n"
                + "            if k < len(fn_toks) and fn_toks[k] == ('punct', ':'):\n"
                + "                k += 1\n"
                + "                while k < len(fn_toks) and fn_toks[k] not in (('punct', '='), ('punct', ';')):\n"
                + "                    if fn_toks[k] == ('punct', '<'): k = match_balanced(fn_toks, k, '<', '>') + 1\n"
                + "                    else: k += 1\n"
                + "            if k + 1 < len(fn_toks) and fn_toks[k] == ('punct', '=') and fn_toks[k + 1] == ('punct', '{'):\n"
                + "                end_b = match_balanced(fn_toks, k + 1, '{', '}')\n"
                + "                inner = fn_toks[k+2:end_b]\n"
                + "                if inner and inner[-1] == ('punct', ','): inner = inner[:-1]\n"
                + "                if inner == [('str', 'Content-Type'), ('punct', ':'), ('str', 'application/json')]:\n"
                + "                    return True\n"
                + "    return False\n"
                + "def has_seq(toks, seq):\n"
                + "    m = len(seq)\n"
                + "    return any(toks[idx:idx+m] == seq for idx in range(len(toks) - m + 1))\n"
                + "toks = tokenize_ts(src)\n"
                + "send_cursor = extract_unique_function_body(toks, [('ident', 'async'), ('ident', 'function'), ('ident', 'sendCursor')])\n"
                + "follow = extract_unique_function_body(toks, [('ident', 'function'), ('ident', 'buildFollowPayload')])\n"
                + "on_render = extract_unique_on_render_body(toks)\n"
                + "ret_obj = extract_unique_return_obj(follow)\n"
                + "print(json.dumps({\n"
                + "    'no_inline_headers': not has_inline_headers_alloc(send_cursor),\n"
                + "    'no_start_spread': not has_seq(ret_obj, [('op', '...'), ('ident', 'startTime')]),\n"
                + "    'no_end_spread': not has_seq(ret_obj, [('op', '...'), ('ident', 'endTime')]),\n"
                + "    'no_render_interval': not has_seq(on_render, [('ident', 'const'), ('ident', 'minIntervalMs'), ('punct', '='), ('num', '1000'), ('punct', '/'), ('ident', 'state'), ('punct', '.'), ('ident', 'maxHz')]),\n"
                + "}))\n";
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1dTcParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var files = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var decomposedDir = Path.Combine(Path.GetDirectoryName(fullPath), "Decomposed", Path.GetFileNameWithoutExtension(fullPath));
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }

            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static MethodDeclarationSyntax[] B1dTcFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        internal static string B1dRunPythonReport(string script, int timeoutMs = 30000, string stdinText = null, string rootOverride = null)
        {
            var repoRoot = rootOverride ?? RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = B1dLocatePythonExecutable();
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardInput = stdinText != null,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);

            using (var proc = Process.Start(psi))
            {
                if (proc == null)
                    throw new InvalidOperationException("Failed to start Python interpreter for probe.");
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (stdinText != null)
                {
                    proc.StandardInput.Write(stdinText);
                    proc.StandardInput.Close();
                }
                if (!proc.WaitForExit(timeoutMs))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python probe timed out after " + timeoutMs + " ms.");
                }

                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException("Python probe failed (exit " + proc.ExitCode + "): " + stderr);
                return stdout.Trim();
            }
        }

        private static string B1dLocatePythonExecutable()
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("--version");
                    using (var proc = Process.Start(psi))
                    {
                        if (proc == null)
                            continue;
                        var outTask = proc.StandardOutput.ReadToEndAsync();
                        var errTask = proc.StandardError.ReadToEndAsync();
                        if (!proc.WaitForExit(5000))
                        {
                            try { proc.Kill(entireProcessTree: true); } catch { }
                            continue;
                        }
                        _ = outTask.GetAwaiter().GetResult();
                        _ = errTask.GetAwaiter().GetResult();
                        if (proc.ExitCode == 0)
                            return candidate;
                    }
                }
                catch
                {
                }
            }

            throw new InvalidOperationException("Unable to locate Python interpreter for probe.");
        }
    }
}
