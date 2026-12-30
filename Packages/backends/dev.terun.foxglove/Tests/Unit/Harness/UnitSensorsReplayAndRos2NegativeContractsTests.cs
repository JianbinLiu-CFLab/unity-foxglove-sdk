// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-U3 Roslyn AST and XML contracts for Replay, Ros2ForUnity, MsgPack, and Sensor unit suites.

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
    /// Structured Roslyn AST and MSBuild XML contracts replacing raw source-text negative guards
    /// across Replay, Ros2ForUnity, MsgPack, Camera, IMU, OpenH264, and PointCloud unit test suites.
    /// </summary>
    [Trait("Phase", "233-U3")]
    [Trait("Domain", "Harness")]
    public sealed class UnitSensorsReplayAndRos2NegativeContractsTests
    {
        /// <summary>
        /// Verifies Replay adapter/parser/cursor endpoint, optional ROS2 compile project/router,
        /// and MsgPack writer negative boundaries.
        /// </summary>
        [Fact]
        public void ReplayOptionalRos2AndMsgPackContractsHold()
        {
            var adapterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                adapterRoots,
                "GetType",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "Type", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(arg =>
                        arg.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                            lit.IsKind(SyntaxKind.StringLiteralExpression)
                            && string.Equals(lit.Token.ValueText, ", Unity.FoxgloveSDK.Proto", StringComparison.Ordinal))));

            var parserRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ReplayProtobufParser.cs");
            foreach (var root in parserRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<ArrayCreationExpressionSyntax>().Any(arr =>
                        string.Equals(arr.Type.ElementType.ToString(), "object", StringComparison.Ordinal)
                        && arr.Initializer != null
                        && arr.Initializer.Expressions.Count == 1
                        && string.Equals(arr.Initializer.Expressions[0].ToString(), "payload", StringComparison.Ordinal)),
                    "ReplayProtobufParser must reuse invoke argument arrays instead of allocating new object[] { payload }.");
            }

            var endpointRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var listenLoops = endpointRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "ListenLoop"))
                .ToArray();
            Assert.NotEmpty(listenLoops);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(listenLoops, "_listener");

            var handleMethods = endpointRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "Handle"))
                .ToArray();
            Assert.NotEmpty(handleMethods);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(handleMethods, "_options");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(handleMethods, "_queue");

            var unitCsproj = StructuredConfigContract.LoadXmlDocument(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/FoxgloveSdk.UnitTests.csproj");
            var unitCompiles = StructuredConfigContract.ExtractMsBuildCompileItems(unitCsproj);
            Assert.DoesNotContain(unitCompiles, item =>
                item.Include.Replace('\\', '/').IndexOf("NativeCompileStubs", StringComparison.Ordinal) >= 0
                && item.Include.IndexOf('*') >= 0);

            var zenohRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityZenohRouterSettings.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                zenohRoots,
                "ReadAllText",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "File", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a =>
                        string.Equals(a.Expression.ToString(), "templatePath", StringComparison.Ordinal)));

            var msgPackRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/MsgPack/FoxgloveMsgPackWriter.cs");
            var writeStrings = msgPackRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "WriteString"))
                .ToArray();
            Assert.NotEmpty(writeStrings);
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                writeStrings,
                "UTF8",
                node => node is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "Encoding", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies Camera diagnostics attribution, health policy, JPEG allocation, RGB24 orientation,
        /// and CameraCaptureIdentity generation contracts.
        /// </summary>
        [Fact]
        public void CameraDiagnosticsHealthAndAllocationContractsHold()
        {
            foreach (var logPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Diagnostics.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(logPath);
                RoslynNegativeContractAssert.AssertNoInvocation(
                    roots,
                    "Log",
                    inv => inv.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Debug", StringComparison.Ordinal)
                        && inv.ArgumentList.Arguments.Count == 1
                        && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "message", StringComparison.Ordinal));
            }

            var managerDiagRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(managerDiagRoots, "CameraPublishDiagnostics");

            var camDiagRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraPublishDiagnostics.cs");
            var healthSkipMethods = camDiagRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "RecordHealthSkip"))
                .ToArray();
            Assert.NotEmpty(healthSkipMethods);
            foreach (var method in healthSkipMethods)
            {
                foreach (var section in method.DescendantNodes().OfType<SwitchSectionSyntax>())
                {
                    if (U3SrSectionHasCase(section, "CameraPipelineHealthSkipReason.ReadbackQueueFull"))
                        RoslynNegativeContractAssert.AssertNoAssignmentToIdentifier(section, "_readbackBudgetSkipCount");
                    if (U3SrSectionHasCase(section, "CameraPipelineHealthSkipReason.PixelBudgetExceeded"))
                        RoslynNegativeContractAssert.AssertNoAssignmentToIdentifier(section, "_pixelBudgetSkipCount");
                }
            }

            var camPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                camPubRoots,
                "RecordPipelineCooldownIfNeeded",
                inv => inv.ArgumentList.Arguments.Any(a =>
                    string.Equals(a.Expression.ToString(), "readbackLatencyMs", StringComparison.Ordinal)));

            var camJpegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                camJpegRoots,
                "RecordPipelineCooldownIfNeeded",
                inv => inv.ArgumentList.Arguments.Any(a =>
                    string.Equals(a.Expression.ToString(), "result.EncodeMs", StringComparison.Ordinal)));

            var managedJpegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Utilities/ManagedJpegEncoder.cs");
            foreach (var root in managedJpegRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<ArrayCreationExpressionSyntax>().Any(arr =>
                        string.Equals(arr.Type.ElementType.ToString(), "byte", StringComparison.Ordinal)
                        && arr.Type.RankSpecifiers.Any(rs =>
                            rs.Sizes.Any(s => string.Equals(s.ToString(), "expectedBytes", StringComparison.Ordinal)))),
                    "ManagedJpegEncoder must use pooled flip scratch instead of allocating new byte[expectedBytes].");
            }

            var healthPolicyRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Utilities/CameraPipelineHealthPolicy.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(healthPolicyRoots, "CadenceAllowed");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(healthPolicyRoots, "CadenceBudget");

            var openH264ProtoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/Decomposed/OpenH264EncoderSidecar/ProtocolAndOutput.cs");
            foreach (var root in openH264ProtoRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<WhileStatementSyntax>().Any(w =>
                        SyntaxFactory.AreEquivalent(
                            w.Condition,
                            SyntaxFactory.ParseExpression("_outputCount >= _maxOutputQueue && _outputAccessUnits.TryDequeue(out _)"))),
                    "OpenH264EncoderSidecar ProtocolAndOutput must expose output queue pressure rather than dropping old units.");
            }

            foreach (var orientationPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Utilities/ManagedJpegEncoder.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraRawImageFrameBuilder.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraCaptureResources.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(orientationPath);
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(roots, "FlipRgb24Rows");
                foreach (var root in roots)
                    Assert.Empty(RoslynNegativeContractAssert.FindMethodsByName(root, "FlipRgb24Rows"));
            }

            foreach (var identityPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraJpegPublishPipeline.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Raw.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(identityPath);
                RoslynNegativeContractAssert.AssertNoObjectCreation(
                    roots,
                    "CameraCaptureIdentity",
                    creation => creation.ArgumentList != null
                        && creation.ArgumentList.Arguments.Count > 0
                        && creation.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.NumericLiteralExpression)
                        && string.Equals(lit.Token.ValueText, "0", StringComparison.Ordinal));
            }
        }

        /// <summary>
        /// Verifies IMU, OpenH264 sidecar protocol header, and PointCloud replay/hot-path
        /// allocation and diagnostic counter isolation contracts.
        /// </summary>
        [Fact]
        public void ImuOpenH264AndPointCloudHotPathContractsHold()
        {
            EnforcePointCloud2OwnedArrayContract();

            var pointCloudCoreRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var pointCloudUpdates = pointCloudCoreRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "Update"))
                .Where(m => m.ParameterList.Parameters.Count == 0)
                .ToArray();
            Assert.NotEmpty(pointCloudUpdates);
            foreach (var update in pointCloudUpdates)
            {
                Assert.False(
                    update.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>().Any(ca =>
                        SyntaxFactory.AreEquivalent(ca, SyntaxFactory.ParseExpression("Runtime?.ReplayEnabled"))),
                    "FoxglovePointCloudPublisher.Update must use manager suppression policy instead of Runtime?.ReplayEnabled.");
            }

            var virtualImuRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            foreach (var root in virtualImuRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(assign =>
                        string.Equals(assign.Left.ToString(), "Time.fixedDeltaTime", StringComparison.Ordinal)),
                    "VirtualImu must not mutate global Time.fixedDeltaTime.");
            }

            var imuFixedUpdates = virtualImuRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "FixedUpdate"))
                .ToArray();
            Assert.NotEmpty(imuFixedUpdates);
            foreach (var method in imuFixedUpdates)
            {
                Assert.False(
                    method.DescendantNodes().OfType<WhileStatementSyntax>().Any(w =>
                        w.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(inv =>
                            inv.Expression is MemberAccessExpressionSyntax ma
                            && string.Equals(ma.Expression.ToString(), "ImuSubStep", StringComparison.Ordinal)
                            && string.Equals(ma.Name.Identifier.ValueText, "TryGetSampleTime", StringComparison.Ordinal))),
                    "VirtualImu.FixedUpdate must use bounded tick planning instead of while (ImuSubStep.TryGetSampleTime...).");
            }

            var imuUpdates = virtualImuRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "Update"))
                .ToArray();
            Assert.NotEmpty(imuUpdates);
            RoslynNegativeContractAssert.AssertNoInvocation(
                imuUpdates,
                "Invoke",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "nativeFrameHandler", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count == 1
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "nativeFrame", StringComparison.Ordinal));

            var openH264Roots = U3SrParseDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/OpenH264EncoderSidecar.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(openH264Roots, "WriteProtocolHeaderAsync");
            foreach (var root in openH264Roots)
                Assert.Empty(RoslynNegativeContractAssert.FindMethodsByName(root, "WriteProtocolHeaderAsync"));

            var populateHeaders = openH264Roots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "PopulateProtocolHeader"))
                .ToArray();
            Assert.NotEmpty(populateHeaders);
            foreach (var method in populateHeaders)
            {
                Assert.False(
                    method.DescendantNodes().OfType<ArrayCreationExpressionSyntax>().Any(arr =>
                        string.Equals(arr.Type.ElementType.ToString(), "byte", StringComparison.Ordinal)
                        && arr.Type.RankSpecifiers.Any(rs =>
                            rs.Sizes.Any(s => string.Equals(s.ToString(), "12", StringComparison.Ordinal)))),
                    "PopulateProtocolHeader must write into the reused header buffer rather than allocating new byte[12].");
            }

            var protobufWireRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunProtobufWire.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                protobufWireRoots,
                "TryReadOptionalFloat",
                inv => inv.ArgumentList.Arguments.Count > 0
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "payload", StringComparison.Ordinal));

            var compensatorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudMotionCompensator.cs");
            foreach (var root in compensatorRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<GenericNameSyntax>().Any(gn =>
                        string.Equals(gn.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)
                        && gn.TypeArgumentList.Arguments.Count == 2
                        && string.Equals(gn.TypeArgumentList.Arguments[0].ToString(), "uint", StringComparison.Ordinal)
                        && string.Equals(gn.TypeArgumentList.Arguments[1].ToString(), "Matrix4x4", StringComparison.Ordinal)),
                    "PointCloudMotionCompensator must avoid Dictionary<uint, Matrix4x4> allocations.");
            }

            var workerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudWorkerEncoders.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                workerRoots,
                "Rent",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "ArrayPool<byte>.Shared", StringComparison.Ordinal));

            foreach (var rateGatePath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.MotionCompensation.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(rateGatePath);
                foreach (var root in roots)
                {
                    foreach (var block in root.DescendantNodes().OfType<BlockSyntax>())
                    {
                        for (var i = 0; i + 1 < block.Statements.Count; i++)
                        {
                            if (block.Statements[i] is ExpressionStatementSyntax exprStmt
                                && SyntaxFactory.AreEquivalent(
                                    exprStmt.Expression,
                                    SyntaxFactory.ParseExpression("_diagnostics.RecordDrop(_logPerformanceDiagnostics)"))
                                && block.Statements[i + 1] is ReturnStatementSyntax retStmt
                                && retStmt.Expression != null
                                && retStmt.Expression.IsKind(SyntaxKind.FalseLiteralExpression))
                            {
                                Assert.Fail(
                                    rateGatePath + " must use a separate rate-gate diagnostic counter instead of _diagnostics.RecordDrop before return false.");
                            }
                        }
                    }
                }
            }

            var dracoPublisherRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(
                pointCloudCoreRoots.Concat(dracoPublisherRoots).Concat(workerRoots),
                "DracoPointCloudEncoderSidecar");
        }

        /// <summary>
        /// Enforces that <c>PackedPointCloudDataBuilder</c> writes packed bytes directly into an
        /// owned array without <c>MemoryStream</c>, <c>BinaryWriter</c>, <c>stream.ToArray()</c>,
        /// <c>ArrayPool&lt;byte&gt;.Shared.Rent</c>, or <c>BitConverter.TryWriteBytes</c>.
        /// </summary>
        public static void EnforcePointCloud2OwnedArrayContract()
        {
            var builderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PackedPointCloudDataBuilder.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                builderRoots,
                "ToArray",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "stream", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                builderRoots,
                "Rent",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "ArrayPool<byte>.Shared", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoObjectCreation(builderRoots, "MemoryStream");
            RoslynNegativeContractAssert.AssertNoObjectCreation(builderRoots, "BinaryWriter");
            RoslynNegativeContractAssert.AssertNoInvocation(
                builderRoots,
                "TryWriteBytes",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "BitConverter", StringComparison.Ordinal));
        }

        private static bool U3SrSectionHasCase(SwitchSectionSyntax section, string expectedCaseExpr)
        {
            var expected = SyntaxFactory.ParseExpression(expectedCaseExpr);
            return section.Labels
                .OfType<CaseSwitchLabelSyntax>()
                .Any(label => SyntaxFactory.AreEquivalent(label.Value, expected));
        }

        private static IReadOnlyList<CompilationUnitSyntax> U3SrParseDecomposedAcrossProfiles(string relativeFacadePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var facadeFullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativeFacadePath);
            var trees = new List<CompilationUnitSyntax>();
            trees.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(relativeFacadePath));
            var decomposedDir = Path.Combine(
                Path.GetDirectoryName(facadeFullPath) ?? string.Empty,
                "Decomposed",
                Path.GetFileNameWithoutExtension(facadeFullPath));
            if (Directory.Exists(decomposedDir))
            {
                foreach (var full in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                    .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, full).Replace('\\', '/');
                    trees.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(rel));
                }
            }
            return trees;
        }
    }
}
