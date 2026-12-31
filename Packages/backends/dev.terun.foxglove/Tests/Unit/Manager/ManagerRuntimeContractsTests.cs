// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Manager
// Purpose: Consolidated Manager contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    [Trait("Domain", "Manager")]
    public sealed class ManagerRuntimeContractsTests
    {
        /// <summary>
        /// Verifies Phase134_27/29/30 smoke scripts and Phase134_3/4/5/6 + Phase137F
        /// core runtime/WebSocket/hub boundaries.
        /// </summary>
        [Fact]
        public void SmokeScriptsAndRuntimeCoreBoundaryContractsHold()
        {
            var p132SmokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Samples~/ROS2 Standard Message Expansion/Ros2StandardMessagesSample.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                p132SmokeRoots,
                "Min",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "Math", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Any(a =>
                           a.Expression is LiteralExpressionSyntax lit
                           && lit.IsKind(SyntaxKind.NumericLiteralExpression)
                           && ((lit.Token.Value is double d && d == 999999999d)
                               || (lit.Token.Value is int i && i == 999999999)
                               || (lit.Token.Value is long l && l == 999999999L))));
            foreach (var root in p132SmokeRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.EqualsExpression)
                         && string.Equals(b.Left.ToString(), "nanosec", StringComparison.Ordinal)
                         && b.Right is LiteralExpressionSyntax lit
                         && lit.IsKind(SyntaxKind.NumericLiteralExpression)
                         && ((lit.Token.Value is uint u && u == 1000000000u)
                             || (lit.Token.Value is int i && i == 1000000000)
                             || (lit.Token.Value is ulong ul && ul == 1000000000UL)));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(
                p132SmokeRoots,
                "GetDirectories",
                inv => inv.ArgumentList.Arguments.Count > 0
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "packagesRoot", StringComparison.Ordinal));
            R4SrcAssertNoTokenOrLiteral(p132SmokeRoots, "dev.terun.ros2.runtime.", StringComparison.Ordinal);

            var p132CamRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Samples~/ROS2 Standard Message Expansion/Ros2StandardCameraSampleSource.cs");
            foreach (var root in p132CamRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.NotEqualsExpression)
                         && string.Equals(b.Left.ToString(), "data.Length", StringComparison.Ordinal)
                         && string.Equals(b.Right.ToString(), "expectedLength", StringComparison.Ordinal));
            }

            var p130BuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Samples~/RViz2 MarkerArray Acceptance/Rviz2MarkerArrayMessageBuilder.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                p130BuilderRoots,
                "CreateBaseMarker",
                inv => inv.ArgumentList.Arguments.Count > 0
                       && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.StringLiteralExpression)
                       && string.Equals(lit.Token.ValueText, "delete_all", StringComparison.Ordinal));

            R4SrcAssertPythonSmokeContracts();

            var recRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Recording/RecordingController.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(recRoots, "_recordingCompression");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(recRoots, "_recordingChunkSize");

            var pubBaseRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var validateTopics = pubBaseRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ValidateConfiguredTopic"))
                .ToArray();
            Assert.NotEmpty(validateTopics);
            foreach (var method in validateTopics)
            {
                Assert.DoesNotContain(
                    method.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.AddExpression)
                         && string.Equals(b.Right.ToString(), "operation", StringComparison.Ordinal));
            }

            var mgrPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            R4SrcAssertNoTokenOrLiteral(mgrPubRoots, "publish ROS2", StringComparison.Ordinal);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(mgrPubRoots, "GetOrRegisterRos2MsgSchemaChannel");

            var replayAdapterRoots = R4SrcParseWithPartials(
                CoreRoot + "/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(replayAdapterRoots, "_warnedAuto");

            var logHubRoots = R4SrcParseWithPartials(
                CoreRoot + "/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.cs");
            var hubUpdates = logHubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Update"))
                .ToArray();
            Assert.NotEmpty(hubUpdates);
            foreach (var forbidden in new[] { "FoxgloveLog_Publish", "FoxgloveLog_ShouldPublish", "FoxgloveLog_MarkPublished" })
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(hubUpdates, forbidden);

            var schemaRegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Terun/TerunSchemaInfoRegistry.cs");
            foreach (var root in schemaRegRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                         && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                         && string.Equals(m.Identifier.ValueText, "ClearForTests", StringComparison.Ordinal)
                         && m.ParameterList.Parameters.Count == 0);
            }

            var wsConnRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Transport/WebSocket/WsConnection.cs");
            foreach (var root in wsConnRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                         && string.Equals(m.Identifier.ValueText, "WriteFrame", StringComparison.Ordinal)
                         && m.ParameterList.Parameters.Count > 0
                         && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "byte", StringComparison.Ordinal)
                         && string.Equals(m.ParameterList.Parameters[0].Identifier.ValueText, "opcode", StringComparison.Ordinal));
            }

            var wsHandshakeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Transport/WebSocket/WsHandshakeHandler.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                wsHandshakeRoots,
                "StartsWith",
                inv => inv.ArgumentList.Arguments.Count > 0
                       && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.StringLiteralExpression)
                       && string.Equals(lit.Token.ValueText, "file://", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                wsHandshakeRoots,
                "Append",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "sb", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression is CastExpressionSyntax cast
                       && string.Equals(cast.Type.ToString(), "char", StringComparison.Ordinal)
                       && string.Equals(cast.Expression.ToString(), "next", StringComparison.Ordinal));

            var factoryRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Runtime/SessionFactory.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(factoryRoots, "ReplayOrchestrator");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(factoryRoots, "TickCoordinator");

            var orchestratorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Replay/ReplayOrchestrator.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(orchestratorRoots, "TickCoordinator");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(orchestratorRoots, "SessionFactory");

            var coordinatorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Runtime/TickCoordinator.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(coordinatorRoots, "ReplayOrchestrator");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(coordinatorRoots, "SessionFactory");
        }

        /// <summary>
        /// Verifies cursor-bridge TypeScript render loop purity, runtime/selection closure boundaries,
        /// and Manager client event epoch dispatch boundaries.
        /// </summary>
        [Fact]
        public void CursorBridgeRenderContractsHold()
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

        [Fact]
        public void RemoteTimelineAndManagerControlsContracts()
        {
            VerifyScriptContractPin();

            var manager = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs", null);
            Assert.Contains(manager.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "_enableRemoteMcapFileServer");
            Assert.Contains(manager.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "_remoteMcapFileServerPort"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "8891");
            Assert.Contains(manager.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "_disableLivePublishers"
                    && (v.Initializer == null || v.Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression)));

            var editor = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Mcap.cs", null);
            var editorStrings = CollectStrings(editor);
            foreach (var label in new[]
            {
                "Foxglove Timeline Replay",
                "Foxglove as Replay Timeline",
                "Unity Replay Sync",
                "Copy Foxglove URL",
                "Open in Foxglove",
                "/v1/files/",
                "Foxglove as Replay Timeline is on",
                "Replay Auto Play is unavailable",
                "_enableRemoteMcapFileServer",
            })
            {
                RequireLiteralPresent(editorStrings, label);
            }
            Assert.True(editorStrings.Any(s => s.IndexOf("Foxglove can load it and control replay time", StringComparison.OrdinalIgnoreCase) >= 0));
            Assert.True(editorStrings.Any(s => s.IndexOf("Replay Auto Play is disabled", StringComparison.OrdinalIgnoreCase) >= 0));
            Assert.True(editorStrings.Any(s => s.IndexOf("foxglove", StringComparison.OrdinalIgnoreCase) >= 0));
            foreach (var forbidden in new[] { "Open Local MCAP", "Copy Manifest URL", "Use Foxglove as Replay Timeline", "FindFoxgloveCliExecutable" })
            {
                Assert.DoesNotContain(editorStrings, s => s.IndexOf(forbidden, StringComparison.Ordinal) >= 0);
            }
            Assert.DoesNotContain("FindFoxgloveCliExecutable", CollectIdentifiers(editor));
            Assert.Contains(editor.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "remoteFileServerEnabled"
                    && v.Initializer != null
                    && v.Initializer.Value is InvocationExpressionSyntax call
                    && call.Expression.ToString() == "GetBool"
                    && call.ArgumentList.Arguments.Count == 1
                    && IsStringLiteral(call.ArgumentList.Arguments[0].Expression, "_enableRemoteMcapFileServer"));
            Assert.Contains(editor.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString().EndsWith("DisabledScope", StringComparison.Ordinal)
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.Count == 1
                    && oc.ArgumentList.Arguments[0].Expression.ToString() == "remoteFileServerEnabled");
            Assert.Contains(editor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FoxgloveAppUrl.BuildRemoteFileDesktopUrl"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "remoteUrl");
            Assert.Contains(editor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Application.OpenURL"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "foxgloveUrl");

            var setup = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Setup.cs", null);
            Assert.Contains(setup.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LogicalAndExpression)
                    && b.Left.ToString() == "_replayAutoPlay"
                    && b.Right.ToString() == "!_enableRemoteMcapFileServer");
            RequireLiteralPresent(CollectStrings(setup), "Replay Auto Play ignored");

        }

        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        private const string R2fuRoot = "Packages/ros2/dev.terun.ros2.native";

        private static void R4SrcAssertPythonSmokeContracts()
        {
            R4SrcAssertPythonSmokeContractsFromRoot(RoslynNegativeContractAssert.LocateRepositoryRoot());
        }

        private static void R4SrcAssertPythonSmokeContractsFromRoot(string repoRoot)
        {
            const string script =
                "import ast, asyncio, importlib.util, json, pathlib, struct, sys, types\n"
                + "repo = pathlib.Path(sys.argv[1])\n"
                + "def load_pkg(rel):\n"
                + "    p = repo / rel\n"
                + "    if not p.is_file(): sys.exit('MISSING_PY_FILE:' + rel)\n"
                + "    files = [p]\n"
                + "    pkg = p.parent / p.stem\n"
                + "    dec = p.parent / 'Decomposed' / p.stem\n"
                + "    if pkg.is_dir() and (pkg / 'sections.manifest').is_file() and not (pkg / '__init__.py').is_file():\n"
                + "        dec = pkg\n"
                + "    elif pkg.is_dir():\n"
                + "        init_py = pkg / '__init__.py'\n"
                + "        if not init_py.is_file(): sys.exit('MISSING_PKG_INIT:' + rel)\n"
                + "        init_tree = ast.parse(init_py.read_text(encoding='utf-8'), filename=str(init_py))\n"
                + "        declared, seen = [], set()\n"
                + "        for stmt in init_tree.body:\n"
                + "            if isinstance(stmt, ast.ImportFrom) and stmt.level == 1:\n"
                + "                if stmt.module:\n"
                + "                    m = stmt.module.split('.')[0]\n"
                + "                    if m != '__init__':\n"
                + "                        if m in seen: sys.exit('DUPLICATE_PKG_SECTION:' + rel + ':' + m)\n"
                + "                        seen.add(m); declared.append(m)\n"
                + "                else:\n"
                + "                    for al in stmt.names:\n"
                + "                        if al.name == '*': sys.exit('STAR_PKG_SECTION:' + rel)\n"
                + "                        if al.name == '__init__': continue\n"
                + "                        if al.name in seen: sys.exit('DUPLICATE_PKG_SECTION:' + rel + ':' + al.name)\n"
                + "                        seen.add(al.name); declared.append(al.name)\n"
                + "        if not declared: sys.exit('EMPTY_PKG_SECTIONS:' + rel)\n"
                + "        files.append(init_py)\n"
                + "        declared_rel = set()\n"
                + "        for name in declared:\n"
                + "            sec = pkg / (name + '.py')\n"
                + "            if not sec.is_file(): sys.exit('MISSING_PKG_SECTION:' + rel + ':' + name)\n"
                + "            declared_rel.add(name + '.py')\n"
                + "            files.append(sec)\n"
                + "        main_py = pkg / '__main__.py'\n"
                + "        if main_py.is_file(): files.append(main_py)\n"
                + "        actual_rel = {x.relative_to(pkg).as_posix() for x in pkg.rglob('*.py') if x.relative_to(pkg).as_posix() not in ('__init__.py', '__main__.py')}\n"
                + "        if actual_rel != declared_rel: sys.exit('PKG_SECTION_MISMATCH:' + rel)\n"
                + "    if dec.is_dir():\n"
                + "        mf = dec / 'sections.manifest'\n"
                + "        if not mf.is_file(): sys.exit('MISSING_DECOMPOSED_MANIFEST:' + rel)\n"
                + "        expected = [l.strip() for l in mf.read_text(encoding='utf-8').splitlines() if l.strip() and not l.strip().startswith('#')]\n"
                + "        actual = sorted(x.relative_to(dec).as_posix() for x in dec.rglob('*.py'))\n"
                + "        if not expected or len(expected) != len(set(expected)) or sorted(expected) != actual:\n"
                + "            sys.exit('DECOMPOSED_MANIFEST_MISMATCH:' + rel)\n"
                + "        for name in expected:\n"
                + "            files.append(dec / name)\n"
                + "    return [(f, ast.parse(f.read_text(encoding='utf-8'), filename=str(f))) for f in files]\n"
                + "def find_forbidden_ident(tree, forbidden):\n"
                + "    for n in ast.walk(tree):\n"
                + "        if isinstance(n, ast.Name) and n.id in forbidden: return n.id\n"
                + "        if isinstance(n, ast.Attribute) and n.attr in forbidden: return n.attr\n"
                + "        if isinstance(n, ast.alias):\n"
                + "            if n.name in forbidden: return n.name\n"
                + "            if n.asname in forbidden: return n.asname\n"
                + "        if isinstance(n, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)) and n.name in forbidden: return n.name\n"
                + "        if isinstance(n, ast.arg) and n.arg in forbidden: return n.arg\n"
                + "        if isinstance(n, ast.keyword) and n.arg in forbidden: return n.arg\n"
                + "        if isinstance(n, ast.Constant) and isinstance(n.value, str):\n"
                + "            for tok in forbidden:\n"
                + "                if tok in n.value: return tok\n"
                + "    return None\n"
                + "tf_mods = load_pkg('Scripts/smoke/websocket/tf_websocket_smoke.py')\n"
                + "run_funcs = []\n"
                + "for f, t in tf_mods:\n"
                + "    hit = find_forbidden_ident(t, {'TF_CHANNEL_ID', 'DEFAULT_STARTUP_FRAMES_TO_DRAIN'})\n"
                + "    if hit: sys.exit('FORBIDDEN_WS_CONST:' + hit)\n"
                + "    for n in ast.walk(t):\n"
                + "        if isinstance(n, ast.AsyncFunctionDef) and n.name == 'run': run_funcs.append(n)\n"
                + "if len(run_funcs) != 1: sys.exit('EXPECTED_ONE_RUN_FUNC:' + str(len(run_funcs)))\n"
                + "run_fn = run_funcs[0]\n"
                + "chan_vars, assigned_vars, mutated_attrs = set(), {}, set()\n"
                + "for n in ast.walk(run_fn):\n"
                + "    if isinstance(n, ast.Assign):\n"
                + "        is_wait = isinstance(n.value, ast.Await) and isinstance(n.value.value, ast.Call) and isinstance(n.value.value.func, ast.Name) and n.value.value.func.id == 'wait_for_channel'\n"
                + "        for tgt in n.targets:\n"
                + "            if isinstance(tgt, ast.Name):\n"
                + "                assigned_vars[tgt.id] = assigned_vars.get(tgt.id, 0) + 1\n"
                + "                if is_wait: chan_vars.add(tgt.id)\n"
                + "            elif isinstance(tgt, ast.Attribute) and isinstance(tgt.value, ast.Name) and tgt.attr == 'channel_id':\n"
                + "                mutated_attrs.add(tgt.value.id)\n"
                + "    elif isinstance(n, ast.AnnAssign) and n.value is not None:\n"
                + "        is_wait = isinstance(n.value, ast.Await) and isinstance(n.value.value, ast.Call) and isinstance(n.value.value.func, ast.Name) and n.value.value.func.id == 'wait_for_channel'\n"
                + "        if isinstance(n.target, ast.Name):\n"
                + "            assigned_vars[n.target.id] = assigned_vars.get(n.target.id, 0) + 1\n"
                + "            if is_wait: chan_vars.add(n.target.id)\n"
                + "        elif isinstance(n.target, ast.Attribute) and isinstance(n.target.value, ast.Name) and n.target.attr == 'channel_id':\n"
                + "            mutated_attrs.add(n.target.value.id)\n"
                + "    elif isinstance(n, ast.AugAssign) and isinstance(n.target, ast.Attribute) and isinstance(n.target.value, ast.Name) and n.target.attr == 'channel_id':\n"
                + "        mutated_attrs.add(n.target.value.id)\n"
                + "chan_vars = {v for v in chan_vars if assigned_vars.get(v, 0) == 1 and v not in mutated_attrs}\n"
                + "if not chan_vars: sys.exit('MISSING_WAIT_FOR_CHANNEL_BINDING')\n"
                + "sub_calls = [n for n in ast.walk(run_fn) if isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id == 'build_subscribe_payload']\n"
                + "if not sub_calls: sys.exit('MISSING_SUBSCRIBE_CALL')\n"
                + "for call in sub_calls:\n"
                + "    arg0 = call.args[0] if call.args else next((kw.value for kw in call.keywords if kw.arg == 'channel_id'), None)\n"
                + "    if not (isinstance(arg0, ast.Attribute) and isinstance(arg0.value, ast.Name) and arg0.value.id in chan_vars and arg0.attr == 'channel_id'):\n"
                + "        sys.exit('NON_DISCOVERED_CHANNEL_ID_SUBSCRIBE')\n"
                + "if not any(isinstance(n, ast.Await) and isinstance(n.value, ast.Call) and isinstance(n.value.func, ast.Name) and n.value.func.id == 'drain_for_seconds' for n in ast.walk(run_fn)):\n"
                + "    sys.exit('MISSING_BOUNDED_DRAIN_CALL')\n"
                + "if 'websockets' not in sys.modules:\n"
                + "    ws_stub = types.ModuleType('websockets'); ws_stub.WebSocketClientProtocol = object; sys.modules['websockets'] = ws_stub\n"
                + "tf_path = repo / 'Scripts/smoke/websocket/tf_websocket_smoke.py'\n"
                + "spec = importlib.util.spec_from_file_location('_r4_tf_smoke', str(tf_path))\n"
                + "tf_mod = importlib.util.module_from_spec(spec); sys.modules['_r4_tf_smoke'] = tf_mod; spec.loader.exec_module(tf_mod)\n"
                + "class _FakeWs:\n"
                + "    def __init__(self, frames): self._frames = list(frames); self.sent = []\n"
                + "    async def __aenter__(self): return self\n"
                + "    async def __aexit__(self, *a): return False\n"
                + "    async def recv(self):\n"
                + "        if not self._frames: await asyncio.sleep(5.0)\n"
                + "        return self._frames.pop(0)\n"
                + "    async def send(self, data): self.sent.append(data)\n"
                + "async def _verify_tf_behavior():\n"
                + "    for expected_id, enc in ((42, 'protobuf'), (9001, 'json')):\n"
                + "        msg_frame = struct.pack('<BIQ', 1, 77, 123456789) + b'{\"child_frame_id\":\"base\",\"translation\":{\"x\":1}}'\n"
                + "        ws = _FakeWs([json.dumps({'op': 'advertise', 'channels': [{'id': 1, 'topic': '/other', 'encoding': 'json'}]}), json.dumps({'op': 'advertise', 'channels': [{'id': expected_id, 'topic': '/tf', 'encoding': enc}]}), msg_frame])\n"
                + "        tf_mod.websockets = types.SimpleNamespace(connect=lambda url, subprotocols=None, _ws=ws: _ws)\n"
                + "        args = types.SimpleNamespace(host='127.0.0.1', port=8765, topic='/tf', subscription_id=77, advertise_timeout_seconds=1.0, settle_seconds=0.0, max_frames=1, timeout_seconds=1.0)\n"
                + "        rc = await tf_mod.run(args)\n"
                + "        if rc != 0: sys.exit('RUN_NONZERO_EXIT:' + str(rc))\n"
                + "        if len(ws.sent) != 1: sys.exit('UNEXPECTED_SENT_COUNT:' + str(len(ws.sent)))\n"
                + "        payload = json.loads(ws.sent[0])\n"
                + "        subs = payload.get('subscriptions', [])\n"
                + "        if payload.get('op') != 'subscribe' or len(subs) != 1 or subs[0].get('channelId') != expected_id or subs[0].get('id') != 77:\n"
                + "            sys.exit('RUN_SUBSCRIBE_PAYLOAD_MISMATCH:' + str(payload))\n"
                + "asyncio.run(_verify_tf_behavior())\n"
                + "mcap_mods = load_pkg('Scripts/smoke/mcap/phase34_attachment_mcap.py')\n"
                + "if len(mcap_mods) < 2: sys.exit('MISSING_MCAP_PKG_SECTIONS:' + str(len(mcap_mods)))\n"
                + "for f, t in mcap_mods:\n"
                + "    hit = find_forbidden_ident(t, {'MESSAGE_RECORD_OFFSET_IN_CHUNK', 'NONZERO_CRC_SENTINEL', 'SUMMARY_OFFSET_ENTRY_COUNT'})\n"
                + "    if hit: sys.exit('FORBIDDEN_MCAP_CONST:' + hit)\n"
                + "jazzy_mods = load_pkg('Scripts/ros2forunity/windows/jazzy/build_r2fu_jazzy_windows.py')\n"
                + "if len(jazzy_mods) < 4: sys.exit('MISSING_JAZZY_DECOMPOSED_SHARDS:' + str(len(jazzy_mods)))\n"
                + "for f, t in jazzy_mods:\n"
                + "    for n in ast.walk(t):\n"
                + "        if isinstance(n, ast.Call):\n"
                + "            for kw in n.keywords:\n"
                + "                if kw.arg == 'default' and isinstance(kw.value, ast.Constant) and kw.value.value in (r'D:\\r', r'D:\\t'):\n"
                + "                    sys.exit('FORBIDDEN_DEFAULT_DRIVE:' + str(kw.value.value))\n"
                + "        elif isinstance(n, ast.Assign):\n"
                + "            for tgt in n.targets:\n"
                + "                if isinstance(tgt, ast.Subscript) and isinstance(tgt.value, ast.Name) and tgt.value.id == 'cleaned' and isinstance(tgt.slice, ast.Constant) and tgt.slice.value == 'Path' and isinstance(n.value, ast.Name) and n.value.id == 'merged_path':\n"
                + "                    sys.exit('FORBIDDEN_CLEANED_PATH_CASE')\n"
                + "                if isinstance(tgt, ast.Name) and tgt.id == 'old' and isinstance(n.value, ast.Constant) and isinstance(n.value.value, str) and '\\n' in n.value.value:\n"
                + "                    sys.exit('FORBIDDEN_MULTILINE_OLD_PATCH')\n"
                + "        elif isinstance(n, ast.BinOp) and isinstance(n.op, ast.Div):\n"
                + "            if isinstance(n.left, ast.Name) and n.left.id == 'repo_root' and isinstance(n.right, ast.Constant) and n.right.value == 'Developer':\n"
                + "                sys.exit('FORBIDDEN_DEVELOPER_EVIDENCE_PATH')\n"
                + "for f, t in load_pkg('Scripts/smoke/ros2/launch_phase128_rviz2.py'):\n"
                + "    for n in ast.walk(t):\n"
                + "        if isinstance(n, ast.FunctionDef) and n.name == 'build_rviz_env': sys.exit('FORBIDDEN_BUILD_RVIZ_ENV')\n"
                + "        if isinstance(n, ast.Attribute) and isinstance(n.value, ast.Name) and n.value.id == 'subprocess' and n.attr == 'Popen': sys.exit('FORBIDDEN_SUBPROCESS_POPEN')\n"
                + "for rel in ('Scripts/smoke/ros2/phase130_markerarray_acceptance.py', 'Scripts/smoke/ros2/phase131_standard_visualization_acceptance.py'):\n"
                + "    for f, t in load_pkg(rel):\n"
                + "        for n in ast.walk(t):\n"
                + "            if isinstance(n, ast.Compare) and isinstance(n.left, ast.Constant) and n.left.value == 'action: 3' and any(isinstance(op, ast.In) for op in n.ops):\n"
                + "                sys.exit('FORBIDDEN_DELETEALL_ONLY_ACCEPT:' + rel)\n";

            R4SrcRunPythonScript(script, repoRoot, timeoutMs: 30000);
        }

        private static void R4SrcRunPythonScript(string script, string repoRoot, int timeoutMs)
        {
            string pythonExe = null;
            foreach (var candidate in OperatingSystem.IsWindows() ? new[] { "python", "python3" } : new[] { "python3", "python" })
            {
                try
                {
                    var probe = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    probe.ArgumentList.Add("--version");
                    using (var p = Process.Start(probe))
                    {
                        if (p == null)
                            continue;
                        var probeOut = p.StandardOutput.ReadToEndAsync();
                        var probeErr = p.StandardError.ReadToEndAsync();
                        if (!p.WaitForExit(5000))
                        {
                            try { p.Kill(entireProcessTree: true); } catch { }
                            continue;
                        }
                        _ = probeOut.GetAwaiter().GetResult();
                        _ = probeErr.GetAwaiter().GetResult();
                        if (p.ExitCode == 0)
                        {
                            pythonExe = candidate;
                            break;
                        }
                    }
                }
                catch
                {
                }
            }
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for AST probe.");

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
                Assert.NotNull(proc);
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(timeoutMs))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    Assert.Fail("Python AST smoke probe timed out after " + timeoutMs + " ms.");
                }
                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "Python smoke script violated AST guard: " + stderr + stdout);
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> R4SrcParseWithPartials(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }

        private static void R4SrcAssertNoTokenOrLiteral(
            IEnumerable<SyntaxNode> nodes,
            string fragment,
            StringComparison comparison)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, comparison) >= 0,
                            "Forbidden AST token/literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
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

        private const string ScriptTestPath = "Scripts/smoke/ros2/regression_checks/test_schema_and_timeline_script_contracts.py";

        private const string ScriptTestModule = "Scripts.smoke.ros2.regression_checks.test_schema_and_timeline_script_contracts";

        private const string ScriptTestSha256 = "a4f0902041fe00f3f228799eb23c14f9e7e966ac50b9ddca4cae1d329ea99678";

        private static void VerifyScriptContractPin()
        {
            var fullPath = RepoPath(ScriptTestPath);
            var normalized = File.ReadAllText(fullPath, Encoding.UTF8).Replace("\r\n", "\n");
            using (var sha = SHA256.Create())
            {
                var digest = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(normalized)))
                    .Replace("-", string.Empty)
                    .ToLowerInvariant();
                Assert.Equal(ScriptTestSha256, digest);
            }

            var invLines = File.ReadAllLines(RepoPath("Scripts/release/regression_inventory.py"));
            var regLines = File.ReadAllLines(RepoPath("Scripts/release/regression_checks/test_regression_inventory.py"));
            Assert.True(invLines.Any(l => l.IndexOf("\"" + ScriptTestModule + "\"", StringComparison.Ordinal) >= 0));
            Assert.True(regLines.Any(l => l.IndexOf("\"" + ScriptTestModule + "\"", StringComparison.Ordinal) >= 0));
        }

        private static void RequireLiteralPresent(List<string> literals, string needle)
        {
            Assert.True(literals.Any(s => s.IndexOf(needle, StringComparison.Ordinal) >= 0), "Missing literal: " + needle);
        }

        private static bool IsStringLiteral(ExpressionSyntax expr, string expected)
            => expr is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static HashSet<string> CollectIdentifiers(SyntaxNode root)
            => new HashSet<string>(
                root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText),
                StringComparer.Ordinal);

        private static List<string> CollectStrings(SyntaxNode root)
            => root.DescendantTokens()
                .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                .Select(t => t.ValueText)
                .ToList();

        private static string RepoPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode ParseTree(string relativePath, string[] symbols)
        {
            var fullPath = RepoPath(relativePath);
            var options = symbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }
    }
}
