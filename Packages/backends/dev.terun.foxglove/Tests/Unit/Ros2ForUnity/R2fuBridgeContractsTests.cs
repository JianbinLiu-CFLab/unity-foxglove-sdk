// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Consolidated Ros2ForUnity contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Domain", "Ros2ForUnity")]
    public sealed class R2fuBridgeContractsTests
    {
        [Fact]
        public void VendoredRuntimeAndTimeContracts()
        {
            var r2fuEditorRoot = ParseR2fuCSharp(RuntimeScripts + "/ROS2ForUnity.cs", includeEditor: true);
            var r2fuPlayerRoot = ParseR2fuCSharp(RuntimeScripts + "/ROS2ForUnity.cs", includeEditor: false);
            var r2fuLifecycleEditor = ParseR2fuCSharp(RuntimeScripts + "/ROS2ForUnity.Lifecycle.cs", includeEditor: true);
            var r2fuLifecyclePlayer = ParseR2fuCSharp(RuntimeScripts + "/ROS2ForUnity.Lifecycle.cs", includeEditor: false);

            Assert.Contains(r2fuEditorRoot.Usings, u => u.Name.ToString() == "UnityEditor");
            Assert.DoesNotContain(r2fuPlayerRoot.Usings, u => u.Name.ToString() == "UnityEditor");
            Assert.Contains(r2fuEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, "FindForAssetPath"));
            Assert.DoesNotContain(r2fuPlayerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, "FindForAssetPath"));

            Assert.Contains(r2fuLifecycleEditor.Usings, u => u.Name.ToString() == "UnityEditor");
            Assert.DoesNotContain(r2fuLifecyclePlayer.Usings, u => u.Name.ToString() == "UnityEditor");
            foreach (var editorToken in new[] { "UnityEditor", "EditorApplication", "AssemblyReloadEvents", "PackageInfo", "AssetDatabase" })
                Assert.DoesNotContain(r2fuLifecyclePlayer.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == editorToken);

            Assert.Empty(r2fuEditorRoot.DescendantNodes().OfType<DestructorDeclarationSyntax>());
            Assert.Empty(r2fuLifecycleEditor.DescendantNodes().OfType<DestructorDeclarationSyntax>());
            Assert.Contains(r2fuEditorRoot.DescendantNodes().OfType<EnumDeclarationSyntax>(), e => e.Identifier.ValueText == "LifecycleState");
            Assert.Contains(r2fuEditorRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(), v => v.Identifier.ValueText == "referenceCount");
            Assert.Contains(r2fuLifecycleEditor.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "AcquireContextOwner");
            Assert.Contains(r2fuLifecycleEditor.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Dispose" && m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.ReturnType.ToString() == "void");
            Assert.Contains(r2fuLifecycleEditor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "GC.SuppressFinalize" && i.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.ThisExpression));

            var completeShutdown = Assert.Single(r2fuLifecycleEditor.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CompleteShutdownShared");
            var shutdownLoop = Assert.Single(completeShutdown.Body.Statements.OfType<ForStatementSyntax>());
            var loopBlock = Assert.IsType<BlockSyntax>(shutdownLoop.Statement);
            var stopTry = Assert.Single(loopBlock.Statements.OfType<TryStatementSyntax>(),
                t => t.Block.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(
                    a => a.Left.ToString() == "executorsStopped"
                         && a.Right is InvocationExpressionSyntax inv
                         && inv.Expression.ToString() == "ROS2UnityComponent.StopAllExecutorsForRosShutdown"));
            var releaseLock = Assert.Single(loopBlock.Statements.OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "initMutex"
                     && l.Statement.DescendantNodes().OfType<IfStatementSyntax>().Any(
                         s => s.Condition.ToString() == "executorsStopped"));
            Assert.True(loopBlock.Statements.IndexOf(stopTry) < loopBlock.Statements.IndexOf(releaseLock));
            var nativeGate = Assert.Single(releaseLock.Statement.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "executorsStopped");
            var nativeCall = Assert.Single(completeShutdown.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "CompleteNativeShutdownLocked"));
            Assert.True(nativeGate.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>().Contains(nativeCall),
                "The sole CompleteNativeShutdownLocked() call in CompleteShutdownShared must execute inside if (executorsStopped).");
            Assert.DoesNotContain(completeShutdown.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "TryReleaseNativeContextLocked"));
            var completeNative = Assert.Single(r2fuLifecycleEditor.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CompleteNativeShutdownLocked");
            AssertInvokedMethod(completeNative, "TryReleaseNativeContextLocked");

            var nodeRoot = ParseR2fuCSharp(RuntimeScripts + "/ROS2Node.cs");
            var nodeClass = Assert.Single(nodeRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "ROS2Node");
            Assert.Contains(nodeClass.BaseList.Types, t => t.Type.ToString() == "IDisposable");
            Assert.Empty(nodeClass.DescendantNodes().OfType<DestructorDeclarationSyntax>());
            Assert.Contains(nodeClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Ros2cs.TryRemoveNode");
            Assert.Contains(nodeClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Dispose" && m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.ReturnType.ToString() == "void");
            Assert.Contains(nodeClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryDispose" && m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.ReturnType.ToString() == "bool");

            var compRoot = ParseR2fuCSharp(RuntimeScripts + "/ROS2UnityComponent.cs");
            var compClass = Assert.Single(compRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "ROS2UnityComponent");
            AssertIdentifier(compClass, "ROS2ExecutorLifecycle");
            Assert.Contains(compClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDestroy");
            Assert.DoesNotContain(compClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDisable");
            Assert.Contains(compClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "executor.Stop");
            AssertInvokedMethod(compClass, "DisposeNodes");
            Assert.Contains(compClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CaptureSnapshot");
            Assert.Contains(compClass.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.Left.ToString() == "snapshotVersion" && b.Right.ToString() == "collectionVersion");
            Assert.Contains(compClass.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(), oc => oc.Type.ToString() == "ROS2ExecutorSnapshot");
            var compExecSet = Assert.Single(compClass.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "executableActionSet"));
            Assert.True(compExecSet.Modifiers.Any(SyntaxKind.PrivateKeyword));
            Assert.Equal("HashSet<Action>", compExecSet.Declaration.Type.ToString());
            Assert.Contains(compClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "executableActionSet.Add" && i.ArgumentList.Arguments[0].ToString() == "executable");
            Assert.Contains(compClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "executableActionSet.Remove" && i.ArgumentList.Arguments[0].ToString() == "executable");
            Assert.Contains(compClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "StopExecutor" && m.Modifiers.Any(SyntaxKind.PrivateKeyword) && m.ReturnType.ToString() == "bool");
            Assert.Contains(compClass.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "executor.IsExecutorThread");
            AssertInvokedMethod(compClass, "MarkRuntimeShutdownPendingExecutor");
            AssertInvokedMethod(compClass, "QuarantineNodesAfterExecutorTimeout");
            Assert.Contains(compClass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "TryDetachRuntimeState")
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "executorStopped"
                     && i.ArgumentList.Arguments[1].RefKindKeyword.IsKind(SyntaxKind.OutKeyword)
                     && i.ArgumentList.Arguments[1].Expression.ToString() == "instance");

            var coreRoot = ParseR2fuCSharp(RuntimeScripts + "/ROS2UnityCore.cs");
            var coreClass = Assert.Single(coreRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "ROS2UnityCore");
            Assert.Contains(coreClass.BaseList.Types, t => t.Type.ToString() == "IDisposable");
            AssertIdentifier(coreClass, "ROS2ExecutorLifecycle");
            Assert.Contains(coreClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "executor.DisposeLifecycle");
            Assert.Contains(coreClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CaptureSnapshot");
            Assert.Contains(coreClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "SnapshotFinished");
            Assert.Contains(coreClass.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.Left.ToString() == "snapshotVersion" && b.Right.ToString() == "collectionVersion");
            Assert.Contains(coreClass.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(), oc => oc.Type.ToString() == "ROS2ExecutorSnapshot");
            var coreExecSet = Assert.Single(coreClass.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "executableActionSet"));
            Assert.True(coreExecSet.Modifiers.Any(SyntaxKind.PrivateKeyword));
            Assert.Equal("HashSet<Action>", coreExecSet.Declaration.Type.ToString());
            Assert.Contains(coreClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "executableActionSet.Add" && i.ArgumentList.Arguments[0].ToString() == "executable");
            Assert.Contains(coreClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "executableActionSet.Remove" && i.ArgumentList.Arguments[0].ToString() == "executable");
            Assert.Contains(coreClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "StopExecutor" && m.Modifiers.Any(SyntaxKind.PrivateKeyword) && m.ReturnType.ToString() == "bool");
            Assert.Contains(coreClass.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "lifecycle.IsExecutorThread");
            Assert.Contains(coreClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "lifecycle.Stop");
            AssertInvokedMethod(coreClass, "QuarantineNodesAfterExecutorTimeout");
            Assert.Contains(coreClass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "TryDetachRuntimeState")
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "executorStopped"
                     && i.ArgumentList.Arguments[1].RefKindKeyword.IsKind(SyntaxKind.OutKeyword)
                     && i.ArgumentList.Arguments[1].Expression.ToString() == "instance");
            Assert.Contains(coreClass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Monitor.Enter"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "mutex"
                     && i.ArgumentList.Arguments[1].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                     && i.ArgumentList.Arguments[1].Expression.ToString() == "lockTaken");
            Assert.Contains(coreClass.DescendantNodes().OfType<IfStatementSyntax>(), s => s.Condition.ToString() == "lockTaken");
            var cachedOk = Assert.Single(coreClass.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "cachedOk"));
            Assert.DoesNotContain(cachedOk.Modifiers, m => m.IsKind(SyntaxKind.VolatileKeyword));

            var dotnetTimeRoot = ParseR2fuCSharp(RuntimeScripts + "/Time/DotnetTimeSource.cs");
            Assert.Contains(dotnetTimeRoot.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.DivideExpression) && b.Right.ToString().Contains("Stopwatch.Frequency", StringComparison.Ordinal));

            var timeUtilsRoot = ParseR2fuCSharp(RuntimeScripts + "/Time/TimeUtils.cs");
            Assert.Contains(timeUtilsRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Math.Floor" && i.ArgumentList.Arguments[0].ToString() == "secondsIn");
            AssertIdentifier(timeUtilsRoot, "fractionalSeconds");
            Assert.Contains(timeUtilsRoot.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                     && b.Left.ToString() == "wholeNanoseconds"
                     && b.Right.ToString() == "NanosecondsPerSecond");
            Assert.DoesNotContain(timeUtilsRoot.DescendantNodes().OfType<CastExpressionSyntax>(),
                c => c.Type.ToString() == "uint" && c.Expression.ToString().Contains("nanosec %", StringComparison.Ordinal));

            var sensorRoot = ParseR2fuCSharp(RuntimeScripts + "/Sensor.cs");
            Assert.Contains(sensorRoot.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString().Contains("readings == null || !publishing || publisherOwnership == null", StringComparison.Ordinal));
            Assert.DoesNotContain(sensorRoot.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == "clockSubscriber");

            foreach (var example in new[] { "ROS2TalkerExample.cs", "ROS2ListenerExample.cs", "ROS2ClientExample.cs", "ROS2ServiceExample.cs", "ROS2PerformanceTest.cs", "PostInstall.cs" })
            {
                var fullPath = Path.Combine(TestSources.RepoRoot, (RuntimeScripts + "/" + example).Replace('/', Path.DirectorySeparatorChar));
                Assert.False(File.Exists(fullPath), "Leaky upstream example must not ship: " + example);
            }
        }

        /// <summary>
        /// Verifies Phase138L PointCloud2 bridge/publisher AST boundaries, README documentation, and registry wiring.
        /// </summary>
        [Fact]
        public void PointCloudBridgeDocsAndRegistryContractsHold()
        {
            var bridgeRoots = B3R1ParseRequiredSourceSet(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs",
                B3R1PackedPointCloudBridgeSiblings);
            B3R1AssertNoSymbolOrLiteralContaining(bridgeRoots, "VirtualLidarPointCloud2Sample", StringComparison.Ordinal);

            var publisherRoots = B3R1ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs",
                B3R1PointCloudPublisherSiblings);
            B3R1AssertNoSymbolOrLiteralContaining(publisherRoots, "tf2_msgs", StringComparison.Ordinal);
            B3R1AssertNoSymbolOrLiteralContaining(publisherRoots, "EnsurePackedPointCloudTfAnchorInitialized", StringComparison.Ordinal);

            var builderRoots = B3R1ParseRequiredSourceSet(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityPointCloud2MessageBuilder.cs");
            foreach (var root in builderRoots)
            {
                var frameBuildOverloads = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "Build", StringComparison.Ordinal)
                                && m.ParameterList.Parameters.Count > 0
                                && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "PointCloudFrame", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(frameBuildOverloads);
            }

            var r2fuReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/ros2/dev.terun.ros2.native/README.md");
            var r2fuLines = B3R1AllDocLines(r2fuReadme);
            foreach (var token in new[]
            {
                "No extra smoke component is required",
                "Publish PointCloud2 TF Anchor",
                "Enable it only as an RViz fallback",
                "/tf",
                "ros2 topic info /points",
                "ros2 topic hz /points",
                "ros2 topic bw /points",
                "ros2 topic echo /points --once",
            })
            {
                B3R1AssertContainsLine(r2fuLines, token, StringComparison.Ordinal);
            }

            var sampleReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/ros2/dev.terun.ros2.native/Samples~/Virtual LiDAR PointCloud2 Digital Twin/README.md");
            var sampleLines = B3R1AllDocLines(sampleReadme);
            foreach (var token in new[]
            {
                "not required for the product path",
                "FoxgloveManager",
                "PointCloud2 Native",
                "Publish PointCloud2 TF Anchor",
                "Enable it only as an RViz fallback",
                "/points",
            })
            {
                B3R1AssertContainsLine(sampleLines, token, StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// Verifies the TransportStats.cs.meta GUID, camera compressed-topic alias doc/body,
        /// R2FU PointCloud2 field caching, IMU allocation comment, Ros2BridgeFrame validation bypass
        /// for pre-validated callers, provider Publish wiring, and R2FU guard sentinel literals.
        /// </summary>
        [Fact]
        public void TransportStatsMetaCameraAliasAndR2fuBuildersContractsHold()
        {
            var meta = StructuredYamlContract.ParseYamlMappingLines(File.ReadAllLines(ResolveFile(
                "Packages/backends/dev.terun.foxglove/Runtime/Transport/Common/TransportStats.cs.meta")));
            Assert.Equal("ff999633f6d940a38ffcfbb1cd78dd9b", meta.GetScalar("guid"));

            var resolver = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraSensorProfileResolver.cs");
            var resolveImage = FindMethod(resolver, "ResolveImageTopic");
            Assert.NotNull(resolveImage.ExpressionBody);
            Assert.True(SyntaxFactory.AreEquivalent(
                resolveImage.ExpressionBody.Expression,
                SyntaxFactory.ParseExpression("ResolveCompressedImageTopic(sensorUnitProfile, fallbackTopic)")));

            var pcBuilder = ParseTree(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityPointCloud2MessageBuilder.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var cachedField = pcBuilder.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == "s_cachedFields");
            var cachedDecl = Assert.IsType<FieldDeclarationSyntax>(cachedField.Parent.Parent);
            Assert.Equal("sensor_msgs.msg.PointField[]", cachedDecl.Declaration.Type.ToString());
            Assert.Contains(cachedDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(cachedDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            var createFields = FindMethod(pcBuilder, "CreateFields");
            Assert.Contains(createFields.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "FieldsMatch"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "s_cachedFields"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "packedFields"
                    && s.Statement is ReturnStatementSyntax ret
                    && ret.Expression?.ToString() == "s_cachedFields");
            Assert.Contains(createFields.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "s_cachedFields"
                    && a.Right.ToString() == "fields");
            var fieldsMatch = FindMethod(pcBuilder, "FieldsMatch");
            Assert.Contains(fieldsMatch.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "string.Equals"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "cached.Name"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "field.Name"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "StringComparison.Ordinal");

            var imuBuilder = ParseTree(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityImuMessageBuilder.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");

            var bridgeFrame = ParseTree("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeFrame.cs");
            var createValidated = FindMethod(bridgeFrame, "CreateValidated");
            Assert.Contains(createValidated.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            Assert.Contains(createValidated.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("Ros2BridgeFrame", createValidated.ReturnType.ToString());
            Assert.Contains(createValidated.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon?.Name.Identifier.ValueText == "validateSchema"
                    && a.Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(bridgeFrame.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .SelectMany(c => c.DescendantNodes().OfType<IfStatementSyntax>()),
                s => s.Condition is BinaryExpressionSyntax bin
                    && bin.IsKind(SyntaxKind.LogicalAndExpression)
                    && bin.Left.ToString() == "validateSchema"
                    && bin.Right is PrefixUnaryExpressionSyntax unary
                    && unary.Operand is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "FoxgloveRos2MsgSchemaCatalog.TryGet");

            var guardHelper = ParseTree("Packages/backends/dev.terun.foxglove/Tests/Unit/Harness/R2fuGuardHelperOptimizationTests.cs");
            var guardLiterals = GatherStringLiterals(guardHelper);
            Assert.Contains("README.md", guardLiterals);
            Assert.Contains("Unity2Foxglove", guardLiterals);
            Assert.Contains("Packages", guardLiterals);
        }

        private const string RuntimeScripts = "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts";

        private static CompilationUnitSyntax ParseR2fuCSharp(string relativePath, bool includeEditor = true)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            var symbols = includeEditor
                ? new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" }
                : new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };
            var options = new CSharpParseOptions(preprocessorSymbols: symbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static void AssertInvokedMethod(SyntaxNode root, string methodName)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, methodName));

        private static void AssertIdentifier(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == name);

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };

        private static readonly string[] B3R1PackedPointCloudBridgeSiblings =
        {
            "Ros2ForUnityPackedPointCloudBridge.Publishing.cs",
            "Ros2ForUnityPackedPointCloudBridge.TfAnchor.cs",
        };

        private static readonly string[] B3R1PointCloudPublisherSiblings =
        {
            "ComponentMessagePackPointCloudPublishing.cs",
            "FoxglovePointCloudPublisher.Diagnostics.cs",
            "FoxglovePointCloudPublisher.Draco.cs",
            "FoxglovePointCloudPublisher.MotionCompensation.cs",
            "FoxglovePointCloudPublisher.PackedPointCloud.cs",
            "FoxglovePointCloudPublisher.Raw.cs",
        };

        private static IReadOnlyList<CompilationUnitSyntax> B3R1ParseRequiredSourceSet(
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames = null)
        {
            return B3R1ParseRequiredSourceSetFromRoot(
                RoslynNegativeContractAssert.LocateRepositoryRoot(),
                primaryRelativePath,
                expectedSiblingFileNames);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B3R1ParseRequiredSourceSetFromRoot(
            string rootDir,
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames)
        {
            var primaryFull = Path.Combine(rootDir, primaryRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(primaryFull))
                throw new FileNotFoundException("Expected source file was not found: " + primaryRelativePath, primaryFull);

            var dir = Path.GetDirectoryName(primaryFull)
                      ?? throw new DirectoryNotFoundException("Missing directory for: " + primaryRelativePath);
            var primaryName = Path.GetFileName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            var expectedNames = new HashSet<string>(StringComparer.Ordinal) { primaryName };
            if (expectedSiblingFileNames != null)
            {
                foreach (var sibling in expectedSiblingFileNames)
                    expectedNames.Add(sibling);
            }

            var missingExpected = expectedNames
                .Where(n => !File.Exists(Path.Combine(dir, n)))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            var actualStemSiblings = Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetFileName(p))
                .Append(primaryName)
                .ToHashSet(StringComparer.Ordinal);
            var unexpectedStemSiblings = actualStemSiblings
                .Except(expectedNames)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            if (missingExpected.Length > 0 || unexpectedStemSiblings.Length > 0)
            {
                throw new InvalidDataException(
                    "Partial source set mismatch for " + primaryRelativePath
                    + ". Missing: " + string.Join(", ", missingExpected)
                    + "; unexpected: " + string.Join(", ", unexpectedStemSiblings));
            }

            var roots = new List<CompilationUnitSyntax>();
            var primaryRoots = RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, primaryRelativePath);
            roots.AddRange(primaryRoots);

            var primaryPartialTypes = primaryRoots
                .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                .Where(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)))
                .Select(t => B3R1GetQualifiedTypeKey(t))
                .ToHashSet(StringComparer.Ordinal);

            var dirRel = Path.GetRelativePath(rootDir, dir).Replace('\\', '/');
            foreach (var siblingName in expectedNames.Where(n => !string.Equals(n, primaryName, StringComparison.Ordinal))
                         .OrderBy(n => n, StringComparer.Ordinal))
            {
                var siblingRel = string.IsNullOrEmpty(dirRel) || dirRel == "."
                    ? siblingName
                    : dirRel + "/" + siblingName;
                roots.AddRange(RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, siblingRel));
            }

            if (primaryPartialTypes.Count > 0)
            {
                foreach (var otherFile in Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var fileName = Path.GetFileName(otherFile);
                    if (expectedNames.Contains(fileName))
                        continue;

                    var otherRoots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(File.ReadAllText(otherFile), fileName);
                    var unexpectedPartial = otherRoots
                        .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                        .FirstOrDefault(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword))
                                             && primaryPartialTypes.Contains(B3R1GetQualifiedTypeKey(t)));
                    if (unexpectedPartial != null)
                    {
                        throw new InvalidDataException(
                            "Unexpected partial declaration of '" + B3R1GetQualifiedTypeKey(unexpectedPartial)
                            + "' found in unlisted file '" + fileName + "' alongside " + primaryRelativePath + ".");
                    }
                }
            }

            return roots;
        }

        private static string B3R1GetQualifiedTypeKey(TypeDeclarationSyntax typeDecl)
        {
            var typeParts = typeDecl.AncestorsAndSelf()
                .OfType<TypeDeclarationSyntax>()
                .Reverse()
                .Select(t => t.Identifier.ValueText + (t.Arity > 0 ? "`" + t.Arity : string.Empty));
            var nsParts = typeDecl.Ancestors()
                .OfType<BaseNamespaceDeclarationSyntax>()
                .Reverse()
                .Select(ns => ns.Name.ToString());
            var nsPrefix = string.Join(".", nsParts);
            var typeChain = string.Join("+", typeParts);
            return string.IsNullOrEmpty(nsPrefix) ? typeChain : nsPrefix + "." + typeChain;
        }

        private static void B3R1AssertNoSymbolOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var identHit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(identHit == default,
                    "Forbidden identifier containing '" + fragment + "' found: " + identHit.ValueText);

                var directiveTokenHit = root.DescendantNodes(descendIntoTrivia: true)
                    .OfType<DirectiveTriviaSyntax>()
                    .SelectMany(d => d.DescendantTokens())
                    .FirstOrDefault(t => (t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken))
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(directiveTokenHit == default,
                    "Forbidden preprocessor directive token containing '" + fragment + "' found: " + directiveTokenHit.ValueText);

                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(literalHit);

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(interpHit);
            }
        }

        private static IReadOnlyList<string> B3R1AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void B3R1AssertContainsLine(
            IReadOnlyList<string> lines,
            string expectedFragment,
            StringComparison comparison)
        {
            Assert.Contains(lines, l => l.IndexOf(expectedFragment, comparison) >= 0);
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
    }
}
