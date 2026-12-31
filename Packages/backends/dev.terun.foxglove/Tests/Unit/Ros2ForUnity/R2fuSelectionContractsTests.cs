// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Consolidated Ros2ForUnity contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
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
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Domain", "Ros2ForUnity")]
    public sealed class R2fuSelectionContractsTests
    {
        /// <summary>
        /// Verifies Terun descriptor JSON type guards, smoke stdout forwarding, shared source
        /// helper wiring, and multiple-runtime selection diagnostics.
        /// </summary>
        [Fact]
        public void DescriptorSmokeNamingAndRuntimeSelectionContractsHold()
        {
            var reader = ParseTree("Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/TerunGenerationDescriptorJsonReader.cs");
            Assert.Contains(reader.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.AsExpression)
                    && SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("typeToken as JObject")));
            Assert.Contains(reader.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.AsExpression)
                    && SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("memberToken as JObject")));
            var readerLiterals = GatherStringLiterals(reader);
            Assert.Contains(readerLiterals, s => s == "Terun generation descriptor 'types' entries must be JSON objects.");
            Assert.Contains(readerLiterals, s => s == "Terun generation descriptor 'members' entries must be JSON objects.");

            const string pyProbe = @"
import ast, pathlib, sys
src = (pathlib.Path(sys.argv[1]) / 'Scripts/smoke/mcap/ros2_cdr_mcap_inspect.py').read_text(encoding='utf-8')
tree = ast.parse(src)
fn = next(n for n in ast.walk(tree) if isinstance(n, ast.FunctionDef) and n.name == 'run_dotnet')
if_node = next(n for n in fn.body if isinstance(n, ast.If) and ast.unparse(n.test) == 'result.stdout')
assert any(
    isinstance(c, ast.Call)
    and ast.unparse(c) == ""print(result.stdout, file=sys.stderr if result.returncode != EXIT_SUCCESS else sys.stdout, end='')""
    for stmt in if_node.body
    for c in ast.walk(stmt)
)
assert any(
    isinstance(c, ast.Call)
    and ast.unparse(c.func) == 'print'
    and any(kw.arg == 'file' and ast.unparse(kw.value) == 'sys.stderr' for kw in c.keywords)
    for c in ast.walk(fn)
)
print('OK')
";
            var repoRoot = Path.GetDirectoryName(ResolveFile("README.md"));
            var (exitCode, stdout, stderr) = RunPythonProbe(pyProbe, repoRoot);
            Assert.True(exitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"MCAP inspect Python AST probe failed (exit={exitCode}): stdout={stdout} stderr={stderr}");

            var repoReaders = ParseTree("Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/Decomposed/PhaseValidationSourceHelpers/RepositoryReaders.cs");
            FindMethod(repoReaders, "FindRequiredRepoRoot");

            var locator = ParseTree("Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/TestRepoRootLocator.cs");
            Assert.Contains(GatherStringLiterals(locator), s => s == "Unity2Foxglove");
            Assert.Contains(locator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Path.Combine"
                    && i.ArgumentList.Arguments.Count == 5
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "\"Packages\""
                    && i.ArgumentList.Arguments[3].Expression.ToString() == "\"dev.terun.foxglove\""
                    && i.ArgumentList.Arguments[4].Expression.ToString() == "\"package.json\"");

            Assert.True(File.Exists(ResolveFile("Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/TestRepoRootLocator.cs")));

            var selection = ParseTree("Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs", "UNITY_EDITOR");
            Assert.Contains(selection.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanExpression)
                    && SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("activePackages.Length > 1")));
            Assert.Contains(GatherStringLiterals(selection),
                s => s.Contains("Multiple ROS2 For Unity runtime packages are resolved in the Unity manifest", StringComparison.Ordinal));

            var sessionComm = ParseTree("Packages/ros2/dev.terun.ros2.native/Editor/Decomposed/Ros2ForUnityRuntimeSelection/SessionAndCommunication.cs", "UNITY_EDITOR");
            FindMethod(sessionComm, "BindActiveRuntimeForPlayMode");
        }

        /// <summary>
        /// Verifies R2FU active runtime selector, Lyrical Zenoh README/runtime/lifecycle,
        /// Phase143 ROS-free package manifest, and legacy runtime validation contracts.
        /// </summary>
        [Fact]
        public void ActiveRuntimeSelectorAndLyricalZenohContractsHold()
        {
            var selectionRoots = R6SelParseWithPartials(
                R2fuRoot + "/Editor/Ros2ForUnityRuntimeSelection.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                selectionRoots,
                "UnescapeDataString",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && R6SelIsTypeReceiverNamed(ma.Expression, "Uri"));
            foreach (var forbidden in new[]
            {
                "KnownRuntimes",
                "KnownRuntimeDescriptors",
                "JazzyWin64CompileSymbol",
                "LyricalWin64CompileSymbol",
                "SaveActiveRuntimePackage",
                "EditorPrefs",
            })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(selectionRoots, forbidden);
            }
            R6SelAssertNoTokenOrLiteral(selectionRoots, "Unity2FoxgloveRos2ForUnitySettings.json", StringComparison.Ordinal);

            var installerRoots = R6SelParseWithPartials(
                R2fuRoot + "/Editor/Ros2ForUnityRuntimeDefineInstaller.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(installerRoots, "RuntimeCompileSymbols");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                installerRoots,
                "CompileSymbol",
                n => n is MemberAccessExpressionSyntax ma
                     && ma.Expression.ToString().EndsWith("SelectedRuntime", StringComparison.Ordinal));

            using (var coreEditorAsmdef = StructuredConfigContract.LoadJsonDocument(
                       CoreRoot + "/Editor/Unity.FoxgloveSDK.Editor.asmdef"))
            {
                R6SelAssertJsonContainsNoFragment(coreEditorAsmdef.RootElement, "Unity2Foxglove.Ros2ForUnity", StringComparison.Ordinal);
            }

            var setupDrawerRoots = R6SelParseWithPartials(
                R2fuRoot + "/Editor/Ros2ForUnityManagerSetupDrawer.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                setupDrawerRoots,
                "GetType",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && R6SelIsTypeReceiverNamed(ma.Expression, "Type"));
            RoslynNegativeContractAssert.AssertNoInvocation(setupDrawerRoots, "GetMethod");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(setupDrawerRoots, "TargetInvocationException");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                setupDrawerRoots,
                "Message",
                n => n is MemberAccessExpressionSyntax ma
                     && (ma.Expression.ToString().EndsWith("InnerException", StringComparison.Ordinal)
                         || string.Equals(ma.Expression.ToString(), "exception", StringComparison.Ordinal)));

            var selectorInspectorRoots = R6SelParseWithPartials(
                R2fuRoot + "/Editor/Ros2ForUnityRuntimeSelectorInspector.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                selectorInspectorRoots,
                "Button",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && R6SelIsTypeReceiverNamed(ma.Expression, "GUILayout")
                       && inv.ArgumentList.Arguments.Count > 0
                       && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.StringLiteralExpression)
                       && lit.Token.ValueText.StartsWith("Use", StringComparison.Ordinal));

            var r2fuReadme = MarkdownContractDocument.LoadRepositoryFile(R2fuRoot + "/README.md");
            var r2fuProse = string.Join("\n", r2fuReadme.ProseLines);
            Assert.Contains("candidate runtime packages", r2fuProse, StringComparison.Ordinal);
            Assert.Contains("exactly one active runtime", r2fuProse, StringComparison.Ordinal);
            Assert.True(
                r2fuReadme.HasInlineCodeToken("Packages/manifest.json")
                || r2fuProse.IndexOf("manifest.json", StringComparison.Ordinal) >= 0,
                "R2FU README must document manifest.json runtime switching.");
            Assert.Contains("ROS2 For Unity Runtime", r2fuProse, StringComparison.Ordinal);
            Assert.Contains("package reimport", r2fuProse, StringComparison.Ordinal);
            Assert.Contains("After an Editor session has loaded one ROS2 runtime", r2fuProse, StringComparison.Ordinal);

            foreach (var zenohReadmePath in new[]
            {
                R2fuRoot + "/README.md",
                R2fuRoot + "/Samples~/ROS2 For Unity External Adapter/README.md",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 For Unity External Adapter/README.md",
            })
            {
                var doc = MarkdownContractDocument.LoadRepositoryFile(zenohReadmePath);
                var prose = string.Join("\n", doc.ProseLines);
                var codeText = string.Join("\n", doc.CodeBlocks.SelectMany(b => b.Lines));
                var allStructuredText = prose + "\n" + codeText + "\n" + string.Join("\n", doc.InlineCodeTokens);
                Assert.Contains("FastDDS and Zenoh are separate ROS2 communication modes", prose, StringComparison.Ordinal);
                Assert.Contains("They do not discover or exchange topics with each other", prose, StringComparison.Ordinal);
                Assert.Contains("RMW_IMPLEMENTATION=rmw_zenoh_cpp", allStructuredText, StringComparison.Ordinal);
                Assert.Contains("RMW_IMPLEMENTATION=rmw_fastrtps_cpp", allStructuredText, StringComparison.Ordinal);
                Assert.Contains("rmw_zenohd", allStructuredText, StringComparison.Ordinal);
                Assert.Contains("does not bridge FastDDS traffic", prose, StringComparison.Ordinal);
            }

            var lyricalRuntimeRoots = R6SelParseWithPartials(
                LyricalRoot + "/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var windowsBlocks = lyricalRuntimeRoots
                .SelectMany(r => r.DescendantNodes().OfType<ConstructorDeclarationSyntax>())
                .Where(c => string.Equals(c.Identifier.ValueText, "ROS2ForUnity", StringComparison.Ordinal))
                .SelectMany(c => c.DescendantNodes().OfType<IfStatementSyntax>())
                .Where(s => string.Equals(s.Condition.ToString(), "GetOS() == Platform.Windows", StringComparison.Ordinal) && s.Else != null)
                .Select(s => s.Statement)
                .ToArray();
            Assert.NotEmpty(windowsBlocks);
            foreach (var dupCall in new[]
            {
                "SetStandaloneRosDistro",
                "SetStandalonePrefixPath",
                "SetStandaloneRmwImplementation",
                "SetStandaloneRcutilsConsoleMode",
            })
            {
                RoslynNegativeContractAssert.AssertNoInvocation(windowsBlocks, dupCall);
            }

            var lyricalCompRoots = R6SelParseWithPartials(
                LyricalRoot + "/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs");
            var awakeMethods = lyricalCompRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Awake"))
                .ToArray();
            Assert.NotEmpty(awakeMethods);
            foreach (var awake in awakeMethods)
            {
                Assert.DoesNotContain(
                    awake.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => string.Equals(a.Left.ToString(), "runtimeShutdownRequested", StringComparison.Ordinal)
                         && a.Right is LiteralExpressionSyntax lit
                         && lit.IsKind(SyntaxKind.FalseLiteralExpression));
            }
            var startMethods = lyricalCompRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Start"))
                .ToArray();
            Assert.NotEmpty(startMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(startMethods, "StartExecutor");

            using (var sdkPkg = StructuredConfigContract.LoadJsonDocument(CoreRoot + "/package.json"))
            {
                R6SelAssertJsonContainsNoFragment(sdkPkg.RootElement, "rclcpp", StringComparison.OrdinalIgnoreCase);
                R6SelAssertJsonContainsNoFragment(sdkPkg.RootElement, "Ros2ForUnity", StringComparison.Ordinal);
            }
        }

        [Fact]
        public void yricalRuntimeSelectionContracts()
        {
            var selector = ParseCSharp(SelectorPath, EditorSymbols);
            var inspector = ParseCSharp(InspectorPath, EditorSymbols);
            var capabilities = ParseCSharp(CapabilityPath, EditorSymbols);
            var guard = ParseCSharp(GuardPath, EditorSymbols);
            var lyricalRt = ParseCSharp(LyricalRuntimePath, EditorSymbols);
            var lyricalComp = ParseCSharp(LyricalComponentPath, EditorSymbols);

            Assert.DoesNotContain(selector.Usings, u => u.Name?.ToString() == "System.Text.RegularExpressions");
            var removeDeps = GetMethod(selector, "RemoveRuntimePackageDependencies");
            AssertInvokedMethod(removeDeps, "ReadManifestJson");
            AssertInvokedMethod(removeDeps, "Properties", receiver: "dependencies");
            AssertInvokedMethod(removeDeps, "Remove", receiver: "property");

            var addDep = GetMethod(selector, "AddRuntimePackageDependency");
            Assert.Contains(addDep.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "JProperty" && oc.ArgumentList?.Arguments[0].ToString() == "packageName");
            AssertInvokedMethod(addDep, "AddAfterSelf", receiver: "anchor");
            AssertHasStringLiteralContaining(addDep, "dependencies object is empty");
            AssertNoInvokedMethod(addDep, "Add", receiver: "lines");

            AssertInvokedMethod(selector, "SerializeManifest");
            AssertInvokedMethod(selector, "DetectLineEnding");
            AssertMemberAccess(selector, "Newtonsoft.Json.Formatting.Indented");

            var getter = GetMethod(selector, "GetCommunicationModeForRuntime");
            var setter = GetMethod(selector, "SetCommunicationMode");
            AssertInvokedMethodWithArg(getter, "GetCommunicationModeSettingsKey", "runtime");
            AssertIdentifierToken(getter, "CommunicationModeEditorUserSettingsKey");
            AssertInvokedMethodWithArg(setter, "GetCommunicationModeSettingsKey", "runtime");

            Assert.Contains(selector.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "ZenohPayloadDiagnostic" && p.Modifiers.Any(SyntaxKind.PublicKeyword));
            var descCtor = GetConstructor(selector, "Ros2ForUnityRuntimeDescriptor");
            AssertAssignment(descCtor, "ZenohPayloadDiagnostic", "zenohPayloadDiagnostic ?? string.Empty");
            AssertInvokedMethod(descCtor, "BuildAvailableCommunicationModes");

            var diagMethod = GetMethod(selector, "ComputeZenohPayloadDiagnostic");
            AssertHasStringLiteralContaining(diagMethod, "rmw_zenoh_cpp native library");
            AssertHasStringLiteralContaining(diagMethod, "StreamingAssets Zenoh router config");
            AssertHasStringLiteralContaining(diagMethod, "Rebuild or re-import the runtime ZIP");

            var descFactory = GetMethod(selector, "TryCreateDescriptor");
            Assert.Contains(descFactory.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(), oc => oc.Type.ToString() == "Ros2ForUnityRuntimeDescriptor");
            Assert.Contains(descFactory.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression is ConditionalExpressionSyntax cond
                     && cond.Condition.ToString() == "descriptor.CommunicationModes.Count == 0"
                     && cond.WhenTrue.IsKind(SyntaxKind.NullLiteralExpression)
                     && cond.WhenFalse.ToString() == "descriptor");

            AssertInvokedMethod(selector, "GetZenohPayloadDiagnostic");
            AssertIdentifierToken(capabilities, "ZenohRmwImplementation");
            AssertNoIdentifierToken(selector, "IsZenohCapableDistro");
            AssertMemberAccess(inspector, "status.SelectedRuntime.ZenohPayloadDiagnostic");
            AssertMemberAccess(inspector, "MessageType.Warning");

            var lyricalCtor = GetConstructor(lyricalRt, "ROS2ForUnity");
            var checkIntegrity = GetMethod(lyricalRt, "CheckIntegrity");
            Assert.True(checkIntegrity.Modifiers.Any(SyntaxKind.PublicKeyword));
            AssertInvokedMethod(checkIntegrity, "GetROSVersionSourced");
            Assert.NotNull(GetMethod(lyricalRt, "FailIntegrity"));
            AssertCallBeforeCall(lyricalCtor, "CheckIntegrity", "SetStandaloneRosDistro");
            AssertInvokedMethodWithSingleArg(lyricalCtor, "CheckROSSupport", "currentRos2Version");
            AssertInvokedMethodWithSingleArg(lyricalCtor, "SetStandaloneRosDistro", "currentRos2Version");
            AssertInvokedMethod(lyricalCtor, "SetStandaloneRmwImplementation");
            AssertHasStringLiteralContaining(lyricalCtor, "ROS2 version: ");
            AssertNoIdentifierToken(lyricalRt, "StackTrace");

            var winBlock = Assert.Single(lyricalCtor.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "GetOS() == Platform.Windows" && s.Else != null);
            Assert.NotNull(GetMethod(lyricalRt, "SetProcessEnvironmentVariable"));
            Assert.NotNull(GetMethod(lyricalRt, "_wputenv_s"));
            foreach (var forbidden in new[] { "SetStandaloneRosDistro", "SetStandalonePrefixPath", "SetStandaloneRmwImplementation", "SetStandaloneRcutilsConsoleMode" })
                Assert.DoesNotContain(winBlock.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, forbidden));

            var completeShutdown = GetMethod(lyricalRt, "CompleteShutdownShared");
            AssertCallBeforeCall(completeShutdown, "StopAllExecutorsForRosShutdown", "CompleteNativeShutdownLocked");
            Assert.NotNull(GetMethod(lyricalRt, "TryReleaseNativeContextLocked"));

            AssertFieldModifiers(lyricalComp, "runtimeShutdownRequested", SyntaxKind.PrivateKeyword, SyntaxKind.VolatileKeyword);
            Assert.NotNull(GetMethod(lyricalComp, "StopAllExecutorsForRosShutdown"));
            Assert.NotNull(GetMethod(lyricalComp, "StopForRosShutdown"));
            Assert.NotNull(GetMethod(lyricalComp, "DisposeNodes"));
            Assert.Contains(lyricalComp.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "ObjectDisposedException");
            Assert.Contains(lyricalComp.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "ros2forUnity" && a.Right.IsKind(SyntaxKind.NullLiteralExpression));
            AssertInvokedMethod(GetMethod(lyricalComp, "Awake"), "PrewarmUnityMainThreadPaths");
            AssertAssignment(lyricalComp, "runtimeShutdownRequested", "false");

            AssertInvokedMethod(GetMethod(guard, "OnPlayModeStateChanged"), "OnExitingEditMode");
            var onExitEdit = GetMethod(guard, "OnExitingEditMode");
            AssertInvokedMethod(onExitEdit, "TryGetMissingZenohRouterDiagnostic");
            AssertAssignment(onExitEdit, "EditorApplication.isPlaying", "false");
            var requireRouter = GetMethod(guard, "TryGetMissingZenohRouterDiagnostic");
            AssertInvokedMethod(requireRouter, "HasR2fuNativeDemand");
            AssertInvokedMethod(requireRouter, "GetRmwImplementationForCommunicationMode");
            AssertMemberAccess(requireRouter, "status.SelectedRuntime");
            AssertIdentifierToken(requireRouter, "communicationMode");
            AssertMemberAccess(requireRouter, "Ros2ForUnityRuntimeSelection.ZenohRmwImplementation");
            AssertInvokedMethod(requireRouter, "IsZenohRouterProcessRunning");

            var nativeDemand = GetMethod(guard, "HasR2fuNativeDemand");
            AssertInvokedMethod(nativeDemand, "CaptureLoadedScenes");
            AssertInvokedMethodWithArg(nativeDemand, "HasExplicitPublishTransport", "R2fuProviderId");
            AssertInvokedMethodWithArg(nativeDemand, "HasExplicitSubscribeTransport", "R2fuProviderId");
            AssertInvokedMethod(nativeDemand, "FindProperty");
            AssertIdentifierToken(nativeDemand, "PublishTransportIdsSerializedProperty");
            AssertIdentifierToken(nativeDemand, "SubscribeTransportIdSerializedProperty");
            AssertInvokedMethod(nativeDemand, "SerializedArrayContains");
            Assert.Contains(nativeDemand.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Resources.FindObjectsOfTypeAll<MonoBehaviour>");
            AssertInvokedMethod(GetMethod(guard, "IsZenohRouterProcessRunning"), "GetProcesses", receiver: "Process");
            AssertHasStringLiteralContaining(guard, "rmw_zenohd");
            AssertHasStringLiteralContaining(guard, "_terunPublishTransportIds");
            AssertIdentifierToken(guard, "TerunInboundEnabledSerializedProperty");
            AssertHasStringLiteralContaining(guard, "_terunSubscribeTransportId");
        }

        [Fact]
        public void untimeSelectionAndPlayModeContracts()
        {
            var selector = ParseCSharp(SelectorPath, EditorSymbols);
            var inspector = ParseCSharp(InspectorPath, EditorSymbols);
            var guard = ParseCSharp(GuardPath, EditorSymbols);
            var provider = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2TransportProvider.cs", EditorSymbols);
            var setupDrawer = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityManagerSetupDrawer.cs", EditorSymbols);
            var providerDrawer = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Editor/Native/TerunR2fuProviderDrawer.cs", EditorSymbols);
            var managerPublish = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.PublishData.cs", EditorSymbols);

            var writeAtomic = GetMethod(selector, "WriteManifestAtomically");
            Assert.Contains(writeAtomic.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "File.Replace"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "tempPath"
                     && i.ArgumentList.Arguments[1].ToString() == "manifestPath"
                     && i.ArgumentList.Arguments[2].Expression.IsKind(SyntaxKind.NullLiteralExpression));
            AssertInvokedMethod(selector, "DetectLineEnding");
            AssertInvokedMethod(selector, "SerializeManifest");
            var resolveLambda = selector.DescendantNodes().OfType<ArgumentSyntax>()
                .First(a => a.NameColon?.Name.Identifier.ValueText == "resolve" && a.ToString().Contains("Client.Resolve()", StringComparison.Ordinal));
            var invalidateCall = selector.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => IsInvokedMethodName(i.Expression, "InvalidateStatusCache") && i.SpanStart > resolveLambda.Span.End);
            var applyEnvCall = selector.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => IsInvokedMethodName(i.Expression, "ApplyCommunicationModeEnvironment") && i.SpanStart > invalidateCall.Span.End);
            Assert.True(resolveLambda.Span.End < invalidateCall.SpanStart && invalidateCall.Span.End < applyEnvCall.SpanStart);

            Assert.Contains(selector.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "EnumerateDirectories")
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "SearchOption.AllDirectories"));
            AssertInvokedMethodWithArg(selector, "HasNativeLibrary", "\"rmw_zenoh_cpp\"");
            AssertHasStringLiteralContaining(selector, ".dll");
            AssertHasStringLiteralContaining(selector, ".so");
            AssertHasStringLiteralContaining(selector, ".dylib");

            var drawPopup = GetMethod(inspector, "DrawRuntimePopup");
            Assert.Contains(drawPopup.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                     && a.Left.ToString() == "popupLabels[0]"
                     && a.Right is LiteralExpressionSyntax literal
                     && literal.IsKind(SyntaxKind.StringLiteralExpression)
                     && literal.Token.ValueText == "No active runtime");
            var runtimeIndexDecl = Assert.Single(drawPopup.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "runtimeIndex");
            var runtimeIndexCond = Assert.IsType<ConditionalExpressionSyntax>(runtimeIndexDecl.Initializer?.Value);
            var runtimeIndexEq = Assert.IsType<BinaryExpressionSyntax>(runtimeIndexCond.Condition);
            Assert.True(runtimeIndexEq.IsKind(SyntaxKind.EqualsExpression));
            Assert.Equal("popupLabels.Length", runtimeIndexEq.Left.ToString());
            Assert.Equal("installed.Length", runtimeIndexEq.Right.ToString());
            Assert.Equal("changedIndex", runtimeIndexCond.WhenTrue.ToString());
            var adjustedIndex = Assert.IsType<BinaryExpressionSyntax>(runtimeIndexCond.WhenFalse);
            Assert.True(adjustedIndex.IsKind(SyntaxKind.SubtractExpression));
            Assert.Equal("changedIndex", adjustedIndex.Left.ToString());
            Assert.Equal("1", adjustedIndex.Right.ToString());
            var drawRestart = GetMethod(inspector, "DrawRestartStatus");
            AssertInvokedMethodWithArg(drawRestart, "GetRuntimePackageRequiringEditorRestart", "status");
            AssertInvokedMethodWithArg(drawRestart, "GetCommunicationModeRequiringEditorRestart", "status");
            AssertNoInvokedMethod(drawRestart, "GetStatus");

            Assert.Contains(guard.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                     && a.Left.ToString() == "CompilationPipeline.compilationFinished"
                     && a.Right.ToString() == "OnCompilationFinished");
            var beforeReload = GetMethod(guard, "OnBeforeAssemblyReload");
            var reloadEarlyExit = Assert.Single(beforeReload.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax be
                     && be.IsKind(SyntaxKind.LogicalAndExpression)
                     && be.Left is PrefixUnaryExpressionSyntax leftNot
                     && leftNot.IsKind(SyntaxKind.LogicalNotExpression)
                     && leftNot.Operand.ToString() == "compilationStartedWhilePlaying"
                     && be.Right is PrefixUnaryExpressionSyntax rightNot
                     && rightNot.IsKind(SyntaxKind.LogicalNotExpression)
                     && rightNot.Operand.ToString() == "EditorApplication.isPlaying");
            var reloadEarlyExitBlock = Assert.IsType<BlockSyntax>(reloadEarlyExit.Statement);
            Assert.IsType<ReturnStatementSyntax>(reloadEarlyExitBlock.Statements.Last());
            var clearCompilationFlag = Assert.Single(beforeReload.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SessionState.SetBool"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "CompilationStartedWhileR2fuPlayModeKey"
                     && i.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.True(reloadEarlyExit.Span.End < clearCompilationFlag.SpanStart);
            AssertReloadReasonConditional(beforeReload, reloadEarlyExit.Span.End, "RequestNativeRuntimeShutdownBeforeReload");
            AssertReloadReasonConditional(beforeReload, reloadEarlyExit.Span.End, "StopPlayModeBeforeNativeReload");
            Assert.NotNull(GetMethod(guard, "ScheduleReloadAssembliesUnlock"));
            AssertInvokedMethod(guard, "UnlockReloadAssemblies", receiver: "EditorApplication");
            AssertMemberAccess(guard, "PlayModeStateChange.ExitingPlayMode");
            AssertMemberAccess(guard, "PlayModeStateChange.EnteredEditMode");

            var sessionClass = Assert.Single(provider.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "Session"
                     && c.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && c.Modifiers.Any(SyntaxKind.SealedKeyword)
                     && c.BaseList?.Types.Any(t => t.Type.ToString() == "ITerunTransportSession") == true);
            var disposeMethod = GetMethod(sessionClass, "Dispose");
            Assert.Contains(disposeMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Volatile.Read"
                     && i.ArgumentList.Arguments.Single().RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                     && i.ArgumentList.Arguments.Single().Expression.ToString() == "_owner");
            Assert.Contains(disposeMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "owner != null && owner.Release(Generation)"
                     && s.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(
                         i => i.Expression.ToString() == "Interlocked.CompareExchange"
                              && i.ArgumentList.Arguments.Count == 3
                              && i.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                              && i.ArgumentList.Arguments[0].Expression.ToString() == "_owner"
                              && i.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.NullLiteralExpression)
                              && i.ArgumentList.Arguments[2].ToString() == "owner"));
            Assert.Contains(provider.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "manager.UnregisterTerunTransportProvider"
                     && i.ArgumentList.Arguments.Single().ToString() == "this");

            AssertIdentifierToken(setupDrawer, "ITerunManagerSetupDrawer");
            Assert.Equal(1, setupDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "TerunManagerSetupDrawerRegistry.Register"));
            Assert.Equal(1, GetMethod(setupDrawer, "Draw").DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => IsInvokedMethodName(i.Expression, "DrawActiveRuntimeSelector")));
            Assert.Equal(1, setupDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => IsInvokedMethodName(i.Expression, "DrawActiveRuntimeSelector")));
            Assert.DoesNotContain(providerDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "DrawActiveRuntimeSelector"));
            var drawExt = GetMethod(managerPublish, "DrawTerunTransportProviderExtensions");
            Assert.Equal(1, drawExt.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "TerunManagerSetupDrawerRegistry.Capture"));
            Assert.Equal(1, drawExt.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "setupDrawer.Draw"));
            Assert.DoesNotContain(setupDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Type.GetType");

            var asmdefPath = Path.Combine(TestSources.RepoRoot, "Packages/ros2/dev.terun.ros2.native/Editor/Unity2Foxglove.Ros2ForUnity.Editor.asmdef".Replace('/', Path.DirectorySeparatorChar));
            var asmdef = JObject.Parse(File.ReadAllText(asmdefPath));
            Assert.Equal("Unity2Foxglove.Ros2ForUnity.Editor", (string)asmdef["name"]);
            Assert.Contains(asmdef["references"] ?? new JArray(), t => (string)t == "Unity.FoxgloveSDK.Editor");
            Assert.Empty(asmdef["defineConstraints"] ?? new JArray());

        }

        /// <summary>
        /// Verifies Phase 163-27 and 163-28 R2FU selector, setup drawer, and custom publisher binding contracts.
        /// </summary>
        [Fact]
        public void nd16328R2fuSelectionAndBindingContractsHold()
        {
            var selectionRoots = B1bEdParseAcrossProfiles(R2fuSelectionPath);
            RoslynNegativeContractAssert.AssertNoInvocation(selectionRoots, "Join",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && (string.Equals(ma.Expression.ToString(), "string", StringComparison.Ordinal)
                            || string.Equals(ma.Expression.ToString(), "String", StringComparison.Ordinal))
                        && call.ArgumentList.Arguments.Count == 2
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "Environment.NewLine", StringComparison.Ordinal)
                        && string.Equals(call.ArgumentList.Arguments[1].Expression.ToString(), "lines", StringComparison.Ordinal));

            var inspectorRoots = B1bEdParseAcrossProfiles(R2fuInspectorPath);
            var drawRestartMethods = B1bEdFindMethods(inspectorRoots, "DrawRestartStatus");
            Assert.NotEmpty(drawRestartMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(drawRestartMethods, "GetStatus",
                call => call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "projectDirectory", StringComparison.Ordinal));

            var switchMethods = B1bEdFindMethods(inspectorRoots, "SwitchAndResolve");
            Assert.NotEmpty(switchMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(switchMethods, "HelpBox",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "EditorGUILayout", StringComparison.Ordinal));

            var setupDrawerRoots = B1bEdParseAcrossProfiles(R2fuSetupDrawerPath);
            RoslynNegativeContractAssert.AssertNoInvocation(setupDrawerRoots, "GetType",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && (string.Equals(ma.Expression.ToString(), "Type", StringComparison.Ordinal)
                            || string.Equals(ma.Expression.ToString(), "System.Type", StringComparison.Ordinal)));

            var bindingRoots = B1bEdParseAcrossProfiles(CustomPublisherBindingPath);
            foreach (var root in bindingRoots)
            {
                var nullCoalesce = root.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.CoalesceExpression)
                                && b.Left is IdentifierNameSyntax id
                                && string.Equals(id.Identifier.ValueText, "payload", StringComparison.Ordinal)
                                && b.Right is InvocationExpressionSyntax inv
                                && inv.Expression is MemberAccessExpressionSyntax ma
                                && string.Equals(ma.Expression.ToString(), "Array", StringComparison.Ordinal)
                                && ma.Name is GenericNameSyntax gn
                                && string.Equals(gn.Identifier.ValueText, "Empty", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(nullCoalesce);
            }
        }

        /// <summary>
        /// Verifies the R2FU package validators, Lyrical Zenoh mirror documentation/builder alignment,
        /// Phase107 optional runtime boundary method, and core smoke script helpers.
        /// </summary>
        [Fact]
        public void uPackageValidatorsAndLyricalMirrorContractsHold()
        {
            const string pyR2fuProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])

core = ast.parse((repo / 'Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package/core.py').read_text(encoding='utf-8'))
core_names = {
    n.targets[0].id
    for n in core.body
    if isinstance(n, ast.Assign) and len(n.targets) == 1 and isinstance(n.targets[0], ast.Name)
}
for sym in ('RVIZ_POINTCLOUD2_SAMPLE', 'RVIZ_SAMPLE', 'RVIZ_MARKERARRAY_SAMPLE', 'FORBIDDEN_RUNTIME_TOKENS'):
    assert sym in core_names, sym
core_strs = {n.value for n in ast.walk(core) if isinstance(n, ast.Constant) and isinstance(n.value, str)}
assert any('RViz2 PointCloud2 Acceptance' in s for s in core_strs)
assert any('RViz2 MarkerArray Acceptance' in s for s in core_strs)
assert any('External Adapter' in s for s in core_strs)

bc = ast.parse((repo / 'Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package/boundary_checks.py').read_text(encoding='utf-8'))
bc_fns = {n.name: n for n in bc.body if isinstance(n, ast.FunctionDef)}
assert 'check_runtime_source_boundary' in bc_fns
assert any(isinstance(n, ast.Name) and n.id == 'FORBIDDEN_RUNTIME_TOKENS'
           for n in ast.walk(bc_fns['check_runtime_source_boundary']))

lyrical_pf = ast.parse((repo / 'Scripts/ros2forunity/windows/lyrical/Decomposed/build_r2fu_runtime_package/02_package_files.py').read_text(encoding='utf-8'))
lyrical_strs = [n.value for n in ast.walk(lyrical_pf) if isinstance(n, ast.Constant) and isinstance(n.value, str)]
assert any('byte-identical' in s for s in lyrical_strs)

smoke_f = ast.parse((repo / 'Scripts/smoke/test_core_smoke_scripts/foundation.py').read_text(encoding='utf-8'))
assert any(isinstance(n, ast.FunctionDef) and n.name == 'load_smoke_module' for n in smoke_f.body)
smoke_p110 = ast.parse((repo / 'Scripts/smoke/test_core_smoke_scripts/phase110_fetch_tests.py').read_text(encoding='utf-8'))
assert any(isinstance(n, ast.FunctionDef) and n.name == 'test_phase110_import_does_not_exit_when_ros2_env_helper_is_missing'
           for n in ast.walk(smoke_p110))
print('OK')
";
            P47ScAssertPythonProbe(pyR2fuProbe, "R2FU package validators and core smoke AST contracts");

            var lyricalReadmeLines = File.ReadLines(P47ScResolveFile(
                "Packages/ros2/runtimes/dev.terun.ros2.runtime.lyrical.win64/README.md")).ToArray();
            Assert.Contains(lyricalReadmeLines, l => P47ScHasSub(l, "StreamingAssets/Ros2ForUnity/share"));
            Assert.Contains(lyricalReadmeLines, l => P47ScHasSub(l, "byte-identical"));
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static string[] GatherStringLiterals(SyntaxNode root)
        {
            return root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();
        }

        private static (int ExitCode, string Stdout, string Stderr) RunPythonProbe(string script, string repoRoot)
        {
            var python = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "python" : "python3";
            var psi = new ProcessStartInfo(python)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);
            using var proc = Process.Start(psi);
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            return (proc.ExitCode, stdout, stderr);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var text = File.ReadAllText(ResolveFile(relativePath));
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(text, options).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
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

        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        private const string R2fuRoot = "Packages/ros2/dev.terun.ros2.native";

        private const string LyricalRoot = "Packages/ros2/runtimes/dev.terun.ros2.runtime.lyrical.win64";

        private static bool R6SelIsTypeReceiverNamed(ExpressionSyntax expr, string typeSimpleName)
        {
            var terminal = expr switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
                _ => null,
            };
            return string.Equals(terminal, typeSimpleName, StringComparison.Ordinal);
        }

        private static IReadOnlyList<CompilationUnitSyntax> R6SelParseWithPartials(string primaryRelativePath)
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

        private static void R6SelAssertNoTokenOrLiteral(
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

        private static void R6SelAssertJsonContainsNoFragment(
            JsonElement element,
            string fragment,
            StringComparison comparison)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.False(
                            prop.Name.IndexOf(fragment, comparison) >= 0,
                            "Forbidden JSON key fragment '" + fragment + "': " + prop.Name);
                        R6SelAssertJsonContainsNoFragment(prop.Value, fragment, comparison);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        R6SelAssertJsonContainsNoFragment(item, fragment, comparison);
                    break;
                case JsonValueKind.String:
                    var val = element.GetString() ?? string.Empty;
                    Assert.False(
                        val.IndexOf(fragment, comparison) >= 0,
                        "Forbidden JSON string fragment '" + fragment + "': " + val);
                    break;
            }
        }

        private const string SelectorPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs";

        private const string InspectorPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelectorInspector.cs";

        private const string CapabilityPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeCapabilityModel.cs";

        private const string GuardPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimePlayModeGuard.cs";

        private const string LyricalRuntimePath = "Packages/ros2/runtimes/dev.terun.ros2.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs";

        private const string LyricalComponentPath = "Packages/ros2/runtimes/dev.terun.ros2.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs";

        private static readonly string[] EditorSymbols = { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };

        private static CompilationUnitSyntax ParseCSharp(string relativePath, params string[] symbols)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected C# file: " + relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: symbols);
            var mainRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
            var directory = Path.GetDirectoryName(fullPath) ?? string.Empty;
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            var decomposedDir = Path.Combine(directory, "Decomposed", stem);
            var partFiles = Directory.GetFiles(directory, stem + ".*.cs");
            if (Directory.Exists(decomposedDir))
                partFiles = partFiles.Concat(Directory.GetFiles(decomposedDir, "*.cs")).ToArray();
            if (partFiles.Length == 0)
                return mainRoot;

            var parts = partFiles.OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p), options).GetCompilationUnitRoot())
                .ToArray();
            var usings = mainRoot.Usings.AddRange(parts.SelectMany(p => p.Usings));
            var members = mainRoot.Members.AddRange(parts.SelectMany(p => p.Members));
            return SyntaxFactory.CompilationUnit(mainRoot.Externs, usings, mainRoot.AttributeLists, members);
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
            => Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static ConstructorDeclarationSyntax GetConstructor(SyntaxNode root, string typeName)
            => Assert.Single(root.DescendantNodes().OfType<ConstructorDeclarationSyntax>(), c => c.Identifier.ValueText == typeName);

        private static void AssertFieldModifiers(SyntaxNode root, string name, params SyntaxKind[] requiredModifiers)
        {
            var field = Assert.Single(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));
            foreach (var mod in requiredModifiers)
                Assert.True(field.Modifiers.Any(mod), $"Field {name} missing modifier {mod}");
        }

        private static void AssertAssignment(SyntaxNode root, string left, string right)
            => Assert.Contains(root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Left.ToString() == left && a.Right.ToString() == right);

        private static void AssertCallBeforeCall(SyntaxNode root, string firstMethod, string secondMethod)
        {
            var first = root.DescendantNodes().OfType<InvocationExpressionSyntax>().First(i => IsInvokedMethodName(i.Expression, firstMethod));
            var second = root.DescendantNodes().OfType<InvocationExpressionSyntax>().First(i => IsInvokedMethodName(i.Expression, secondMethod));
            Assert.True(first.Span.End < second.SpanStart, $"{firstMethod} must precede {secondMethod}");
        }

        private static void AssertInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertInvokedMethodWithArg(SyntaxNode root, string methodName, string argText)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == argText));

        private static void AssertInvokedMethodWithSingleArg(SyntaxNode root, string methodName, string argText)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression.ToString() == argText);

        private static void AssertNoInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertMemberAccess(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == expected);

        private static void AssertIdentifierToken(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertNoIdentifierToken(SyntaxNode root, string name)
            => Assert.DoesNotContain(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertHasStringLiteralContaining(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains(expected, StringComparison.Ordinal));

        private static void AssertReloadReasonConditional(SyntaxNode method, int afterPosition, string methodName)
        {
            Assert.Contains(method.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.SpanStart > afterPosition
                     && IsInvokedMethodName(i.Expression, methodName)
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression is ConditionalExpressionSyntax cond
                     && cond.Condition.ToString() == "compilationStartedWhilePlaying"
                     && cond.WhenTrue is LiteralExpressionSyntax wt
                     && wt.IsKind(SyntaxKind.StringLiteralExpression)
                     && wt.Token.ValueText == "script compilation assembly reload"
                     && cond.WhenFalse is LiteralExpressionSyntax wf
                     && wf.IsKind(SyntaxKind.StringLiteralExpression)
                     && wf.Token.ValueText == "assembly reload");
        }

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };

        private const string R2fuSelectionPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs";

        private const string R2fuInspectorPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelectorInspector.cs";

        private const string R2fuSetupDrawerPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityManagerSetupDrawer.cs";

        private const string CustomPublisherBindingPath = "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2CustomPublisherBinding.cs";

        private static IReadOnlyList<CompilationUnitSyntax> B1bEdParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in B1bEdCollectSourceSet(relativePath))
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static IReadOnlyList<string> B1bEdCollectSourceSet(string relativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var results = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs").OrderBy(p => p, StringComparer.Ordinal))
                results.Add(Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/'));
            var decomposedDir = Path.Combine(dir, "Decomposed", stem);
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    results.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }
            return results;
        }

        private static MethodDeclarationSyntax[] B1bEdFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        private static bool P47ScHasSub(string text, string needle)
            => text != null && text.IndexOf(needle, StringComparison.Ordinal) >= 0;

        private static void P47ScAssertPythonProbe(string script, string label)
        {
            var repoRoot = Path.GetDirectoryName(P47ScResolveFile("README.md"));
            var python = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "python" : "python3";
            var psi = new ProcessStartInfo(python)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);
            using var proc = Process.Start(psi);
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            Assert.True(proc.ExitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"{label} failed (exit={proc.ExitCode}): stdout={stdout} stderr={stderr}");
        }

        private static string P47ScResolveFile(string relativePath)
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
    }
}
