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
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Domain", "Ros2ForUnity")]
    public sealed class R2fuPackageContractsTests
    {
        [Fact]
        public void ridgeAndR2fuBoundaryContracts()
        {
            var tcp = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTcpClient.cs");
            var shell = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeRuntimeShell.cs");
            var selector = ParseCSharp(SelectorPath, EditorSymbols);
            var inspector = ParseCSharp(InspectorPath, EditorSymbols);
            var guard = ParseCSharp(GuardPath, EditorSymbols);
            var helper = ParseCSharp("Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/PhaseRos2ForUnityValidationHelpers.cs");
            var frame = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeFrame.cs");

            var connectCall = tcp.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "task.Wait" && i.ArgumentList.Arguments.Any(a => a.ToString() == "timeoutMs"));
            var nullClientAssign = tcp.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Left.ToString() == "client" && a.Right.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.True(connectCall.Span.End < nullClientAssign.SpanStart);
            Assert.Contains(tcp.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                c => c.Expression.ToString() == "client" && c.WhenNotNull.ToString() == ".Dispose()");
            AssertFieldExists(shell, "_sendTimeoutMs");
            AssertFieldExists(shell, "_joinTimeoutMs");

            var writeAtomic = GetMethod(selector, "WriteManifestAtomically");
            Assert.Contains(writeAtomic.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "File.Replace"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "tempPath"
                     && i.ArgumentList.Arguments[1].ToString() == "manifestPath"
                     && i.ArgumentList.Arguments[2].Expression.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.Contains(selector.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "File.Replace"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "tempPath"
                     && i.ArgumentList.Arguments[1].ToString() == "manifestPath"
                     && i.ArgumentList.Arguments[2].Expression.IsKind(SyntaxKind.NullLiteralExpression));
            AssertInvokedMethod(selector, "BuildRuntimePackageReference");
            var buildRef = GetMethod(selector, "BuildRuntimePackageReference");
            Assert.Contains(buildRef.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "GetRelativePath")
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].Expression.ToString() == "projectPackagesDirectory"
                     && i.ArgumentList.Arguments[1].Expression.ToString() == "runtimePackageDirectory");
            Assert.DoesNotContain(selector.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                     && l.Token.ValueText.Contains("file:../../Packages/", StringComparison.Ordinal));
            Assert.Contains(selector.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "status.SelectedRuntime == null");
            AssertInvokedMethod(selector, "RestoreProcessEnvironment");
            AssertInvokedMethodWithArg(selector, "Set", "\"RMW_IMPLEMENTATION\"");

            Assert.NotNull(GetMethod(inspector, "DrawPendingResolveMessage"));
            var switchMethod = GetMethod(inspector, "SwitchAndResolve");
            var pendingAssign = switchMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.Left.ToString() == "_pendingResolveMessage");
            var switchCall = switchMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => IsInvokedMethodName(i.Expression, "SwitchActiveRuntimePackage"));
            Assert.True(pendingAssign.Span.End < switchCall.SpanStart);
            AssertNoInvokedMethod(switchMethod, "HelpBox", receiver: "EditorGUILayout");

            AssertHasStringLiteralContaining(guard, "assembly reload is continuing before Play Mode fully exited");
            AssertMemberAccess(guard, "EditorApplication.isPlayingOrWillChangePlaymode");
            AssertInvokedMethod(guard, "LockReloadAssemblies", receiver: "EditorApplication");
            AssertInvokedMethod(guard, "RequestNativeRuntimeShutdownBeforeReload");
            AssertIdentifierToken(guard, "TerunLoadedSceneContractProbe");
            AssertIdentifierToken(guard, "Ros2UnityComponentSuffix");
            Assert.DoesNotContain(guard.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "ROS2.ROS2UnityComponent");
            AssertHasStringLiteralContaining(guard, "ShutdownShared");

            var lockMethod = GetMethod(guard, "LockReloadAssembliesForNativePlayMode");
            AssertInvokedMethod(lockMethod, "Log", receiver: "Debug");
            AssertNoInvokedMethod(lockMethod, "LogWarning", receiver: "Debug");
            var persistedLockCall = lockMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "SessionState.GetBool"
                            && i.ArgumentList.Arguments.Any(a => a.ToString() == "ReloadAssembliesLockedForR2fuKey"));
            var lockCall = lockMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "EditorApplication.LockReloadAssemblies");
            Assert.True(persistedLockCall.Span.End < lockCall.SpanStart);
            AssertAssignment(lockMethod, "_reloadAssembliesLockedForR2fu", "true");

            var shutdownMethod = GetMethod(guard, "RequestNativeRuntimeShutdownBeforeReload");
            AssertInvokedMethod(shutdownMethod, "Log", receiver: "Debug");
            AssertNoInvokedMethod(shutdownMethod, "LogWarning", receiver: "Debug");
            AssertHasStringLiteralContaining(guard, "failed to unlock editor assembly reloads after Play Mode exit");
            AssertHasStringLiteralContaining(guard, "native shutdown hook failed");
            AssertInvokedMethod(guard, "LogWarning", receiver: "Debug");

            Assert.Contains(helper.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Declaration?.Type.ToString() == "FileNotFoundException");
            AssertHasStringLiteralContaining(helper, "git is not in PATH");

            var payloadMem = Assert.Single(frame.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "PayloadMemory");
            Assert.True(payloadMem.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.Equal("ReadOnlyMemory<byte>", payloadMem.Type.ToString());
            AssertHasStringLiteralContaining(frame, "Use PayloadMemory for a non-allocating read-only view");
        }

        /// <summary>
        /// Verifies Phase 100, Phase 105, and Phase 111F negative Roslyn AST and MSBuild project boundaries.
        /// </summary>
        [Fact]
        public void o111FNegativeBoundaryContractsHold()
        {
            var writerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeFrameWriter.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                writerRoots,
                "Write",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "stream", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(arg =>
                        string.Equals(arg.Expression.ToString(), "frame.Payload", StringComparison.Ordinal)));

            var transformRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(transformRoots, "PublishRos2Transform");

            const string r2fuScripts = "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts";

            var r2fuRuntimeRoots = PythonAstProbeHelpers.B1aCiParseDecomposedAcrossProfiles(r2fuScripts + "/ROS2ForUnity.cs");
            foreach (var root in r2fuRuntimeRoots)
                Assert.Empty(root.DescendantNodes().OfType<DestructorDeclarationSyntax>());

            var r2fuNodeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(r2fuScripts + "/ROS2Node.cs");
            foreach (var root in r2fuNodeRoots)
                Assert.Empty(root.DescendantNodes().OfType<DestructorDeclarationSyntax>());

            var r2fuCompRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(r2fuScripts + "/ROS2UnityComponent.cs");
            foreach (var root in r2fuCompRoots)
                Assert.Empty(RoslynNegativeContractAssert.FindMethodsByName(root, "OnDisable"));

            var r2fuCoreRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(r2fuScripts + "/ROS2UnityCore.cs");
            foreach (var root in r2fuCoreRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(field =>
                        field.Modifiers.Any(mod => mod.IsKind(SyntaxKind.VolatileKeyword))
                        && string.Equals(field.Declaration.Type.ToString(), "bool", StringComparison.Ordinal)
                        && field.Declaration.Variables.Any(v =>
                            string.Equals(v.Identifier.ValueText, "cachedOk", StringComparison.Ordinal))),
                    "ROS2UnityCore must keep cachedOk non-volatile.");
            }

            var timeUtilsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(r2fuScripts + "/Time/TimeUtils.cs");
            foreach (var root in timeUtilsRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<CastExpressionSyntax>().Any(cast =>
                        string.Equals(cast.Type.ToString(), "uint", StringComparison.Ordinal)
                        && cast.Expression.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>().Any(bin =>
                            bin.IsKind(SyntaxKind.ModuloExpression)
                            && string.Equals(bin.Left.ToString(), "nanosec", StringComparison.Ordinal))),
                    "TimeUtils must avoid direct (uint)(nanosec % ...) modulo casts.");
            }

            var sensorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(r2fuScripts + "/Sensor.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(sensorRoots, "clockSubscriber");
        }

        private const string SelectorPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs";

        private const string InspectorPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelectorInspector.cs";

        private const string GuardPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimePlayModeGuard.cs";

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

        private static void AssertFieldExists(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

        private static void AssertAssignment(SyntaxNode root, string left, string right)
            => Assert.Contains(root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Left.ToString() == left && a.Right.ToString() == right);

        private static void AssertInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertInvokedMethodWithArg(SyntaxNode root, string methodName, string argText)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == argText));

        private static void AssertNoInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertMemberAccess(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == expected);

        private static void AssertIdentifierToken(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertHasStringLiteralContaining(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains(expected, StringComparison.Ordinal));

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };
    }
}
