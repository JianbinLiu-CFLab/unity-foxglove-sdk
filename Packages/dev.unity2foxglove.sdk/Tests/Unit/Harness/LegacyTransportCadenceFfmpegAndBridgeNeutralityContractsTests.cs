// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R5 (Legacy transport/cadence/registry/replay adapter, video encoders/FFmpeg, PointCloud/bridge neutrality, and R2FU native lifecycle).

using System;
using System.Collections.Generic;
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
    /// Enforces multi-profile Roslyn AST and MSBuild XML contracts replacing source-text
    /// assertions in Phase36, Phase50, Phase53, Phase55, Phase57, Phase71-75, Phase82,
    /// Phase85, Phase86, Phase90, Phase96, R2fuNativeBridgeHotPathLifecycleValidation, and
    /// ValidationRegistryDescriptiveNamesValidation (Wave 233-R5).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class LegacyTransportCadenceFfmpegAndBridgeNeutralityContractsTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";
        private const string BridgeRoot = "Packages/dev.unity2foxglove.ros2bridge";
        private const string R2fuRoot = "Packages/dev.unity2foxglove.ros2forunity";

        /// <summary>
        /// Verifies Phase36/50/53/55/57/71/72/73/74 transport, cadence, subscription registry,
        /// session snapshot, and replay adapter negative boundaries.
        /// </summary>
        [Fact]
        public void TransportCadenceRegistryAndReplayAdapterContractsHold()
        {
            var mgrEditorRoots = R5LtcParseWithPartials(CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.cs");
            foreach (var root in mgrEditorRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<IfStatementSyntax>(),
                    ifs => SyntaxFactory.AreEquivalent(ifs.Condition, SyntaxFactory.ParseExpression("stats.TotalQueuedFrames > 0"))
                           || SyntaxFactory.AreEquivalent(ifs.Condition, SyntaxFactory.ParseExpression("stats.TotalDroppedDataFrames > 0")));
            }

            var wsBackendRoots = R5LtcParseWithPartials(
                CoreRoot + "/Runtime/Transport/WebSocket/ManagedWsBackend.cs");
            foreach (var root in wsBackendRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<UsingStatementSyntax>(),
                    u => u.Expression != null
                         && string.Equals(u.Expression.ToString(), "tcpClient", StringComparison.Ordinal));
            }

            var logHubRoots = R5LtcParseWithPartials(
                CoreRoot + "/Runtime/Components/FoxRun/FoxgloveLogHub.cs");
            var triggerMethods = logHubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Trigger"))
                .ToArray();
            Assert.NotEmpty(triggerMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(triggerMethods, "StartServer");
            RoslynNegativeContractAssert.AssertNoInvocation(triggerMethods, "Start");

            var scheduledMethods = logHubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TryPublishScheduled"))
                .ToArray();
            Assert.NotEmpty(scheduledMethods);
            foreach (var sm in scheduledMethods)
            {
                Assert.DoesNotContain(
                    sm.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, "dt", StringComparison.Ordinal)
                         && v.Initializer?.Value != null
                         && R5LtcIsStaticMemberAccess(v.Initializer.Value, "Time", "deltaTime"));
                Assert.DoesNotContain(
                    sm.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                         && string.Equals(a.Left.ToString(), "t[i]", StringComparison.Ordinal)
                         && string.Equals(a.Right.ToString(), "dt", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    sm.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                         && string.Equals(a.Left.ToString(), "t[i]", StringComparison.Ordinal)
                         && a.Right is ConditionalExpressionSyntax cond
                         && cond.Condition.ToString().IndexOf("info.RateHz", StringComparison.Ordinal) >= 0);
            }

            var adapterRoots = R5LtcParseWithPartials(
                CoreRoot + "/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            var startMethods = adapterRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Start"))
                .ToArray();
            Assert.NotEmpty(startMethods);
            foreach (var sm in startMethods)
            {
                Assert.DoesNotContain(
                    sm.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                         && a.Left.ToString().EndsWith("OnReplayMessage", StringComparison.Ordinal));
            }

            var protoSetupRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Schemas/Proto/Registry/ProtobufSchemasSetup.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(protoSetupRoots, "_seenRegistries");
            foreach (var root in protoSetupRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<GenericNameSyntax>(),
                    g => string.Equals(g.Identifier.ValueText, "HashSet", StringComparison.Ordinal)
                         && g.TypeArgumentList.Arguments.Count == 1
                         && R5LtcIsTypeNamed(g.TypeArgumentList.Arguments[0], "ISchemaRegistry"));
            }

            var pubBaseRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var shouldPublishMethods = pubBaseRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ShouldPublishNow"))
                .ToArray();
            Assert.NotEmpty(shouldPublishMethods);
            foreach (var sp in shouldPublishMethods)
            {
                Assert.DoesNotContain(
                    sp.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.DivideExpression)
                         && string.Equals(b.Right.ToString(), "_publishRateHz", StringComparison.Ordinal));
            }
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(pubBaseRoots, "_lastPublishTime");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(pubBaseRoots, "TryPrepareRos2Publish");
            R5LtcAssertNoRos2EffectiveEncoding(pubBaseRoots);

            var subRegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Registries/SubscriptionRegistry.cs");
            var hasDemandMethods = subRegRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "HasSubscribersForChannel"))
                .ToArray();
            Assert.NotEmpty(hasDemandMethods);
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                hasDemandMethods,
                "Values",
                n => n is MemberAccessExpressionSyntax ma
                     && string.Equals(ma.Expression.ToString(), "_clients", StringComparison.Ordinal));

            var sessionRoots = R5LtcParseWithPartials(CoreRoot + "/Runtime/Core/Session/FoxgloveSession.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                sessionRoots,
                "GetSubscribersForChannel",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "_subscriptions", StringComparison.Ordinal));

            var compVidRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedVideoCameraPublisher.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                compVidRoots,
                "PublishProto",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "_manager", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies Phase75/82/85/86/90/96 FFmpeg, MediaFoundation, PointCloud editor,
        /// ROS2 bridge neutrality, and Phase165/164-58 R2FU lifecycle &amp; csproj contracts.
        /// </summary>
        [Fact]
        public void VideoEncodersFfmpegPointCloudBridgeAndNativeLifecycleContractsHold()
        {
            var ffmpegCheckRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Schemas/Proto/Video/FfmpegExecutableCheck.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(ffmpegCheckRoots, "SetEnvironmentVariable");
            RoslynNegativeContractAssert.AssertNoInvocation(ffmpegCheckRoots, "GetFiles");
            RoslynNegativeContractAssert.AssertNoInvocation(ffmpegCheckRoots, "EnumerateFiles");
            R5LtcAssertNoTokenOrLiteral(ffmpegCheckRoots, "Program Files", StringComparison.Ordinal);
            R5LtcAssertNoTokenOrLiteral(ffmpegCheckRoots, @"C:\Tools", StringComparison.Ordinal);

            var camEditorRoots = R5LtcParseCameraEditorSources(RoslynNegativeContractAssert.LocateRepositoryRoot());
            R5LtcAssertCameraEditorContracts(camEditorRoots);

            var mgrEditorRoots = R5LtcParseWithPartials(CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.cs");
            R5LtcAssertNoTokenOrLiteral(mgrEditorRoots, "Camera Output Mode", StringComparison.Ordinal);
            R5LtcAssertNoTokenOrLiteral(mgrEditorRoots, "Check FFmpeg", StringComparison.Ordinal);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(mgrEditorRoots, "DrawRos2BridgeSection");

            var mfRoots = R5LtcParseWithPartials(
                CoreRoot + "/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs");
            foreach (var root in mfRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.ExternKeyword))
                         && (string.Equals(m.Identifier.ValueText, "MFSetAttributeSize", StringComparison.Ordinal)
                             || string.Equals(m.Identifier.ValueText, "MFSetAttributeRatio", StringComparison.Ordinal)));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<CheckedExpressionSyntax>(),
                    c => SyntaxFactory.AreEquivalent(
                             c.Expression,
                             SyntaxFactory.ParseExpression("(int)Math.Max(1, options.BitrateKbps) * 1000"))
                         || (c.Expression is BinaryExpressionSyntax mul
                             && mul.IsKind(SyntaxKind.MultiplyExpression)
                             && mul.Left is CastExpressionSyntax cast
                             && cast.Expression is InvocationExpressionSyntax maxInv
                             && maxInv.Expression is MemberAccessExpressionSyntax maxMa
                             && R5LtcIsTypeReceiverNamed(maxMa.Expression, "Math")
                             && string.Equals(maxMa.Name.Identifier.ValueText, "Max", StringComparison.Ordinal)
                             && string.Equals(mul.Right.ToString(), "1000", StringComparison.Ordinal)));
            }

            var pcEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                pcEditorRoots,
                "LabelField",
                inv => inv.ArgumentList.Arguments.Count > 0
                       && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.StringLiteralExpression)
                       && string.Equals(lit.Token.ValueText, "General", StringComparison.Ordinal));
            R5LtcAssertNoTokenOrLiteral(pcEditorRoots, "Transform Fallback Sources", StringComparison.Ordinal);
            R5LtcAssertNoTokenOrLiteral(pcEditorRoots, "Point Sources", StringComparison.Ordinal);
            R5LtcAssertNoTokenOrLiteral(pcEditorRoots, "Bridge Topic Override", StringComparison.Ordinal);

            var ros2CatalogRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                BridgeRoot + "/Runtime/Schemas/Ros2Msg/FoxgloveRos2MsgSchemaCatalog.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(ros2CatalogRoots, "HasDedicatedUnityPublisher");

            var pubBaseRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(pubBaseRoots, "_ros2BridgeTopicOverride");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(pubBaseRoots, "EffectiveRos2BridgeTopic");

            var mgrMainRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.cs");
            R5LtcAssertNoTokenOrLiteral(mgrMainRoots, "Ros2Bridge", StringComparison.Ordinal);

            var mgrProvidersRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            R5LtcAssertNoTokenOrLiteral(mgrProvidersRoots, "Ros2Bridge", StringComparison.Ordinal);

            var bridgePubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                BridgeRoot + "/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgePublisher.cs");
            RoslynNegativeContractAssert.AssertNoObjectCreation(
                bridgePubRoots,
                "Ros2BridgeFrame",
                oc => oc.ArgumentList != null
                      && oc.ArgumentList.Arguments.Count >= 3
                      && string.Equals(oc.ArgumentList.Arguments[0].Expression.ToString(), "topic", StringComparison.Ordinal)
                      && string.Equals(oc.ArgumentList.Arguments[1].Expression.ToString(), "schemaName", StringComparison.Ordinal)
                      && R5LtcIsStaticMemberAccess(oc.ArgumentList.Arguments[2].Expression, "Ros2BridgeFrame", "CdrEncoding"));

            var gateRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Runtime/Native/Ros2ForUnityNativeBridgeLifecycleGate.cs");
            R5LtcAssertNoTimeFrameCount(gateRoots);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(gateRoots, "EditorPlayModeStableDelaySeconds");
            var hierarchyHandlers = gateRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "OnEditorHierarchyChanged"))
                .ToArray();
            Assert.NotEmpty(hierarchyHandlers);
            RoslynNegativeContractAssert.AssertNoInvocation(
                hierarchyHandlers,
                "RefreshSceneState",
                inv => inv.ArgumentList.Arguments.Count == 0);
            var shutdownGates = gateRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "IsShuttingDownForBridge"))
                .ToArray();
            Assert.NotEmpty(shutdownGates);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(shutdownGates, "IsActiveSceneCacheCurrent");
            foreach (var root in gateRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                    arr => arr.Type.ElementType is PredefinedTypeSyntax pt
                           && pt.Keyword.IsKind(SyntaxKind.IntKeyword)
                           && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                               SyntaxFactory.AreEquivalent(s, SyntaxFactory.ParseExpression("Math.Max(SceneManager.sceneCount, 1)"))
                               || (s is InvocationExpressionSyntax maxInv
                                   && maxInv.Expression is MemberAccessExpressionSyntax maxMa
                                   && R5LtcIsTypeReceiverNamed(maxMa.Expression, "Math")
                                   && string.Equals(maxMa.Name.Identifier.ValueText, "Max", StringComparison.Ordinal)
                                   && maxInv.ArgumentList.Arguments.Count == 2
                                   && R5LtcIsStaticMemberAccess(maxInv.ArgumentList.Arguments[0].Expression, "SceneManager", "sceneCount")))));
            }

            var runtimeCsproj = StructuredConfigContract.LoadXmlDocument(
                CoreRoot + "/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var runtimeCompiles = StructuredConfigContract.ExtractMsBuildCompileItems(runtimeCsproj);
            Assert.DoesNotContain(runtimeCompiles, c =>
                c.Include.Replace('\\', '/').IndexOf("Phase165Validation.cs", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.DoesNotContain(runtimeCompiles, c =>
                c.Include.Replace('\\', '/').IndexOf("Phase164_58Validation.cs", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>
        /// Verifies RED/GREEN mutation detection for FoxgloveCameraPublisherEditor partial files:
        /// restoring a Browse button in Paths.cs, deleting a required partial file, or adding an
        /// unlisted conditional-compiled partial file must fail closed.
        /// </summary>
        [Fact]
        public void R5CameraEditorPartialMutationsAreCaught()
        {
            var tempRepo = Path.Combine(Path.GetTempPath(), "r5ltc_cam_mut_" + Guid.NewGuid().ToString("N"));
            try
            {
                var pubDir = Path.Combine(tempRepo, "Packages", "dev.unity2foxglove.sdk", "Editor", "Publishers");
                Directory.CreateDirectory(pubDir);

                const string cleanMain = "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { } }\n#endif\n";
                const string cleanPaths = "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { void DrawPath() { UnityEngine.GUILayout.Button(\"...\"); } } }\n#endif\n";
                const string cleanSections = "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { } }\n#endif\n";
                const string cleanWindows = "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { } }\n#endif\n";

                File.WriteAllText(Path.Combine(pubDir, "FoxgloveCameraPublisherEditor.cs"), cleanMain);
                var pathsFile = Path.Combine(pubDir, "FoxgloveCameraPublisherEditor.Paths.cs");
                File.WriteAllText(pathsFile, cleanPaths);
                File.WriteAllText(Path.Combine(pubDir, "FoxgloveCameraPublisherEditor.Sections.cs"), cleanSections);
                var windowsFile = Path.Combine(pubDir, "FoxgloveCameraPublisherEditor.Windows.cs");
                File.WriteAllText(windowsFile, cleanWindows);

                R5LtcAssertCameraEditorContracts(R5LtcParseCameraEditorSources(tempRepo));

                File.WriteAllText(pathsFile, "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { void DrawPath() { GUILayout.Button(\"Browse\"); } } }\n#endif\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5LtcAssertCameraEditorContracts(R5LtcParseCameraEditorSources(tempRepo)));

                File.WriteAllText(pathsFile, "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { void DrawPath() { global::UnityEngine.GUILayout.Button(\"Browse\"); } } }\n#endif\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5LtcAssertCameraEditorContracts(R5LtcParseCameraEditorSources(tempRepo)));

                File.WriteAllText(pathsFile, cleanPaths);
                File.Delete(windowsFile);
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R5LtcParseCameraEditorSources(tempRepo));
                File.WriteAllText(windowsFile, cleanWindows);

                var unlistedFile = Path.Combine(pubDir, "FoxgloveCameraPublisherEditorExtra.cs");
                File.WriteAllText(unlistedFile, "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { } }\n#endif\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R5LtcParseCameraEditorSources(tempRepo));
                File.Delete(unlistedFile);

                R5LtcAssertCameraEditorContracts(R5LtcParseCameraEditorSources(tempRepo));
            }
            finally
            {
                if (Directory.Exists(tempRepo))
                    Directory.Delete(tempRepo, recursive: true);
            }

            foreach (var badEncoding in new[]
            {
                "class P { object E => PublisherEffectiveEncoding.Ros2; }",
                "class P { object E => Unity.FoxgloveSDK.Components.PublisherEffectiveEncoding.Ros2; }",
                "class P { object E => global::Unity.FoxgloveSDK.Components.PublisherEffectiveEncoding.Ros2; }",
            })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5LtcAssertNoRos2EffectiveEncoding(
                        RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badEncoding)));
            }
            R5LtcAssertNoRos2EffectiveEncoding(
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles("class P { object E => Unity.FoxgloveSDK.Components.PublisherEffectiveEncoding.Protobuf; }"));

            foreach (var badFrameCount in new[]
            {
                "class G { int F => Time.frameCount; }",
                "class G { int F => UnityEngine.Time.frameCount; }",
                "class G { int F => global::UnityEngine.Time.frameCount; }",
            })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5LtcAssertNoTimeFrameCount(
                        RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badFrameCount)));
            }
            R5LtcAssertNoTimeFrameCount(
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles("class G { int F => 0; }"));
        }

        private static readonly string[] R5LtcExpectedCameraEditorFiles =
        {
            "FoxgloveCameraPublisherEditor.cs",
            "FoxgloveCameraPublisherEditor.Paths.cs",
            "FoxgloveCameraPublisherEditor.Sections.cs",
            "FoxgloveCameraPublisherEditor.Windows.cs",
        };

        private static IReadOnlyList<CompilationUnitSyntax> R5LtcParseCameraEditorSources(string repoRoot)
        {
            var pubDir = Path.Combine(repoRoot, "Packages", "dev.unity2foxglove.sdk", "Editor", "Publishers");
            Assert.True(Directory.Exists(pubDir), "Missing Camera Publisher editor directory: " + pubDir);

            var expectedRelSet = new HashSet<string>(
                R5LtcExpectedCameraEditorFiles.Select(name => CoreRoot + "/Editor/Publishers/" + name),
                StringComparer.OrdinalIgnoreCase);
            var roots = new List<CompilationUnitSyntax>();
            foreach (var fileName in R5LtcExpectedCameraEditorFiles)
            {
                var fullPath = Path.Combine(pubDir, fileName);
                Assert.True(File.Exists(fullPath), "Missing expected Camera Editor partial file: " + fileName);
                var rel = CoreRoot + "/Editor/Publishers/" + fileName;
                roots.AddRange(RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(repoRoot, rel));
            }

            foreach (var otherFull in Directory.GetFiles(pubDir, "*.cs", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(repoRoot, otherFull).Replace('\\', '/');
                if (expectedRelSet.Contains(rel))
                    continue;
                var otherRoots = RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(repoRoot, rel);
                foreach (var otherRoot in otherRoots)
                {
                    Assert.DoesNotContain(
                        otherRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                        c => string.Equals(c.Identifier.ValueText, "FoxgloveCameraPublisherEditor", StringComparison.Ordinal));
                }
            }

            return roots;
        }

        private static void R5LtcAssertCameraEditorContracts(IEnumerable<CompilationUnitSyntax> camEditorRoots)
        {
            RoslynNegativeContractAssert.AssertNoInvocation(
                camEditorRoots,
                "PropertyField",
                inv => inv.ArgumentList.Arguments.Count > 0
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "outputMode", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                camEditorRoots,
                "Button",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && R5LtcIsTypeReceiverNamed(ma.Expression, "GUILayout")
                       && inv.ArgumentList.Arguments.Count > 0
                       && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.StringLiteralExpression)
                       && string.Equals(lit.Token.ValueText, "Browse", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                camEditorRoots,
                "RevealInFinder",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && R5LtcIsTypeReceiverNamed(ma.Expression, "EditorUtility")
                       && inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "dir", StringComparison.Ordinal));
            R5LtcAssertNoTokenOrLiteral(camEditorRoots, "Bridge Topic Override", StringComparison.Ordinal);
        }

        private static void R5LtcAssertNoRos2EffectiveEncoding(IEnumerable<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                roots,
                "Ros2",
                n => n is MemberAccessExpressionSyntax ma
                     && R5LtcIsTypeReceiverNamed(ma.Expression, "PublisherEffectiveEncoding"));
        }

        private static void R5LtcAssertNoTimeFrameCount(IEnumerable<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                roots,
                "frameCount",
                n => n is MemberAccessExpressionSyntax ma
                     && R5LtcIsTypeReceiverNamed(ma.Expression, "Time"));
        }

        private static bool R5LtcIsStaticMemberAccess(ExpressionSyntax expr, string typeSimpleName, string memberName)
        {
            return expr is MemberAccessExpressionSyntax ma
                   && R5LtcIsTypeReceiverNamed(ma.Expression, typeSimpleName)
                   && string.Equals(ma.Name.Identifier.ValueText, memberName, StringComparison.Ordinal);
        }

        private static bool R5LtcIsTypeNamed(TypeSyntax typeSyntax, string typeSimpleName)
        {
            var terminal = typeSyntax switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
                _ => null,
            };
            return string.Equals(terminal, typeSimpleName, StringComparison.Ordinal);
        }

        private static bool R5LtcIsTypeReceiverNamed(ExpressionSyntax expr, string typeSimpleName)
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

        private static IReadOnlyList<CompilationUnitSyntax> R5LtcParseWithPartials(string primaryRelativePath)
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

        private static void R5LtcAssertNoTokenOrLiteral(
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
    }
}
