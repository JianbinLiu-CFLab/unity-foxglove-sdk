// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Consolidated Sensors contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class SensorPipelineContractsTests
    {
        [Fact]
        public void SensorContracts()
        {
            foreach (var symbols in new[] { UnityEditorSymbols, UnityPlayerSymbols })
            {
                var converter = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Sensors/CoordinateConverterFloat3.cs", symbols);
                var rigid = converter.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .FirstOrDefault(m => m.Identifier.ValueText == "RigidWorldToLocal"
                        && m.ParameterList.Parameters.Count == 2
                        && m.ParameterList.Parameters[0].Type?.ToString() == "Vector3"
                        && m.ParameterList.Parameters[1].Type?.ToString() == "Quaternion");
                Assert.NotNull(rigid);
                Assert.True(rigid!.Modifiers.Any(SyntaxKind.PublicKeyword));
                Assert.True(rigid.Modifiers.Any(SyntaxKind.StaticKeyword));
                Assert.Equal("float4x4", rigid.ReturnType.ToString());
                Assert.Contains(rigid.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => v.Identifier.ValueText == "inverseRotation"
                        && v.Initializer?.Value.ToString() == "UnityEngine.Quaternion.Inverse(rotation)");
                Assert.Contains(rigid.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => v.Identifier.ValueText == "inversePosition"
                        && v.Initializer?.Value.ToString() == "inverseRotation * -position");
                Assert.Contains(rigid.DescendantNodes().OfType<ReturnStatementSyntax>(),
                    r => r.Expression is InvocationExpressionSyntax inv
                        && inv.Expression.ToString() == "float4x4.TRS");
                Assert.DoesNotContain(converter.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "math.inverse");

                var buildJob = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarBuildPointsJob.cs", symbols);
                var execute = GetMethod(buildJob, "Execute");
                Assert.Contains(execute.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "output.TimeOffsetSeconds" && a.Right.ToString() == "RayTimeOffsets[index]");
                Assert.Contains(execute.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "output.Ring" && a.Right.ToString() == "RayRings[index]");
            }

            var scheduler = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            var schedulerUsings = new HashSet<string>(
                scheduler.DescendantNodes().OfType<UsingDirectiveSyntax>().Select(u => u.Name?.ToString() ?? string.Empty),
                StringComparer.Ordinal);
            Assert.DoesNotContain("System.Collections.Generic", schedulerUsings);
            Assert.DoesNotContain(scheduler.DescendantNodes().OfType<GenericNameSyntax>(),
                g => g.Identifier.ValueText == "List");
            Assert.DoesNotContain(scheduler.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Expression.ToString() == "_scanCrossings"
                    && ma.Name.Identifier.ValueText == "Clear");
            var schedulePending = GetMethod(scheduler, "SchedulePendingScan");
            Assert.Contains(schedulePending.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CoordinateConverterFloat3.RigidWorldToLocal"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "worldPos"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "worldRot");
            Assert.Contains(scheduler.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "int[]"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_scanCrossings"
                        && v.Initializer?.Value.ToString() == "new int[4]"));
            Assert.Contains(scheduler.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "int"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_scanCrossingCount"));
            Assert.Contains(schedulePending.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_scanCrossingCount" && a.Right.ToString() == "0");
            var ensureCap = schedulePending.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "EnsureScanCrossingCapacity"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "_scanCrossingCount + 1");
            var storeCrossing = schedulePending.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .FirstOrDefault(a => a.Left.ToString() == "_scanCrossings[_scanCrossingCount++]"
                    && a.Right.ToString() == "batchCount");
            Assert.NotNull(ensureCap);
            Assert.NotNull(storeCrossing);
            Assert.True(ensureCap!.Span.End < storeCrossing!.SpanStart,
                "EnsureScanCrossingCapacity must execute before writing _scanCrossings.");

            var lidar = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs");
            var startNewScan = GetMethod(lidar, "StartNewScan");
            Assert.Contains(startNewScan.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CoordinateConverterFloat3.RigidWorldToLocal"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "transform.position"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "transform.rotation");

            var pattern = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/SpinningScanPattern.cs");
            var patternFields = new HashSet<string>(
                pattern.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Where(f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                        && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                        && f.Declaration.Type.ToString() == "double[]")
                    .SelectMany(f => f.Declaration.Variables)
                    .Select(v => v.Identifier.ValueText),
                StringComparer.Ordinal);
            foreach (var table in new[] { "_sinAlt", "_cosAlt", "_sinColumnAzm", "_cosColumnAzm" })
                Assert.Contains(table, patternFields);

            var ctor = pattern.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .FirstOrDefault(c => c.Identifier.ValueText == "SpinningScanPattern");
            Assert.NotNull(ctor);
            Assert.Contains(ctor!.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_sinAlt[i]" && a.Right.ToString() == "Math.Sin(_altRad[i])");
            Assert.Contains(ctor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_cosAlt[i]" && a.Right.ToString() == "Math.Cos(_altRad[i])");
            Assert.Contains(ctor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_sinColumnAzm[i]" && a.Right.ToString() == "Math.Sin(columnAzm)");

            var tryGetRay = GetMethod(pattern, "TryGetRay");
            Assert.DoesNotContain(tryGetRay.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && (ma.Expression.ToString() == "Math" || ma.Expression.ToString() == "System.Math")
                    && (ma.Name.Identifier.ValueText == "Sin" || ma.Name.Identifier.ValueText == "Cos"));
            Assert.Contains(tryGetRay.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "sinTotalAzm");
            Assert.Contains(tryGetRay.DescendantNodes().OfType<ElementAccessExpressionSyntax>(),
                e => e.Expression.ToString() == "_cosAlt"
                    && e.ArgumentList.Arguments.Count == 1
                    && e.ArgumentList.Arguments[0].Expression.ToString() == "ring");

            var imu = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            var imuUpdate = GetMethod(imu, "Update");
            var snapshot = imuUpdate.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .FirstOrDefault(v => v.Identifier.ValueText == "nativeFrameHandler"
                    && v.Initializer?.Value.ToString() == "ImuNativeFrameReady");
            var dequeueLoop = imuUpdate.DescendantNodes().OfType<WhileStatementSyntax>()
                .FirstOrDefault(w => w.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "_queue.TryDequeue"));
            Assert.NotNull(snapshot);
            Assert.NotNull(dequeueLoop);
            Assert.True(snapshot!.Span.End < dequeueLoop!.SpanStart,
                "VirtualImu.Update must snapshot ImuNativeFrameReady before the dequeue loop.");
        }

        [Fact]
        public void ProviderOwnershipAngularVelocityManifestAndImageContractsHold()
        {
            var providerRoot = ReviewBridgeParse(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2TransportProvider.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "UNITY_5_3_OR_NEWER");
            var mgrField = providerRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_manager"));
            Assert.True(mgrField.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.DoesNotContain(mgrField.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword)
                || m.IsKind(SyntaxKind.ReadOnlyKeyword)
                || m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("FoxgloveManager", mgrField.Declaration.Type.ToString());
            var detach = ReviewBridgeFindMethod(providerRoot, "Detach");
            Assert.True(detach.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Equal("void", detach.ReturnType.ToString());
            Assert.True(detach.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "DetachUnderLifecycleLock"
                    && inv.ArgumentList.Arguments.Count == 0));
            var detachLocked = ReviewBridgeFindMethod(providerRoot, "DetachUnderLifecycleLock");
            Assert.True(detachLocked.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left.ToString() == "_manager"
                && a.Right.ToString() == "null"));

            var coordRoot = ReviewBridgeParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Utilities/CoordinateConverter.cs");
            var angular = ReviewBridgeFindMethod(coordRoot, "FoxgloveToUnityAngularVelocity");
            Assert.True(angular.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Any(oc =>
                oc.Type.ToString() == "UnityEngine.Vector3"
                && oc.ArgumentList != null
                && oc.ArgumentList.Arguments.Count == 3
                && oc.ArgumentList.Arguments[0].ToString() == "angular.y"
                && oc.ArgumentList.Arguments[1].ToString() == "-angular.z"
                && oc.ArgumentList.Arguments[2].ToString() == "-angular.x"));

            using (var manifest = JsonDocument.Parse(ReviewBridgeReadText(
                       "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/Plugins/Windows/x86_64/foxglove-gateway-native-artifact.json")))
            {
                var found = manifest.RootElement.EnumerateObject()
                    .SelectMany(p => p.Value.ValueKind == JsonValueKind.Object ? p.Value.EnumerateObject() : Enumerable.Empty<JsonProperty>())
                    .FirstOrDefault(p => p.Name == "CARGO_TARGET_DIR");
                Assert.Equal("<build-local>", found.Value.GetString());
            }

            var camBuilderRoot = ReviewBridgeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/CameraCompressedImageBuilder.cs");
            Assert.True(camBuilderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "System.Array.Empty<byte>"
                    && inv.ArgumentList.Arguments.Count == 0));

            var auRoot = ReviewBridgeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/EncodedVideoAccessUnit.cs");
            Assert.Contains("input ownership and encoded", ReviewBridgeGatherComments(auRoot), StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies the ROS2 Bridge sample asmdef, Unity YAML scene, Foxglove layout JSON,
        /// sidecar CMake/package.xml/C++ source, bash/PowerShell preflight scripts, and bridge provider AST.
        /// </summary>
        [Fact]
        public void Ros2BridgeSampleSceneLayoutAndLaunchKitContractsHold()
        {
            const string namespacePrefix = "/unity2foxglove";
            var requiredProductTopics = new (string Topic, string Schema)[]
            {
                ("/unity2foxglove/tf", "foxglove_msgs/msg/FrameTransform"),
                ("/unity2foxglove/scene", "foxglove_msgs/msg/SceneUpdate"),
                ("/unity2foxglove/camera", "foxglove_msgs/msg/CompressedImage"),
                ("/unity2foxglove/camera_calibration", "foxglove_msgs/msg/CameraCalibration"),
                ("/unity2foxglove/laser_scan", "foxglove_msgs/msg/LaserScan"),
                ("/unity2foxglove/point_cloud", "foxglove_msgs/msg/PointCloud")
            };
            var optionalDracoTopic = (Topic: "/unity2foxglove/point_cloud_draco", Schema: "foxglove_msgs/msg/CompressedPointCloud");
            var layoutTopics = new (string Topic, string Schema)[]
            {
                ("/tf", "foxglove.FrameTransform"),
                ("/scene", "foxglove.SceneUpdate"),
                ("/camera", "foxglove.CompressedImage"),
                ("/camera_calibration", "foxglove.CameraCalibration"),
                ("/laser_scan", "foxglove.LaserScan"),
                ("/point_cloud", "foxglove.PointCloud"),
                ("/point_cloud_draco", "foxglove.CompressedPointCloud")
            };
            Assert.NotEmpty(requiredProductTopics);
            Assert.NotEmpty(layoutTopics);
            var allProductTopics = requiredProductTopics.Concat(new[] { optionalDracoTopic }).ToList();
            var requiredRos2Schemas = allProductTopics.Select(item => item.Schema).Distinct(StringComparer.Ordinal).ToList();
            Assert.Equal(allProductTopics.Count, layoutTopics.Length);
            foreach (var product in allProductTopics)
                Assert.True(product.Topic.StartsWith(namespacePrefix + "/", StringComparison.Ordinal), product.Topic);

            var asmdef = JObject.Parse(File.ReadAllText(P46BrResolveFile(
                "Packages/ros2/dev.terun.ros2.bridge/Samples~/Ros2BridgeSample/Scripts/Unity2Foxglove.Ros2Bridge.Sample.asmdef")));
            var refs = ((JArray)asmdef["references"]).Values<string>().ToArray();
            Assert.Contains("Unity2Foxglove.Ros2Bridge.Generated", refs);

            var sceneBlocks = P46BrParseUnityYamlDocuments(
                "Packages/ros2/dev.terun.ros2.bridge/Samples~/Ros2BridgeSample/Scenes/Ros2BridgeSample.unity");
            Assert.True(sceneBlocks.Count > 5);
            var controllerBlock = sceneBlocks.Single(b =>
                b.Fields.TryGetValue("m_EditorClassIdentifier", out var id)
                && string.Equals(id, "Assembly-CSharp::Ros2BridgeSampleController", StringComparison.Ordinal));
            Assert.True(controllerBlock.Fields.TryGetValue("_provider", out var providerRef)
                && P46BrHasInlineMapKey(providerRef, "fileID"));
            Assert.Contains(sceneBlocks, b =>
                b.Fields.TryGetValue("m_Script", out var scriptRef)
                && P46BrInlineMapValue(scriptRef, "guid") == "6e1c973bf0174cf5ae0ec73f69d8a242");
            Assert.Contains(sceneBlocks, b =>
                b.ListFields.TryGetValue("_terunPublishTransportIds", out var transportIds)
                && transportIds.Contains("unity2foxglove.ros2bridge"));
            var sceneTopics = sceneBlocks
                .Where(b => b.Fields.ContainsKey("_topic"))
                .Select(b => b.Fields["_topic"])
                .ToHashSet(StringComparer.Ordinal);
            foreach (var product in allProductTopics)
            {
                var relativeTopic = product.Topic.Substring(namespacePrefix.Length);
                Assert.Contains(relativeTopic, sceneTopics);
            }
            foreach (var (topic, _) in layoutTopics)
                Assert.Contains(topic, sceneTopics);
            Assert.Contains(sceneBlocks, b =>
                b.Fields.TryGetValue("_frameId", out var fid) && string.Equals(fid, "Moving Cube", StringComparison.Ordinal));
            Assert.Contains(sceneBlocks, b =>
                b.Fields.TryGetValue("_childFrameId", out var cfid) && string.Equals(cfid, "Moving Cube", StringComparison.Ordinal));

            var cubeRoot = P46BrParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            Assert.Contains(cubeRoot.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null
                    && SyntaxFactory.AreEquivalent(
                        r.Expression,
                        SyntaxFactory.ParseExpression("_cachedExplicitFrameId ?? SanitizeFrameId(_frameId, gameObject.name)")));

            var layout = JObject.Parse(File.ReadAllText(P46BrResolveFile(
                "Packages/ros2/dev.terun.ros2.bridge/Samples~/Ros2BridgeSample/FoxgloveRos2BridgeLayout.json")));
            var layoutTopicPairs = ((JArray)layout["savedProps"]?["topics"])
                .OfType<JObject>()
                .Select(o => (o["topic"]?.Value<string>(), o["schemaName"]?.Value<string>()))
                .ToHashSet();
            foreach (var pair in layoutTopics)
                Assert.Contains(pair, layoutTopicPairs);

            var cmakeTokens = P46BrLexHashCommentTokens("Tools/ros2_bridge/unity2foxglove_ros2_bridge/CMakeLists.txt");
            Assert.True(P46BrHasSeq(cmakeTokens, "install", "(", "DIRECTORY", "launch"));
            Assert.True(P46BrHasSeq(cmakeTokens, "install", "(", "DIRECTORY", "scripts"));
            Assert.True(P46BrHasSeq(cmakeTokens, "find_package", "(", "rclcpp"));
            Assert.True(P46BrHasSeq(cmakeTokens, "find_package", "(", "nlohmann_json"));

            var pkgXml = XDocument.Load(P46BrResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/package.xml"));
            var execDepends = pkgXml.Descendants("exec_depend").Select(e => e.Value.Trim()).ToHashSet(StringComparer.Ordinal);
            Assert.Contains("launch", execDepends);
            Assert.Contains("launch_ros", execDepends);

            var (cppTokens, cppStrings, cppDirectives) = P46BrLexSidecarCppBundle();
            Assert.Contains("init_and_remove_ros_arguments", cppTokens);
            Assert.True(P46BrHasSeq(cppTokens, "parse_args", "(", "non_ros_args", ")"));
            Assert.Contains("read_exact", cppTokens);
            Assert.Contains("create_generic_publisher", cppTokens);
            Assert.True(cppTokens.Contains("nlohmann") || cppDirectives.Any(d => P46BrHasSubstring(d, "nlohmann")));
            Assert.Contains(cppStrings, s => P46BrHasSubstring(s, "0.0.0.0"));
            Assert.Contains(cppStrings, s => P46BrHasSubstring(s, "reject non-loopback host"));
            Assert.Contains(cppStrings, s => s == "cdr-body-only" || P46BrHasSubstring(s, "cdr-body-only"));

            var bashTokens = P46BrLexBashWords("Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.sh");
            Assert.True(P46BrHasSeq(bashTokens, "$(", "ros2", "interface", "package", "foxglove_msgs", ")"));
            Assert.False(P46BrHasSeq(
                P46BrLexBashWordsText("interfaces=\"$(ros2 interface package\nfoxglove_msgs)\""),
                "ros2", "interface", "package", "foxglove_msgs"));
            Assert.False(P46BrHasSeq(
                P46BrLexBashWordsText("ros2 interface package; foxglove_msgs"),
                "ros2", "interface", "package", "foxglove_msgs"));
            Assert.True(P46BrHasSeq(
                P46BrLexBashWordsText("interfaces=\"$(ros2 interface package \\\nfoxglove_msgs)\""),
                "$(", "ros2", "interface", "package", "foxglove_msgs", ")"));
            Assert.False(P46BrHasSeq(
                P46BrLexBashWordsText("interfaces=\"$(ros2 interface package\\\nfoxglove_msgs)\""),
                "ros2", "interface", "package", "foxglove_msgs"));
            Assert.False(P46BrHasSeq(
                P46BrLexBashWordsText("interfaces=\"$(ros2 interface package\\\\\nfoxglove_msgs)\""),
                "ros2", "interface", "package", "foxglove_msgs"));
            foreach (var schema in requiredRos2Schemas)
                Assert.True(P46BrHasSeq(bashTokens, schema), schema);

            var (ps1Tokens, ps1Strings) = P46BrLexPs1("Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.ps1");
            Assert.True(P46BrHasSeq(ps1Tokens, "\"interface\"", ",", "\"package\"", ",", "\"foxglove_msgs\""));
            foreach (var schema in requiredRos2Schemas)
                Assert.Contains(schema, ps1Strings);

            var providerRoots = P46BrParseWithPartials(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.cs",
                "UNITY_5_3_OR_NEWER");
            Assert.Contains(providerRoots.SelectMany(r => r.DescendantNodes().OfType<IdentifierNameSyntax>()),
                id => id.Identifier.ValueText == "ITerunOrdinaryPayloadMapper");
            Assert.Contains(providerRoots.SelectMany(r => r.DescendantNodes().OfType<MemberAccessExpressionSyntax>()),
                ma => SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("Ros2BridgeFrame.CreateOwned")));
            Assert.Contains(providerRoots.SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("runtime.TryEnqueue(frame, out reason)")));

            P46BrAssertValidateUnityPackageAst();
        }

        private static readonly string[] UnityEditorSymbols = { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" };

        private static readonly string[] UnityPlayerSymbols = { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE_WIN" };

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method!;
        }

        private static SyntaxNode ParseCSharp(string relativePath, string[] preprocessorSymbols = null)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }

        private static readonly string ReviewBridgeRepoRoot = ReviewBridgeFindRepoRoot();

        private static MethodDeclarationSyntax ReviewBridgeFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static string ReviewBridgeGatherComments(SyntaxNode node)
            => string.Join("\n", node.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToString()));

        private static SyntaxNode ReviewBridgeParse(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(ReviewBridgeReadText(relativePath), options).GetRoot();
        }

        private static string ReviewBridgeReadText(string relativePath)
        {
            var full = Path.Combine(ReviewBridgeRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string ReviewBridgeFindRepoRoot()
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

        private static void P46BrAssertValidateUnityPackageAst()
        {
            const string pyProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])
found = ast.parse((repo / 'Scripts/package/validate_unity_package/foundation.py').read_text(encoding='utf-8'))
assigns = {
    n.targets[0].id: ast.unparse(n.value)
    for n in found.body
    if isinstance(n, ast.Assign) and len(n.targets) == 1 and isinstance(n.targets[0], ast.Name)
}
assert assigns.get('EXPECTED_SAMPLE_COUNT') == 'len(EXPECTED_SAMPLES)'
assert 'ROS2_BRIDGE_PACKAGE' in assigns

contracts = ast.parse((repo / 'Scripts/package/validate_unity_package/package_contracts.py').read_text(encoding='utf-8'))
fns = {n.name: n for n in contracts.body if isinstance(n, ast.FunctionDef)}
assert 'check_ros2_bridge_package' in fns
strs = {n.value for n in ast.walk(fns['check_ros2_bridge_package']) if isinstance(n, ast.Constant) and isinstance(n.value, str)}
for req in ('ROS2 Bridge Sample', 'Samples~/Ros2BridgeSample', 'ROS2 Bridge package identity',
            'ROS2 Bridge dependency boundary', 'ROS2 Bridge sample declaration'):
    assert req in strs, req

cli = ast.parse((repo / 'Scripts/package/validate_unity_package/cli.py').read_text(encoding='utf-8'))
assert any(
    isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id == 'check_ros2_bridge_package'
    for n in ast.walk(cli)
)
print('OK')
";
            var repoRoot = Path.GetDirectoryName(P46BrResolveFile("README.md"));
            var python = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "python" : "python3";
            var psi = new ProcessStartInfo(python)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(pyProbe);
            psi.ArgumentList.Add(repoRoot);
            using var proc = Process.Start(psi);
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            Assert.True(proc.ExitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"validate_unity_package AST probe failed (exit={proc.ExitCode}): stdout={stdout} stderr={stderr}");
        }

        private sealed class P46BrYamlDoc
        {
            public Dictionary<string, string> Fields { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
            public Dictionary<string, List<string>> ListFields { get; } = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        }

        private static bool P46BrHasInlineMapKey(string inlineMap, string key)
            => P46BrParseInlineMap(inlineMap).ContainsKey(key);

        private static string P46BrInlineMapValue(string inlineMap, string key)
            => P46BrParseInlineMap(inlineMap).TryGetValue(key, out var val) ? val : null;

        private static Dictionary<string, string> P46BrParseInlineMap(string inlineMap)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(inlineMap))
                return result;
            var trimmed = inlineMap.Trim();
            if (trimmed.Length < 2 || trimmed[0] != '{' || trimmed[trimmed.Length - 1] != '}')
                return result;
            var inner = trimmed.Substring(1, trimmed.Length - 2);
            foreach (var part in inner.Split(','))
            {
                var colon = part.IndexOf(':');
                if (colon <= 0)
                    continue;
                result[part.Substring(0, colon).Trim()] = part.Substring(colon + 1).Trim();
            }
            return result;
        }

        private static List<P46BrYamlDoc> P46BrParseUnityYamlDocuments(string relativePath)
        {
            var rawLines = File.ReadAllLines(P46BrResolveFile(relativePath));
            Assert.True(rawLines.Length > 0 && rawLines[0].Length >= 5 && rawLines[0].Substring(0, 5) == "%YAML");
            var docs = new List<P46BrYamlDoc>();
            P46BrYamlDoc current = null;
            string activeListKey = null;
            foreach (var raw in rawLines)
            {
                if (raw.Length >= 7 && raw.Substring(0, 7) == "--- !u!")
                {
                    current = new P46BrYamlDoc();
                    docs.Add(current);
                    activeListKey = null;
                    continue;
                }
                if (current == null)
                    continue;
                var trimmed = raw.Trim();
                if (trimmed.Length == 0)
                    continue;
                if (trimmed.Length >= 2 && trimmed[0] == '-' && trimmed[1] == ' ' && activeListKey != null)
                {
                    if (!current.ListFields.TryGetValue(activeListKey, out var items))
                    {
                        items = new List<string>();
                        current.ListFields[activeListKey] = items;
                    }
                    items.Add(trimmed.Substring(2).Trim());
                    continue;
                }
                var colon = trimmed.IndexOf(':');
                if (colon > 0)
                {
                    var key = trimmed.Substring(0, colon).Trim();
                    var value = trimmed.Substring(colon + 1).Trim();
                    if (value.Length == 0)
                    {
                        activeListKey = key;
                    }
                    else
                    {
                        activeListKey = null;
                        current.Fields[key] = value;
                    }
                }
            }
            return docs;
        }

        private static List<string> P46BrLexBashWords(string relativePath)
            => P46BrLexBashWordsText(File.ReadAllText(P46BrResolveFile(relativePath)));

        private static string P46BrStripBashLineContinuations(string text)
        {
            var lf = text.Replace("\r\n", "\n");
            var sb = new StringBuilder(lf.Length);
            var inSingleQuote = false;
            var i = 0;
            while (i < lf.Length)
            {
                var ch = lf[i];
                if (inSingleQuote)
                {
                    if (ch == '\'')
                        inSingleQuote = false;
                    sb.Append(ch);
                    i++;
                    continue;
                }
                if (ch == '\'')
                {
                    inSingleQuote = true;
                    sb.Append(ch);
                    i++;
                    continue;
                }
                if (ch == '\\' && i + 1 < lf.Length)
                {
                    if (lf[i + 1] == '\n')
                    {
                        i += 2;
                        continue;
                    }
                    sb.Append(ch);
                    sb.Append(lf[i + 1]);
                    i += 2;
                    continue;
                }
                sb.Append(ch);
                i++;
            }
            return sb.ToString();
        }

        private static List<string> P46BrLexBashWordsText(string text)
        {
            var normalized = P46BrStripBashLineContinuations(text);
            var tokens = new List<string>();
            foreach (var rawLine in normalized.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line[0] == '#')
                {
                    tokens.Add("\n");
                    continue;
                }
                var i = 0;
                while (i < line.Length)
                {
                    var ch = line[i];
                    if (ch == '#' && (i == 0 || char.IsWhiteSpace(line[i - 1])))
                        break;
                    if (ch == '$' && i + 1 < line.Length && line[i + 1] == '(')
                    {
                        tokens.Add("$(");
                        i += 2;
                        continue;
                    }
                    if (ch == ')' || ch == ';')
                    {
                        tokens.Add(ch.ToString());
                        i++;
                        continue;
                    }
                    if (char.IsWhiteSpace(ch) || ch == '"' || ch == '\'' || ch == '(' || ch == '$' || ch == '=')
                    {
                        i++;
                        continue;
                    }
                    var start = i;
                    while (i < line.Length && !char.IsWhiteSpace(line[i])
                        && line[i] != '"' && line[i] != '\'' && line[i] != '(' && line[i] != ')'
                        && line[i] != '$' && line[i] != '=' && line[i] != ';')
                    {
                        i++;
                    }
                    tokens.Add(line.Substring(start, i - start));
                }
                tokens.Add("\n");
            }
            return tokens;
        }

        private static List<string> P46BrLexHashCommentTokens(string relativePath)
        {
            var text = File.ReadAllText(P46BrResolveFile(relativePath));
            var tokens = new List<string>();
            var i = 0;
            while (i < text.Length)
            {
                var ch = text[i];
                if (char.IsWhiteSpace(ch))
                {
                    i++;
                    continue;
                }
                if (ch == '#')
                {
                    while (i < text.Length && text[i] != '\n')
                        i++;
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    i++;
                    var sb = new StringBuilder();
                    while (i < text.Length && text[i] != quote)
                    {
                        if (sourceEscape(text, quote, ref i, sb))
                            continue;
                        sb.Append(text[i++]);
                    }
                    if (i < text.Length)
                        i++;
                    tokens.Add(sb.ToString());
                    continue;
                }
                if (ch == '(' || ch == ')' || ch == '{' || ch == '}' || ch == ';' || ch == '=')
                {
                    tokens.Add(ch.ToString());
                    i++;
                    continue;
                }
                var start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i])
                    && text[i] != '(' && text[i] != ')' && text[i] != '{' && text[i] != '}'
                    && text[i] != ';' && text[i] != '=' && text[i] != '"' && text[i] != '\'' && text[i] != '#')
                {
                    i++;
                }
                tokens.Add(text.Substring(start, i - start));
            }
            return tokens;

            static bool sourceEscape(string s, char quote, ref int idx, StringBuilder sb)
            {
                if (quote == '"' && s[idx] == '\\' && idx + 1 < s.Length)
                {
                    sb.Append(s[idx + 1]);
                    idx += 2;
                    return true;
                }
                return false;
            }
        }

        private static (List<string> Tokens, List<string> Strings) P46BrLexPs1(string relativePath)
        {
            var text = File.ReadAllText(P46BrResolveFile(relativePath));
            var tokens = new List<string>();
            var strings = new List<string>();
            var i = 0;
            while (i < text.Length)
            {
                var ch = text[i];
                if (char.IsWhiteSpace(ch))
                {
                    i++;
                    continue;
                }
                if (ch == '#')
                {
                    while (i < text.Length && text[i] != '\n')
                        i++;
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    i++;
                    var sb = new StringBuilder();
                    while (i < text.Length && text[i] != quote)
                    {
                        if (quote == '"' && text[i] == '`' && i + 1 < text.Length)
                        {
                            sb.Append(text[i + 1]);
                            i += 2;
                        }
                        else
                        {
                            sb.Append(text[i++]);
                        }
                    }
                    if (i < text.Length)
                        i++;
                    var val = sb.ToString();
                    strings.Add(val);
                    tokens.Add("\"" + val + "\"");
                    continue;
                }
                if (ch == ',' || ch == '(' || ch == ')' || ch == '{' || ch == '}' || ch == '@')
                {
                    tokens.Add(ch.ToString());
                    i++;
                    continue;
                }
                var start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i])
                    && text[i] != ',' && text[i] != '(' && text[i] != ')' && text[i] != '{'
                    && text[i] != '}' && text[i] != '"' && text[i] != '\'' && text[i] != '#')
                {
                    i++;
                }
                tokens.Add(text.Substring(start, i - start));
            }
            return (tokens, strings);
        }

        private static (List<string> Tokens, List<string> Strings, List<string> Directives) P46BrLexSidecarCppBundle()
        {
            var tokens = new List<string>();
            var strings = new List<string>();
            var directives = new List<string>();
            var mainCpp = P46BrResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge.cpp");
            var inlDir = P46BrResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge");
            var files = new List<string> { mainCpp };
            if (Directory.Exists(inlDir))
                files.AddRange(Directory.GetFiles(inlDir, "*.inl").OrderBy(p => p, StringComparer.Ordinal));
            foreach (var f in files)
                P46BrLexCppInto(File.ReadAllText(f), tokens, strings, directives);
            return (tokens, strings, directives);
        }

        private static void P46BrLexCppInto(string source, List<string> tokens, List<string> strings, List<string> directives)
        {
            var i = 0;
            var atLineStart = true;
            while (i < source.Length)
            {
                var ch = source[i];
                if (ch == '\r' || ch == '\n')
                {
                    atLineStart = true;
                    i++;
                    continue;
                }
                if (char.IsWhiteSpace(ch))
                {
                    i++;
                    continue;
                }
                if (ch == '/' && i + 1 < source.Length && source[i + 1] == '/')
                {
                    i += 2;
                    while (i < source.Length && source[i] != '\n')
                        i++;
                    continue;
                }
                if (ch == '/' && i + 1 < source.Length && source[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/'))
                        i++;
                    i = Math.Min(i + 2, source.Length);
                    continue;
                }
                if (atLineStart && ch == '#')
                {
                    var start = i;
                    while (i < source.Length && source[i] != '\r' && source[i] != '\n')
                        i++;
                    directives.Add(source.Substring(start, i - start).Trim());
                    atLineStart = false;
                    continue;
                }
                atLineStart = false;
                if (ch == '"')
                {
                    i++;
                    var sb = new StringBuilder();
                    while (i < source.Length && source[i] != '"')
                    {
                        if (source[i] == '\\' && i + 1 < source.Length)
                        {
                            sb.Append(source[i + 1]);
                            i += 2;
                        }
                        else
                        {
                            sb.Append(source[i++]);
                        }
                    }
                    if (i < source.Length)
                        i++;
                    strings.Add(sb.ToString());
                    continue;
                }
                if (ch == ':' && i + 1 < source.Length && source[i + 1] == ':')
                {
                    tokens.Add("::");
                    i += 2;
                    continue;
                }
                if (char.IsLetter(ch) || ch == '_')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_'))
                        i++;
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                tokens.Add(ch.ToString());
                i++;
            }
        }

        private static bool P46BrHasSubstring(string text, string needle)
            => text != null && text.IndexOf(needle, StringComparison.Ordinal) >= 0;

        private static bool P46BrHasSeq(IReadOnlyList<string> tokens, params string[] sequence)
        {
            for (var i = 0; i <= tokens.Count - sequence.Length; i++)
            {
                var ok = true;
                for (var j = 0; j < sequence.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], sequence[j], StringComparison.Ordinal))
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok)
                    return true;
            }
            return false;
        }

        private static CompilationUnitSyntax P46BrParseSingle(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P46BrResolveFile(relativePath))).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> P46BrParseWithPartials(string relativePath, params string[] symbols)
        {
            var opts = symbols != null && symbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)
                : CSharpParseOptions.Default;
            var fullPath = P46BrResolveFile(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), opts).GetCompilationUnitRoot()
            };
            foreach (var partial in Directory.GetFiles(dir, stem + ".*.cs").OrderBy(p => p, StringComparer.Ordinal))
                list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(partial), opts).GetCompilationUnitRoot());
            var decompDir = Path.Combine(dir, "Decomposed", stem);
            if (Directory.Exists(decompDir))
            {
                foreach (var partial in Directory.GetFiles(decompDir, "*.cs").OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(partial), opts).GetCompilationUnitRoot());
            }
            return list;
        }

        private static string P46BrResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }
    }
}
