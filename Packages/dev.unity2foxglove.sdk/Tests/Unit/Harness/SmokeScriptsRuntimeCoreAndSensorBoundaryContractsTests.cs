// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R4 (Smoke scripts, runtime core acyclicity/boundaries, sensor extrinsics, camera video, and IMU hot paths).

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// Enforces multi-profile Roslyn AST and Python AST contracts replacing source-text
    /// assertions in Phase134_27/29/30/3/4/5/6, Phase137F, Phase138H/J/K, Phase140G, and
    /// Phase140_15 validations (Wave 233-R4).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class SmokeScriptsRuntimeCoreAndSensorBoundaryContractsTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";
        private const string R2fuRoot = "Packages/dev.unity2foxglove.ros2forunity";

        /// <summary>
        /// Verifies Phase134_27/29/30 smoke scripts and Phase134_3/4/5/6 + Phase137F
        /// core runtime/WebSocket/hub boundaries.
        /// </summary>
        [Fact]
        public void SmokeScriptsAndRuntimeCoreBoundaryContractsHold()
        {
            var p132SmokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Samples~/ROS2 Standard Message Expansion/Phase132StandardMessagesSmoke.cs");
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
            R4SrcAssertNoTokenOrLiteral(p132SmokeRoots, "dev.unity2foxglove.ros2forunity.runtime.", StringComparison.Ordinal);

            var p132CamRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Samples~/ROS2 Standard Message Expansion/Phase132StandardCameraSource.cs");
            foreach (var root in p132CamRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.NotEqualsExpression)
                         && string.Equals(b.Left.ToString(), "data.Length", StringComparison.Ordinal)
                         && string.Equals(b.Right.ToString(), "expectedLength", StringComparison.Ordinal));
            }

            var p130BuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Samples~/RViz2 MarkerArray Acceptance/Phase130MarkerArrayMessageBuilder.cs");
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
                CoreRoot + "/Runtime/Components/FoxRun/FoxgloveLogHub.cs");
            var hubUpdates = logHubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Update"))
                .ToArray();
            Assert.NotEmpty(hubUpdates);
            foreach (var forbidden in new[] { "FoxgloveLog_Publish", "FoxgloveLog_ShouldPublish", "FoxgloveLog_MarkPublished" })
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(hubUpdates, forbidden);

            var schemaRegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/FoxRun/FoxRunSchemaInfoRegistry.cs");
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
        /// Verifies Phase138H/J/K, Phase140G, and Phase140_15 sensor extrinsic, Inspector,
        /// JPEG worker Unity-API isolation, video submit/sidecar, and IMU hot-path contracts.
        /// </summary>
        [Fact]
        public void SensorExtrinsicCameraVideoAndImuHotPathContractsHold()
        {
            var sensorUnitRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Sensors/Lidar/SensorUnitProfile.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(sensorUnitRoots, "ExtrinsicAuthoringMode");
            foreach (var root in sensorUnitRoots)
            {
                foreach (var hdr in new[] { "Profile", "Frames", "LiDAR -> Sensor Extrinsic", "IMU -> Sensor Extrinsic" })
                    R4SrcAssertNoHeaderAttribute(root, hdr);
            }

            var lidarEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Sensors/VirtualLidarEditor.cs");
            R4SrcAssertNoTokenOrLiteral(lidarEditorRoots, "IMU -> Sensor Extrinsic", StringComparison.Ordinal);

            var lidarRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Sensors/Lidar/VirtualLidar.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(lidarRoots, "ApplyEffectiveTIlToImuMount");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(lidarRoots, "FindGeneratedImuMount");
            foreach (var root in lidarRoots)
            {
                R4SrcAssertNoHeaderAttribute(root, "Scan");
                R4SrcAssertNoHeaderAttribute(root, "Synthetic Values");
            }

            var sensorUnitEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Sensors/SensorUnitProfileEditor.cs");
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
                CoreRoot + "/Samples~/Virtual LiDAR Maze Demo/Phase138MazeDemoBootstrap.cs");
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
                CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraJpegPipeline.cs");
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
                CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs");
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
                    g => string.Equals(g.Identifier.ValueText, "Func", StringComparison.Ordinal)
                         && g.TypeArgumentList.Arguments.Count == 1
                         && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "byte[]", StringComparison.Ordinal));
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
                CoreRoot + "/Runtime/Schemas/Proto/Builders/ImuMessageBuilder.cs");
            RoslynNegativeContractAssert.AssertNoObjectCreation(imuBuilderRoots, "MemoryStream");
            RoslynNegativeContractAssert.AssertNoInvocation(imuBuilderRoots, "ToArray");

            var virtualImuRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Sensors/Imu/VirtualImu.cs");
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
                CoreRoot + "/Runtime/Schemas/Proto/Video/H264AccessUnitNormalizer.cs");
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
                CoreRoot + "/Runtime/Schemas/Proto/Video/OpenH264EncoderSidecar.cs");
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

            foreach (var sidecarPath in new[]
            {
                CoreRoot + "/Runtime/Schemas/Proto/Video/FfmpegH264EncoderSidecar.cs",
                CoreRoot + "/Runtime/Schemas/Proto/Video/FfmpegH265EncoderSidecar.cs",
                CoreRoot + "/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs",
            })
            {
                var sidecarRoots = R4SrcParseWithPartials(sidecarPath);
                foreach (var root in sidecarRoots)
                {
                    Assert.DoesNotContain(
                        root.DescendantNodes().OfType<ParameterSyntax>(),
                        p => string.Equals(p.Identifier.ValueText, "copyFrame", StringComparison.Ordinal)
                             && p.Type is GenericNameSyntax g
                             && string.Equals(g.Identifier.ValueText, "Action", StringComparison.Ordinal)
                             && g.TypeArgumentList.Arguments.Count == 1
                             && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "byte[]", StringComparison.Ordinal));
                }
            }
        }

        /// <summary>
        /// Verifies that the Python smoke AST contract scans Decomposed sections via sections.manifest,
        /// catches attribute/alias references to forbidden constants, enforces dynamic channel_id subscription,
        /// and kills hung subprocesses before reading stdout/stderr synchronously.
        /// </summary>
        [Fact]
        public void Phase13427And13430PythonDecomposedAndIdentifierContractsCatchMutations()
        {
            var tempRepo = Path.Combine(Path.GetTempPath(), "r4src_py_guard_" + Guid.NewGuid().ToString("N"));
            try
            {
                R4SrcCreateCleanSyntheticPythonRepo(tempRepo);
                R4SrcAssertPythonSmokeContractsFromRoot(tempRepo);

                var jazzySafety = Path.Combine(
                    tempRepo, "Scripts", "ros2forunity", "windows", "jazzy",
                    "Decomposed", "phase138b_r2fu_jazzy_windows_build", "safety_and_environment.py");
                File.WriteAllText(jazzySafety, "def clean(cleaned, merged_path):\n    cleaned['Path'] = merged_path\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R4SrcAssertPythonSmokeContractsFromRoot(tempRepo));

                File.WriteAllText(jazzySafety, "def clean(cleaned, merged_path):\n    cleaned['PATH'] = merged_path\n");
                var extraShard = Path.Combine(Path.GetDirectoryName(jazzySafety), "unlisted.py");
                File.WriteAllText(extraShard, "x = 1\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R4SrcAssertPythonSmokeContractsFromRoot(tempRepo));
                File.Delete(extraShard);

                var tfSmoke = Path.Combine(tempRepo, "Scripts", "smoke", "websocket", "tf_websocket_smoke.py");
                File.WriteAllText(tfSmoke,
                    "async def run(ws, args, channel):\n"
                    + "    args.TF_CHANNEL_ID = 1\n"
                    + "    await ws.send(build_subscribe_payload(args.TF_CHANNEL_ID, args.subscription_id))\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R4SrcAssertPythonSmokeContractsFromRoot(tempRepo));

                File.WriteAllText(tfSmoke,
                    "from constants import value as TF_CHANNEL_ID\n"
                    + "async def run(ws, args, channel):\n"
                    + "    await ws.send(build_subscribe_payload(channel.channel_id, args.subscription_id))\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R4SrcAssertPythonSmokeContractsFromRoot(tempRepo));

                File.WriteAllText(tfSmoke,
                    "async def run(ws, args, channel):\n"
                    + "    await ws.send(build_subscribe_payload(1, args.subscription_id))\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R4SrcAssertPythonSmokeContractsFromRoot(tempRepo));

                var sw = Stopwatch.StartNew();
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R4SrcRunPythonScript("import time; time.sleep(10)\n", tempRepo, timeoutMs: 400));
                sw.Stop();
                Assert.True(sw.ElapsedMilliseconds < 5000, "Hung Python probe must terminate promptly on timeout.");
            }
            finally
            {
                if (Directory.Exists(tempRepo))
                    Directory.Delete(tempRepo, recursive: true);
            }
        }

        private static void R4SrcCreateCleanSyntheticPythonRepo(string repoRoot)
        {
            void WriteRel(string rel, string content)
            {
                var full = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                File.WriteAllText(full, content);
            }

            WriteRel("Scripts/smoke/websocket/tf_websocket_smoke.py",
                "async def run(ws, args, channel):\n    await ws.send(build_subscribe_payload(channel.channel_id, args.subscription_id))\n");
            WriteRel("Scripts/smoke/mcap/phase34_attachment_mcap.py", "def ok():\n    return True\n");
            WriteRel("Scripts/ros2forunity/windows/jazzy/phase138b_r2fu_jazzy_windows_build.py", "def main():\n    return 0\n");
            WriteRel("Scripts/ros2forunity/windows/jazzy/Decomposed/phase138b_r2fu_jazzy_windows_build/sections.manifest",
                "safety_and_environment.py\nbuild_pipeline.py\nevidence.py\n");
            WriteRel("Scripts/ros2forunity/windows/jazzy/Decomposed/phase138b_r2fu_jazzy_windows_build/safety_and_environment.py",
                "def clean(cleaned, merged_path):\n    cleaned['PATH'] = merged_path\n");
            WriteRel("Scripts/ros2forunity/windows/jazzy/Decomposed/phase138b_r2fu_jazzy_windows_build/build_pipeline.py",
                "def build():\n    return True\n");
            WriteRel("Scripts/ros2forunity/windows/jazzy/Decomposed/phase138b_r2fu_jazzy_windows_build/evidence.py",
                "def write_evidence():\n    return True\n");
            WriteRel("Scripts/smoke/ros2/launch_phase128_rviz2.py", "def launch():\n    return 0\n");
            WriteRel("Scripts/smoke/ros2/phase130_markerarray_acceptance.py", "def check():\n    return True\n");
            WriteRel("Scripts/smoke/ros2/phase131_standard_visualization_acceptance.py", "def check():\n    return True\n");
        }

        private static void R4SrcAssertPythonSmokeContracts()
        {
            R4SrcAssertPythonSmokeContractsFromRoot(RoslynNegativeContractAssert.LocateRepositoryRoot());
        }

        private static void R4SrcAssertPythonSmokeContractsFromRoot(string repoRoot)
        {
            const string script =
                "import ast, pathlib, sys\n"
                + "repo = pathlib.Path(sys.argv[1])\n"
                + "def load_pkg(rel):\n"
                + "    p = repo / rel\n"
                + "    if not p.is_file(): sys.exit('MISSING_PY_FILE:' + rel)\n"
                + "    files = [p]\n"
                + "    pkg = p.parent / p.stem\n"
                + "    if pkg.is_dir(): files.extend(sorted(pkg.rglob('*.py')))\n"
                + "    dec = p.parent / 'Decomposed' / p.stem\n"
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
                + "    return None\n"
                + "tf_mods = load_pkg('Scripts/smoke/websocket/tf_websocket_smoke.py')\n"
                + "has_discovered_sub = False\n"
                + "for f, t in tf_mods:\n"
                + "    hit = find_forbidden_ident(t, {'TF_CHANNEL_ID', 'DEFAULT_STARTUP_FRAMES_TO_DRAIN'})\n"
                + "    if hit: sys.exit('FORBIDDEN_WS_CONST:' + hit)\n"
                + "    for n in ast.walk(t):\n"
                + "        if isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id == 'build_subscribe_payload' and n.args:\n"
                + "            arg0 = n.args[0]\n"
                + "            if isinstance(arg0, ast.Attribute) and arg0.attr == 'channel_id':\n"
                + "                has_discovered_sub = True\n"
                + "if not has_discovered_sub: sys.exit('MISSING_DISCOVERED_CHANNEL_ID_SUBSCRIBE')\n"
                + "for f, t in load_pkg('Scripts/smoke/mcap/phase34_attachment_mcap.py'):\n"
                + "    hit = find_forbidden_ident(t, {'MESSAGE_RECORD_OFFSET_IN_CHUNK', 'NONZERO_CRC_SENTINEL', 'SUMMARY_OFFSET_ENTRY_COUNT'})\n"
                + "    if hit: sys.exit('FORBIDDEN_MCAP_CONST:' + hit)\n"
                + "jazzy_mods = load_pkg('Scripts/ros2forunity/windows/jazzy/phase138b_r2fu_jazzy_windows_build.py')\n"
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
    }
}
