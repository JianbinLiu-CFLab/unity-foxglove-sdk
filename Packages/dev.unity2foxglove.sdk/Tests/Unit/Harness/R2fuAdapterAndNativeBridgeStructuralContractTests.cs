// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and csproj XML structural contracts for Phase 110 external adapter and Phase 165 native bridge hot-path lifecycle.

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class R2fuAdapterAndNativeBridgeStructuralContractTests
    {
        private const string OptionalPackage = "Packages/dev.unity2foxglove.ros2forunity";
        private const string SamplePath = OptionalPackage + "/Samples~/ROS2 For Unity External Adapter";
        private const string NativeDir = OptionalPackage + "/Runtime/Native";

        private static readonly string[] SubscriptionHubFiles =
        {
            NativeDir + "/FoxRun/FoxRunRos2SubscriptionHub.cs",
            NativeDir + "/FoxRun/Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Scanning.cs",
            NativeDir + "/FoxRun/Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Lifecycle.cs",
            NativeDir + "/FoxRun/Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Bindings.cs",
        };

        [Fact]
        public void Phase110ExternalAdapterContracts()
        {
            var factoryRoot = ParseCSharp(SamplePath + "/Phase110Ros2ForUnityContextFactory.cs", ParseMode.WindowsEditor);
            var factoryClass = GetClass(factoryRoot, "Phase110Ros2ForUnityContextFactory");
            var factoryCreate = GetMethod(factoryClass, "Create");
            Assert.Contains(factoryCreate.ParameterList.Parameters, p => p.Type?.ToString() == "GameObject" && p.Identifier.ValueText == "host");
            Assert.Contains(factoryCreate.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "Phase110Ros2ForUnityContext" && oc.ArgumentList?.Arguments.Count == 1);

            var ctxRoot = ParseCSharp(SamplePath + "/Phase110Ros2ForUnityContext.cs", ParseMode.WindowsEditor);
            Assert.Contains(ctxRoot.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                     && b.Left is TypeOfExpressionSyntax tl && tl.Type.ToString() == "T"
                     && b.Right is TypeOfExpressionSyntax tr && tr.Type.ToString() == "std_msgs.msg.String");
            AssertHasStringLiteralContaining(ctxRoot, "Unsupported ROS2 message type");
            AssertGenericInvocation(ctxRoot, "GetComponent", "ROS2UnityComponent");
            AssertGenericInvocation(ctxRoot, "AddComponent", "ROS2UnityComponent");
            AssertInvokedMethod(ctxRoot, "Ok");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_ros2Unity.CreateNode" && i.ArgumentList.Arguments.Single().ToString() == "normalizedName");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<WhileStatementSyntax>(),
                w => w.Condition is BinaryExpressionSyntax b
                     && b.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                     && b.Left.ToString() == "_pending.Count"
                     && b.Right.ToString() == "MaxPendingCallbacks");
            AssertIdentifierToken(ctxRoot, "_droppedCallbacks");
            AssertIdentifierToken(ctxRoot, "_ownsRos2UnityComponent");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "UnityEngine.Object.Destroy" && i.ArgumentList.Arguments.Single().ToString() == "_ros2Unity");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DrainPendingCallbacks");

            foreach (var sampleFile in new[]
                     {
                         SamplePath + "/Phase110Ros2ForUnityContextFactory.cs",
                         SamplePath + "/Phase110Ros2ForUnityContext.cs",
                         SamplePath + "/Phase110Ros2ForUnityStringSmoke.cs",
                     })
            {
                foreach (var disabledMode in new[] { ParseMode.NoDefine, ParseMode.WindowsEditorNoRos2, ParseMode.WindowsPlayerNoRos2 })
                {
                    var disabledRoot = ParseCSharp(sampleFile, disabledMode);
                    foreach (var token in new[] { "ROS2", "ROS2UnityComponent", "ROS2Node", "IPublisher", "ISubscription", "std_msgs", "ros2cs" })
                        AssertNoIdentifierToken(disabledRoot, token);
                }
            }

            var smokeRoot = ParseCSharp(SamplePath + "/Phase110Ros2ForUnityStringSmoke.cs", ParseMode.WindowsEditor);
            var smokePlayer = ParseCSharp(SamplePath + "/Phase110Ros2ForUnityStringSmoke.cs", ParseMode.WindowsPlayer);
            AssertNoIdentifierToken(smokeRoot, "SpinOnce");
            AssertNoIdentifierToken(smokeRoot, "QualityOfServiceProfile");
            AssertNoIdentifierToken(smokePlayer, "SpinOnce");
            AssertNoIdentifierToken(smokePlayer, "QualityOfServiceProfile");
            var smokeClass = GetClass(smokeRoot, "Phase110Ros2ForUnityStringSmoke");
            AssertConstString(smokeClass, "NodeName", "unity2foxglove_ros2forunity_string_smoke");
            AssertConstString(smokeClass, "OutTopic", "/unity2foxglove/ros2forunity/string/out");
            AssertConstString(smokeClass, "InTopic", "/unity2foxglove/ros2forunity/string/in");
            AssertConstString(smokeClass, "LogPrefix", "[Ros2ForUnityStringSmoke] ");
            AssertHasStringLiteralContaining(smokeClass, "unity2foxglove string tick ");
            AssertHasStringLiteralContaining(smokeClass, "received: ");
            foreach (var field in new[] { "_publishedCount", "_receivedCount", "_lastReceived", "_lastError", "_statusMessage" })
                AssertFieldExists(smokeClass, field);

            Assert.Contains(smokeClass.DescendantNodes().OfType<AttributeSyntax>(),
                a => a.Name.ToString() == "InspectorName"
                     && a.ArgumentList?.Arguments.Count == 1
                     && a.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                     && lit.Token.ValueText == "Use Direct Runtime");
            Assert.NotNull(GetMethod(smokeClass, "QueueDirectStringReceived"));
            Assert.NotNull(GetMethod(smokeClass, "DrainDirectReceived"));
            Assert.NotNull(GetMethod(smokeClass, "RecordReceived"));
            Assert.Contains(smokeClass.DescendantNodes().OfType<GenericNameSyntax>(), g => g.Identifier.ValueText == "Queue");
            Assert.Contains(GetMethod(smokeClass, "EnsureEndpoints").DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "CreateNode")
                     && i.ArgumentList.Arguments.Single().ToString() == "NormalizeName(_nodeName, NodeName)");

            AssertSubscriptionBeforePublisher(GetMethod(smokeClass, "EnsureDirectEndpoints"), "_directRos2Node", "_directSubscription", "_directPublisher", "std_msgs.msg.String");
            AssertSubscriptionBeforePublisher(GetMethod(smokeClass, "EnsureEndpoints"), "_node", "_subscription", "_publisher", "std_msgs.msg.String");

            var installerRoot = ParseCSharp(OptionalPackage + "/Editor/Ros2ForUnityRuntimeDefineInstaller.cs", ParseMode.WindowsEditor);
            Assert.Contains(installerRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.ToString() == "NamedBuildTarget.Standalone");
            Assert.NotNull(Assert.Single(installerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ReconcileCompileSymbol"));
            AssertInvokedMethod(installerRoot, "RemoveStaleRuntimePackageSymbols");
            Assert.Contains(installerRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.ToString() == "Ros2ForUnityRuntimeSelection.BaseCompileSymbol");

            var selectionRoot = ParseCSharp(OptionalPackage + "/Editor/Ros2ForUnityRuntimeSelection.cs", ParseMode.WindowsEditor);
            var discoveryRoot = ParseCSharp(OptionalPackage + "/Editor/Decomposed/Ros2ForUnityRuntimeSelection/Discovery.cs", ParseMode.WindowsEditor);
            Assert.Contains(selectionRoot.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "RuntimePackagePrefix"));
            Assert.Contains(discoveryRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ReadManifestRuntimePackages");
            Assert.Contains(selectionRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "SwitchActiveRuntimePackage");
            Assert.Contains(selectionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Client.Resolve");

            var facadeFactoryRoot = ParseCSharp(OptionalPackage + "/Runtime/Unity2FoxgloveRos2ContextFactory.cs", ParseMode.WindowsEditor);
            var facadeClass = GetClass(facadeFactoryRoot, "Unity2FoxgloveRos2ContextFactory");
            var facadeCreate = GetMethod(facadeClass, "Create");
            Assert.True(facadeCreate.Modifiers.Any(SyntaxKind.PublicKeyword) && facadeCreate.Modifiers.Any(SyntaxKind.StaticKeyword));
            Assert.Equal("IUnity2FoxgloveRos2Context", facadeCreate.ReturnType.ToString());
            Assert.Empty(facadeCreate.ParameterList.Parameters);
            var ret = Assert.Single(facadeCreate.DescendantNodes().OfType<ReturnStatementSyntax>());
            Assert.Equal("Unity2FoxgloveRos2UnavailableContext.Instance", ret.Expression?.ToString());
        }

        [Fact]
        public void Phase165NativeBridgeHotPathLifecycleContracts()
        {
            var gateEditor = ParseCSharp(NativeDir + "/Ros2ForUnityNativeBridgeLifecycleGate.cs", ParseMode.WindowsEditor);
            var gateClass = GetClass(gateEditor, "Ros2ForUnityNativeBridgeLifecycleGate");
            Assert.True(gateClass.Modifiers.Any(SyntaxKind.InternalKeyword) && gateClass.Modifiers.Any(SyntaxKind.StaticKeyword));
            Assert.DoesNotContain(gateClass.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.ToString() == "Time.frameCount");
            AssertNoIdentifierToken(gateClass, "EditorPlayModeStableDelaySeconds");
            Assert.DoesNotContain(gateClass.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                ac => ac.Type.ElementType.ToString() == "int"
                      && ac.Type.RankSpecifiers.SelectMany(r => r.Sizes).Any(
                          sz => sz.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>().Any(ma => ma.ToString() == "SceneManager.sceneCount")
                                || sz.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Any(id => id.Identifier.ValueText == "sceneCount")));

            var attrs = gateClass.DescendantNodes().OfType<AttributeSyntax>().Select(a => a.ToString()).ToArray();
            Assert.Contains(attrs, a => a.Contains("RuntimeInitializeLoadType.SubsystemRegistration", StringComparison.Ordinal));
            Assert.Contains(attrs, a => a.Contains("RuntimeInitializeLoadType.AfterSceneLoad", StringComparison.Ordinal));
            foreach (var member in new[]
                     {
                         "SceneManager.sceneLoaded",
                         "SceneManager.activeSceneChanged",
                         "Application.quitting",
                         "EditorApplication.playModeStateChanged",
                         "AssemblyReloadEvents.beforeAssemblyReload",
                         "EditorApplication.hierarchyChanged",
                         "EditorSceneManager.sceneOpened",
                         "EditorSceneManager.sceneClosed",
                         "SceneManager.sceneCount",
                         "SceneManager.GetSceneAt",
                         "scene.path",
                         "scene.name",
                     })
            {
                Assert.Contains(gateClass.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == member);
            }
            AssertHasStringLiteralContaining(gateClass, "Temp/__Backupscenes/");
            Assert.Contains(gateClass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "EndsWith")
                     && i.ArgumentList.Arguments.Any(a => a.Expression is LiteralExpressionSyntax lit && lit.Token.ValueText == ".backup"));
            Assert.Contains(gateClass.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "anyBackupSceneLoaded");

            foreach (var methodName in new[] { "IsShuttingDownForBridge", "IsBridgeSceneUnsafe", "CanInitializeNativeRuntimeForBridge", "OnEditorUpdateUntilPlayModeStable" })
                Assert.NotNull(GetMethod(gateClass, methodName));
            Assert.Contains(gateClass.Members.OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "IsStablePlayModeScene");
            AssertFieldExists(gateClass, "_isStablePlayModeScene");
            AssertFieldExists(gateClass, "_lastRefreshedActiveSceneHandle");

            var dirtyField = GetField(gateClass, "_sceneStateDirty");
            Assert.True(dirtyField.Modifiers.Any(SyntaxKind.VolatileKeyword));
            Assert.Equal("true", dirtyField.Declaration.Variables.Single().Initializer?.Value.ToString());
            var unsafeCountField = GetField(gateClass, "_unsafeSceneHandleCount");
            Assert.True(unsafeCountField.Modifiers.Any(SyntaxKind.VolatileKeyword));
            Assert.NotNull(GetMethod(gateClass, "EnsureUnsafeSceneHandleCapacity"));

            var onHierarchy = GetMethod(gateClass, "OnEditorHierarchyChanged");
            Assert.Contains(onHierarchy.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_isStablePlayModeScene" && a.Right.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(onHierarchy.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_sceneStateDirty" && a.Right.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.DoesNotContain(onHierarchy.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "RefreshSceneState"));

            var bootstrapProp = Assert.Single(gateClass.Members.OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "CanBootstrapBridge");
            Assert.Contains(bootstrapProp.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "IsActiveSceneCacheCurrent");
            var activeCacheProp = Assert.Single(gateClass.Members.OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "IsActiveSceneCacheCurrent");
            Assert.Contains(activeCacheProp.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                     && b.Left.ToString() == "SceneManager.GetActiveScene().handle"
                     && b.Right.ToString() == "_lastRefreshedActiveSceneHandle");
            Assert.Contains(gateClass.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_lastRefreshedActiveSceneHandle" && a.Right.ToString() == "activeScene.handle");
            var shutdownGate = GetMethod(gateClass, "IsShuttingDownForBridge");
            Assert.DoesNotContain(shutdownGate.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "IsActiveSceneCacheCurrent");

            var nativeInitGate = GetMethod(gateClass, "CanInitializeNativeRuntimeForBridge");
            AssertInvokedMethod(nativeInitGate, "RefreshSceneStateIfNeeded");
            Assert.Contains(nativeInitGate.DescendantNodes().OfType<PrefixUnaryExpressionSyntax>(),
                u => u.IsKind(SyntaxKind.LogicalNotExpression) && u.Operand.ToString() == "_nativeReloadWindow");
            Assert.Contains(nativeInitGate.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "_isStablePlayModeScene");
            Assert.Contains(nativeInitGate.DescendantNodes().OfType<PrefixUnaryExpressionSyntax>(),
                u => u.IsKind(SyntaxKind.LogicalNotExpression)
                     && u.Operand is InvocationExpressionSyntax inv
                     && IsInvokedMethodName(inv.Expression, "IsBridgeSceneUnsafe")
                     && inv.ArgumentList.Arguments.Single().ToString() == "ownerScene");

            var identityRoot = ParseCSharp(NativeDir + "/Ros2ForUnityNativeRuntimeIdentity.cs", ParseMode.WindowsEditor);
            var identityClass = GetClass(identityRoot, "Ros2ForUnityNativeRuntimeIdentity");
            AssertFieldExists(identityClass, "_cachedObservationKey");
            Assert.NotNull(GetMethod(identityClass, "BuildObservationKey"));
            Assert.NotNull(GetMethod(identityClass, "ResetForRuntimeLoss"));
            Assert.Contains(identityClass.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "FileStamp");
            Assert.Contains(identityClass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogWarning");
            AssertHasStringLiteralContaining(identityClass, "runtime manifest validation failed");

            var pcRoot = ParseCSharp(NativeDir + "/Ros2ForUnityPackedPointCloudBridge.cs", ParseMode.WindowsEditor);
            var pcClass = GetClass(pcRoot, "Ros2ForUnityPackedPointCloudBridge");
            AssertInvokedMethod(GetMethod(pcClass, "RefreshBindings"), "ScanScene");
            AssertInvokedMethod(GetMethod(pcClass, "ScanScene"), "RegisterPublisherBinding");
            Assert.Contains(GetMethod(pcClass, "RegisterPublisherBinding").DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "PrewarmPublishers") && i.ArgumentList.Arguments.Single().ToString() == "_ros2Unity");
            var bindingClass = Assert.Single(pcClass.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == "PrewarmPublishers"));
            var prewarm = GetMethod(bindingClass, "PrewarmPublishers");
            Assert.Contains(prewarm.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "TryEnsurePublisher")
                     && i.ArgumentList.Arguments.Count >= 2
                     && i.ArgumentList.Arguments[0].ToString() == "ros2Unity"
                     && i.ArgumentList.Arguments[1].ToString() == "Topic");
            AssertInvokedMethod(prewarm, "ResolvePrewarmDeskewedTopic");
            Assert.Contains(prewarm.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "TryEnsurePublisher")
                     && i.ArgumentList.Arguments.Count >= 2
                     && i.ArgumentList.Arguments[0].ToString() == "ros2Unity"
                     && i.ArgumentList.Arguments[1].ToString() == "deskewedTopic");
            AssertInvokedMethod(prewarm, "PrewarmTfAnchorPublisher");
            var deskewPrewarm = GetMethod(bindingClass, "ResolvePrewarmDeskewedTopic");
            Assert.Contains(deskewPrewarm.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.ToString() == "PointCloudMotionCompensationOutputPolicy.RawOnly");
            Assert.Contains(deskewPrewarm.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.ToString() == "PointCloudMotionCompensationOutputPolicy.ReplaceOutput");
            Assert.Contains(deskewPrewarm.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "MotionCompensatedPackedPointCloudTopic");
            var frameCallback = GetMethod(bindingClass, "OnPackedPointCloudFrameReady");
            Assert.Contains(frameCallback.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "TryEnsurePublisher")
                     && i.ArgumentList.Arguments.Count >= 2
                     && i.ArgumentList.Arguments[0].ToString() == "ros2Unity"
                     && i.ArgumentList.Arguments[1].ToString() == "frameTopic");

            var hubMethods = SubscriptionHubFiles
                .Select(p => ParseCSharp(p, ParseMode.WindowsEditor))
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .ToList();
            var updateMethod = Assert.Single(hubMethods, m => m.Identifier.ValueText == "Update");
            var ensureNodeMethod = Assert.Single(hubMethods, m => m.Identifier.ValueText == "TryEnsureNodeOwner");
            var addBindingMethod = Assert.Single(hubMethods, m => m.Identifier.ValueText == "AddBinding");
            Assert.Contains(hubMethods, m => m.Identifier.ValueText == "BeginShutdown");
            Assert.Contains(hubMethods, m => m.Identifier.ValueText == "ScanAndReconcile");

            var shutdownCheck = Assert.Single(updateMethod.Body.Statements.OfType<IfStatementSyntax>(),
                s => s.Condition.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(
                    i => IsInvokedMethodName(i.Expression, "IsShuttingDownForBridge")));
            var scanCall = Assert.Single(updateMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "ScanAndReconcile"));
            var drainCall = Assert.Single(updateMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "DrainBindings"));
            Assert.True(shutdownCheck.Span.End < scanCall.SpanStart && shutdownCheck.Span.End < drainCall.SpanStart);

            var initCheck = Assert.Single(ensureNodeMethod.Body.Statements.OfType<IfStatementSyntax>(),
                s => s.Condition.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(
                    i => IsInvokedMethodName(i.Expression, "CanInitializeNativeRuntimeForBridge")));
            var getCompCall = ensureNodeMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => ExtractGenericName(i.Expression)?.Identifier.ValueText == "GetComponent");
            var okCall = ensureNodeMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => IsInvokedMethodName(i.Expression, "Ok"));
            var createNodeCall = ensureNodeMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => IsInvokedMethodName(i.Expression, "CreateNode"));
            Assert.True(initCheck.Span.End < getCompCall.SpanStart
                        && initCheck.Span.End < okCall.SpanStart
                        && initCheck.Span.End < createNodeCall.SpanStart);

            var tryRegCall = Assert.Single(addBindingMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "binding.TryRegister");
            Assert.Contains(tryRegCall.Ancestors().OfType<IfStatementSyntax>(),
                s => SyntaxFactory.AreEquivalent(
                    s.Condition,
                    SyntaxFactory.ParseExpression("Ros2ForUnityNativeBridgeLifecycleGate.CanInitializeNativeRuntimeForBridge(gameObject.scene)"))
                     && s.Statement.Span.Contains(tryRegCall.Span));

            var backendRoot = ParseCSharp(NativeDir + "/FoxRun/Ros2ForUnityFoxRunInboundBackend.cs", ParseMode.WindowsEditor);
            var backendRegister = Assert.Single(backendRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Register");
            var createSubCall = Assert.Single(backendRegister.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_driver.CreateSubscription");
            Assert.Contains(createSubCall.Ancestors().OfType<BlockSyntax>(),
                block => block.Statements.OfType<IfStatementSyntax>().Any(
                    branch => branch.Span.End < createSubCall.SpanStart
                              && SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression("!_canUseNativeRuntime()"))
                              && branch.Statement is BlockSyntax denied
                              && denied.Statements.Last() is ReturnStatementSyntax));

            var csprojPath = Path.Combine(TestSources.RepoRoot, "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj".Replace('/', Path.DirectorySeparatorChar));
            var doc = XDocument.Load(csprojPath);
            Assert.Contains(doc.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => e.Attribute("Include")?.Value == "R2fuNativeBridgeHotPathLifecycleValidation.cs");
        }

        private enum ParseMode
        {
            NoDefine,
            WindowsEditorNoRos2,
            WindowsPlayerNoRos2,
            WindowsEditor,
            WindowsPlayer
        }

        private static CompilationUnitSyntax ParseCSharp(string relativePath, ParseMode mode)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected C# file: " + relativePath);
            var symbols = mode switch
            {
                ParseMode.WindowsEditorNoRos2 => new[] { "UNITY_EDITOR", "UNITY_EDITOR_WIN" },
                ParseMode.WindowsPlayerNoRos2 => new[] { "UNITY_STANDALONE", "UNITY_STANDALONE_WIN" },
                ParseMode.WindowsEditor => new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR", "UNITY_EDITOR_WIN" },
                ParseMode.WindowsPlayer => new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_STANDALONE", "UNITY_STANDALONE_WIN" },
                _ => Array.Empty<string>()
            };
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), new CSharpParseOptions(preprocessorSymbols: symbols)).GetCompilationUnitRoot();
        }

        private static void AssertSubscriptionBeforePublisher(
            MethodDeclarationSyntax method,
            string receiverName,
            string subscriptionField,
            string publisherField,
            string messageType)
        {
            var subIf = Assert.Single(method.Body.Statements.OfType<IfStatementSyntax>(),
                s => s.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                         && a.Left.ToString() == subscriptionField
                         && IsTypedEndpointCall(a.Right, receiverName, "CreateSubscription", messageType)));
            var pubIf = Assert.Single(method.Body.Statements.OfType<IfStatementSyntax>(),
                s => s.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                         && a.Left.ToString() == publisherField
                         && IsTypedEndpointCall(a.Right, receiverName, "CreatePublisher", messageType)));
            Assert.True(method.Body.Statements.IndexOf(subIf) < method.Body.Statements.IndexOf(pubIf));
        }

        private static bool IsTypedEndpointCall(ExpressionSyntax expr, string receiverName, string methodName, string messageType)
            => expr is InvocationExpressionSyntax inv
               && inv.Expression is MemberAccessExpressionSyntax ma
               && ma.Expression.ToString() == receiverName
               && ma.Name is GenericNameSyntax gen
               && gen.Identifier.ValueText == methodName
               && gen.TypeArgumentList.Arguments.Count == 1
               && gen.TypeArgumentList.Arguments[0].ToString() == messageType;

        private static ClassDeclarationSyntax GetClass(CompilationUnitSyntax root, string name)
            => Assert.Single(root.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == name);

        private static MethodDeclarationSyntax GetMethod(ClassDeclarationSyntax cls, string name)
            => Assert.Single(cls.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static FieldDeclarationSyntax GetField(ClassDeclarationSyntax cls, string name)
            => Assert.Single(cls.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

        private static void AssertFieldExists(ClassDeclarationSyntax cls, string name)
            => _ = GetField(cls, name);

        private static void AssertConstString(ClassDeclarationSyntax cls, string name, string expected)
        {
            var field = GetField(cls, name);
            Assert.True(field.Modifiers.Any(SyntaxKind.ConstKeyword));
            var lit = Assert.IsType<LiteralExpressionSyntax>(field.Declaration.Variables.Single().Initializer?.Value);
            Assert.Equal(expected, lit.Token.ValueText);
        }

        private static void AssertGenericInvocation(SyntaxNode root, string methodName, string genericArg)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => ExtractGenericName(i.Expression) is GenericNameSyntax g
                     && g.Identifier.ValueText == methodName
                     && g.TypeArgumentList.Arguments.Count == 1
                     && g.TypeArgumentList.Arguments[0].ToString() == genericArg);

        private static GenericNameSyntax ExtractGenericName(ExpressionSyntax expr) => expr switch
        {
            GenericNameSyntax gen => gen,
            MemberAccessExpressionSyntax ma => ma.Name as GenericNameSyntax,
            MemberBindingExpressionSyntax mb => mb.Name as GenericNameSyntax,
            _ => null
        };

        private static void AssertInvokedMethod(SyntaxNode root, string methodName)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, methodName));

        private static void AssertIdentifierToken(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertNoIdentifierToken(SyntaxNode root, string name)
            => Assert.DoesNotContain(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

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
