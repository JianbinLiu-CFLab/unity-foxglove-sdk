// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Consolidated Sensors contract tests triaged from legacy Harness composite suites.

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
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class VideoSidecarContractsTests
    {
        [Fact]
        public void FfmpegIntegrationAndReplayAdapterContracts()
        {
            var videoSessionRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/CameraVideoSidecarSession.cs");
            var ffmpegSection = Assert.Single(
                videoSessionRoot.DescendantNodes().OfType<SwitchSectionSyntax>(),
                s => s.Labels.OfType<CasePatternSwitchLabelSyntax>().Any(l =>
                    l.Pattern.ToString() == "CameraVideoCodec.H264"
                    && l.WhenClause?.Condition.ToString() == "profile.Mode == CameraOutputMode.H264Ffmpeg"));
            var h264Decl = Assert.Single(
                ffmpegSection.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "h264"
                     && v.Initializer?.Value is ObjectCreationExpressionSyntax oc
                     && oc.Type.ToString() == "FfmpegH264EncoderSidecar");
            var sidecarAssign = Assert.Single(
                ffmpegSection.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_sidecar" && a.Right.ToString() == "h264");
            var startCall = Assert.Single(
                ffmpegSection.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "h264.Start"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax optCall
                     && optCall.Expression.ToString() == "CameraVideoSidecarOptionsFactory.CreateH264Options");
            Assert.True(h264Decl.Span.End <= sidecarAssign.SpanStart && sidecarAssign.Span.End <= startCall.SpanStart,
                "H264Ffmpeg branch must construct FfmpegH264EncoderSidecar, store it in _sidecar, and pass CreateH264Options to Start.");

            var ffmpegCheckRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/FfmpegExecutableCheck.cs");
            Assert.Contains(ffmpegCheckRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "ResolveExecutablePath");
            Assert.Contains(ffmpegCheckRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "EnvironmentVariableTarget.User");
            Assert.Contains(ffmpegCheckRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "EnvironmentVariableTarget.Machine");

            var adapterRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            Assert.Contains(ContractFieldNames(adapterRoot), f => f == "_activeReplaySessionId");
            Assert.Contains(ContractFieldNames(adapterRoot), f => f == "_missedFrames");
            Assert.Contains(ContractFieldNames(adapterRoot), f => f == "_missedEntities");
            Assert.Contains(adapterRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "IsSameReplaySession");
        }

        /// <summary>
        /// Verifies Phase75/82/85/86/90/96 FFmpeg, MediaFoundation, PointCloud editor,
        /// ROS2 bridge neutrality, and Phase165/164-58 R2FU lifecycle &amp; csproj contracts.
        /// </summary>
        [Fact]
        public void VideoEncodersFfmpegPointCloudBridgeAndNativeLifecycleContractsHold()
        {
            var ffmpegCheckRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S16 + "/Runtime/Schemas/Proto/Video/FfmpegExecutableCheck.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(ffmpegCheckRoots, "SetEnvironmentVariable");
            RoslynNegativeContractAssert.AssertNoInvocation(ffmpegCheckRoots, "GetFiles");
            RoslynNegativeContractAssert.AssertNoInvocation(ffmpegCheckRoots, "EnumerateFiles");
            R5LtcAssertNoTokenOrLiteral(ffmpegCheckRoots, "Program Files", StringComparison.Ordinal);
            R5LtcAssertNoTokenOrLiteral(ffmpegCheckRoots, @"C:\Tools", StringComparison.Ordinal);

            var camEditorRoots = R5LtcParseCameraEditorSources(RoslynNegativeContractAssert.LocateRepositoryRoot());
            R5LtcAssertCameraEditorContracts(camEditorRoots);

            var mgrEditorRoots = R5LtcParseWithPartials(CoreRoot_S16 + "/Editor/Manager/FoxgloveManagerEditor.cs");
            R5LtcAssertNoTokenOrLiteral(mgrEditorRoots, "Camera Output Mode", StringComparison.Ordinal);
            R5LtcAssertNoTokenOrLiteral(mgrEditorRoots, "Check FFmpeg", StringComparison.Ordinal);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(mgrEditorRoots, "DrawRos2BridgeSection");

            var mfRoots = R5LtcParseWithPartials(
                CoreRoot_S16 + "/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs");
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
                CoreRoot_S16 + "/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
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
                CoreRoot_S16 + "/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(pubBaseRoots, "_ros2BridgeTopicOverride");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(pubBaseRoots, "EffectiveRos2BridgeTopic");

            var mgrMainRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S16 + "/Runtime/Components/Manager/FoxgloveManager.cs");
            R5LtcAssertNoTokenOrLiteral(mgrMainRoots, "Ros2Bridge", StringComparison.Ordinal);

            var mgrProvidersRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S16 + "/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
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
        }

        [Fact]
        public void MediaFoundationSidecarContracts()
        {
            var mainRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs");
            var mainClass = Assert.Single(mainRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "MediaFoundationH264EncoderSidecar");
            AssertField(mainClass, "_normalizer", "H264AccessUnitNormalizer", isPrivate: true, isStatic: false, isReadOnly: true);
            var isWindows = Assert.Single(mainClass.Members.OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "IsWindows");
            Assert.Equal("bool", isWindows.Type.ToString());
            Assert.True(HasModifier(isWindows.Modifiers, SyntaxKind.StaticKeyword));
            Assert.Equal("RuntimeInformation.IsOSPlatform(OSPlatform.Windows)", isWindows.ExpressionBody?.Expression.ToString());

            var interopRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.ComInterop.cs");
            Assert.Contains(
                interopRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "MFStartup" && HasModifier(m.Modifiers, SyntaxKind.ExternKeyword));
            Assert.Contains(
                interopRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CoCreateInstance" && HasModifier(m.Modifiers, SyntaxKind.ExternKeyword));
            Assert.Contains(
                interopRoot.DescendantNodes().OfType<InterfaceDeclarationSyntax>(),
                i => i.Identifier.ValueText == "ICodecAPI");
            Assert.Contains(
                interopRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "SetUINT64" && m.ParameterList.Parameters.Count == 2);

            var lifecycleRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.Lifecycle.cs");
            Assert.Contains(
                lifecycleRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Rgb24ToNv12Converter.TryConvertRgb24ToNv12");
            Assert.Contains(
                lifecycleRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "LastError"
                     && a.Right is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "DescribeException");

            var nativeRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.NativeLifecycle.cs");
            var initMf = Assert.Single(nativeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "InitializeMediaFoundation");
            Assert.Contains(initMf.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "NativeMethods.MFStartup");

            var configure = Assert.Single(nativeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ConfigureEncoder");
            Assert.Contains(configure.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "NativeMethods.CoCreateInstance");
            var lowLatencyCall = Assert.Single(
                configure.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ConfigureLowLatencyEncoderOptions"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "options");
            var setOutputCall = Assert.Single(
                configure.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_transform.SetOutputType");
            var setInputCall = Assert.Single(
                configure.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_transform.SetInputType");
            Assert.True(lowLatencyCall.Span.End < setOutputCall.SpanStart);
            Assert.True(setOutputCall.Span.End < setInputCall.SpanStart);

            var configLowLatency = Assert.Single(nativeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ConfigureLowLatencyEncoderOptions");
            Assert.Contains(configLowLatency.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "ApplyMftLowLatencyAttribute");
            Assert.Contains(
                configLowLatency.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.AsExpression) && b.Right.ToString() == "ICodecAPI");
            Assert.Contains(
                configLowLatency.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SetCodecBool"
                     && i.ArgumentList.Arguments.Count == 4
                     && i.ArgumentList.Arguments[1].ToString() == "MfGuids.CODECAPI_AVLowLatencyMode");
            Assert.Contains(
                configLowLatency.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SetCodecUInt32"
                     && i.ArgumentList.Arguments.Count == 4
                     && i.ArgumentList.Arguments[1].ToString() == "MfGuids.CODECAPI_AVEncMPVGOPSize");
            Assert.Contains(
                configLowLatency.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SetCodecUInt32"
                     && i.ArgumentList.Arguments.Count == 4
                     && i.ArgumentList.Arguments[1].ToString() == "MfGuids.CODECAPI_AVEncMPVDefaultBPictureCount"
                     && i.ArgumentList.Arguments[2].ToString() == "0");

            var processInput = Assert.Single(nativeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ProcessInputFrame");
            Assert.Contains(processInput.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_transform.ProcessInput");

            var createSample = Assert.Single(nativeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CreateSample");
            Assert.Contains(
                createSample.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ThrowForHr"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax lit
                     && lit.Token.ValueText == "IMFSample.SetSampleTime failed.");
            Assert.Contains(
                createSample.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ThrowForHr"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax lit
                     && lit.Token.ValueText == "IMFSample.SetSampleDuration failed.");

            var outputRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.Output.cs");
            var drainOutput = Assert.Single(outputRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DrainEncoderOutput");
            var structToPtr = Assert.Single(
                drainOutput.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Marshal.StructureToPtr"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "output"
                     && i.ArgumentList.Arguments[1].ToString() == "outputPtr");
            var processOutput = Assert.Single(
                drainOutput.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_transform.ProcessOutput");
            var ptrToStruct = Assert.Single(
                drainOutput.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Marshal.PtrToStructure<MftOutputDataBuffer>");
            Assert.True(structToPtr.Span.End < processOutput.SpanStart);
            Assert.True(processOutput.Span.End < ptrToStruct.SpanStart);

            var packPair = Assert.Single(outputRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PackUInt32PairAsUInt64");
            Assert.Contains(
                packPair.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.BitwiseOrExpression));
            Assert.Equal(3, outputRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "attributes.SetUINT64"
                            && i.ArgumentList.Arguments.Count == 2
                            && i.ArgumentList.Arguments[1].Expression is InvocationExpressionSyntax inner
                            && inner.Expression.ToString() == "PackUInt32PairAsUInt64"));

            var describe = Assert.Single(outputRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DescribeException");
            Assert.Contains(
                describe.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                lit => lit.IsKind(SyntaxKind.StringLiteralExpression) && lit.Token.ValueText == " HResult=0x");
        }

        /// <summary>
        /// Verifies Phase138H/J/K, Phase140G, and Phase140_15 sensor extrinsic, Inspector,
        /// JPEG worker Unity-API isolation, video submit/sidecar, and IMU hot-path contracts.
        /// </summary>
        [Fact]
        public void SensorExtrinsicCameraVideoAndImuHotPathContractsHold()
        {
            var sensorUnitRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S56 + "/Runtime/Sensors/Lidar/SensorUnitProfile.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(sensorUnitRoots, "ExtrinsicAuthoringMode");
            foreach (var root in sensorUnitRoots)
            {
                foreach (var hdr in new[] { "Profile", "Frames", "LiDAR -> Sensor Extrinsic", "IMU -> Sensor Extrinsic" })
                    R4SrcAssertNoHeaderAttribute(root, hdr);
            }

            var lidarEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S56 + "/Editor/Sensors/VirtualLidarEditor.cs");
            R4SrcAssertNoTokenOrLiteral(lidarEditorRoots, "IMU -> Sensor Extrinsic", StringComparison.Ordinal);

            var lidarRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S56 + "/Runtime/Sensors/Lidar/VirtualLidar.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(lidarRoots, "ApplyEffectiveTIlToImuMount");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(lidarRoots, "FindGeneratedImuMount");
            foreach (var root in lidarRoots)
            {
                R4SrcAssertNoHeaderAttribute(root, "Scan");
                R4SrcAssertNoHeaderAttribute(root, "Synthetic Values");
            }

            var sensorUnitEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S56 + "/Editor/Sensors/SensorUnitProfileEditor.cs");
            foreach (var retiredLabel in new[]
            {
                "Extrinsic Authoring Mode", "Ouster Metadata", "SLAM Friendly",
                "IMU Anchored", "Model ", "Apply T_IL To IMUMount",
            })
            {
                if (string.Equals(retiredLabel, "Model ", StringComparison.Ordinal))
                {
                    foreach (var root in sensorUnitEditorRoots)
                    {
                        Assert.DoesNotContain(
                            root.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>(),
                            i => i.ToString().IndexOf("Model {labelPrefix}", StringComparison.Ordinal) >= 0);
                    }
                }
                else
                {
                    R4SrcAssertNoTokenOrLiteral(sensorUnitEditorRoots, retiredLabel, StringComparison.Ordinal);
                }
            }

            var mazeBootstrapRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S56 + "/Samples~/Virtual LiDAR Maze Demo/VirtualLidarMazeDemoBootstrap.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                mazeBootstrapRoots,
                "AddComponent",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "mgrGo", StringComparison.Ordinal)
                       && ma.Name is GenericNameSyntax gn
                       && gn.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), "FoxglovePointCloudPublisher", StringComparison.Ordinal)));
            RoslynNegativeContractAssert.AssertNoInvocation(
                mazeBootstrapRoots,
                "SetParent",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "imuMount", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count > 0
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "lidarMount", StringComparison.Ordinal));

            var jpegPipelineRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S56 + "/Runtime/Schemas/Proto/Publishers/CameraJpegPipeline.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(jpegPipelineRoots, "Texture2D");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(jpegPipelineRoots, "ImageConversion");
            RoslynNegativeContractAssert.AssertNoUsingDirective(jpegPipelineRoots, "UnityEngine");
            foreach (var root in jpegPipelineRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                    ma => string.Equals(ma.Expression.ToString(), "UnityEngine", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<QualifiedNameSyntax>(),
                    qn => string.Equals(qn.Left.ToString(), "UnityEngine", StringComparison.Ordinal));
            }

            var videoPipelineRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S56 + "/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs");
            var submitMethods = videoPipelineRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "SubmitVideoFrame"))
                .ToArray();
            Assert.NotEmpty(submitMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                submitMethods,
                "Max",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "Math", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 2
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "1", StringComparison.Ordinal)
                       && (string.Equals(inv.ArgumentList.Arguments[1].Expression.ToString(), "_width", StringComparison.Ordinal)
                           || string.Equals(inv.ArgumentList.Arguments[1].Expression.ToString(), "_height", StringComparison.Ordinal)));
            var genericSubmits = submitMethods
                .Where(m => m.TypeParameterList != null && m.TypeParameterList.Parameters.Count == 1)
                .ToArray();
            Assert.NotEmpty(genericSubmits);
            foreach (var gm in genericSubmits)
            {
                Assert.DoesNotContain(
                    gm.DescendantNodes().OfType<GenericNameSyntax>(),
                    g => R4SrcIsGenericDelegateOfByteArray(g, "Func"));
            }
            foreach (var root in videoPipelineRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                    arr => arr.Type.ElementType is PredefinedTypeSyntax pt
                           && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                           && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                               SyntaxFactory.AreEquivalent(s, SyntaxFactory.ParseExpression("captureWidth * captureHeight * 3 / 2")))));
            }

            var imuBuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S56 + "/Runtime/Schemas/Proto/Builders/ImuMessageBuilder.cs");
            RoslynNegativeContractAssert.AssertNoObjectCreation(imuBuilderRoots, "MemoryStream");
            RoslynNegativeContractAssert.AssertNoInvocation(imuBuilderRoots, "ToArray");

            var virtualImuRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S56 + "/Runtime/Sensors/Imu/VirtualImu.cs");
            foreach (var root in virtualImuRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<StructDeclarationSyntax>(),
                    s => string.Equals(s.Identifier.ValueText, "ImuSample", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                    c => string.Equals(c.Identifier.ValueText, "ImuSampleQueue", StringComparison.Ordinal));
            }

            var h264NormRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S56 + "/Runtime/Schemas/Proto/Video/H264AccessUnitNormalizer.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(h264NormRoots, "System.Linq");
            var normMethods = h264NormRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TryNormalizeSample"))
                .ToArray();
            var buildAnnexB = h264NormRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "BuildAnnexB"))
                .ToArray();
            Assert.NotEmpty(normMethods);
            Assert.NotEmpty(buildAnnexB);
            RoslynNegativeContractAssert.AssertNoInvocation(normMethods, "Any");
            RoslynNegativeContractAssert.AssertNoInvocation(buildAnnexB, "Sum");

            var openH264Roots = R4SrcParseWithPartials(
                CoreRoot_S56 + "/Runtime/Schemas/Proto/Video/OpenH264EncoderSidecar.cs");
            var lengthReaders = openH264Roots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ReadLittleEndianLength"))
                .ToArray();
            Assert.NotEmpty(lengthReaders);
            foreach (var lr in lengthReaders)
            {
                Assert.DoesNotContain(
                    lr.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                    arr => arr.Type.ElementType is PredefinedTypeSyntax pt
                           && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                           && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s => string.Equals(s.ToString(), "4", StringComparison.Ordinal))));
            }

            foreach (var sidecarPath in new[] {
                CoreRoot_S56 + "/Runtime/Schemas/Proto/Video/FfmpegH264EncoderSidecar.cs", CoreRoot_S56 + "/Runtime/Schemas/Proto/Video/FfmpegH265EncoderSidecar.cs",
                CoreRoot_S56 + "/Runtime/Schemas/Proto/Video/FfmpegVideoEncoderSidecarCore.cs", CoreRoot_S56 + "/Runtime/Schemas/Proto/Video/FfmpegVideoEncoderSidecarCore.Workers.cs",
                CoreRoot_S56 + "/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs" })
                R4SrcAssertNoCopyFrameByteArrayParameter(R4SrcParseWithPartials(sidecarPath));
        }

        [Fact]
        public void VideoSidecarArchitectureContracts()
        {
            var mfMain = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs", null);
            var mfCom = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.ComInterop.cs", null);
            var mfLifecycle = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.Lifecycle.cs", null);
            var mfNative = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.NativeLifecycle.cs", null);
            var mfOutput = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.Output.cs", null);
            var mfTrees = new[] { mfMain, mfCom, mfLifecycle, mfNative, mfOutput };
            var createSample = RequireMethod(mfNative, "CreateSample");
            Assert.Contains(createSample.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "sampleReturned"
                    && v.Initializer != null
                    && v.Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(createSample.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "sampleReturned"
                    && a.Right.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Contains(createSample.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is PrefixUnaryExpressionSyntax u
                    && u.IsKind(SyntaxKind.LogicalNotExpression)
                    && u.Operand.ToString() == "sampleReturned"
                    && s.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                        .Any(i => i.Expression.ToString().EndsWith("ReleaseComObject", StringComparison.Ordinal)
                            && i.ArgumentList.Arguments.Count == 1
                            && i.ArgumentList.Arguments[0].Expression.ToString() == "sample"));

            var mfIds = new HashSet<string>(mfTrees.SelectMany(t => CollectIdentifiers(t)), StringComparer.Ordinal);
            foreach (var token in new[]
            {
                "MaxConsecutiveOutputStreamChanges",
                "HandleOutputStreamChange",
                "GetOutputAvailableType",
                "SetOutputType",
                "TrySubmitFrameCore",
                "EncoderWorkerMain",
                "ReleaseEncoderResources",
            })
            {
                Assert.Contains(token, mfIds);
            }
            Assert.Contains(mfLifecycle.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_workerInitialized.Wait"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "StartupTimeoutMs");
            Assert.Contains(mfNative.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LogicalAndExpression)
                    && b.Left.ToString() == "worker != null"
                    && b.Right.ToString() == "worker.IsAlive");

            var pipeline = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs", null);
            var submit = RequireMethod(pipeline, "SubmitVideoFrame");
            Assert.Contains(submit.ConstraintClauses,
                cc => cc.Name.Identifier.ValueText == "TFrameBytes"
                    && cc.Constraints.Any(c => c is ClassOrStructConstraintSyntax sc && sc.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword))
                    && cc.Constraints.Any(c => c is TypeConstraintSyntax tc && tc.Type.ToString() == "ICameraVideoFrameBytesSource"));
            Assert.Contains(submit.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "frameBytes.Length <= 0");
            Assert.Contains(submit.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "frameBytes.CopyTo"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "_rgbScratch");
            var pipelineIds = CollectIdentifiers(pipeline);
            foreach (var token in new[]
            {
                "_i420Scratch",
                "EnsureI420Scratch",
                "SupportsRgbFrameSource",
                "TrySubmitRgbFrame",
                "TrySubmitFrame",
            })
            {
                Assert.Contains(token, pipelineIds);
            }

            var openH264 = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/OpenH264EncoderSidecar.cs", null);
            var openWorker = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/OpenH264EncoderSidecar.WorkerLifecycle.cs", null);
            var openIds = CollectIdentifiers(openH264);
            Assert.Contains("ICameraVideoRgbFrameSourceSidecar", openIds);
            Assert.Contains("TrySubmitRgbFrame", openIds);
            Assert.Contains(openWorker.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "frame" && ma.Name.Identifier.ValueText == "IsRgb24");
            Assert.Contains(openWorker.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "Rgb24ToI420Converter"
                    && ma.Name.Identifier.ValueText == "TryConvertRgb24ToI420");
            Assert.Contains(openH264.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Buffer.BlockCopy"
                    && inv.ArgumentList.Arguments.Count == 5
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "frame"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "0"
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "copy"
                    && inv.ArgumentList.Arguments[3].Expression.ToString() == "0"
                    && inv.ArgumentList.Arguments[4].Expression.ToString() == "frame.Length");
            var openReader = RequireMethod(openWorker, "RunStdoutReaderForSession");
            Assert.Contains(openReader.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "header"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "new byte[4]");
            Assert.Contains(openReader.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ReadLittleEndianLength"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "header");
            var openProtocol = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/OpenH264EncoderSidecar.Output.cs", null);
            var readLength = RequireMethod(openProtocol, "ReadLittleEndianLength");
            Assert.Empty(readLength.DescendantNodes().OfType<ArrayCreationExpressionSyntax>());
            Assert.Empty(readLength.DescendantNodes().OfType<ImplicitArrayCreationExpressionSyntax>());
            Assert.Empty(readLength.DescendantNodes().OfType<StackAllocArrayCreationExpressionSyntax>());

            var normalizer = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/H264AccessUnitNormalizer.cs", null);
            var tryNorm = RequireMethod(normalizer, "TryNormalizeSample");
            var buildAnnexB = RequireMethod(normalizer, "BuildAnnexB");
            Assert.Contains(tryNorm.DescendantNodes().OfType<ForEachStatementSyntax>(),
                fe => fe.Identifier.ValueText == "nal" && fe.Expression.ToString() == "nals");
            Assert.Contains(buildAnnexB.DescendantNodes().OfType<ForEachStatementSyntax>(),
                fe => fe.Identifier.ValueText == "nal" && fe.Expression.ToString() == "nals");

            var h264 = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/FfmpegH264EncoderSidecar.cs", null);
            var h265 = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/FfmpegH265EncoderSidecar.cs", null);
            var ffmpegCore = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/FfmpegVideoEncoderSidecarCore.cs", null);
            Assert.Contains(h264.DescendantNodes().OfType<InvocationExpressionSyntax>(), inv => inv.Expression.ToString() == "Core.TrySubmitFrameSource");
            Assert.Contains(h265.DescendantNodes().OfType<InvocationExpressionSyntax>(), inv => inv.Expression.ToString() == "Core.TrySubmitFrameSource");
            Assert.Contains(ffmpegCore.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryEnqueueFrame" && m.TypeParameterList != null);

            var session = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/CameraVideoSidecarSession.cs", null);
            Assert.Contains("ICameraVideoSidecarDeferredCleanup", CollectIdentifiers(session));
            Assert.Contains(session.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CameraVideoSidecarRetirementRegistry.Retire");
            Assert.Contains(session.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CameraVideoSidecarRetirementRegistry.Poll");
        }

        private static CompilationUnitSyntax ParseContractCSharp(string relativePath)
        {
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY"
            });
            return CSharpSyntaxTree.ParseText(ReadContractRepoFile(relativePath), options).GetCompilationUnitRoot();
        }

        private static string ReadContractRepoFile(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            return File.ReadAllText(fullPath);
        }

        private static string[] ContractFieldNames(SyntaxNode root)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Select(v => v.Identifier.ValueText)
                .ToArray();

        private static string ContractInvokedName(InvocationExpressionSyntax call)
        {
            return call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
        }

        private const string CoreRoot_S16 = "Packages/backends/dev.terun.foxglove";

        private const string BridgeRoot = "Packages/ros2/dev.terun.ros2.bridge";

        private const string R2fuRoot = "Packages/ros2/dev.terun.ros2.native";

        private static readonly string[] R5LtcExpectedCameraEditorFiles =
        {
            "FoxgloveCameraPublisherEditor.cs",
            "FoxgloveCameraPublisherEditor.Paths.cs",
            "FoxgloveCameraPublisherEditor.Sections.cs",
            "FoxgloveCameraPublisherEditor.Windows.cs",
        };

        private static IReadOnlyList<CompilationUnitSyntax> R5LtcParseCameraEditorSources(string repoRoot)
        {
            var pubDir = Path.Combine(repoRoot, "Packages", "backends", "dev.terun.foxglove", "Editor", "Publishers");
            Assert.True(Directory.Exists(pubDir), "Missing Camera Publisher editor directory: " + pubDir);

            var expectedRelSet = new HashSet<string>(
                R5LtcExpectedCameraEditorFiles.Select(name => CoreRoot_S16 + "/Editor/Publishers/" + name),
                StringComparer.OrdinalIgnoreCase);
            var roots = new List<CompilationUnitSyntax>();
            foreach (var fileName in R5LtcExpectedCameraEditorFiles)
            {
                var fullPath = Path.Combine(pubDir, fileName);
                Assert.True(File.Exists(fullPath), "Missing expected Camera Editor partial file: " + fileName);
                var rel = CoreRoot_S16 + "/Editor/Publishers/" + fileName;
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

        private static SyntaxNode ParseCSharp(string relativePath)
        {
            var fullPath = Path.Combine(LocateRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetRoot();
        }

        private static void AssertField(ClassDeclarationSyntax cls, string name, string type, bool isPrivate, bool isStatic, bool isReadOnly)
        {
            var field = Assert.Single(
                cls.Members.OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));
            Assert.Equal(type, field.Declaration.Type.ToString());
            Assert.Equal(isPrivate, HasModifier(field.Modifiers, SyntaxKind.PrivateKeyword));
            Assert.Equal(isStatic, HasModifier(field.Modifiers, SyntaxKind.StaticKeyword));
            Assert.Equal(isReadOnly, HasModifier(field.Modifiers, SyntaxKind.ReadOnlyKeyword));
        }

        private static bool HasModifier(SyntaxTokenList modifiers, SyntaxKind kind)
            => modifiers.Any(m => m.IsKind(kind));

        private static string LocateRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Scripts", "architecture", "structure_guards.py"))
                    && Directory.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove")))
                {
                    return dir;
                }
                var parent = Directory.GetParent(dir);
                if (parent == null)
                    break;
                dir = parent.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }

        private const string CoreRoot_S56 = "Packages/backends/dev.terun.foxglove";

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

        private static void R4SrcAssertNoHeaderAttribute(CompilationUnitSyntax root, string headerText)
        {
            Assert.DoesNotContain(
                root.DescendantNodes().OfType<AttributeSyntax>(),
                attr =>
                {
                    var name = attr.Name.ToString();
                    return (string.Equals(name, "Header", StringComparison.Ordinal)
                            || name.EndsWith(".Header", StringComparison.Ordinal)
                            || string.Equals(name, "HeaderAttribute", StringComparison.Ordinal))
                           && attr.ArgumentList != null
                           && attr.ArgumentList.Arguments.Any(a =>
                               a.Expression is LiteralExpressionSyntax lit
                               && lit.IsKind(SyntaxKind.StringLiteralExpression)
                               && string.Equals(lit.Token.ValueText, headerText, StringComparison.Ordinal));
                });
        }

        private static void R4SrcAssertNoCopyFrameByteArrayParameter(IEnumerable<CompilationUnitSyntax> roots)
        {
            foreach (var root in roots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ParameterSyntax>(),
                    p => string.Equals(p.Identifier.ValueText, "copyFrame", StringComparison.Ordinal)
                         && R4SrcIsGenericDelegateOfByteArray(p.Type, "Action"));
            }
        }

        private static bool R4SrcIsGenericDelegateOfByteArray(TypeSyntax type, string delegateSimpleName)
        {
            GenericNameSyntax generic = type switch
            {
                GenericNameSyntax g => g,
                QualifiedNameSyntax q when q.Right is GenericNameSyntax g => g,
                AliasQualifiedNameSyntax a when a.Name is GenericNameSyntax g => g,
                _ => null,
            };
            return generic != null
                   && string.Equals(generic.Identifier.ValueText, delegateSimpleName, StringComparison.Ordinal)
                   && generic.TypeArgumentList.Arguments.Count == 1
                   && R4SrcIsByteArrayType(generic.TypeArgumentList.Arguments[0]);
        }

        private static bool R4SrcIsByteArrayType(TypeSyntax type)
        {
            if (type is not ArrayTypeSyntax arr || arr.RankSpecifiers.Count != 1 || arr.RankSpecifiers[0].Rank != 1)
                return false;
            if (arr.ElementType is PredefinedTypeSyntax pt)
                return pt.Keyword.IsKind(SyntaxKind.ByteKeyword);
            var elemName = arr.ElementType switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
                _ => null,
            };
            return string.Equals(elemName, "Byte", StringComparison.Ordinal);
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

        private static MethodDeclarationSyntax RequireMethod(SyntaxNode root, string methodName)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == methodName);
            Assert.NotNull(method);
            return method;
        }

        private static HashSet<string> CollectIdentifiers(SyntaxNode root)
            => new HashSet<string>(
                root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText),
                StringComparer.Ordinal);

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
