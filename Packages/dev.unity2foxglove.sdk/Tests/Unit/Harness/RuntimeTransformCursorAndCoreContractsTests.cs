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

            var tsReport = B1dRunPythonReport(
                "import json, pathlib, re, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "src = '\\n'.join(p.read_text(encoding='utf-8').replace('\\r\\n', '\\n') for p in sorted((root / 'Tools/foxglove-extensions/unity-cursor-bridge/src').rglob('*.ts')))\n"
                + "def strip_comments(s):\n"
                + "    out, i, n = [], 0, len(s)\n"
                + "    while i < n:\n"
                + "        c = s[i]\n"
                + "        nxt = s[i+1] if i+1 < n else ''\n"
                + "        if c == '/' and nxt == '/':\n"
                + "            i += 2\n"
                + "            while i < n and s[i] != '\\n': i += 1\n"
                + "            continue\n"
                + "        if c == '/' and nxt == '*':\n"
                + "            i += 2\n"
                + "            while i+1 < n and not (s[i] == '*' and s[i+1] == '/'): i += 1\n"
                + "            i = min(i+2, n); continue\n"
                + "        if c in ('\"', \"'\", '`'):\n"
                + "            q = c; out.append(c); i += 1\n"
                + "            while i < n and s[i] != q:\n"
                + "                if s[i] == '\\\\' and i+1 < n: out.append(s[i:i+2]); i += 2\n"
                + "                else: out.append(s[i]); i += 1\n"
                + "            if i < n: out.append(s[i]); i += 1\n"
                + "            continue\n"
                + "        out.append(c); i += 1\n"
                + "    return ''.join(out)\n"
                + "def find_block(s, sig):\n"
                + "    idx = s.find(sig)\n"
                + "    assert idx >= 0, 'missing ' + sig\n"
                + "    p = s.find('(', idx)\n"
                + "    depth, i = 0, p\n"
                + "    while i < len(s):\n"
                + "        if s[i] == '(': depth += 1\n"
                + "        elif s[i] == ')':\n"
                + "            depth -= 1\n"
                + "            if depth == 0: i += 1; break\n"
                + "        i += 1\n"
                + "    expect_type = False\n"
                + "    while i < len(s):\n"
                + "        c = s[i]\n"
                + "        if c.isspace(): i += 1; continue\n"
                + "        if c == '{':\n"
                + "            start = i; depth = 0\n"
                + "            while i < len(s):\n"
                + "                if s[i] == '{': depth += 1\n"
                + "                elif s[i] == '}':\n"
                + "                    depth -= 1\n"
                + "                    if depth == 0: break\n"
                + "                i += 1\n"
                + "            if not expect_type: return s[start:i+1]\n"
                + "            i += 1; expect_type = False; continue\n"
                + "        if c == '<':\n"
                + "            ad = 0\n"
                + "            while i < len(s):\n"
                + "                if s[i] == '<': ad += 1\n"
                + "                elif s[i] == '>':\n"
                + "                    ad -= 1\n"
                + "                    if ad == 0: i += 1; break\n"
                + "                i += 1\n"
                + "            expect_type = False; continue\n"
                + "        if c in (':', '&', '|'): expect_type = True; i += 1; continue\n"
                + "        expect_type = False; i += 1\n"
                + "    raise AssertionError('unterminated ' + sig)\n"
                + "clean = strip_comments(src)\n"
                + "send_cursor = find_block(clean, 'async function sendCursor')\n"
                + "follow = find_block(clean, 'function buildFollowPayload')\n"
                + "render_idx = clean.find('context.onRender = (renderState, done) =>')\n"
                + "end_idx = clean.find('return () =>', render_idx)\n"
                + "assert render_idx >= 0 and end_idx > render_idx\n"
                + "render_tail = clean[render_idx:end_idx]\n"
                + "ret_idx = follow.find('return {')\n"
                + "assert ret_idx >= 0\n"
                + "ret_obj = follow[ret_idx:]\n"
                + "print(json.dumps({\n"
                + "    'no_inline_headers': re.search(r'const\\s+headers\\s*:\\s*Record<string,\\s*string>\\s*=\\s*\\{\\s*\"Content-Type\"\\s*:\\s*\"application/json\"\\s*\\}', send_cursor) is None,\n"
                + "    'no_start_spread': '...startTime' not in ret_obj,\n"
                + "    'no_end_spread': '...endTime' not in ret_obj,\n"
                + "    'no_render_interval': re.search(r'const\\s+minIntervalMs\\s*=\\s*1000\\s*/\\s*state\\.maxHz', render_tail) is None,\n"
                + "}))\n");
            Assert.Contains("\"no_inline_headers\": true", tsReport, StringComparison.Ordinal);
            Assert.Contains("\"no_start_spread\": true", tsReport, StringComparison.Ordinal);
            Assert.Contains("\"no_end_spread\": true", tsReport, StringComparison.Ordinal);
            Assert.Contains("\"no_render_interval\": true", tsReport, StringComparison.Ordinal);

            var pyReport = B1dRunPythonReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "def qname(n):\n"
                + "    if isinstance(n, ast.Name): return n.id\n"
                + "    if isinstance(n, ast.Attribute):\n"
                + "        p = qname(n.value)\n"
                + "        return (p + '.' + n.attr) if p else n.attr\n"
                + "    return ''\n"
                + "def find_func(paths, name):\n"
                + "    for p in paths:\n"
                + "        tree = ast.parse(p.read_text(encoding='utf-8'), filename=str(p))\n"
                + "        for n in ast.walk(tree):\n"
                + "            if isinstance(n, ast.FunctionDef) and n.name == name:\n"
                + "                return n\n"
                + "    return None\n"
                + "smoke_files = [root / 'Scripts/smoke/test_core_smoke_scripts.py'] + sorted((root / 'Scripts/smoke/test_core_smoke_scripts').glob('*.py'))\n"
                + "fn_loader = find_func(smoke_files, 'load_smoke_module')\n"
                + "fn_p110 = find_func(smoke_files, 'test_phase110_import_does_not_exit_when_ros2_env_helper_is_missing')\n"
                + "def has_orig_path(fn):\n"
                + "    return any(isinstance(n, ast.Assign) and any(isinstance(t, ast.Name) and t.id == 'original_path' for t in n.targets) for n in ast.walk(fn))\n"
                + "def has_slice_restore(fn):\n"
                + "    return any(isinstance(n, ast.Assign) and any(isinstance(t, ast.Subscript) and qname(t.value) == 'sys.path' for t in n.targets) for n in ast.walk(fn))\n"
                + "def has_sys_path_listcomp(fn):\n"
                + "    return any(isinstance(n, ast.Assign) and any(qname(t) == 'sys.path' for t in n.targets) and isinstance(n.value, ast.ListComp) for n in ast.walk(fn))\n"
                + "fn_gen = find_func([root / 'Scripts/schema/generate_ros2_msg_schema_catalog.py'], 'generate')\n"
                + "has_direct_write = fn_gen is None or any(\n"
                + "    isinstance(n, ast.Call) and qname(n.func) == 'output.write_text' for n in ast.walk(fn_gen))\n"
                + "print(json.dumps({\n"
                + "    'loader_clean': fn_loader is not None and not has_orig_path(fn_loader) and not has_slice_restore(fn_loader),\n"
                + "    'p110_clean': fn_p110 is not None and not has_orig_path(fn_p110) and not has_sys_path_listcomp(fn_p110),\n"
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

        internal static string B1dRunPythonReport(string script, int timeoutMs = 30000)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = B1dLocatePythonExecutable();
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
            psi.ArgumentList.Add(repoRoot);

            using (var proc = Process.Start(psi))
            {
                if (proc == null)
                    throw new InvalidOperationException("Failed to start Python interpreter for probe.");
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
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
