// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Consolidated Harness contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class AdapterSampleContractsTests
    {
        [Fact]
        public void ManualAdapterAndSmokeBoundaryContracts()
        {
            var optFactory = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Runtime/Unity2FoxgloveRos2ContextFactory.cs");
            var optCreate = GetMethod(optFactory, "Create");
            Assert.True(optCreate.Modifiers.Any(SyntaxKind.PublicKeyword) && optCreate.Modifiers.Any(SyntaxKind.StaticKeyword));
            Assert.Equal("IUnity2FoxgloveRos2Context", optCreate.ReturnType.ToString());
            Assert.Empty(optCreate.ParameterList.Parameters);
            Assert.Contains(optCreate.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "Unity2FoxgloveRos2UnavailableContext.Instance");

            foreach (var symbols in new[] { EditorR2fuSymbols, PlayerR2fuSymbols })
            {
                var factory = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Ros2ForUnityLocalFacadeContextFactory.cs", symbols);
                var create = GetMethod(factory, "Create");
                Assert.Single(create.ParameterList.Parameters);
                Assert.Equal("GameObject", create.ParameterList.Parameters[0].Type?.ToString());
                Assert.Contains(create.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                    oc => oc.Type.ToString() == "Ros2ForUnityLocalFacadeContext");

                var ctx = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Ros2ForUnityLocalFacadeContext.cs", symbols);
                Assert.Contains(ctx.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.Kind() == SyntaxKind.EqualsExpression
                        && b.Left.ToString() == "typeof(T)"
                        && b.Right.ToString() == "typeof(std_msgs.msg.String)");
                Assert.Contains(GetStringLiterals(ctx),
                    s => s.Contains("Unsupported local facade ROS2 message type", StringComparison.Ordinal));
                Assert.Contains(ctx.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "_host.GetComponent<ROS2UnityComponent>");
                Assert.Contains(ctx.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "_host.AddComponent<ROS2UnityComponent>");
                Assert.Contains(ctx.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "Ok");
                Assert.Contains(ctx.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => v.Identifier.ValueText == "normalizedName"
                        && v.Initializer?.Value is InvocationExpressionSyntax inv
                        && inv.Expression.ToString() == "NormalizeName");
                Assert.Contains(ctx.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "_ros2Unity.CreateNode"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "normalizedName");
                Assert.Contains(ctx.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                    oc => oc.Type.ToString() == "LocalFacadeRos2Node"
                        && oc.ArgumentList != null
                        && oc.ArgumentList.Arguments.Count == 3
                        && oc.ArgumentList.Arguments[2].Expression.ToString() == "normalizedName");
                Assert.Contains(ctx.DescendantNodes().OfType<GenericNameSyntax>(),
                    g => g.Identifier.ValueText == "Queue");
                Assert.Contains(ctx.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Identifier.ValueText == "DrainPendingCallbacks");

                var smoke = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Ros2ForUnityBidirectionalStringSmoke.cs", symbols);
                var smokeStrings = GetStringLiterals(smoke).ToList();
                Assert.Contains("/unity2foxglove/phase109/out", smokeStrings);
                Assert.Contains("/unity2foxglove/phase109/in", smokeStrings);
                Assert.Contains(smokeStrings, s => s.Contains("phase109 unity tick", StringComparison.Ordinal));
                Assert.Contains(smokeStrings, s => s.Contains("[Ros2ForUnityBidirectionalStringSmoke] received:", StringComparison.Ordinal));
                foreach (var field in new[] { "_publishedCount", "_receivedCount", "_lastReceived", "_statusMessage" })
                {
                    Assert.Contains(smoke.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                        f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == field));
                }

                var subCall = smoke.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .FirstOrDefault(inv => inv.Expression.ToString() == "_node.CreateSubscription<std_msgs.msg.String>");
                var pubCall = smoke.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .FirstOrDefault(inv => inv.Expression.ToString() == "_node.CreatePublisher<std_msgs.msg.String>");
                Assert.NotNull(subCall);
                Assert.NotNull(pubCall);
                Assert.True(subCall.SpanStart < pubCall.SpanStart,
                    "Subscription must be created before publisher.");
            }

        }

        [Fact]
        public void StandardMessageSampleAndMarkerArrayContracts()
        {
            foreach (var symbols in new[] { EditorR2fuSymbols, PlayerR2fuSymbols })
            {
                var p132 = ParseCSharp(
                    "Packages/ros2/dev.terun.ros2.native/Samples~/ROS2 Standard Message Expansion/Ros2StandardMessagesSample.cs",
                    symbols);
                var createStamp = GetMethod(p132, "CreateStamp");
                var nanosDecl = Assert.Single(createStamp.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => v.Identifier.ValueText == "nanos");
                Assert.Equal("(uint)Math.Max(0d, Math.Round(fractional * 1000000000d))", nanosDecl.Initializer?.Value.ToString());
                Assert.Contains(createStamp.DescendantNodes().OfType<IfStatementSyntax>(),
                    s => s.Condition is BinaryExpressionSyntax b
                        && b.Kind() == SyntaxKind.GreaterThanOrEqualExpression
                        && b.Left.ToString() == "nanos"
                        && b.Right.ToString() == "1000000000u"
                        && s.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                            .Any(a => a.Left.ToString() == "sec" && a.Right.ToString() == "checked(sec + 1)")
                        && s.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                            .Any(a => a.Kind() == SyntaxKind.SubtractAssignmentExpression
                                && a.Left.ToString() == "nanos"
                                && a.Right.ToString() == "1000000000u"));
                Assert.Contains(createStamp.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "nanosec" && a.Right.ToString() == "nanos");

                var cleanup = GetMethod(p132, "CleanupRuntime");
                var execReset = cleanup.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .FirstOrDefault(a => a.Left.ToString() == "_executorStarted" && a.Right.Kind() == SyntaxKind.FalseLiteralExpression);
                var warnReset = cleanup.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .FirstOrDefault(a => a.Left.ToString() == "_warnedMissingStartExecutor" && a.Right.Kind() == SyntaxKind.FalseLiteralExpression);
                Assert.NotNull(execReset);
                Assert.NotNull(warnReset);
                Assert.True(execReset.SpanStart < warnReset.SpanStart);

                Assert.Contains(p132.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "AppDomain.CurrentDomain.GetAssemblies");
                Assert.Contains(GetStringLiterals(p132), s => s == "GetRos2ForUnityPath");
                Assert.Contains(p132.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "assembly.GetType"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "\"ROS2.\" + \"ROS2ForUnity\"");
                Assert.DoesNotContain(p132.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => (inv.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "GetDirectories"
                            || inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "GetDirectories")
                        && inv.ArgumentList.Arguments.Count >= 1
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "packagesRoot");
                Assert.DoesNotContain(GetStringLiterals(p132),
                    s => s.Contains("dev.terun.ros2.runtime.", StringComparison.Ordinal));

                var p130 = ParseCSharp(
                    "Packages/ros2/dev.terun.ros2.native/Samples~/RViz2 MarkerArray Acceptance/Rviz2MarkerArrayMessageBuilder.cs",
                    symbols);
                var buildAdd = GetMethod(p130, "BuildAddOrModify");
                Assert.Contains(buildAdd.ParameterList.Parameters,
                    p => p.Identifier.ValueText == "frameId" && p.Default?.Value.ToString() == "DefaultFrameId");
                Assert.Contains(buildAdd.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "CreateAddOrModifyMarker"
                        && inv.ArgumentList.Arguments.Count == 7
                        && inv.ArgumentList.Arguments[6].Expression.ToString() == "frameId");
                var createAdd = GetMethod(p130, "CreateAddOrModifyMarker");
                Assert.Contains(createAdd.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "Header" && a.Right.ToString() == "CreateHeader(sec, nanosec, frameId)");
                var buildDelete = GetMethod(p130, "BuildDelete");
                Assert.Contains(buildDelete.ParameterList.Parameters,
                    p => p.Identifier.ValueText == "frameId" && p.Default?.Value.ToString() == "DefaultFrameId");
                Assert.Contains(buildDelete.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "CreateBaseMarker"
                        && inv.ArgumentList.Arguments.Count == 6
                        && inv.ArgumentList.Arguments[5].Expression.ToString() == "frameId");
                var createBase = GetMethod(p130, "CreateBaseMarker");
                Assert.Contains(createBase.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "Header" && a.Right.ToString() == "CreateHeader(sec, nanosec, frameId)");
                var buildDeleteAll = GetMethod(p130, "BuildDeleteAll");
                Assert.Equal(2, buildDeleteAll.ParameterList.Parameters.Count);
                Assert.Contains(buildDeleteAll.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "CreateDeleteAllMarker"
                        && inv.ArgumentList.Arguments.Count == 2);
                Assert.DoesNotContain(buildDeleteAll.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "CreateBaseMarker");
                var createDeleteAll = GetMethod(p130, "CreateDeleteAllMarker");
                Assert.Contains(createDeleteAll.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "Header" && a.Right.ToString() == "CreateHeader(sec, nanosec)");
                Assert.Contains(createDeleteAll.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "Ns" && a.Right.ToString() == "string.Empty");
                Assert.Contains(createDeleteAll.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "Id" && a.Right.ToString() == "0");
                var createHeader = GetMethod(p130, "CreateHeader");
                Assert.Equal(3, createHeader.ParameterList.Parameters.Count);
                Assert.Equal("DefaultFrameId", createHeader.ParameterList.Parameters[2].Default?.Value.ToString());
                Assert.Contains(createHeader.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "Frame_id"
                        && a.Right is ConditionalExpressionSyntax c
                        && c.Condition.ToString() == "string.IsNullOrWhiteSpace(frameId)"
                        && c.WhenTrue.ToString() == "DefaultFrameId"
                        && c.WhenFalse.ToString() == "frameId.Trim()");
            }
        }

        [Fact]
        public void AdapterAndManualAcceptanceLifecycleContracts()
        {
            var shellRoot = ParseR2fuCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeRuntimeShell.cs");
            Assert.Contains(shellRoot.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax b
                     && b.IsKind(SyntaxKind.LogicalOrExpression)
                     && b.Left.ToString() == "!enabled"
                     && b.Right.ToString() == "!autoConnect");
            AssertHasStringLiteralContaining(shellRoot, "runtime is not ready");

            var ctxRoot = ParseR2fuCSharp(SamplePath + "/Ros2ForUnityExternalContext.cs");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<WhileStatementSyntax>(),
                w => w.Condition is BinaryExpressionSyntax b
                     && b.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                     && b.Left.ToString() == "_pending.Count"
                     && b.Right.ToString() == "MaxPendingCallbacks");
            AssertIdentifier(ctxRoot, "_droppedCallbacks");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<LockStatementSyntax>(), l => l.Expression.ToString() == "_gate");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_disposed" && a.Right.IsKind(SyntaxKind.TrueLiteralExpression));
            AssertGenericInvocation(ctxRoot, "RemoveSubscription", "std_msgs.msg.String");
            AssertGenericInvocation(ctxRoot, "RemovePublisher", "std_msgs.msg.String");
            AssertIdentifier(ctxRoot, "_ownsRos2UnityComponent");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "UnityEngine.Object.Destroy" && i.ArgumentList.Arguments[0].ToString() == "_ros2Unity");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "removeImmediately" && v.Initializer?.Value.IsKind(SyntaxKind.FalseLiteralExpression) == true);
            Assert.Contains(ctxRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "RemoveSubscriptionSafely") && i.ArgumentList.Arguments[0].ToString() == "subscription");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "subscription" && a.Right.ToString() == "_subscription");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_subscription" && a.Right.IsKind(SyntaxKind.NullLiteralExpression));

            var smokeRoot = ParseR2fuCSharp(SamplePath + "/Ros2ForUnityStringPublishSample.cs");
            Assert.Contains(smokeRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "QueueDirectStringReceived");
            Assert.Contains(smokeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "QueueDirectStringReceived");
            AssertInvokedMethod(smokeRoot, "RecordReceived");
            var drainCall = Assert.Single(smokeRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, "DrainDirectReceived"));
            var publishCall = Assert.Single(smokeRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, "PublishIfDue"));
            Assert.True(drainCall.Span.End < publishCall.SpanStart);
            Assert.Contains(smokeRoot.DescendantNodes().OfType<AttributeSyntax>(),
                a => a.Name.ToString() == "InspectorName"
                     && a.ArgumentList?.Arguments.Count == 1
                     && a.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                     && lit.Token.ValueText == "Use Direct Runtime");

            var p106Root = ParseR2fuCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Ros2ForUnityStandaloneAcceptance.cs");
            var p106Class = Assert.Single(p106Root.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Ros2ForUnityStandaloneAcceptance");
            AssertInvokedMethod(Assert.Single(p106Class.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDisable"), "DisposeRos2Endpoints");
            AssertInvokedMethod(Assert.Single(p106Class.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDestroy"), "DisposeRos2Endpoints");
            var p106Dispose = Assert.Single(p106Class.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DisposeRos2Endpoints");
            AssertGenericInvocation(p106Dispose, "RemoveSubscription", "std_msgs.msg.String");
            AssertGenericInvocation(p106Dispose, "RemovePublisher", "std_msgs.msg.String");
            AssertIdentifier(p106Class, "_ownsRos2UnityComponent");

            var p109Root = ParseR2fuCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Ros2ForUnityLocalFacadeContext.cs");
            AssertIdentifier(p109Root, "MaxPendingCallbacks");
            AssertGenericInvocation(p109Root, "RemovePublisher", "std_msgs.msg.String");
            AssertGenericInvocation(p109Root, "RemoveSubscription", "std_msgs.msg.String");
            AssertIdentifier(p109Root, "_ownsRos2UnityComponent");
        }

        /// <summary>
        /// Verifies Phase98/Phase99 ROS2 Bridge sample Unity scene YAML, Foxglove layout JSON,
        /// sidecar shell/PowerShell launch scripts, companion docs, and registry command wiring.
        /// </summary>
        [Fact]
        public void Ros2BridgeSampleSceneLayoutScriptsAndDocsContractsHold()
        {
            R2RcbAssertUnitySceneNoRetiredBridgeFields(
                BridgeRoot + "/Samples~/Ros2BridgeSample/Scenes/Ros2BridgeSample.unity");

            using (var layout = StructuredConfigContract.LoadJsonDocument(
                       BridgeRoot + "/Samples~/Ros2BridgeSample/FoxgloveRos2BridgeLayout.json"))
            {
                R2RcbAssertJsonTreeContainsNoFragment(layout.RootElement, "/unity2foxglove/");
                R2RcbAssertJsonTreeContainsNoFragment(layout.RootElement, "foxglove_msgs/msg/");
            }

            foreach (var scriptPath in new[]
            {
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.sh",
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.ps1",
            })
            {
                R2RcbAssertLaunchScriptSafe(scriptPath);
            }

            var sampleReadmeLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                BridgeRoot + "/Samples~/Ros2BridgeSample/README.md"));
            foreach (var token in new[]
            {
                "ros2 launch",
                "## Ordinary Publisher Topics",
                "Foxglove WebSocket topics",
                "Bridge CDR",
                "/tf", "/scene", "/camera", "/camera_calibration", "/laser_scan", "/point_cloud",
                "optional `/point_cloud_draco`",
            })
            {
                Assert.Contains(sampleReadmeLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }

            var bridgeGuideLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                BridgeRoot + "/Documentation~/en/16_ROS2_Bridge_Sample.md"));
            foreach (var token in new[]
            {
                "# ROS2 Bridge Provider and Sample",
                "## Lifecycle and diagnostics",
                "health/provenance probes",
                "RViz2-native",
                "outside this sample",
                "ros2 launch unity2foxglove_ros2_bridge unity2foxglove_bridge.launch.py",
            })
            {
                Assert.Contains(bridgeGuideLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }

            var samplesDocLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                CoreRoot + "/Documentation~/en/03_Samples_and_Demo_Project.md"));
            Assert.Contains(samplesDocLines, l => l.IndexOf("dev.terun.ros2.bridge", StringComparison.Ordinal) >= 0);
            Assert.Contains(samplesDocLines, l => l.IndexOf("companion package", StringComparison.OrdinalIgnoreCase) >= 0);

            var sidecarReadmeLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/README.md"));
            foreach (var token in new[]
            {
                "ros2 launch unity2foxglove_ros2_bridge unity2foxglove_bridge.launch.py",
                "ros2 topic list",
                "ros2 topic echo",
                "ros2 bag record",
            })
            {
                Assert.Contains(sidecarReadmeLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }

            var docsIndexLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                CoreRoot + "/Documentation~/README.md"));
            Assert.Contains(docsIndexLines, l => l.IndexOf(
                "ROS-specific setup and sample guides are shipped by the relevant companion package.",
                StringComparison.Ordinal) >= 0);
            Assert.Contains(docsIndexLines, l => l.IndexOf(
                "Packages/ros2/dev.terun.ros2.bridge/Samples~/Ros2BridgeSample",
                StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// Verifies the runtime validation csproj entry and the RViz/Zenoh Python contract pin. A PlayMode test
        /// covers the timestamps of the R2FU transform bridge.
        /// </summary>
        [Fact]
        public void R2fuTransformClampAndSampleHardeningContractsHold()
        {
            AssertPinnedScriptHash();

        }

        /// <summary>
        /// Verifies Terun link.xml emitter grouping, FullDemo InputActions exclusion across scripts
        /// and documentation, and certificate pair staged-write isolation.
        /// </summary>
        [Fact]
        public void DemoSampleAssetsAndCertificateStagingContractsHold()
        {
            var codegenRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            Assert.NotEmpty(codegenRoots);
            foreach (var root in codegenRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<ForEachVariableStatementSyntax>(), fe =>
                    string.Equals(fe.Expression.ToString(), "types", StringComparison.Ordinal)
                    && fe.Variable.DescendantNodesAndSelf().OfType<SingleVariableDesignationSyntax>()
                        .Select(v => v.Identifier.ValueText)
                        .SequenceEqual(new[] { "asm", "ns", "cn" }, StringComparer.Ordinal));
            }

            var syncAst = StructuredConfigContract.InspectPythonModule("Scripts/samples/sync_full_demo.py");
            Assert.NotEmpty(syncAst.Functions);
            foreach (var fn in syncAst.Functions)
            {
                Assert.DoesNotContain(fn.StringLiterals, s => Regex.IsMatch(s, @"InputSystem_Actions\.inputactions", RegexOptions.CultureInvariant));
            }
            foreach (var kv in syncAst.TopLevelStringConstants)
                Assert.DoesNotMatch(@"InputSystem_Actions\.inputactions", kv.Value);
            foreach (var kv in syncAst.TopLevelStringLists)
                Assert.DoesNotContain(kv.Value, s => Regex.IsMatch(s, @"InputSystem_Actions\.inputactions", RegexOptions.CultureInvariant));

            var assetContractsSource = File.ReadAllText(
                RoslynNegativeContractAssert.ResolveRepositoryFile("Scripts/package/validate_unity_package/asset_contracts.py"));
            U1AgcAssertPythonRequiredFullExcludesInputActions(assetContractsSource);
            foreach (var badFullDemoSource in new[]
                     {
                         "def check_sample_boundaries():\n"
                         + "    required_full = [full / 'a']\n"
                         + "    extra_required = [full / 'InputSystem_Actions.inputactions']\n"
                         + "    required_full = required_full + extra_required\n"
                         + "    forbidden_full = [full / 'InputSystem_Actions.inputactions']\n",
                         "def check_sample_boundaries():\n"
                         + "    extra = full / 'InputSystem_Actions.inputactions'\n"
                         + "    required_full = [full / 'a', extra]\n"
                         + "    forbidden_full = [full / 'InputSystem_Actions.inputactions']\n",
                         "def check_sample_boundaries():\n"
                         + "    required_full = [full / 'a']\n"
                         + "    required_full.append(full / 'InputSystem_Actions.inputactions')\n"
                         + "    forbidden_full = [full / 'InputSystem_Actions.inputactions']\n",
                     })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    U1AgcAssertPythonRequiredFullExcludesInputActions(badFullDemoSource));
            }

            var sampleReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/README.md");
            Assert.NotEmpty(sampleReadme.Headings);
            Assert.DoesNotContain(sampleReadme.ProseLines, l => Regex.IsMatch(l, @"InputSystem_Actions\.inputactions", RegexOptions.CultureInvariant));
            Assert.DoesNotContain(sampleReadme.InlineCodeTokens, t => Regex.IsMatch(t, @"InputSystem_Actions\.inputactions", RegexOptions.CultureInvariant));
            Assert.DoesNotContain(sampleReadme.Links, l => Regex.IsMatch(l.Target, @"InputSystem_Actions\.inputactions", RegexOptions.CultureInvariant));
            Assert.False(sampleReadme.HasCodeBlockLine(null, l => Regex.IsMatch(l, @"InputSystem_Actions\.inputactions", RegexOptions.CultureInvariant)));

            var certGenRoots = new[]
                {
                    "Packages/backends/dev.terun.foxglove/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Certificates/FoxgloveLocalDevCertificateOptions.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Certificates/BuiltInLocalDevCertificateBackend.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Certificates/MonoSecurityLocalDevCertificateBackend.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Certificates/OpenSslLocalDevCertificateBackend.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Certificates/OpenSslResolver.cs",
                }
                .SelectMany(p => RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(p))
                .ToArray();
            Assert.NotEmpty(certGenRoots);
            RoslynNegativeContractAssert.AssertNoInvocation(
                certGenRoots,
                "WritePkcs12",
                inv => inv.ArgumentList.Arguments.Any(a => string.Equals(a.Expression.ToString(), "context.PfxPath", StringComparison.Ordinal)));
            RoslynNegativeContractAssert.AssertNoInvocation(
                certGenRoots,
                "Quote",
                inv => inv.ArgumentList.Arguments.Count == 1
                    && (string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "context.PfxPath", StringComparison.Ordinal)
                        || string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "context.RootCaPath", StringComparison.Ordinal)));
            RoslynNegativeContractAssert.AssertNoInvocation(
                certGenRoots,
                "WriteAllText",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "File", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a => string.Equals(a.Expression.ToString(), "context.RootCaPath", StringComparison.Ordinal)));
        }

        private static readonly string[] EditorR2fuSymbols = { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };

        private static readonly string[] PlayerR2fuSymbols = { "UNITY_STANDALONE_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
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

        private static SyntaxNode ParseCSharp(string relativePath, string[] preprocessorSymbols = null)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }

        private const string SamplePath = "Packages/ros2/dev.terun.ros2.native/Samples~/ROS2 For Unity External Adapter";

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

        private static void AssertIdentifier(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == name);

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

        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        private const string BridgeRoot = "Packages/ros2/dev.terun.ros2.bridge";

        private static IReadOnlyList<string> R2RcbAllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void R2RcbAssertJsonTreeContainsNoFragment(JsonElement element, string fragment)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.False(
                            prop.Name.IndexOf(fragment, StringComparison.Ordinal) >= 0,
                            "Forbidden JSON key fragment '" + fragment + "': " + prop.Name);
                        R2RcbAssertJsonTreeContainsNoFragment(prop.Value, fragment);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        R2RcbAssertJsonTreeContainsNoFragment(item, fragment);
                    break;
                case JsonValueKind.String:
                    var val = element.GetString() ?? string.Empty;
                    Assert.False(
                        val.IndexOf(fragment, StringComparison.Ordinal) >= 0,
                        "Forbidden JSON string fragment '" + fragment + "': " + val);
                    break;
            }
        }

        private static void R2RcbAssertUnitySceneNoRetiredBridgeFields(string relativeScenePath)
        {
            const string script =
                "import pathlib, sys\n"
                + "text = pathlib.Path(sys.argv[1]).read_text(encoding='utf-8').replace('\\r\\n', '\\n')\n"
                + "if not text.startswith('%YAML'): sys.exit('NOT_UNITY_YAML')\n"
                + "docs = text.split('--- !u!')\n"
                + "ctrl = None\n"
                + "for d in docs:\n"
                + "    lines = [l.strip() for l in d.splitlines()]\n"
                + "    for l in lines:\n"
                + "        if l.startswith('_ros2BridgeEnabled:') or l.startswith('_ros2BridgeOutput:'):\n"
                + "            sys.exit('FORBIDDEN_LEGACY_SCENE_FIELD:' + l)\n"
                + "    if 'm_EditorClassIdentifier: Assembly-CSharp::Ros2BridgeSampleController' in lines:\n"
                + "        ctrl = lines\n"
                + "if ctrl is None: sys.exit('MISSING_BRIDGE_CONTROLLER')\n"
                + "for l in ctrl:\n"
                + "    if l.startswith('_manager: {fileID:'): sys.exit('FORBIDDEN_CONTROLLER_MANAGER_FIELD')\n";

            R2RcbRunPythonProbe(script, RoslynNegativeContractAssert.ResolveRepositoryFile(relativeScenePath));
        }

        private static void R2RcbAssertLaunchScriptSafe(string relativeScriptPath)
        {
            const string script =
                "import pathlib, sys\n"
                + "text = pathlib.Path(sys.argv[1]).read_text(encoding='utf-8').replace('\\r\\n', '\\n')\n"
                + "forb = ['apt install', 'sudo ', 'setx ', '>> ~/.', 'PATH=']\n"
                + "for raw in text.splitlines():\n"
                + "    line = raw.strip()\n"
                + "    if not line or line.startswith('#'): continue\n"
                + "    for f in forb:\n"
                + "        if f in line: sys.exit('FORBIDDEN_SCRIPT_OP:' + f)\n";

            R2RcbRunPythonProbe(script, RoslynNegativeContractAssert.ResolveRepositoryFile(relativeScriptPath));
        }

        private static void R2RcbRunPythonProbe(string script, params string[] args)
        {
            string pythonExe = null;
            foreach (var candidate in new[] { "python3", "python" })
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
                        if (p != null && p.WaitForExit(5000) && p.ExitCode == 0)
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
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for structured probe.");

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
            foreach (var a in args)
                psi.ArgumentList.Add(a);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                Assert.True(proc.WaitForExit(30000), "Structured probe timed out.");
                Assert.True(proc.ExitCode == 0, "Structured probe failed: " + stderr + stdout);
            }
        }

        private const string SmokeScriptRelPath =
            "Scripts/smoke/ros2/regression_checks/test_ros2_smoke_rviz_and_bridge_script_contracts.py";

        private const string SmokeScriptSha256 =
            "6ad5b09368c4d88dccab8ee212a1e18ae079c2748ac62d65b5e3e8963a898efc";

        private static void AssertPinnedScriptHash()
        {
            var raw = File.ReadAllBytes(ResolveRepoFile(SmokeScriptRelPath));
            var normalized = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(raw).Replace("\r\n", "\n"));
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized)).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(SmokeScriptSha256, actual);
        }

        private static string ResolveRepoFile(string relativePath)
        {
            return Path.Combine(FindRepoRootDirectory(), relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string FindRepoRootDirectory()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current != null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return current.FullName;
                current = current.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private static void U1AgcAssertPythonRequiredFullExcludesInputActions(string pythonSource)
        {
            const string pyScript =
                "import ast, sys\n"
                + "MUTATING = {'append', 'extend', 'insert', '__iadd__'}\n"
                + "def is_static_full_path(expr):\n"
                + "    if isinstance(expr, ast.Constant) and isinstance(expr.value, str):\n"
                + "        return True\n"
                + "    if isinstance(expr, ast.Name) and expr.id == 'full':\n"
                + "        return True\n"
                + "    if isinstance(expr, ast.BinOp) and isinstance(expr.op, ast.Div):\n"
                + "        return is_static_full_path(expr.left) and is_static_full_path(expr.right)\n"
                + "    return False\n"
                + "tree = ast.parse(sys.stdin.buffer.read().decode('utf-8'))\n"
                + "fn = next((n for n in tree.body if isinstance(n, ast.FunctionDef) and n.name == 'check_sample_boundaries'), None)\n"
                + "assert fn is not None, 'check_sample_boundaries not found'\n"
                + "aliases = {'required_full'}\n"
                + "changed = True\n"
                + "while changed:\n"
                + "    changed = False\n"
                + "    for node in ast.walk(fn):\n"
                + "        if isinstance(node, ast.Assign) and isinstance(node.value, ast.Name) and node.value.id in aliases:\n"
                + "            for t in node.targets:\n"
                + "                if isinstance(t, ast.Name) and t.id not in aliases:\n"
                + "                    aliases.add(t.id); changed = True\n"
                + "        elif isinstance(node, ast.AnnAssign) and isinstance(node.value, ast.Name) and node.value.id in aliases and isinstance(node.target, ast.Name) and node.target.id not in aliases:\n"
                + "            aliases.add(node.target.id); changed = True\n"
                + "req_assign_count, found_forbid = 0, False\n"
                + "for node in ast.walk(fn):\n"
                + "    if isinstance(node, (ast.Assign, ast.AnnAssign)):\n"
                + "        targets = node.targets if isinstance(node, ast.Assign) else [node.target]\n"
                + "        if any(isinstance(t, ast.Name) and t.id == 'required_full' for t in targets):\n"
                + "            req_assign_count += 1\n"
                + "            if not isinstance(node.value, (ast.List, ast.Tuple)):\n"
                + "                raise AssertionError('required_full must be initialized directly from a list or tuple literal')\n"
                + "            for elt in node.value.elts:\n"
                + "                if not is_static_full_path(elt):\n"
                + "                    raise AssertionError(f'required_full contains non-static path element: {ast.dump(elt)}')\n"
                + "                for sub in ast.walk(elt):\n"
                + "                    if isinstance(sub, ast.Constant) and isinstance(sub.value, str) and 'InputSystem_Actions.inputactions' in sub.value:\n"
                + "                        raise AssertionError('required_full must not reference InputSystem_Actions.inputactions')\n"
                + "        if any(isinstance(t, ast.Subscript) and isinstance(t.value, ast.Name) and t.value.id in aliases for t in targets):\n"
                + "            raise AssertionError('required_full must not be mutated via subscript assignment')\n"
                + "        if any(isinstance(t, ast.Name) and t.id == 'forbidden_full' for t in targets) and node.value is not None:\n"
                + "            if any(isinstance(sub, ast.Constant) and isinstance(sub.value, str) and 'InputSystem_Actions.inputactions' in sub.value for sub in ast.walk(node.value)):\n"
                + "                found_forbid = True\n"
                + "    elif isinstance(node, ast.AugAssign) and isinstance(node.target, ast.Name) and node.target.id in aliases:\n"
                + "        raise AssertionError('required_full must not be mutated via augmented assignment')\n"
                + "    elif isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute) and isinstance(node.func.value, ast.Name) and node.func.value.id in aliases and node.func.attr in MUTATING:\n"
                + "        raise AssertionError(f'required_full must not be mutated via .{node.func.attr}()')\n"
                + "assert req_assign_count == 1, f'expected exactly one required_full assignment, found {req_assign_count}'\n"
                + "assert found_forbid, 'forbidden_full InputSystem_Actions guard not found'\n"
                + "print('OK')\n";

            U1AgcRunPythonAstProbe(pyScript, pythonSource, "Python required_full AST check failed");
        }

        private static void U1AgcRunPythonAstProbe(string pyScript, string pythonSource, string failurePrefix)
        {
            var python = U1AgcLocatePythonExecutable();
            var psi = new ProcessStartInfo(python)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(pyScript);
            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                var utf8Bytes = System.Text.Encoding.UTF8.GetBytes(pythonSource);
                proc.StandardInput.BaseStream.Write(utf8Bytes, 0, utf8Bytes.Length);
                proc.StandardInput.BaseStream.Flush();
                proc.StandardInput.Close();
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python AST probe timed out after 30000 ms.");
                }
                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0 && string.Equals(stdout.Trim(), "OK", StringComparison.Ordinal),
                    failurePrefix + ": " + stderr);
            }
        }

        private static string U1AgcLocatePythonExecutable()
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo(candidate)
                    {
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
