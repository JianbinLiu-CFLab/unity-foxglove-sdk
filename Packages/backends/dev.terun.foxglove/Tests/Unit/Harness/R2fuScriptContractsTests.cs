// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Consolidated Harness contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class R2fuScriptContractsTests
    {
        /// <summary>
        /// Verifies the standalone R2FU acceptance component uses the define guard, creates or
        /// fetches ROS2UnityComponent, calls instance Ok(), and creates subscription before publisher.
        /// </summary>
        [Fact]
        public void R2fuStandaloneAcceptanceComponentContractsHold()
        {
            const string rel = "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Ros2ForUnityStandaloneAcceptance.cs";
            var tree = ParseTree(rel, "UNITY_5_3_OR_NEWER", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            Assert.Contains(
                tree.DescendantTrivia(descendIntoTrivia: true)
                    .Select(t => t.GetStructure())
                    .OfType<IfDirectiveTriviaSyntax>(),
                d => d.Condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                    .Any(id => id.Identifier.ValueText == "UNITY2FOXGLOVE_ROS2_FOR_UNITY"));
            Assert.True(HasCall(tree, "GetComponent<ROS2UnityComponent>"));
            Assert.True(HasCall(tree, "gameObject.AddComponent<ROS2UnityComponent>"));
            Assert.True(HasCall(tree, "ros2Unity.Ok"));
            Assert.True(HasCall(tree, "ros2Unity.CreateNode", "\"unity2foxglove_phase106\""));

            var ensureEndpoints = FindMethod(tree, "EnsureNodeAndEndpoints");
            var firstSub = ensureEndpoints.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "_ros2Node.CreateSubscription<std_msgs.msg.String>");
            Assert.Contains(firstSub.ArgumentList.Arguments, a => a.ToString() == "\"/unity2foxglove/phase106/in\"");

            var firstPub = ensureEndpoints.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "_ros2Node.CreatePublisher<std_msgs.msg.String>");
            Assert.Contains(ensureEndpoints.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_ros2Node.CreatePublisher<std_msgs.msg.String>"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].ToString() == "\"/unity2foxglove/phase106/out\"");

            Assert.True(firstSub.SpanStart < firstPub.SpanStart);
        }

        [Fact]
        public void JazzyTransformAndSupportCachesStayReusable()
        {
            var tfRoot = PkgMetaDefineParse("Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Transformations.cs");
            PkgMetaDefineAssertStaticReadOnlyField(tfRoot, "Unity2RosMatrix", "Matrix4x4");
            var ros2Unity = PkgMetaDefineAssertStaticReadOnlyField(tfRoot, "Ros2UnityMatrix", "Matrix4x4");
            Assert.Equal("Unity2RosMatrix.inverse", ros2Unity.Declaration.Variables.Single(v => v.Identifier.ValueText == "Ros2UnityMatrix").Initializer?.Value.ToString());
            var unity2RosMethod = PkgMetaDefineFindMethod(tfRoot, "Unity2RosMatrix4x4");
            Assert.True(unity2RosMethod.DescendantNodes().OfType<ReturnStatementSyntax>()
                .Any(r => r.Expression?.ToString() == "Unity2RosMatrix"));

            var ros2Root = PkgMetaDefineParse("Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            PkgMetaDefineAssertStaticReadOnlyField(ros2Root, "supportedVersionsOrdered", "string[]", SyntaxKind.PrivateKeyword);
            PkgMetaDefineAssertStaticReadOnlyField(ros2Root, "supportedVersions", "HashSet<string>", SyntaxKind.PrivateKeyword);
            PkgMetaDefineAssertStaticReadOnlyField(ros2Root, "supportedVersionsString", "string", SyntaxKind.PrivateKeyword);
            var checkSupport = PkgMetaDefineFindMethod(ros2Root, "CheckROSSupport");
            Assert.True(checkSupport.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "supportedVersionsString"));
            Assert.True(checkSupport.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "supportedVersions.Contains"
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].ToString() == "ros2Codename"));
        }

        /// <summary>
        /// Verifies Phase151 profiler neutrality/endian/manual-marker guards, Phase153-155
        /// TerunTopicBus and emitter contracts, Phase156 R2FU provider isolation, and Phase157
        /// inbound JSON type-handling guard.
        /// </summary>
        [Fact]
        public void ProfilerTopicBusEmitterAndR2fuNativeContractsHold()
        {
            var profilerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Abstractions/IFoxgloveProfiler.cs");
            R5PfeAssertUnityNeutralProfilerContracts(profilerRoots);

            var nullProfilerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Profiling/NullProfiler.cs");
            var sampleMethods = nullProfilerRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Sample"))
                .ToArray();
            Assert.NotEmpty(sampleMethods);
            foreach (var sm in sampleMethods)
            {
                Assert.DoesNotContain(sm.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(), _ => true);
                Assert.DoesNotContain(sm.DescendantNodes().OfType<ImplicitObjectCreationExpressionSyntax>(), _ => true);
            }

            var mgrPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            R5PfeAssertNoTokenOrLiteral(mgrPubRoots, "FoxgloveManager.PublishRos2", StringComparison.Ordinal);
            RoslynNegativeContractAssert.AssertNoInvocation(mgrPubRoots, "PublishRos2");
            foreach (var root in mgrPubRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => string.Equals(m.Identifier.ValueText, "PublishRos2", StringComparison.Ordinal));
            }

            var pc2Roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                BridgeRoot + "/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrSensorPointCloud2Builder.cs");
            var serializeMethods = pc2Roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "Serialize", StringComparison.Ordinal)
                            || string.Equals(m.Identifier.ValueText, "SerializeOwned", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(serializeMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(serializeMethods, "EnsureLittleEndianRuntime");

            var manualProfilerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/ProfilerMarkerAcceptance.cs");
            RoslynNegativeContractAssert.AssertNoObjectCreation(
                manualProfilerRoots,
                "ProfilerMarker",
                oc => oc.ArgumentList != null
                      && oc.ArgumentList.Arguments.Any(a => a.Expression is InterpolatedStringExpressionSyntax));
            RoslynNegativeContractAssert.AssertNoInvocation(
                manualProfilerRoots,
                "BeginSample",
                inv => inv.ArgumentList.Arguments.Any(a => a.Expression is InterpolatedStringExpressionSyntax));
            RoslynNegativeContractAssert.AssertNoInvocation(
                manualProfilerRoots,
                "Sample",
                inv => inv.ArgumentList.Arguments.Any(a => a.Expression is InterpolatedStringExpressionSyntax));

            var busRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Terun/TerunTopicBus.cs");
            foreach (var root in busRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<CastExpressionSyntax>(),
                    c => c.Type is PredefinedTypeSyntax pt
                         && pt.Keyword.IsKind(SyntaxKind.ObjectKeyword)
                         && string.Equals(c.Expression.ToString(), "envelope.Payload", StringComparison.Ordinal));
            }

            var goldenRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Unit/TestHelpers/Fixtures/TerunGenerationModelFixture_Terun.golden.g.cs.txt");
            R5PfeAssertNoTokenOrLiteral(goldenRoots, "topic=/debug/value\nencoding=json\nschema=", StringComparison.Ordinal);

            var emitterRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                CoreRoot + "/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs");
            R5PfeAssertPublishDispatchEmitterContracts(emitterRoots);

            var jsonSchemaRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Terun/TerunJsonSchemaBuilder.cs");
            foreach (var root in jsonSchemaRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<SwitchSectionSyntax>(),
                    sec => sec.Labels.OfType<DefaultSwitchLabelSyntax>().Any()
                           && sec.Statements.SelectMany(s => s.DescendantNodes().OfType<InvocationExpressionSyntax>())
                               .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                                           && string.Equals(ma.Name.Identifier.ValueText, "Append", StringComparison.Ordinal)
                                           && inv.ArgumentList.Arguments.Any(a =>
                                               a.Expression is LiteralExpressionSyntax lit
                                               && lit.IsKind(SyntaxKind.StringLiteralExpression)
                                               && string.Equals(lit.Token.ValueText, "{\"type\":\"string\"}", StringComparison.Ordinal))));
            }

            using (var coreAsmdef = StructuredConfigContract.LoadJsonDocument(CoreRoot + "/Runtime/Unity.FoxgloveSDK.asmdef"))
                R5PfeAssertJsonContainsNoFragment(coreAsmdef.RootElement, "Unity2Foxglove.Ros2ForUnity", StringComparison.Ordinal);

            var providerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Runtime/Native/Terun/TerunRos2TransportProvider.cs");
            R5PfeAssertNoRos2ContextFactoryCreate(providerRoots);

            var bindingRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Runtime/Native/Terun/TerunRos2CustomPublisherBinding.cs");
            R5PfeAssertCustomPublisherBindingContracts(bindingRoots);

            var inboundJsonRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Terun/TerunInboundJson.cs");
            R5PfeAssertInboundJsonTypeHandlingContracts(inboundJsonRoots);
            var settingsField = typeof(TerunInboundJson).GetField(
                "GeneratedObjectSettings",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(settingsField);
            var generatedSettings = Assert.IsType<JsonSerializerSettings>(settingsField.GetValue(null));
            Assert.Equal(TypeNameHandling.None, generatedSettings.TypeNameHandling);
        }

        [Fact]
        public void HumbleRuntimeLifecycleAndShutdownContracts()
        {
            var r2fuMain = ParseCSharp_S31("Packages/ros2/runtimes/dev.terun.ros2.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs", PlayerR2fuSymbols);
            var r2fuLife = ParseCSharp_S31("Packages/ros2/runtimes/dev.terun.ros2.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.Lifecycle.cs", PlayerR2fuSymbols);

            var checkIntegrity = GetMethod_S31(r2fuMain, "CheckIntegrity");
            Assert.True(checkIntegrity.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.Contains(checkIntegrity.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "GetROSVersionSourced");
            Assert.Contains(checkIntegrity.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FailIntegrity");

            var ctor = r2fuLife.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .FirstOrDefault(c => c.Identifier.ValueText == "ROS2ForUnity");
            Assert.NotNull(ctor);
            var checkCall = ctor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "CheckIntegrity");
            var distroCall = ctor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "SetStandaloneRosDistro"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "currentRos2Version");
            Assert.NotNull(checkCall);
            Assert.NotNull(distroCall);
            Assert.True(checkCall.SpanStart < distroCall.SpanStart);
            Assert.Contains(ctor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SetStandaloneRmwImplementation");
            Assert.Contains(GetStringLiterals(ctor),
                s => s.Contains("ROS2 version: ", StringComparison.Ordinal));
            Assert.Contains(r2fuLife.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryReleaseNativeContextLocked");
            Assert.DoesNotContain(r2fuMain.DescendantTokens(),
                t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == "StackTrace");
            Assert.DoesNotContain(r2fuLife.DescendantTokens(),
                t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == "StackTrace");

            var comp = ParseCSharp_S31("Packages/ros2/runtimes/dev.terun.ros2.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs", PlayerR2fuSymbols);
            Assert.Contains(comp.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "runtimeShutdownRequested"));
            foreach (var name in new[] { "StopAllExecutorsForRosShutdown", "StopForRosShutdown", "DisposeNodes", "TryDetachRuntimeState" })
            {
                Assert.Contains(comp.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == name
                        || inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == name);
            }

            var lazy = GetMethod_S31(comp, "LazyConstruct");
            Assert.Contains(lazy.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is IdentifierNameSyntax id && id.Identifier.ValueText == "runtimeShutdownRequested"
                    && s.Statement.DescendantNodesAndSelf().OfType<ThrowStatementSyntax>()
                        .Any(t => t.Expression is ObjectCreationExpressionSyntax oc
                            && oc.Type.ToString() == "ObjectDisposedException"
                            && oc.ArgumentList != null
                            && oc.ArgumentList.Arguments.Count == 1
                            && oc.ArgumentList.Arguments[0].Expression.ToString() == "nameof(ROS2UnityComponent)"));

            var startExec = GetMethod_S31(comp, "StartExecutor");
            Assert.Contains(startExec.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "runtimeShutdownRequested");
            Assert.Contains(startExec.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.Kind() == SyntaxKind.EqualsExpression
                    && b.Left.ToString() == "ros2forUnity"
                    && b.Right.Kind() == SyntaxKind.NullLiteralExpression);

            var markShutdown = GetMethod_S31(comp, "MarkRuntimeShutdown");
            Assert.Contains(markShutdown.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "ros2forUnity" && a.Right.Kind() == SyntaxKind.NullLiteralExpression);

        }

        [Fact]
        public void JazzyRuntimeRefreshContracts()
        {
            var selector = ParseCSharp_S33(SelectorPath, EditorSymbols);
            var capabilities = ParseCSharp_S33(CapabilityPath, EditorSymbols);
            var capabilityParser = ParseCSharp_S33(CapabilityParserPath, EditorSymbols);
            var jazzyRt = ParseCSharp_S33(JazzyRuntimePath, EditorSymbols);
            var jazzyRtStandalone = ParseCSharp_S33(JazzyRuntimePath, StandaloneSymbols);
            var jazzyComp = ParseCSharp_S33(JazzyComponentPath, EditorSymbols);
            var jazzyCore = ParseCSharp_S33(JazzyCorePath, EditorSymbols);

            AssertMemberAccess(selector, "Ros2ForUnityRuntimeCapabilityParser.Parse");
            AssertMemberAccess(selector, "capabilities.SupportsZenoh");
            AssertNoIdentifierToken(selector, "IsZenohCapableDistro");
            foreach (var capRoot in new[] { capabilities, capabilityParser })
            {
                Assert.DoesNotContain(capRoot.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                    l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "lyrical");
            }

            var isEmbedded = GetMethod_S33(selector, "IsEmbeddedPackage");
            var comparisonDecl = Assert.Single(isEmbedded.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "comparison");
            var comparisonTernary = Assert.IsType<ConditionalExpressionSyntax>(comparisonDecl.Initializer?.Value);
            Assert.True(comparisonTernary.Condition is BinaryExpressionSyntax cmpCond
                        && cmpCond.IsKind(SyntaxKind.EqualsExpression)
                        && cmpCond.Left.ToString() == "Application.platform"
                        && cmpCond.Right.ToString() == "RuntimePlatform.WindowsEditor");
            Assert.Equal("StringComparison.OrdinalIgnoreCase", comparisonTernary.WhenTrue.ToString());
            Assert.Equal("StringComparison.Ordinal", comparisonTernary.WhenFalse.ToString());
            Assert.Contains(isEmbedded.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "StartsWith")
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[1].Expression.ToString() == "comparison");

            var jazzyCtor = GetConstructor(jazzyRtStandalone, "ROS2ForUnity");
            var checkIntegrity = GetMethod_S33(jazzyRt, "CheckIntegrity");
            Assert.True(checkIntegrity.Modifiers.Any(SyntaxKind.PublicKeyword));
            AssertInvokedMethod(checkIntegrity, "GetROSVersionSourced");
            AssertInvokedMethod(checkIntegrity, "GetMetadataValue");
            Assert.NotNull(GetMethod_S33(jazzyRt, "FailIntegrity"));
            AssertCallBeforeCall(jazzyCtor, "CheckROSSupport", "CheckIntegrity");
            AssertCallBeforeCall(jazzyCtor, "CheckIntegrity", "SetStandaloneRosDistro");
            AssertInvokedMethodWithSingleArg(jazzyCtor, "CheckROSSupport", "currentRos2Version");
            AssertInvokedMethodWithSingleArg(jazzyCtor, "SetStandaloneRosDistro", "currentRos2Version");
            AssertCallBeforeCall(jazzyCtor, "SetStandalonePrefixPath", "SetStandaloneRmwImplementation");
            Assert.DoesNotContain(jazzyRt.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                     && l.Token.ValueText.Contains("ROS2 version in standalone process environment does not match this runtime package", StringComparison.Ordinal));
            AssertHasStringLiteralContaining(jazzyCtor, "ROS2 version: ");
            AssertNoIdentifierToken(jazzyRt, "StackTrace");

            var checkSupport = GetMethod_S33(jazzyRtStandalone, "CheckROSSupport");
            AssertInvokedMethodWithArg(checkSupport, "Quit", "ROS_NOT_SOURCED_ERROR_CODE");
            AssertInvokedMethodWithArg(checkSupport, "Quit", "ROS_BAD_VERSION_CODE");
            Assert.Contains(checkSupport.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "System.InvalidOperationException");
            Assert.Contains(checkSupport.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "System.NotSupportedException");

            var setRmw = GetMethod_S33(jazzyRtStandalone, "SetStandaloneRmwImplementation");
            var rmwGuard = Assert.Single(setRmw.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Else == null
                     && s.Condition is InvocationExpressionSyntax i
                     && IsInvokedMethodName(i.Expression, "IsNullOrEmpty")
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax envCall
                     && envCall.Expression.ToString() == "Environment.GetEnvironmentVariable"
                     && envCall.ArgumentList.Arguments.Count == 1
                     && envCall.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax envLit
                     && envLit.IsKind(SyntaxKind.StringLiteralExpression)
                     && envLit.Token.ValueText == "RMW_IMPLEMENTATION");
            Assert.Contains(rmwGuard.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SetProcessEnvironmentVariable"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax keyLit
                     && keyLit.IsKind(SyntaxKind.StringLiteralExpression)
                     && keyLit.Token.ValueText == "RMW_IMPLEMENTATION"
                     && i.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax valLit
                     && valLit.IsKind(SyntaxKind.StringLiteralExpression)
                     && valLit.Token.ValueText == "rmw_fastrtps_cpp");
            Assert.NotNull(GetMethod_S33(jazzyRt, "PrewarmUnityMainThreadPaths"));
            AssertInvokedMethod(GetMethod_S33(jazzyComp, "Awake"), "PrewarmUnityMainThreadPaths");
            AssertInvokedMethod(jazzyCore, "PrewarmUnityMainThreadPaths");

            var completeShutdown = GetMethod_S33(jazzyRt, "CompleteShutdownShared");
            AssertCallBeforeCall(completeShutdown, "StopAllExecutorsForRosShutdown", "CompleteNativeShutdownLocked");
            Assert.Contains(jazzyRt.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ros2cs.TryShutdown");

            Assert.Contains(jazzyComp.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "instances")
                     && f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Modifiers.Any(SyntaxKind.StaticKeyword)
                     && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword));
            Assert.NotNull(GetMethod_S33(jazzyComp, "StopForRosShutdown"));
            Assert.NotNull(GetMethod_S33(jazzyComp, "DisposeNodes"));
            AssertInvokedMethodWithArg(jazzyComp, "Remove", "this");

            var lazyConstruct = GetMethod_S33(jazzyComp, "LazyConstruct");
            AssertIdentifierToken(lazyConstruct, "runtimeShutdownRequested");
            Assert.Contains(lazyConstruct.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "ObjectDisposedException");
            var startExecutor = GetMethod_S33(jazzyComp, "StartExecutor");
            AssertIdentifierToken(startExecutor, "runtimeShutdownRequested");
            Assert.Contains(startExecutor.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression) && b.Left.ToString() == "ros2forUnity" && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
            AssertAssignment(GetMethod_S33(jazzyComp, "MarkRuntimeShutdown"), "ros2forUnity", "null");
            AssertPythonRegressionPinnedAndRegistered(BuilderCiTestPath, BuilderCiTestModule, BuilderCiTestSha256);
        }

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && i.ArgumentList.Arguments.Count == expectedArgs.Length
                    && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok));
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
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

        private static readonly string PkgMetaDefineRepoRoot = PkgMetaDefineFindRepoRoot();

        private static FieldDeclarationSyntax PkgMetaDefineAssertStaticReadOnlyField(
            SyntaxNode root, string fieldName, string typeName, SyntaxKind? accessKind = null)
        {
            var field = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
            if (accessKind.HasValue)
                Assert.True(field.Modifiers.Any(m => m.IsKind(accessKind.Value)));
            Assert.True(field.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.True(field.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword)));
            Assert.Equal(typeName, field.Declaration.Type.ToString());
            return field;
        }

        private static MethodDeclarationSyntax PkgMetaDefineFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static SyntaxNode PkgMetaDefineParse(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(PkgMetaDefineReadText(relativePath), options).GetRoot();
        }

        private static string PkgMetaDefineReadText(string relativePath)
        {
            var full = Path.Combine(PkgMetaDefineRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string PkgMetaDefineFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        private const string BridgeRoot = "Packages/ros2/dev.terun.ros2.bridge";

        private const string R2fuRoot = "Packages/ros2/dev.terun.ros2.native";

        private static void R5PfeAssertUnityNeutralProfilerContracts(IEnumerable<CompilationUnitSyntax> profilerRoots)
        {
            RoslynNegativeContractAssert.AssertNoUsingDirective(profilerRoots, "UnityEngine");
            RoslynNegativeContractAssert.AssertNoUsingDirective(profilerRoots, "Unity.Profiling");
            R5PfeAssertNoTokenOrLiteral(profilerRoots, "UnityEngine", StringComparison.Ordinal);
            R5PfeAssertNoTokenOrLiteral(profilerRoots, "Unity.Profiling", StringComparison.Ordinal);
            R5PfeAssertNoNamespaceReference(profilerRoots, "UnityEngine");
            R5PfeAssertNoNamespaceReference(profilerRoots, "Unity.Profiling");
        }

        private static void R5PfeAssertPublishDispatchEmitterContracts(IEnumerable<CompilationUnitSyntax> emitterRoots)
        {
            R5PfeAssertNoTokenOrLiteral(emitterRoots, "JsonConvert.SerializeObject", StringComparison.Ordinal);
            R5PfeAssertNoTokenOrLiteral(
                emitterRoots,
                "router.Publish(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(",
                StringComparison.Ordinal);
            foreach (var root in emitterRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<IfStatementSyntax>(),
                    ifs => ifs.Condition is PrefixUnaryExpressionSyntax unary
                           && unary.IsKind(SyntaxKind.LogicalNotExpression)
                           && unary.Operand is InvocationExpressionSyntax inv
                           && string.Equals(inv.Expression.ToString(), "IsAggregateTopic", StringComparison.Ordinal)
                           && (ifs.Statement is ContinueStatementSyntax
                               || (ifs.Statement is BlockSyntax blk
                                   && blk.Statements.Count == 1
                                   && blk.Statements[0] is ContinueStatementSyntax)));
            }
        }

        private static void R5PfeAssertCustomPublisherBindingContracts(IEnumerable<CompilationUnitSyntax> bindingRoots)
        {
            foreach (var root in bindingRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ParameterSyntax>(),
                    p => string.Equals(p.Identifier.ValueText, "payload", StringComparison.Ordinal)
                         && string.Equals(p.Type?.ToString(), "byte[]", StringComparison.Ordinal));
            }
            var publishPayloads = bindingRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "PublishPayload"))
                .ToArray();
            Assert.NotEmpty(publishPayloads);
            RoslynNegativeContractAssert.AssertNoInvocation(
                publishPayloads,
                "Register",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && (string.Equals(ma.Expression.ToString(), "_backend", StringComparison.Ordinal)
                           || string.Equals(ma.Expression.ToString(), "this._backend", StringComparison.Ordinal)));
        }

        private static void R5PfeAssertNoRos2ContextFactoryCreate(IEnumerable<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoInvocation(
                roots,
                "Create",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && R5PfeIsTypeReceiverNamed(ma.Expression, "Unity2FoxgloveRos2ContextFactory"));
        }

        private static void R5PfeAssertInboundJsonTypeHandlingContracts(IEnumerable<CompilationUnitSyntax> inboundJsonRoots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                inboundJsonRoots,
                "Auto",
                node => node is MemberAccessExpressionSyntax ma
                        && R5PfeIsTypeReceiverNamed(ma.Expression, "TypeNameHandling"));
        }

        private static bool R5PfeIsTypeReceiverNamed(ExpressionSyntax expr, string typeSimpleName)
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

        private static void R5PfeAssertNoNamespaceReference(IEnumerable<CompilationUnitSyntax> roots, string forbiddenNamespace)
        {
            string Normalize(SyntaxNode node)
            {
                var text = string.Concat(node.DescendantTokens().Select(t => t.Text));
                if (text.StartsWith("global::", StringComparison.Ordinal))
                    text = text.Substring("global::".Length);
                return text;
            }

            bool MatchesNamespace(string normalized)
                => string.Equals(normalized, forbiddenNamespace, StringComparison.Ordinal)
                   || normalized.StartsWith(forbiddenNamespace + ".", StringComparison.Ordinal);

            foreach (var root in roots)
            {
                foreach (var u in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
                {
                    if (u.Name != null && MatchesNamespace(Normalize(u.Name)))
                        Assert.Fail("Forbidden using namespace reference '" + forbiddenNamespace + "': " + u.ToString());
                }
                foreach (var qn in root.DescendantNodes().OfType<QualifiedNameSyntax>())
                {
                    if (MatchesNamespace(Normalize(qn)))
                        Assert.Fail("Forbidden qualified namespace reference '" + forbiddenNamespace + "': " + qn.ToString());
                }
                foreach (var aq in root.DescendantNodes().OfType<AliasQualifiedNameSyntax>())
                {
                    if (MatchesNamespace(Normalize(aq)))
                        Assert.Fail("Forbidden alias-qualified namespace reference '" + forbiddenNamespace + "': " + aq.ToString());
                }
                foreach (var ma in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
                {
                    if (MatchesNamespace(Normalize(ma)))
                        Assert.Fail("Forbidden member-access namespace reference '" + forbiddenNamespace + "': " + ma.ToString());
                }
            }
        }

        private static void R5PfeAssertNoTokenOrLiteral(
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

        private static void R5PfeAssertJsonContainsNoFragment(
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
                        R5PfeAssertJsonContainsNoFragment(prop.Value, fragment, comparison);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        R5PfeAssertJsonContainsNoFragment(item, fragment, comparison);
                    break;
                case JsonValueKind.String:
                    var val = element.GetString() ?? string.Empty;
                    Assert.False(
                        val.IndexOf(fragment, comparison) >= 0,
                        "Forbidden JSON string fragment '" + fragment + "': " + val);
                    break;
            }
        }

        private static readonly string[] PlayerR2fuSymbols = { "UNITY_STANDALONE_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };

        private static MethodDeclarationSyntax GetMethod_S31(SyntaxNode root, string name)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method;
        }

        private static IEnumerable<string> GetStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText);

        private static SyntaxNode ParseCSharp_S31(string relativePath, string[] preprocessorSymbols = null)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }

        private const string BuilderCiTestPath = "Scripts/smoke/ros2/regression_checks/test_r2fu_builder_and_ci_contracts.py";

        private const string BuilderCiTestModule = "Scripts.smoke.ros2.regression_checks.test_r2fu_builder_and_ci_contracts";

        private const string BuilderCiTestSha256 = "5b69533d23d7c51d358ef859348bd1e218c6595bc90ef196981e10a67285e4d8";

        private const string SelectorPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs";

        private const string CapabilityPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeCapabilityModel.cs";
        private const string CapabilityParserPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeCapabilityParser.cs";

        private const string JazzyRuntimePath = "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs";

        private const string JazzyComponentPath = "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs";

        private const string JazzyCorePath = "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2UnityCore.cs";

        private static readonly string[] EditorSymbols = { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };

        private static readonly string[] StandaloneSymbols = { "UNITY_STANDALONE_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };

        private static CompilationUnitSyntax ParseCSharp_S33(string relativePath, params string[] symbols)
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

        private static void AssertPythonRegressionPinnedAndRegistered(string relativePath, string moduleName, string expectedLfSha256)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing pinned Python regression test: " + relativePath);
            var raw = File.ReadAllBytes(fullPath);
            var normalized = new List<byte>(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n')
                    continue;
                normalized.Add(raw[i]);
            }
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized.ToArray())).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(expectedLfSha256, actual);

            var invPath = Path.Combine(TestSources.RepoRoot, "Scripts", "release", "regression_inventory.py");
            var inPortableLane = false;
            var registered = false;
            var expectedEntry = "\"" + moduleName + "\",";
            foreach (var rawLine in File.ReadAllLines(invPath))
            {
                var trimmed = rawLine.Trim();
                if (trimmed == "\"portable-regression-tooling\": (") { inPortableLane = true; continue; }
                if (!inPortableLane) continue;
                if (trimmed == "),") break;
                if (trimmed == expectedEntry) registered = true;
            }
            Assert.True(registered, $"Module {moduleName} must remain registered in portable-regression-tooling lane.");
        }

        private static MethodDeclarationSyntax GetMethod_S33(SyntaxNode root, string name)
            => Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static ConstructorDeclarationSyntax GetConstructor(SyntaxNode root, string typeName)
            => Assert.Single(root.DescendantNodes().OfType<ConstructorDeclarationSyntax>(), c => c.Identifier.ValueText == typeName);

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

        private static void AssertMemberAccess(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == expected);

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
