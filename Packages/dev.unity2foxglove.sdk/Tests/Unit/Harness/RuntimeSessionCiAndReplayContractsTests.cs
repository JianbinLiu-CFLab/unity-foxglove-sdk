// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-B1c Roslyn AST, YAML, Python AST, and registry contracts covering Phase 163-3 through Phase 163-8 and 163-35..58.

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
    /// Verifies Plan 233-B1c Roslyn AST, GitHub workflow YAML, Python AST, and reflection registry contracts
    /// migrated from Phase 163-35, 163-3, 163-46, 163-53, 163-57, 163-58, 163-5, 163-6, and 163-8 runtime validations.
    /// </summary>
    public sealed class RuntimeSessionCiAndReplayContractsTests
    {
        private const string CoordConverterPath = "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/CoordinateConverterFloat3.cs";
        private const string SessionConnectionPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.Connection.cs";
        private const string ClientPublishHandlerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionClientPublishHandler.cs";
        private const string SessionServicesPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.Services.cs";
        private const string Phase32Path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase32Validation.cs";
        private const string Phase40Path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase40Validation.cs";
        private const string ProtocolEdgePath = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/ProtocolEdgeHardeningValidation.cs";
        private const string Phase13435Path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase134_35Validation.cs";
        private const string Phase137Path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase137Validation.cs";
        private const string FixedRateSchedulerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Utilities/FixedRatePublishScheduler.cs";
        private const string TimeUtilPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/MessageDefinitions/FoxgloveTimeUtil.cs";
        private const string TickCoordinatorPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/TickCoordinator.cs";
        private const string ReplayAdapterPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs";
        private const string McapReplayEnginePath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs";

        /// <summary>
        /// Verifies Phase 163-35 stateless converter and Phase 163-3 session connection/publish/service contracts.
        /// </summary>
        [Fact]
        public void Phase16335And1633SessionAndConverterContractsHold()
        {
            var coordRoots = B1cSesParseAcrossProfiles(CoordConverterPath);
            foreach (var root in coordRoots)
            {
                var serializeFieldAttrs = root.DescendantNodes()
                    .OfType<AttributeSyntax>()
                    .Where(a => string.Equals(a.Name.ToString(), "SerializeField", StringComparison.Ordinal)
                                || string.Equals(a.Name.ToString(), "UnityEngine.SerializeField", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(serializeFieldAttrs);
            }

            var connRoots = B1cSesParseAcrossProfiles(SessionConnectionPath);
            var broadcastCalls = connRoots
                .SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(c => c.Expression is MemberAccessExpressionSyntax ma
                            && string.Equals(ma.Expression.ToString(), "_graph", StringComparison.Ordinal)
                            && string.Equals(ma.Name.Identifier.ValueText, "BroadcastUpdate", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(broadcastCalls);
            foreach (var call in broadcastCalls)
            {
                var exprStmt = call.Ancestors().OfType<ExpressionStatementSyntax>().FirstOrDefault();
                Assert.NotNull(exprStmt);
                var enclosingTry = exprStmt.Ancestors().OfType<TryStatementSyntax>().FirstOrDefault();
                if (enclosingTry != null)
                {
                    var isDirectChildOfTryBlock = exprStmt.Parent == enclosingTry.Block;
                    Assert.False(isDirectChildOfTryBlock,
                        "FoxgloveSession.Connection must guard _graph.BroadcastUpdate() rather than calling it unconditionally before catch.");
                }
            }

            var clientPubRoots = B1cSesParseAcrossProfiles(ClientPublishHandlerPath);
            RoslynNegativeContractAssert.AssertNoInvocation(clientPubRoots, "TryDecodeClientMessageData",
                call => call.ArgumentList.Arguments.Count >= 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "data", StringComparison.Ordinal));

            var serviceRoots = B1cSesParseAcrossProfiles(SessionServicesPath);
            foreach (var root in serviceRoots)
            {
                var parseBytesIds = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, "ParseJsonPayloadBytes", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(parseBytesIds);
            }
        }

        /// <summary>
        /// Verifies Phase 163-46 and 163-53 runtime validation hardening and governance-audit documentation contracts.
        /// </summary>
        [Fact]
        public void Phase16346And16353ValidationHarnessContractsHold()
        {
            foreach (var path in new[] { Phase32Path, Phase40Path })
            {
                var roots = B1cSesParseAcrossProfiles(path);
                foreach (var root in roots)
                {
                    var skipLiterals = root.DescendantTokens()
                        .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                        .Where(t => t.ValueText.Contains("skipping source inspection", StringComparison.Ordinal))
                        .ToArray();
                    Assert.Empty(skipLiterals);
                }
            }

            var protoEdgeRoots = B1cSesParseAcrossProfiles(ProtocolEdgePath);
            foreach (var root in protoEdgeRoots)
            {
                var bogusLogMethods = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                                && string.Equals(m.ReturnType.ToString(), "void", StringComparison.Ordinal)
                                && string.Equals(m.Identifier.ValueText, "Log", StringComparison.Ordinal)
                                && m.ParameterList.Parameters.Count == 1
                                && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "string", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(bogusLogMethods);
            }

            var p13435Roots = B1cSesParseAcrossProfiles(Phase13435Path);
            foreach (var root in p13435Roots)
            {
                var manualRootChecks = root.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.LogicalAndExpression)
                                && b.Right is InvocationExpressionSyntax inv
                                && inv.Expression is MemberAccessExpressionSyntax ma
                                && string.Equals(ma.ToString(), "Directory.Exists", StringComparison.Ordinal)
                                && inv.ArgumentList.Arguments.Count == 1
                                && inv.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax comb
                                && comb.Expression is MemberAccessExpressionSyntax cma
                                && string.Equals(cma.ToString(), "Path.Combine", StringComparison.Ordinal)
                                && comb.ArgumentList.Arguments.Count == 2
                                && string.Equals(comb.ArgumentList.Arguments[0].Expression.ToString(), "dir.FullName", StringComparison.Ordinal)
                                && comb.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax slit
                                && string.Equals(slit.Token.ValueText, "Scripts", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(manualRootChecks);
            }

            var p137Roots = B1cSesParseAcrossProfiles(Phase137Path);
            RoslynNegativeContractAssert.AssertNoInvocation(p137Roots, "GetType",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Type", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "typeName", StringComparison.Ordinal));

            var registryRoot = RoslynNegativeContractAssert.ParseRepositoryFile(
                PhaseRegistryReflectionContract.RegistryRelativePath,
                "UNITY2FOXGLOVE_R2FU_VALIDATION");
            var hasPhase137GComment = registryRoot.DescendantTrivia()
                .Any(t => (t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                          && t.ToString().Contains("Phase 137G is an explicit governance audit", StringComparison.Ordinal));
            Assert.True(hasPhase137GComment,
                "PhaseValidationRegistry.cs must retain the explicit governance-audit rationale comment for --phase137g.");
        }

        /// <summary>
        /// Verifies Phase 163-57 and 163-58 GitHub workflow and local run_ci isolation contracts.
        /// </summary>
        [Fact]
        public void Phase16357And16358CiConformanceAndIsolationContractsHold()
        {
            var dotnetWorkflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/dotnet-tests.yml");
            var allSteps = dotnetWorkflow.Jobs.Values.SelectMany(j => j.Steps).ToArray();

            var conformanceStep = allSteps.FirstOrDefault(s =>
                (s.Name ?? string.Empty).Contains("Run official MCAP differential conformance", StringComparison.Ordinal));
            Assert.NotNull(conformanceStep);
            Assert.Contains("run_phase121_conformance.py", conformanceStep.Run ?? string.Empty, StringComparison.Ordinal);
            Assert.Contains("--release-blocking", conformanceStep.Run ?? string.Empty, StringComparison.Ordinal);

            Assert.Contains(allSteps, s => (s.Name ?? string.Empty).Contains("Run default runtime validation suite", StringComparison.Ordinal));
            Assert.Contains(allSteps, s => (s.Name ?? string.Empty).Contains("Run xUnit unit tests", StringComparison.Ordinal));

            var report = B1cRunPythonAstReport(
                "import ast, contextlib, importlib.util, io, json, pathlib, sys\n"
                + "from unittest import mock\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "files = [root / 'Scripts/release/run_ci.py'] + sorted((root / 'Scripts/release/run_ci').glob('*.py'))\n"
                + "lits, names, funcs, restore_sig_ok, restore_star_ok = set(), set(), {}, False, False\n"
                + "props_calls = {}\n"
                + "restore_calls = []\n"
                + "mcap_cmd_args = []\n"
                + "def qname(n):\n"
                + "    if isinstance(n, ast.Name): return n.id\n"
                + "    if isinstance(n, ast.Attribute):\n"
                + "        p = qname(n.value)\n"
                + "        return (p + '.' + n.attr) if p else n.attr\n"
                + "    return ''\n"
                + "for f in files:\n"
                + "    tree = ast.parse(f.read_text(encoding='utf-8'), filename=str(f))\n"
                + "    for n in ast.walk(tree):\n"
                + "        if isinstance(n, ast.Constant) and isinstance(n.value, str):\n"
                + "            lits.add(n.value)\n"
                + "        elif isinstance(n, ast.Name):\n"
                + "            names.add(n.id)\n"
                + "        elif isinstance(n, ast.Attribute):\n"
                + "            qn = qname(n)\n"
                + "            if qn: names.add(qn)\n"
                + "        elif isinstance(n, ast.FunctionDef):\n"
                + "            funcs[n.name] = [a.arg for a in n.args.args]\n"
                + "            if n.name == 'restore_with_ignoring_failed_sources':\n"
                + "                for a in n.args.args:\n"
                + "                    if a.arg == 'msbuild_props' and a.annotation is not None:\n"
                + "                        restore_sig_ok = True\n"
                + "                for sub in ast.walk(n):\n"
                + "                    if isinstance(sub, ast.Starred) and isinstance(sub.value, ast.Name) and sub.value.id == 'msbuild_props':\n"
                + "                        restore_star_ok = True\n"
                + "        elif isinstance(n, ast.Assign):\n"
                + "            if len(n.targets) == 1 and isinstance(n.targets[0], ast.Name) and isinstance(n.value, ast.Call):\n"
                + "                if qname(n.value.func) == 'dotnet_msbuild_props' and n.value.args and isinstance(n.value.args[0], ast.Constant):\n"
                + "                    props_calls[n.targets[0].id] = n.value.args[0].value\n"
                + "            if len(n.targets) == 1 and isinstance(n.targets[0], ast.Subscript) and isinstance(n.value, ast.Call):\n"
                + "                sub_t = n.targets[0]\n"
                + "                if isinstance(sub_t.slice, ast.Constant) and sub_t.slice.value == 'mcap-conformance-differential':\n"
                + "                    if qname(n.value.func) == 'run' and n.value.args and isinstance(n.value.args[0], (ast.List, ast.Tuple)):\n"
                + "                        mcap_cmd_args.extend(el.value for el in n.value.args[0].elts if isinstance(el, ast.Constant) and isinstance(el.value, str))\n"
                + "        elif isinstance(n, ast.Call) and qname(n.func) == 'restore_with_ignoring_failed_sources':\n"
                + "            arg_repr = [a.value if isinstance(a, ast.Constant) else qname(a) for a in n.args]\n"
                + "            restore_calls.append(arg_repr)\n"
                + "sys.path.insert(0, str(root))\n"
                + "sys.path.insert(0, str(root / 'Scripts/release'))\n"
                + "spec = importlib.util.spec_from_file_location('b1c_run_ci_probe', root / 'Scripts/release/run_ci.py')\n"
                + "mod = importlib.util.module_from_spec(spec)\n"
                + "sys.modules['b1c_run_ci_probe'] = mod\n"
                + "spec.loader.exec_module(mod)\n"
                + "observed = {}\n"
                + "def fake_run(cmd, label, **kwargs):\n"
                + "    observed['cmd'] = [str(x) for x in cmd]\n"
                + "    observed['label'] = label\n"
                + "    return True\n"
                + "with mock.patch.object(mod, 'run', side_effect=fake_run):\n"
                + "    with mock.patch.object(sys, 'argv', ['run_ci.py', '--only', 'mcap-conformance']):\n"
                + "        with contextlib.redirect_stdout(io.StringIO()):\n"
                + "            rc = mod.main()\n"
                + "live_cmd = observed.get('cmd', [])\n"
                + "p57_ast_cmd_ok = any('run_phase121_conformance.py' in s for s in mcap_cmd_args) and '--release-blocking' in mcap_cmd_args\n"
                + "p57_live_cmd_ok = rc == 0 and any('run_phase121_conformance.py' in s for s in live_cmd) and '--release-blocking' in live_cmd\n"
                + "has_props_fields = all(any(k in s for s in lits) for k in ('BaseOutputPath', 'BaseIntermediateOutputPath', 'MSBuildProjectExtensionsPath', 'RestoreOutputPath'))\n"
                + "print(json.dumps({\n"
                + "    'p57_conformance': p57_ast_cmd_ok and p57_live_cmd_ok,\n"
                + "    'p57_dual': all(k in lits for k in ('dotnet', 'xunit', 'Dotnet validation suite (default CI)', 'xUnit unit tests')),\n"
                + "    'p58_run_root': 'UNITY2FOXGLOVE_CI_RUN_ID' in lits and 'uuid.uuid4' in names and 'ISOLATED_DOTNET_ROOT' in names and 'dotnet_msbuild_props' in funcs and has_props_fields,\n"
                + "    'p58_restore_helper': 'restore_with_ignoring_failed_sources' in funcs and restore_sig_ok and restore_star_ok,\n"
                + "    'p58_suite_props': props_calls.get('ANALYZER_PROPS') == 'analyzer' and props_calls.get('RUNTIME_TEST_PROPS') == 'runtime-tests' and props_calls.get('UNIT_TEST_PROPS') == 'unit-tests',\n"
                + "    'p58_restore_calls': (\n"
                + "        ['SOURCE_GENERATOR_PROJ', 'Restore Roslyn analyzer project', 'ANALYZER_PROPS'] in restore_calls\n"
                + "        and ['RUNTIME_TESTS_PROJ', 'Restore runtime test project', 'RUNTIME_TEST_PROPS'] in restore_calls\n"
                + "        and ['UNIT_TESTS_PROJ', 'Restore xUnit unit test project', 'UNIT_TEST_PROPS'] in restore_calls\n"
                + "    ),\n"
                + "    'p58_analyzer_isolated': 'ANALYZER_OUTPUT_DIR' in names and '--build-output-dir' in lits and 'build/SourceGenerators/Release/netstandard2.0' not in lits,\n"
                + "    'p58_xunit_isolated': 'UNIT_TEST_RESULTS_DIR' in names and 'build/ci' in lits and 'build/TestResults/Unit' not in lits,\n"
                + "}))\n");
            Assert.Contains("\"p57_conformance\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p57_dual\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p58_run_root\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p58_restore_helper\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p58_suite_props\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p58_restore_calls\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p58_analyzer_isolated\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p58_xunit_isolated\": true", report, StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies Phase 163-6 scheduler/time/coordinator and Phase 163-8 replay adapter/snapshot contracts.
        /// </summary>
        [Fact]
        public void Phase1636And1638TimingCoordinatorAndReplayContractsHold()
        {
            var schedulerRoots = B1cSesParseAcrossProfiles(FixedRateSchedulerPath);
            foreach (var root in schedulerRoots)
            {
                var epsilonAccess = root.DescendantNodes()
                    .OfType<MemberAccessExpressionSyntax>()
                    .Where(m => string.Equals(m.Expression.ToString(), "float", StringComparison.Ordinal)
                                && string.Equals(m.Name.Identifier.ValueText, "Epsilon", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(epsilonAccess);
            }

            var timeRoots = B1cSesParseAcrossProfiles(TimeUtilPath);
            var zeroFallbackReturns = timeRoots
                .SelectMany(r => r.DescendantNodes().OfType<ReturnStatementSyntax>())
                .Where(ret => ret.Expression != null
                              && SyntaxFactory.AreEquivalent(
                                  ret.Expression,
                                  SyntaxFactory.ParseExpression("result > 0 ? (ulong)result : 0UL")))
                .ToArray();
            Assert.Empty(zeroFallbackReturns);

            var coordRoots = B1cSesParseAcrossProfiles(TickCoordinatorPath);
            foreach (var root in coordRoots)
            {
                var oldOverloads = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "TryConsumeReplaySceneSnapshot", StringComparison.Ordinal)
                                && m.ParameterList.Parameters.Count == 2
                                && m.ParameterList.Parameters[1].Type != null
                                && string.Equals(m.ParameterList.Parameters[1].Type.ToString(), "IFoxgloveClock", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(oldOverloads);
            }

            var adapterRoots = B1cSesParseAcrossProfiles(ReplayAdapterPath);
            var onReplayMethods = B1cSesFindMethods(adapterRoots, "OnReplayMessage");
            Assert.NotEmpty(onReplayMethods);
            foreach (var method in onReplayMethods)
            {
                var permanentNonPose = method.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => SyntaxFactory.AreEquivalent(
                        a,
                        SyntaxFactory.ParseExpression("_channelBehaviorOverrides[context.ChannelId] = ReplayChannelBehavior.NonPose")))
                    .ToArray();
                Assert.Empty(permanentNonPose);
            }

            var replayRoots = B1cSesParseAcrossProfiles(McapReplayEnginePath);
            var snapshotMethods = B1cSesFindMethods(replayRoots, "Snapshot");
            Assert.NotEmpty(snapshotMethods);
            foreach (var method in snapshotMethods)
            {
                var freshDicts = method.DescendantNodes()
                    .OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax gn
                                && string.Equals(gn.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)
                                && gn.TypeArgumentList.Arguments.Count == 2
                                && string.Equals(gn.TypeArgumentList.Arguments[0].ToString(), "ushort", StringComparison.Ordinal)
                                && string.Equals(gn.TypeArgumentList.Arguments[1].ToString(), "McapMessage", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(freshDicts);
            }
        }

        /// <summary>
        /// Verifies PhaseValidationRegistry wiring for Phase 163-35, 163-3, 163-46, 163-57, 163-58, 163-5, 163-6, and 163-8.
        /// </summary>
        [Fact]
        public void Phase1633To1638And16335To58RegistryWiringContractsHold()
        {
            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(entries);

            B1cSesAssertEntry(entries, "--phase163-35", "Phase163_35Validation.Validate",
                "Phase 163-35: validation for demo sensor and manual smoke review boundaries");
            B1cSesAssertEntry(entries, "--phase163-3", "Phase163_3Validation.Validate",
                "Phase 163-3: phase163-3 review regression checks for session protocol and client routing");
            B1cSesAssertEntry(entries, "--phase163-46", "Phase163_46Validation.Validate", null);
            B1cSesAssertEntry(entries, "--phase163-57", "Phase163_57Validation.Validate", null);
            B1cSesAssertEntry(entries, "--phase163-58", "Phase163_58Validation.Validate", null);
            B1cSesAssertEntry(entries, "--phase163-6", "Phase163_6Validation.Validate", null);
            B1cSesAssertEntry(entries, "--phase163-8", "Phase163_8Validation.Validate", null);

            var p5 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase163-5");
            Assert.Equal("Ci", p5.Kind);
            Assert.Equal("Phase163_5Validation.Validate", p5.TargetMethodExpression);
            Assert.False(p5.IncludeInDefault);
        }

        /// <summary>
        /// Verifies the shared Python AST probe drains noisy stderr concurrently without deadlocking and enforces timeouts.
        /// </summary>
        [Fact]
        public void PythonAstProbeDrainsNoisyStderrAndEnforcesTimeout()
        {
            var drained = B1cRunPythonAstReport(
                "import sys\n"
                + "sys.stderr.write('E' * 262144)\n"
                + "sys.stderr.flush()\n"
                + "sys.stdout.write('DRAINED_OK')\n"
                + "sys.stdout.flush()\n");
            Assert.Equal("DRAINED_OK", drained);

            Assert.Throws<TimeoutException>(() => B1cRunPythonAstReport(
                "import time\n"
                + "time.sleep(30)\n",
                timeoutMs: 500));
        }

        private static void B1cSesAssertEntry(
            IReadOnlyList<PhaseRegistryEntry> entries,
            string flag,
            string expectedTarget,
            string expectedDescription)
        {
            var entry = PhaseRegistryReflectionContract.RequireFlagEntry(entries, flag);
            Assert.Equal("Ci", entry.Kind);
            Assert.Equal(expectedTarget, entry.TargetMethodExpression);
            if (expectedDescription != null)
                Assert.Equal(expectedDescription, entry.Description);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1cSesParseAcrossProfiles(string relativePath)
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

        private static MethodDeclarationSyntax[] B1cSesFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        internal static string B1cRunPythonAstReport(string script, int timeoutMs = 30000)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = B1cLocatePythonExecutable();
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
                    throw new InvalidOperationException("Failed to start Python interpreter for AST probe.");
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(timeoutMs))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python AST probe timed out after " + timeoutMs + " ms.");
                }

                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException("Python AST probe failed (exit " + proc.ExitCode + "): " + stderr);
                return stdout.Trim();
            }
        }

        private static string B1cLocatePythonExecutable()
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

            throw new InvalidOperationException("Unable to locate Python interpreter for AST probe.");
        }
    }
}
