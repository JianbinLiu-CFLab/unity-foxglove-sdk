// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, JSON, and script-pin structural contracts for cart camera and packed PointCloud2 pipelines.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

using Unity.FoxgloveSDK.UnitTests.Harness;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
        public sealed class PointCloudPublisherContractsTests
    {
        [Fact]
        public void PointCloudPublisherContractsHold()
        {
            VerifyScriptContractPin();

            var mode = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudOutputMode.cs", null);
            var modeIds = CollectIdentifiers(mode);
            Assert.Contains("PackedPointCloudTopic", modeIds);
            Assert.Contains("PackedPointCloudSchema", modeIds);

            var pc = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs", null);
            var pcPacked = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.PackedPointCloud.cs", null);
            var worker = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudWorkerEncoders.cs", null);
            var lidar = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs", null);
            var lidarPub = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanFramePublisher.cs", null);
            var buffers = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanBuffers.cs", null);
            var pcEditor = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs", null);

            var pcIds = CollectIdentifiers(pc);
            Assert.Contains("EncodePackedPointCloudRequest", pcIds);
            Assert.Contains("PublishCompletedPackedPointCloudPayload", pcIds);
            Assert.Contains("CanQueueVirtualLidarPackedPointCloudFrame", pcIds);
            Assert.Contains(pc.DescendantNodes().OfType<EventFieldDeclarationSyntax>(),
                ev => ev.Declaration.Type.ToString() == "Action<PackedPointCloudFrame>"
                    && ev.Declaration.Variables.Any(v => v.Identifier.ValueText == "PackedPointCloudFrameReady"));
            Assert.Contains(pc.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression)
                    && b.Left.ToString() == "PackedPointCloudFrameReady"
                    && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.Contains(pcPacked.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryQueueVirtualLidarPackedPointCloudFrame");
            Assert.Contains(pcPacked.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "QueueVirtualLidarPackedPointCloud"
                    && m.ParameterList.Parameters.Any(p => p.Identifier.ValueText == "publishNativeFrame"
                        && p.Type.ToString() == "bool"));
            Assert.DoesNotContain(pc.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "QueueVirtualLidarDracoEncode"
                    && m.ParameterList.Parameters.Any(p => p.Identifier.ValueText == "publishNativeFrame"));

            var workerIds = CollectIdentifiers(worker);
            Assert.Contains("BuildPackedPointCloudFrame", workerIds);
            Assert.Contains("BuildVirtualLidarFullStridePooled", workerIds);
            foreach (var namedFlag in new[] { "useAcquisitionFrameCoordinates", "preserveSourcePointCount", "preferPooledBufferRetention" })
            {
                Assert.Contains(worker.DescendantNodes().OfType<ArgumentSyntax>(),
                    a => a.NameColon != null
                        && a.NameColon.Name.Identifier.ValueText == namedFlag
                        && a.Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            }

            Assert.Contains("UseNativePointCloudSnapshotPath", CollectIdentifiers(lidar));
            Assert.Contains("TryPublishNativePackedPointCloudScan", CollectIdentifiers(lidarPub));
            RequireLiteralPresent(CollectStrings(pcEditor), "Packed Provider Frame");

            RequirePublicProperty(pc, "IsPackedPointCloudOutput", "bool");
            RequirePublicProperty(pc, "PackedPointCloudTopic", "string");
            RequirePublicProperty(pc, "PointCloudFrameId", "string");
            RequirePublicProperty(pc, "PublishPackedPointCloudTfAnchor", "bool");
            RequirePublicProperty(pc, "PackedPointCloudTfParentFrame", "string");
            RequirePublicProperty(pc, "PackedPointCloudTfChildFrame", "string");
            Assert.Contains(pc.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.Declaration.Type.ToString() == "bool"
                    && f.Declaration.Variables.Any(v =>
                        v.Identifier.ValueText == "_publishPackedPointCloudTfAnchor"
                        && (v.Initializer == null || v.Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression))));
            Assert.DoesNotContain("EnsurePackedPointCloudTfAnchorInitialized", CollectIdentifiers(pc));

            var pcEditorStrings = CollectStrings(pcEditor);
            foreach (var label in new[] { "Optional TF Anchor", "Publish PackedPointCloud TF Anchor", "TF Parent Frame", "TF Child Frame" })
            {
                RequireLiteralPresent(pcEditorStrings, label);
            }

            Assert.Contains(lidar.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "_maxRaycastCommandsPerFixedUpdate"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "6144");
            Assert.Contains(lidar.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_scanBuffers.BudgetColumnsPerTick"
                    && inv.ArgumentList.Arguments.Count == 1
                    && (inv.ArgumentList.Arguments[0].Expression.ToString() == "_configurationLifecycle.Configuration.MaxRaycastCommandsPerFixedUpdate"
                        || inv.ArgumentList.Arguments[0].Expression.ToString() == "_activeConfiguration.MaxRaycastCommandsPerFixedUpdate"));
            Assert.Contains(lidar.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "StartNewScan"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "Time.fixedTimeAsDouble");
            Assert.Contains(buffers.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null
                    && r.Expression.ToString() == "Math.Max(1, maxRaycastCommandsPerFixedUpdate / perColumn)");
        }

        private const string ScriptTestPath = "Scripts/smoke/ros2/regression_checks/test_schema_and_timeline_script_contracts.py";

        private const string ScriptTestModule = "Scripts.smoke.ros2.regression_checks.test_schema_and_timeline_script_contracts";

        private const string ScriptTestSha256 = "b0f961940903734e1d41524e2a3156cf817eafa6233e76313f10a6f921d4beb9";

        private static readonly string[] R2fuEditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
        };

        private static void VerifyMazeBootstrap(string relPath, bool checkTopics)
        {
            var root = ParseTree(relPath, null);
            var ids = CollectIdentifiers(root);
            var strings = CollectStrings(root);
            RequireLiteralPresent(strings, "CartCameraMount");
            Assert.Contains("FoxgloveCameraInfoPublisher", ids);
            RequireLiteralPresent(strings, "_imagePublisher");
            Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "PointCloudOutputMode"
                    && ma.Name.Identifier.ValueText == "Draco");
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "cartCameraMount.gameObject.SetActive"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "cameraGo.AddComponent<FoxgloveCameraPublisher>");
            if (checkTopics)
            {
                RequireLiteralPresent(strings, "_useSharedSensorClock");
                RequireLiteralPresent(strings, "/unity/point_cloud_draco");
                RequireLiteralPresent(strings, "/unity/sensor/camera/image/compressed");
                RequireLiteralPresent(strings, "/unity/sensor/camera/camera_info");
                RequireLiteralPresent(strings, "/unity/camera");
                Assert.Contains(root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "sensorCameraInfoPublisher.enabled"
                        && a.Right.IsKind(SyntaxKind.FalseLiteralExpression));
            }
        }

        private static void VerifyMazeBuilder(string relPath, bool checkTopics)
        {
            var root = ParseTree(relPath, null);
            var ids = CollectIdentifiers(root);
            var strings = CollectStrings(root);
            RequireLiteralPresent(strings, "CartCameraMount");
            Assert.Contains("FoxgloveCameraInfoPublisher", ids);
            RequireLiteralPresent(strings, "_imagePublisher");
            Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "PointCloudOutputMode"
                    && ma.Name.Identifier.ValueText == "Draco");
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "cartCameraMount.SetActive"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "camGo.AddComponent<FoxgloveCameraPublisher>");
            if (checkTopics)
            {
                RequireLiteralPresent(strings, "_useSharedSensorClock");
                RequireLiteralPresent(strings, "/unity/point_cloud_draco");
                RequireLiteralPresent(strings, "/unity/sensor/camera/image/compressed");
                RequireLiteralPresent(strings, "/unity/sensor/camera/camera_info");
                RequireLiteralPresent(strings, "/unity/camera");
                Assert.Contains(root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "sensorCamInfoPub.enabled"
                        && a.Right.IsKind(SyntaxKind.FalseLiteralExpression));
            }
        }

        private static void VerifyNativeAsmdef(string relPath)
        {
            using (var doc = JsonDocument.Parse(File.ReadAllBytes(RepoPath(relPath))))
            {
                var refs = doc.RootElement.GetProperty("references").EnumerateArray().Select(e => e.GetString()).ToList();
                var defines = doc.RootElement.GetProperty("defineConstraints").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("Unity2Foxglove.Ros2ForUnity.Runtime", refs);
                Assert.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", defines);
            }
        }

        private static void VerifyScriptContractPin()
        {
            var fullPath = RepoPath(ScriptTestPath);
            var normalized = File.ReadAllText(fullPath, Encoding.UTF8).Replace("\r\n", "\n");
            using (var sha = SHA256.Create())
            {
                var digest = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(normalized)))
                    .Replace("-", string.Empty)
                    .ToLowerInvariant();
                Assert.Equal(ScriptTestSha256, digest);
            }

            var invLines = File.ReadAllLines(RepoPath("Scripts/release/regression_inventory.py"));
            var regLines = File.ReadAllLines(RepoPath("Scripts/release/regression_checks/test_regression_inventory.py"));
            Assert.True(invLines.Any(l => l.IndexOf("\"" + ScriptTestModule + "\"", StringComparison.Ordinal) >= 0));
            Assert.True(regLines.Any(l => l.IndexOf("\"" + ScriptTestModule + "\"", StringComparison.Ordinal) >= 0));
        }

        private static void RequireFieldLiteral(SyntaxNode root, string fieldName, string expectedValue)
        {
            Assert.Contains(root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == fieldName
                    && v.Initializer != null
                    && IsStringLiteral(v.Initializer.Value, expectedValue));
        }

        private static void RequirePublicProperty(SyntaxNode root, string propertyName, string typeName)
        {
            Assert.Contains(root.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == propertyName
                    && p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Type.ToString() == typeName);
        }

        private static void RequireMethod(SyntaxNode root, string methodName)
        {
            Assert.Contains(root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == methodName);
        }

        private static void RequireMethodWithFirstParam(SyntaxNode root, string methodName, string paramType, string paramName)
        {
            Assert.Contains(root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == methodName
                    && m.ParameterList.Parameters.Count >= 1
                    && m.ParameterList.Parameters[0].Type.ToString() == paramType
                    && m.ParameterList.Parameters[0].Identifier.ValueText == paramName);
        }

        private static void RequireLiteralPresent(List<string> literals, string needle)
        {
            Assert.True(literals.Any(s => s.IndexOf(needle, StringComparison.Ordinal) >= 0), "Missing literal: " + needle);
        }

        private static bool IsSingleGenericTypeArgumentCall(InvocationExpressionSyntax inv, string methodName, string typeArgument)
        {
            var target = inv.Expression is MemberAccessExpressionSyntax ma ? ma.Name : inv.Expression;
            return target is GenericNameSyntax gen
                && gen.Identifier.ValueText == methodName
                && gen.TypeArgumentList.Arguments.Count == 1
                && gen.TypeArgumentList.Arguments[0].ToString() == typeArgument;
        }

        private static bool IsStringLiteral(ExpressionSyntax expr, string expected)
            => expr is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static HashSet<string> CollectIdentifiers(SyntaxNode root)
            => new HashSet<string>(
                root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText),
                StringComparer.Ordinal);

        private static List<string> CollectStrings(SyntaxNode root)
            => root.DescendantTokens()
                .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                .Select(t => t.ValueText)
                .ToList();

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

        [Fact]
        public void PointCloudPublisherSamplingAndPendingSlotContractsHold()
        {
            var pc = P42CvParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var pcClass = pc.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "FoxglovePointCloudPublisher");

            var samplingField = pcClass.Members.OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_samplingMode"));
            Assert.Equal("PointCloudSamplingMode", samplingField.Declaration.Type.ToString());
            Assert.Contains(
                pcClass.Members.OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "bool"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_logQosDrops"));

            var pcUpdate = P42CvSingleMethod(pcClass, "Update");
            var pcUpdatePrepare = P42CvFirstCall(pcUpdate, "ShouldPreparePublishPayload");
            var pcUpdateQos = P42CvFirstCall(pcUpdate, "PrepareFrameForQoS");
            var pcUpdateTransform = P42CvFirstCall(pcUpdate, "_transformPointCloudSource.CreateFrameFromTransforms");
            var pcUpdateTake = P42CvFirstCall(pcUpdate, "_pendingFrameSlot.Take");
            Assert.True(pcUpdatePrepare.SpanStart < pcUpdateQos.SpanStart);
            Assert.True(pcUpdatePrepare.SpanStart < pcUpdateTransform.SpanStart);
            Assert.True(pcUpdatePrepare.SpanStart < pcUpdateTake.SpanStart);

            var publishFrame = P42CvSingleMethod(pcClass, "PublishFrame");
            Assert.Contains(
                publishFrame.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression) && b.ToString() == "frame == null");
            Assert.Contains(
                publishFrame.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression) && b.ToString() == "_manager == null");
            var pfPrepare = P42CvFirstCall(publishFrame, "ShouldPreparePublishPayload");
            var pfQos = P42CvFirstCall(publishFrame, "PrepareFrameForQoS");
            var pfPublish = P42CvFirstCall(publishFrame, "PublishPreparedFrame");
            Assert.True(pfPrepare.SpanStart < pfQos.SpanStart);
            Assert.True(pfPrepare.SpanStart < pfPublish.SpanStart);

            var setFrame = P42CvSingleMethod(pcClass, "SetFrame");
            Assert.Contains(
                setFrame.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_pendingFrameSlot.SetFrame"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "frame");

            var slot = P42CvParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudPendingFrameSlot.cs");
            var slotSetFrame = P42CvSingleMethod(slot, "SetFrame");
            Assert.Contains(
                slotSetFrame.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.ToString() == "_frame != null");
            Assert.Contains(
                slotSetFrame.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_frame"
                    && a.Right.ToString() == "frame");
        }

        private static MethodDeclarationSyntax P42CvSingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static InvocationExpressionSyntax P42CvFirstCall(SyntaxNode root, string target)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == target)
                .OrderBy(i => i.SpanStart)
                .First();

        private static SyntaxNode P42CvParse(string relativePath)
            => ParseTree(relativePath, null);

        [Fact]
        public void PointCloudAsyncCloneAndSuppressOrderContractHolds()
        {
            var pcRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var pcUpdate = UsvSingleMethod(pcRoot, "Update");
            var managerGuard = pcUpdate.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifs => ifs.Condition.ToString() == "_manager == null"
                    && ifs.Statement is ReturnStatementSyntax r && r.Expression == null);
            var suppressGuard = pcUpdate.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifs => ifs.Condition.ToString() == "_manager.SuppressLivePublishersForReplay"
                    && ifs.Statement is ReturnStatementSyntax r && r.Expression == null);
            var ensurePipelines = pcUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "EnsureEncodePipelines"
                    && inv.ArgumentList.Arguments.Count == 0);
            Assert.True(managerGuard.SpanStart < suppressGuard.SpanStart);
            Assert.True(suppressGuard.SpanStart < ensurePipelines.SpanStart);

            Assert.True(pcRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.Left.ToString() == "prepared"
                && a.Right.ToString() == "CloneFrameForAsyncEncoding(prepared, logTimeNs)"));
            var cloneMethod = UsvSingleMethod(pcRoot, "CloneFrameForAsyncEncoding");
            Assert.True(UsvHasExactMods(cloneMethod, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("PointCloudFrame", cloneMethod.ReturnType.ToString());
            Assert.True(cloneMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "clone.Points.AddRange"
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].ToString() == "frame.Points"));
        }

        private static MethodDeclarationSyntax UsvSingleMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool UsvHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            var wanted = expected.OrderBy(k => k).ToArray();
            return actual.SequenceEqual(wanted);
        }

        private static SyntaxNode UsvParse(string relativePath)
            => ParseTree(relativePath, null);
}
}
