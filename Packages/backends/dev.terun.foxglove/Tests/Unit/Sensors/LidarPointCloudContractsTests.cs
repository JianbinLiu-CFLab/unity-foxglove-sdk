// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Consolidated Sensors contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Text;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class LidarPointCloudContractsTests
    {
        [Fact]
        public void PointCloudLaserScanAndVirtualLidarNegativeContractsHold()
        {
            var providerTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.cs");
            AssertNoPointCloudPackedDataBuilderBuildCalls(providerTrees);

            foreach (var sampleCall in new[]
                     {
                         "PointCloudPackedDataBuilder.Build(frame);",
                         "PointCloudPackedDataBuilder.BuildLayout(frame);",
                         "PointCloudPackedDataBuilder.BuildPooled(frame, layout);",
                         "Unity.FoxgloveSDK.Schemas.PointCloud.PointCloudPackedDataBuilder.BuildLayout(frame);",
                         "Unity.FoxgloveSDK.Schemas.PointCloud.PointCloudPackedDataBuilder.BuildPooled(frame, layout);",
                     })
            {
                var sampleRoot = CSharpSyntaxTree.ParseText("class C { void M() { " + sampleCall + " } }").GetCompilationUnitRoot();
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    AssertNoPointCloudPackedDataBuilderBuildCalls(new[] { sampleRoot }));
            }

            var laserTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
            var updateMethods = laserTrees
                .SelectMany(t => RoslynNegativeContractAssert.FindMethodsByName(t, "Update"))
                .ToArray();
            Assert.NotEmpty(updateMethods);
            foreach (var update in updateMethods)
            {
                var recomputedAngles = update.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(bin => bin.DescendantNodesAndSelf()
                        .OfType<IdentifierNameSyntax>()
                        .Any(id => string.Equals(id.Identifier.ValueText, "_startAngleDegrees", StringComparison.Ordinal)))
                    .ToArray();
                Assert.Empty(recomputedAngles);
            }

            var lidarTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs");
            var fixedUpdateMethods = lidarTrees
                .SelectMany(t => RoslynNegativeContractAssert.FindMethodsByName(t, "FixedUpdate"))
                .ToArray();
            Assert.NotEmpty(fixedUpdateMethods);
            foreach (var fixedUpdate in fixedUpdateMethods)
            {
                Assert.Empty(fixedUpdate.DescendantNodes().OfType<AnonymousFunctionExpressionSyntax>());
                RoslynNegativeContractAssert.AssertNoObjectCreation(new SyntaxNode[] { fixedUpdate }, "Action");
                RoslynNegativeContractAssert.AssertNoObjectCreation(new SyntaxNode[] { fixedUpdate }, "System.Action");
            }

            var registryTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/LidarModelRegistry.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(registryTrees, "System.Linq");
            RoslynNegativeContractAssert.AssertNoInvocation(registryTrees, "Where");
            RoslynNegativeContractAssert.AssertNoInvocation(registryTrees, "FirstOrDefault");
        }

        /// <summary>
        /// Verifies Phase 164-17 QoS/LaserScan, Phase 164-18 LiDAR math/scheduler/job, and Phase 164-19 CDR contracts.
        /// </summary>
        [Fact]
        public void QosLidarAndCdrHotPathContractsHold()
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
        /// Verifies Phase 138I VirtualLidar async raycast, main-thread isolation, diagnostic namespace
        /// hygiene, Draco UI/README terminology, and smoke scene YAML contracts.
        /// </summary>
        [Fact]
        public void LidarThroughputAndDracoContractsHold()
        {
            var lidarRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                lidarRoots,
                "SetField",
                inv => inv.ArgumentList.Arguments.Any(a =>
                    a.Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && string.Equals(lit.Token.ValueText, "_logPerformanceDiagnostics", StringComparison.Ordinal)));
            B1aS138AssertNoNamespaceUsing(lidarRoots, "System.Diagnostics");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(lidarRoots, "ComputeProtectedScanPeriodSeconds");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(lidarRoots, "_protectMainThreadFrameRate");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(lidarRoots, "_protectedScanRateHz");

            var schedulerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                schedulerRoots,
                "Complete",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Expression is InvocationExpressionSyntax inner
                    && inner.Expression is MemberAccessExpressionSyntax innerMa
                    && (string.Equals(innerMa.Name.Identifier.ValueText, "ScheduleBatch", StringComparison.Ordinal)
                        || string.Equals(innerMa.Name.Identifier.ValueText, "Schedule", StringComparison.Ordinal)));
            RoslynNegativeContractAssert.AssertNoInvocation(
                schedulerRoots,
                "CopyTo",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "_pointData", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a =>
                        string.Equals(a.Expression.ToString(), "_pointDataManaged", StringComparison.Ordinal)));
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(schedulerRoots, "_rayHits");
            foreach (var root in schedulerRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(bin =>
                        bin.IsKind(SyntaxKind.EqualsExpression)
                        && SyntaxFactory.AreEquivalent(bin.Left, SyntaxFactory.ParseExpression("hit.collider"))
                        && bin.Right.IsKind(SyntaxKind.NullLiteralExpression)),
                    "VirtualLidarScanScheduler must not inspect hit.collider == null on the main thread.");
            }

            var buildJobRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarBuildPointsJob.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(buildJobRoots, "VirtualLidarHitData");

            foreach (var diagPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/LidarScanDiagnostics.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudPublishDiagnostics.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudWorkerEncoders.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(diagPath);
                B1aS138AssertNoNamespaceUsing(roots, "System.Diagnostics");
            }

            var transformRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            foreach (var root in transformRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                        string.Equals(v.Identifier.ValueText, "unixNs", StringComparison.Ordinal)
                        && v.Initializer != null
                        && string.Equals(v.Initializer.Value.ToString(), "CurrentLogTimeNs", StringComparison.Ordinal)),
                    "FoxgloveTransformPublisher must use shared sensor clock rather than var unixNs = CurrentLogTimeNs.");
            }

            var dracoEncoderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/PointCloud/DracoPointCloudNativeEncoder.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(dracoEncoderRoots, "Unity.FoxgloveSDK.Sensors.Lidar");

            var pcEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            var pcEditorLiterals = pcEditorRoots
                .SelectMany(r => r.DescendantNodes().OfType<LiteralExpressionSyntax>()
                    .Where(lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
                    .Select(lit => lit.Token.ValueText)
                    .Concat(r.DescendantNodes().OfType<InterpolatedStringTextSyntax>()
                        .Select(text => text.TextToken.ValueText)))
                .ToArray();
            var demoReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Samples~/Virtual LiDAR Maze Demo/README.md");
            var combinedDocs = pcEditorLiterals.Concat(demoReadme.ProseLines).ToArray();
            Assert.False(
                combinedDocs.Any(s =>
                    s.IndexOf("synchronous on the main thread", StringComparison.OrdinalIgnoreCase) >= 0
                    || s.IndexOf("native encode is synchronous", StringComparison.OrdinalIgnoreCase) >= 0),
                "PointCloud editor and Maze README must not claim Draco native encode is synchronous on the main thread.");
            Assert.True(combinedDocs.Any(s => s.IndexOf("worker thread", StringComparison.OrdinalIgnoreCase) >= 0));
            Assert.True(combinedDocs.Any(s => s.IndexOf("Packed Provider Frame", StringComparison.Ordinal) >= 0));
            Assert.True(combinedDocs.Any(s => s.IndexOf("Optional ROS2", StringComparison.Ordinal) >= 0));

            var sdkSamplesBase = Path.Combine(
                RoslynNegativeContractAssert.LocateRepositoryRoot(),
                "Unity2Foxglove", "Assets", "Samples", "Unity2Foxglove SDK");
            var sampleVersionDirs = Directory.GetDirectories(sdkSamplesBase)
                .Where(d => Directory.Exists(Path.Combine(d, "Virtual LiDAR Maze Demo")))
                .ToArray();
            Assert.Single(sampleVersionDirs);
            var importedDemoRoot = "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/"
                + Path.GetFileName(sampleVersionDirs[0])
                + "/Virtual LiDAR Maze Demo";

            foreach (var demoScriptPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Samples~/Virtual LiDAR Maze Demo/Editor/VirtualLidarMazeDemoSceneBuilder.cs",
                         "Packages/backends/dev.terun.foxglove/Samples~/Virtual LiDAR Maze Demo/VirtualLidarMazeDemoBootstrap.cs",
                         importedDemoRoot + "/Editor/VirtualLidarMazeDemoSceneBuilder.cs",
                         importedDemoRoot + "/VirtualLidarMazeDemoBootstrap.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(demoScriptPath);
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(roots, "_nativeDracoPublishRateHz");
                B1aS138AssertNoStringOrInterpolatedFragment(
                    roots,
                    new[] { "_nativeDracoPublishRateHz" },
                    demoScriptPath + " must not reference legacy _nativeDracoPublishRateHz.");
            }

            var smokeSceneDocs = StructuredYamlContract.LoadUnityYamlDocuments(
                "Unity2Foxglove/Assets/Scenes/ManualAcceptance/VirtualLidarMcapSmoke.unity");
            Assert.NotEmpty(smokeSceneDocs);
            foreach (var doc in smokeSceneDocs)
            {
                var mono = doc.Root.GetMapping("MonoBehaviour");
                if (mono != null)
                {
                    Assert.False(mono.TryGetNode("_nativeDracoPublishRateHz", out _),
                        "VirtualLidarMcapSmoke.unity must not serialize legacy _nativeDracoPublishRateHz.");
                }
            }
        }

        private static void AssertNoPointCloudPackedDataBuilderBuildCalls(IEnumerable<CompilationUnitSyntax> trees)
        {
            foreach (var tree in trees)
            {
                var forbiddenBuildCalls = tree.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(inv => inv.Expression is MemberAccessExpressionSyntax access
                        && IsTypeReceiverName(access.Expression, "PointCloudPackedDataBuilder")
                        && access.Name.Identifier.ValueText.StartsWith("Build", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(forbiddenBuildCalls);
            }
        }

        private static bool IsTypeReceiverName(ExpressionSyntax receiver, string expectedTypeName)
        {
            if (receiver is IdentifierNameSyntax id)
                return string.Equals(id.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            if (receiver is MemberAccessExpressionSyntax ma)
                return string.Equals(ma.Name.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            if (receiver is AliasQualifiedNameSyntax alias)
                return string.Equals(alias.Name.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            return false;
        }

        private const string PointCloudQoSReducerPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudQoSReducer.cs";

        private const string LaserScanBuilderPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/LaserScanMessageBuilder.cs";

        private const string CoordConverterPath = "Packages/backends/dev.terun.foxglove/Runtime/Sensors/CoordinateConverterFloat3.cs";

        private const string LidarSchedulerPath = "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs";

        private const string VirtualLidarPath = "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs";

        private const string SpinningPatternPath = "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/SpinningScanPattern.cs";

        private const string LidarBuildJobPath = "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarBuildPointsJob.cs";

        private const string Ros2CdrWriterPath = "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrWriter.cs";

        private const string Ros2CdrGeneratedPath = "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2CdrGeneratedSerializers.g.cs";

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

        private static void B1aS138AssertNoStringOrInterpolatedFragment(
            IEnumerable<CompilationUnitSyntax> roots,
            IReadOnlyList<string> forbiddenFragments,
            string message)
        {
            foreach (var root in roots)
            {
                foreach (var lit in root.DescendantNodes().OfType<LiteralExpressionSyntax>())
                {
                    if (!lit.IsKind(SyntaxKind.StringLiteralExpression))
                        continue;
                    Assert.False(
                        forbiddenFragments.Any(f => lit.Token.ValueText.IndexOf(f, StringComparison.Ordinal) >= 0),
                        message);
                }
                foreach (var text in root.DescendantNodes().OfType<InterpolatedStringTextSyntax>())
                {
                    Assert.False(
                        forbiddenFragments.Any(f => text.TextToken.ValueText.IndexOf(f, StringComparison.Ordinal) >= 0),
                        message);
                }
            }
        }

        private static void B1aS138AssertNoNamespaceUsing(
            IEnumerable<CompilationUnitSyntax> roots,
            string namespaceName)
        {
            foreach (var root in roots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<UsingDirectiveSyntax>().Any(d =>
                        d.Alias == null
                        && string.Equals(d.Name?.ToString(), namespaceName, StringComparison.Ordinal)),
                    "Namespace import 'using " + namespaceName + ";' is forbidden; use explicit type aliases instead.");
            }
        }
    }
}
