// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

using Unity.FoxgloveSDK.UnitTests.Harness;
namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class NativeBridgeEntryContractTests
    {
        [Theory]
        [InlineData("Ros2ForUnityImuNativeBridge", "OnFrameReady")]
        [InlineData("Ros2ForUnityCameraNativeBridge", null)]
        [InlineData("Ros2ForUnityPackedPointCloudBridge", "OnPackedPointCloudFrameReady", "Ros2ForUnityPackedPointCloudBridge.Publishing")]
        [InlineData("Ros2ForUnityTransformNativeBridge", "OnFrameTransformReady", "Ros2ForUnityTransformNativeBridge.Publishing")]
        public void BridgeStartupAndColdInitializationAreGuardedBeforeUnityCalls(
            string bridge,
            string callback,
            string bindingFile = null)
        {
            var type = ParseNativeBridgeType(bridge);
            var binding = ParseNativeBridgeType(bindingFile ?? bridge, bridge);
            var bootstrap = NativeBridgeMethod(type, "Bootstrap");
            AssertBridgeLoadPhase(bootstrap, "AfterSceneLoad");
            AssertBridgeLoadPhase(NativeBridgeMethod(type, "ResetStatics"), "SubsystemRegistration");
            var bootstrapGuard = Assert.IsType<IfStatementSyntax>(bootstrap.Body.Statements.First());
            Assert.True(SyntaxFactory.AreEquivalent(bootstrapGuard.Condition,
                SyntaxFactory.ParseExpression("!Ros2ForUnityNativeBridgeLifecycleGate.CanBootstrapBridge")));
            Assert.IsType<ReturnStatementSyntax>(bootstrapGuard.Statement);
            Assert.Null(bootstrapGuard.Else);
            var lookup = Assert.Single(bootstrap.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => call.Expression is GenericNameSyntax name && name.Identifier.ValueText == "FindFirstObjectByType");
            Assert.True(bootstrapGuard.Span.End < lookup.SpanStart);

            var stop = NativeBridgeMethod(type, "BeginShutdown");
            Assert.True(SyntaxFactory.AreEquivalent(stop.Body.Statements.First(),
                SyntaxFactory.ParseStatement("_isStopping = true;")));
            Assert.True(SyntaxFactory.AreEquivalent(stop.Body.Statements[1],
                SyntaxFactory.ParseStatement("ClearBindings();")));

            var shutdown = type.Members.OfType<PropertyDeclarationSyntax>().Single(p => p.Identifier.ValueText == "IsShuttingDown");
            Assert.True(SyntaxFactory.AreEquivalent(shutdown.ExpressionBody.Expression, SyntaxFactory.ParseExpression(
                "_isStopping || Ros2ForUnityNativeBridgeLifecycleGate.IsShuttingDownForBridge(gameObject.scene)")));
            var ensure = NativeBridgeMethod(type, "EnsureRos2UnityReady");
            Assert.True(SyntaxFactory.AreEquivalent(ensure.Body.Statements.First(), SyntaxFactory.ParseStatement(
                "if (!Ros2ForUnityNativeBridgeLifecycleGate.CanInitializeNativeRuntimeForBridge(gameObject.scene)) return false;")));
            AssertBridgeInvocation(ensure, "GetComponent<ROS2UnityComponent>()");
            AssertBridgeInvocation(ensure, "_ros2Unity.Ok()");

            var update = NativeBridgeMethod(type, "Update");
            var scan = Assert.Single(update.Body.Statements.OfType<IfStatementSyntax>(), branch =>
                SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression(
                    "!Ros2ForUnityNativeScanGate.TryAdvance(Time.unscaledTimeAsDouble, ref _nextScanAt)")));
            Assert.IsType<ReturnStatementSyntax>(scan.Statement);
            Assert.Null(scan.Else);
            Assert.True(scan.Span.End < AssertBridgeInvocation(update, "RefreshBindings()").SpanStart);
            Assert.DoesNotContain(update.DescendantTokens(), token => token.ValueText == "FindObjectsByType");
            Assert.DoesNotContain(update.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                member => SyntaxFactory.AreEquivalent(member, SyntaxFactory.ParseExpression("Time.unscaledTime")));
            foreach (var file in Directory.GetFiles(NativeSourceDirectory, bridge + "*.cs"))
            {
                var part = ParseNativeBridgeType(Path.GetFileNameWithoutExtension(file), bridge);
                Assert.DoesNotContain(part.DescendantTokens(), token => token.ValueText is
                    "Ros2ForUnityNativeBridgeSceneGate" or "InitializeEditorPlayModeGate" or "IsEditorPlayModeTransition" or "IsBackupScene");
                Assert.DoesNotContain(part.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                    member => SyntaxFactory.AreEquivalent(member, SyntaxFactory.ParseExpression("EditorApplication.timeSinceStartup")));
            }
            AssertNoBridgeSceneQuery(update);
            AssertNoBridgeSceneQuery(ensure);
            AssertNoBridgeSceneQuery(NativeBridgeMethod(type, "TryGetRos2Unity"));
            if (callback == null)
                return;
            var readyMethod = bridge == "Ros2ForUnityPackedPointCloudBridge" ? "LogReady" : "LogReadyOnce";
            var ready = binding.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == readyMethod);
            var log = Assert.Single(ready.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("Debug.LogFormat")));
            Assert.True(SyntaxFactory.AreEquivalent(log.ArgumentList.Arguments[1].Expression,
                SyntaxFactory.ParseExpression("LogOption.NoStacktrace")));
            foreach (var name in new[] { callback, "TryEnsurePublisher" })
                AssertNoBridgeSceneQuery(binding.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(method => method.Identifier.ValueText == name));
        }

        [Theory]
        [InlineData("Ros2ForUnityCameraCompressedImageBinding")]
        [InlineData("Ros2ForUnityCameraInfoBinding")]
        [InlineData("Ros2ForUnityCameraRawImageBinding")]
        public void CameraBindingsAvoidSceneLookupsOnFramesAndPublisherAccess(string name)
        {
            var type = ParseNativeBridgeType(name, "Ros2ForUnityCameraNativeBridge").Members.OfType<ClassDeclarationSyntax>().Single();
            AssertNoBridgeSceneQuery(NativeBridgeMethod(type, "OnFrameReady"));
            var publisher = NativeBridgeMethod(type, "TryEnsurePublisher");
            AssertNoBridgeSceneQuery(publisher);
            var retry = Assert.Single(publisher.DescendantNodes().OfType<ForStatementSyntax>());
            var onFailure = Assert.Single(retry.DescendantNodes().OfType<CatchClauseSyntax>());
            var cleanup = Assert.Single(onFailure.Block.Statements, item =>
                SyntaxFactory.AreEquivalent(item, SyntaxFactory.ParseStatement("CleanupRos2();")));
            var abort = Assert.Single(onFailure.Block.Statements, item =>
                SyntaxFactory.AreEquivalent(item, SyntaxFactory.ParseStatement("if (Owner.IsShuttingDown) return false;")));
            Assert.True(cleanup.Span.End < abort.SpanStart);
        }

        [Fact]
        public void BridgeFacingShutdownReadsOnlyCachedSceneState()
        {
            var gate = ParseNativeBridgeType("Ros2ForUnityNativeBridgeLifecycleGate");
            foreach (var name in new[] { "_applicationQuitting", "_nativeReloadWindow", "_isStablePlayModeScene",
                         "_editorEnteredPlayMode", "_editorQuitting" })
            {
                var field = Assert.Single(gate.Members.OfType<FieldDeclarationSyntax>(),
                    f => f.Declaration.Variables.Any(variable => variable.Identifier.ValueText == name));
                Assert.True(field.Modifiers.Any(SyntaxKind.PrivateKeyword) && field.Modifiers.Any(SyntaxKind.StaticKeyword)
                    && field.Modifiers.Any(SyntaxKind.VolatileKeyword)
                    && field.Declaration.Type.IsKind(SyntaxKind.PredefinedType)
                    && field.Declaration.Type.GetFirstToken().IsKind(SyntaxKind.BoolKeyword));
            }
            AssertNoBridgeSceneQuery(NativeBridgeMethod(gate, "IsShuttingDownForBridge"));
            AssertNoBridgeSceneQuery(NativeBridgeMethod(gate, "IsBridgeSceneUnsafe"));
        }

        private static string NativeSourceDirectory
            => Path.Combine(TestSources.RepoRoot, "Packages/ros2/dev.terun.ros2.native/Runtime/Native");

        private static ClassDeclarationSyntax ParseNativeBridgeType(string name, string owner = null)
        {
            var path = Path.Combine(NativeSourceDirectory, name + ".cs");
            var root = CSharpSyntaxTree.ParseText(File.ReadAllText(path),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN", "UNITY_EDITOR")).GetRoot();
            Assert.DoesNotContain(root.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            return root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(type => type.Identifier.ValueText == (owner ?? name));
        }

        private static MethodDeclarationSyntax NativeBridgeMethod(ClassDeclarationSyntax type, string name)
            => type.Members.OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.ValueText == name);

        private static void AssertBridgeLoadPhase(MethodDeclarationSyntax method, string phase)
        {
            Assert.True(method.Modifiers.Any(SyntaxKind.StaticKeyword));
            Assert.Contains(method.AttributeLists.SelectMany(list => list.Attributes),
                attribute => attribute.Name is IdentifierNameSyntax name && name.Identifier.ValueText == "RuntimeInitializeOnLoadMethod"
                    && SyntaxFactory.AreEquivalent(attribute.ArgumentList.Arguments.Single().Expression,
                        SyntaxFactory.ParseExpression("RuntimeInitializeLoadType." + phase)));
        }

        private static InvocationExpressionSyntax AssertBridgeInvocation(MethodDeclarationSyntax method, string expression)
        {
            var expected = SyntaxFactory.ParseExpression(expression);
            return Assert.Single(method.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, expected));
        }

        private static void AssertNoBridgeSceneQuery(MethodDeclarationSyntax method)
        {
            Assert.DoesNotContain(method.DescendantTokens(), token => token.ValueText is "SceneManager" or "IsBackupScene" or "IsSceneUnsafe");
            Assert.DoesNotContain(method.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                access => access.Name.Identifier.ValueText is "name" or "path"
                    && (access.Expression is IdentifierNameSyntax id && id.Identifier.ValueText is "scene" or "gameObject" or "ownerScene"
                        || access.Expression is MemberAccessExpressionSyntax nested && nested.Name.Identifier.ValueText == "scene"));
        }
    }
}
