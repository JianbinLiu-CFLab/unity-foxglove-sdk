// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-B1c Roslyn AST and registry contracts covering Phase 164-11 through Phase 164-19.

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
    /// Verifies Plan 233-B1c Roslyn AST hot-path optimization and reflection registry contracts
    /// migrated from Phase 164-11 through Phase 164-19 runtime validations.
    /// </summary>
    public sealed class RuntimePhase16411To16419HotPathAndCdrContractsTests
    {
        private const string McapReplayEnginePath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs";
        private const string CursorEndpointPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs";
        private const string FoxgloveSchemasPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Generated/Descriptors/FoxgloveSchemas.cs";
        private const string ProtobufRegistryPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Registry/ProtobufSchemaRegistry.cs";
        private const string SchemaManifestBuilderPath = "Packages/dev.unity2foxglove.sdk/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestBuilder.cs";
        private const string TimeUtilPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/MessageDefinitions/FoxgloveTimeUtil.cs";
        private const string PublisherBasePath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs";
        private const string LogHubPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveLogHub.cs";
        private const string CameraCaptureResourcesPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraCaptureResources.cs";
        private const string CameraReadbackTimingPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraReadbackTiming.cs";
        private const string CameraVideoPipelinePath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs";
        private const string CameraJpegPipelinePath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraJpegPublishPipeline.cs";
        private const string CameraInfoEditorPath = "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs";
        private const string MediaFoundationSidecarPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs";
        private const string PointCloudQoSReducerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudQoSReducer.cs";
        private const string LaserScanBuilderPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Builders/LaserScanMessageBuilder.cs";
        private const string CoordConverterPath = "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/CoordinateConverterFloat3.cs";
        private const string LidarSchedulerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs";
        private const string VirtualLidarPath = "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs";
        private const string SpinningPatternPath = "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/SpinningScanPattern.cs";
        private const string LidarBuildJobPath = "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarBuildPointsJob.cs";
        private const string Ros2CdrWriterPath = "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrWriter.cs";
        private const string Ros2CdrGeneratedPath = "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2CdrGeneratedSerializers.g.cs";

        /// <summary>
        /// Verifies Phase 164-11 replay/cursor and Phase 164-12 descriptor/manifest caching contracts.
        /// </summary>
        [Fact]
        public void Phase16411And16412ReplayAndDescriptorHotPathContractsHold()
        {
            var replayRoots = B1cHotParseAcrossProfiles(McapReplayEnginePath);
            var tickMethods = replayRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "Tick", StringComparison.Ordinal)
                            && m.ParameterList.Parameters.Count == 1)
                .ToArray();
            Assert.NotEmpty(tickMethods);
            foreach (var method in tickMethods)
            {
                var freshLists = method.DescendantNodes()
                    .OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax gn
                                && string.Equals(gn.Identifier.ValueText, "List", StringComparison.Ordinal)
                                && gn.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), "McapMessage", StringComparison.Ordinal)))
                    .ToArray();
                Assert.Empty(freshLists);
            }

            var cursorRoots = B1cHotParseAcrossProfiles(CursorEndpointPath);
            var readBodyMethods = B1cHotFindMethods(cursorRoots, "ReadBody");
            Assert.NotEmpty(readBodyMethods);
            foreach (var method in readBodyMethods)
            {
                var charArrays = method.DescendantNodes()
                    .OfType<ArrayCreationExpressionSyntax>()
                    .Where(a => a.Type.ElementType is PredefinedTypeSyntax pt
                                && pt.Keyword.IsKind(SyntaxKind.CharKeyword))
                    .ToArray();
                Assert.Empty(charArrays);
            }

            var schemasRoots = B1cHotParseAcrossProfiles(FoxgloveSchemasPath);
            foreach (var root in schemasRoots)
            {
                var exprProps = root.DescendantNodes()
                    .OfType<PropertyDeclarationSyntax>()
                    .Where(p => string.Equals(p.Identifier.ValueText, "FileDescriptorSetData", StringComparison.Ordinal)
                                && p.ExpressionBody != null)
                    .ToArray();
                Assert.Empty(exprProps);
            }

            var protoRoots = B1cHotParseAcrossProfiles(ProtobufRegistryPath);
            var registerAllMethods = B1cHotFindMethods(protoRoots, "RegisterAll");
            Assert.NotEmpty(registerAllMethods);
            foreach (var method in registerAllMethods)
            {
                var cloneAssigns = method.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => a.Left is IdentifierNameSyntax id
                                && string.Equals(id.Identifier.ValueText, "RawContent", StringComparison.Ordinal)
                                && a.Right.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                                    .Any(c => c.Expression is MemberAccessExpressionSyntax ma
                                              && string.Equals(ma.Name.Identifier.ValueText, "Clone", StringComparison.Ordinal)))
                    .ToArray();
                Assert.Empty(cloneAssigns);
            }

            var buildMapMethods = B1cHotFindMethods(protoRoots, "BuildDescriptorMap");
            Assert.NotEmpty(buildMapMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(buildMapMethods, "OrderBy");

            var manifestRoots = B1cHotParseAcrossProfiles(SchemaManifestBuilderPath);
            var protoSectionMethods = B1cHotFindMethods(manifestRoots, "BuildProtobufRegistrySection");
            Assert.NotEmpty(protoSectionMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(protoSectionMethods, "Sha256Hex",
                call => call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "descriptorData", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies Phase 164-13 time utility, Phase 164-14 warning/hub caches, and Phase 164-15/16 camera/video contracts.
        /// </summary>
        [Fact]
        public void Phase16413To16416TimingHubAndCameraHotPathContractsHold()
        {
            var timeRoots = B1cHotParseAcrossProfiles(TimeUtilPath);
            var nowMethods = B1cHotFindMethods(timeRoots, "NowUnixTimeNs");
            Assert.NotEmpty(nowMethods);
            foreach (var method in nowMethods)
            {
                var utcNowAccesses = method.DescendantNodes()
                    .OfType<MemberAccessExpressionSyntax>()
                    .Where(m => string.Equals(m.Name.Identifier.ValueText, "UtcNow", StringComparison.Ordinal)
                                && (string.Equals(m.Expression.ToString(), "DateTimeOffset", StringComparison.Ordinal)
                                    || string.Equals(m.Expression.ToString(), "DateTime", StringComparison.Ordinal)))
                    .ToArray();
                Assert.Empty(utcNowAccesses);
            }

            var pubRoots = B1cHotParseAcrossProfiles(PublisherBasePath);
            var fallbackMethods = B1cHotFindMethods(pubRoots, "WarnIfEncodingFallback");
            var mismatchMethods = B1cHotFindMethods(pubRoots, "WarnEncodingMismatch");
            Assert.NotEmpty(fallbackMethods);
            Assert.NotEmpty(mismatchMethods);
            B1cHotAssertNoInterpolatedPrefix(fallbackMethods, "fallback:");
            B1cHotAssertNoInterpolatedPrefix(mismatchMethods, "mismatch:");

            var hubRoots = B1cHotParseAcrossProfiles(LogHubPath);
            var scheduledMethods = B1cHotFindMethods(hubRoots, "TryPublishScheduled");
            Assert.NotEmpty(scheduledMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(scheduledMethods, "FoxgloveLog_GetTopic",
                call => call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "topicIndex", StringComparison.Ordinal));

            var captureRoots = B1cHotParseAcrossProfiles(CameraCaptureResourcesPath);
            var ensureMethods = B1cHotFindMethods(captureRoots, "Ensure");
            Assert.NotEmpty(ensureMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(ensureMethods, "CopyFrom",
                call => call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "_sourceCamera", StringComparison.Ordinal));
            foreach (var method in ensureMethods)
            {
                var staleResolvedChecks = method.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.LogicalAndExpression)
                                && b.Right is PrefixUnaryExpressionSyntax pref
                                && pref.IsKind(SyntaxKind.LogicalNotExpression)
                                && string.Equals(pref.Operand.ToString(), "_sourceCameraResolved", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(staleResolvedChecks);
            }

            var timingRoots = B1cHotParseAcrossProfiles(CameraReadbackTimingPath);
            foreach (var root in timingRoots)
            {
                var dicts = root.DescendantNodes()
                    .OfType<GenericNameSyntax>()
                    .Where(g => string.Equals(g.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Count == 2
                                && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "ulong", StringComparison.Ordinal)
                                && string.Equals(g.TypeArgumentList.Arguments[1].ToString(), "long", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(dicts);
                Assert.Empty(root.DescendantNodes().OfType<LockStatementSyntax>());
            }

            var videoPipeRoots = B1cHotParseAcrossProfiles(CameraVideoPipelinePath);
            Assert.Empty(B1cHotFindMethods(videoPipeRoots, "EnsureRgbScratch"));
            var submitVideoMethods = B1cHotFindMethods(videoPipeRoots, "SubmitVideoFrame");
            Assert.NotEmpty(submitVideoMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(submitVideoMethods, "ToArray",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "frameBytes", StringComparison.Ordinal));

            var jpegPipeRoots = B1cHotParseAcrossProfiles(CameraJpegPipelinePath);
            RoslynNegativeContractAssert.AssertNoInvocation(jpegPipeRoots, "ToArray",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "frameBytes", StringComparison.Ordinal));

            var camInfoEdRoots = B1cHotParseAcrossProfiles(CameraInfoEditorPath);
            var getFieldTypeMethods = B1cHotFindMethods(camInfoEdRoots, "GetObjectFieldType");
            Assert.NotEmpty(getFieldTypeMethods);
            foreach (var method in getFieldTypeMethods)
            {
                var propNameSwitches = method.DescendantNodes()
                    .OfType<SwitchStatementSyntax>()
                    .Where(s => string.Equals(s.Expression.ToString(), "property.name", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(propNameSwitches);
            }

            var mfRoots = B1cHotParseAcrossProfiles(MediaFoundationSidecarPath);
            var mfEnqueueMethods = B1cHotFindMethods(mfRoots, "EnqueueAccessUnit");
            Assert.NotEmpty(mfEnqueueMethods);
            foreach (var method in mfEnqueueMethods)
            {
                var optionLookups = method.DescendantNodes()
                    .OfType<ConditionalAccessExpressionSyntax>()
                    .Where(c => string.Equals(c.Expression.ToString(), "_options", StringComparison.Ordinal)
                                && c.WhenNotNull.ToString().Contains("MaxOutputQueue", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(optionLookups);
            }
        }

        /// <summary>
        /// Verifies Phase 164-17 QoS/LaserScan, Phase 164-18 LiDAR math/scheduler/job, and Phase 164-19 CDR contracts.
        /// </summary>
        [Fact]
        public void Phase16417To16419QosLidarAndCdrHotPathContractsHold()
        {
            var qosRoots = B1cHotParseAcrossProfiles(PointCloudQoSReducerPath);
            var prepareMethods = B1cHotFindMethods(qosRoots, "PrepareFrameForQoS");
            Assert.NotEmpty(prepareMethods);
            foreach (var method in prepareMethods)
            {
                var capBeforeVoxel = method.Body.Statements
                    .OfType<ExpressionStatementSyntax>()
                    .Where(s => s.Expression is AssignmentExpressionSyntax assign
                                && string.Equals(assign.Left.ToString(), "copy.Points.Capacity", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(capBeforeVoxel);

                var rebuildLayout = method.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => SyntaxFactory.AreEquivalent(
                        a,
                        SyntaxFactory.ParseExpression("packedLayout = PointCloudPackedDataBuilder.BuildLayout(copy)")))
                    .ToArray();
                Assert.Empty(rebuildLayout);
            }

            var laserRoots = B1cHotParseAcrossProfiles(LaserScanBuilderPath);
            foreach (var root in laserRoots)
            {
                var linqUsings = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .Where(u => u.Alias == null && string.Equals(u.Name?.ToString(), "System.Linq", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(linqUsings);
            }
            var toMutableMethods = B1cHotFindMethods(laserRoots, "ToMutableList");
            Assert.NotEmpty(toMutableMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(toMutableMethods, "ToList",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "values", StringComparison.Ordinal));

            var coordRoots = B1cHotParseAcrossProfiles(CoordConverterPath);
            RoslynNegativeContractAssert.AssertNoInvocation(coordRoots, "inverse",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "math", StringComparison.Ordinal));

            var schedRoots = B1cHotParseAcrossProfiles(LidarSchedulerPath);
            RoslynNegativeContractAssert.AssertNoInvocation(schedRoots, "TRS",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Matrix4x4", StringComparison.Ordinal));
            foreach (var root in schedRoots)
            {
                var genUsings = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .Where(u => u.Alias == null
                                && string.Equals(u.Name?.ToString(), "System.Collections.Generic", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(genUsings);
            }
            RoslynNegativeContractAssert.AssertNoInvocation(schedRoots, "Clear",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_scanCrossings", StringComparison.Ordinal));

            var lidarRoots = B1cHotParseAcrossProfiles(VirtualLidarPath);
            RoslynNegativeContractAssert.AssertNoInvocation(lidarRoots, "TRS",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Matrix4x4", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 3
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "transform.position", StringComparison.Ordinal));

            var spinRoots = B1cHotParseAcrossProfiles(SpinningPatternPath);
            var tryGetRayMethods = B1cHotFindMethods(spinRoots, "TryGetRay");
            Assert.NotEmpty(tryGetRayMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(tryGetRayMethods, "Sin",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Math", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(tryGetRayMethods, "Cos",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Math", StringComparison.Ordinal));

            var buildJobRoots = B1cHotParseAcrossProfiles(LidarBuildJobPath);
            foreach (var root in buildJobRoots)
            {
                var redundantTernaries = root.DescendantNodes()
                    .OfType<ConditionalExpressionSyntax>()
                    .Where(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("index < RayTimeOffsets.Length ? RayTimeOffsets[index] : 0f"))
                                || SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("index < RayRings.Length ? RayRings[index] : (ushort)0")))
                    .ToArray();
                Assert.Empty(redundantTernaries);
            }

            var cdrRoots = B1cHotParseAcrossProfiles(Ros2CdrWriterPath);
            var writeStringMethods = B1cHotFindMethods(cdrRoots, "WriteString");
            Assert.NotEmpty(writeStringMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(writeStringMethods, "GetMaxByteCount");

            var alignMethods = B1cHotFindMethods(cdrRoots, "Align");
            Assert.NotEmpty(alignMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(alignMethods, "Clear",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Array", StringComparison.Ordinal));

            var ensureCapMethods = B1cHotFindMethods(cdrRoots, "EnsureCapacity");
            Assert.NotEmpty(ensureCapMethods);
            foreach (var method in ensureCapMethods)
            {
                var checkedDouble = method.DescendantNodes()
                    .OfType<CheckedExpressionSyntax>()
                    .Where(c => SyntaxFactory.AreEquivalent(c.Expression, SyntaxFactory.ParseExpression("_buffer.Length * 2")))
                    .ToArray();
                Assert.Empty(checkedDouble);

                var growthLoops = method.DescendantNodes()
                    .OfType<WhileStatementSyntax>()
                    .Where(w => SyntaxFactory.AreEquivalent(w.Condition, SyntaxFactory.ParseExpression("newLength < required")))
                    .ToArray();
                Assert.Empty(growthLoops);
            }

            var genCdrRoots = B1cHotParseAcrossProfiles(Ros2CdrGeneratedPath);
            foreach (var name in new[] { "WriteProtoVector3", "WriteProtoQuaternion", "WriteProtoPose" })
            {
                var methods = B1cHotFindMethods(genCdrRoots, name);
                Assert.NotEmpty(methods);
                foreach (var method in methods)
                {
                    var nullChecks = method.DescendantNodes()
                        .OfType<IfStatementSyntax>()
                        .Where(i => SyntaxFactory.AreEquivalent(i.Condition, SyntaxFactory.ParseExpression("writer == null")))
                        .ToArray();
                    Assert.Empty(nullChecks);
                }
            }
        }

        /// <summary>
        /// Verifies PhaseValidationRegistry wiring for Phase 164-11 through Phase 164-19.
        /// </summary>
        [Fact]
        public void Phase16411To16419RegistryWiringContractsHold()
        {
            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(entries);

            var expected = new[]
            {
                ("--phase164-11", "Phase164_11Validation.Validate", false),
                ("--phase164-12", "Phase164_12Validation.Validate", false),
                ("--phase164-13", "Phase164_13Validation.Validate", false),
                ("--phase164-14", "Phase164_14Validation.Validate", true),
                ("--phase164-15", "Phase164_15Validation.Validate", false),
                ("--phase164-16", "Phase164_16Validation.Validate", false),
                ("--phase164-17", "Phase164_17Validation.Validate", false),
                ("--phase164-18", "Phase164_18Validation.Validate", false),
                ("--phase164-19", "Phase164_19Validation.Validate", false),
            };

            foreach (var item in expected)
            {
                var entry = PhaseRegistryReflectionContract.RequireFlagEntry(entries, item.Item1);
                Assert.Equal("Ci", entry.Kind);
                Assert.Equal(item.Item2, entry.TargetMethodExpression);
                if (item.Item3)
                    Assert.True(entry.IncludeInDefault, item.Item1 + " must remain in the default validation lane.");
            }
        }

        private static void B1cHotAssertNoInterpolatedPrefix(IEnumerable<MethodDeclarationSyntax> methods, string prefix)
        {
            foreach (var method in methods)
            {
                var matches = method.DescendantNodes()
                    .OfType<InterpolatedStringExpressionSyntax>()
                    .Where(s => s.Contents.FirstOrDefault() is InterpolatedStringTextSyntax txt
                                && txt.TextToken.ValueText.StartsWith(prefix, StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(matches);
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1cHotParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var files = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            if (stem.IndexOf('.') < 0)
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.Ordinal))
                        files.Add(rel);
                }
            }
            var decomposedDir = Path.Combine(dir, "Decomposed", stem);
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }

            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static MethodDeclarationSyntax[] B1cHotFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }
    }
}
