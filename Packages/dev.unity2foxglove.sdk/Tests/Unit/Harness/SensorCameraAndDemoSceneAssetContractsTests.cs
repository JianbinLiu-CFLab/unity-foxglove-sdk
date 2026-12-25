// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, Unity YAML, and project wiring contracts for IMU/LiDAR/PointCloud/Camera async JPEG pipelines and demo scenes.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for virtual IMU/LiDAR/PointCloud hot paths, async JPEG camera
    /// pipelines, and Unity demo scene / project settings assets.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class SensorCameraAndDemoSceneAssetContractsTests
    {
        /// <summary>
        /// Verifies VirtualImu schema cache and handler snapshot ordering, VirtualLidarScanScheduler
        /// grow-only crossing arrays, PointCloud snapshot ownership, manual acceptance cadence, and
        /// async JPEG camera budget/orientation/dimension contracts.
        /// </summary>
        [Fact]
        public void ImuLidarPointCloudAndCameraJpegPipelineContractsHold()
        {
            var imu = P48CamParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            Assert.Contains(imu.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "ISchemaRegistry"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_schemaRegisteredRegistry"));
            var imuOnEnable = P48CamFindMethod(imu, "OnEnable");
            Assert.Contains(imuOnEnable.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_schemaRegisteredRegistry"
                     && a.Right.IsKind(SyntaxKind.NullLiteralExpression));
            var imuEnsure = P48CamFindMethod(imu, "EnsureSchemaRegistered");
            var refEq = imuEnsure.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "ReferenceEquals"
                               && inv.ArgumentList.Arguments.Count == 2
                               && inv.ArgumentList.Arguments[0].Expression.ToString() == "_schemaRegisteredRegistry"
                               && inv.ArgumentList.Arguments[1].Expression.ToString() == "schemas");
            var tryGetSchema = imuEnsure.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString().EndsWith(".TryGetSchema", StringComparison.Ordinal));
            Assert.True(refEq.SpanStart < tryGetSchema.SpanStart);
            Assert.Contains(imuEnsure.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_schemaRegisteredRegistry" && a.Right.ToString() == "schemas");
            Assert.Contains(imuEnsure.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ImuSchema.Register");

            var imuUpdate = P48CamFindMethod(imu, "Update");
            var handlerSnap = imuUpdate.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "nativeFrameHandler"
                             && v.Initializer?.Value.ToString() == "ImuNativeFrameReady");
            var drainLoop = imuUpdate.DescendantNodes().OfType<WhileStatementSyntax>()
                .Single(w => w.Condition.ToString().IndexOf("_queue.TryDequeue", StringComparison.Ordinal) >= 0);
            Assert.True(handlerSnap.SpanStart < drainLoop.SpanStart);

            var lidar = P48CamParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            Assert.Contains(lidar.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "int[]"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_scanCrossings"
                                                         && v.Initializer?.Value.ToString() == "new int[4]"));
            Assert.Contains(lidar.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "int"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_scanCrossingCount"));
            Assert.Contains(lidar.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EnsureScanCrossingCapacity"
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "_scanCrossingCount + 1");

            var pendingSlot = P48CamParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudPendingFrameSlot.cs");
            Assert.Contains(pendingSlot.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "PointCloudFrame"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_frame"));
            var setFrame = P48CamFindMethod(pendingSlot, "SetFrame");
            Assert.Contains(setFrame.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Snapshot"
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "frame");
            Assert.Contains(setFrame.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_frame" && a.Right.ToString() == "frame");

            var smokeSource = P48CamParseSingle("Unity2Foxglove/Assets/Scripts/PointCloud/PointCloudSmokeSource.cs");
            Assert.Contains(smokeSource.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "PointCloudFrame[]"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_frameBuffers"));
            var fanoutSource = P48CamParseSingle("Unity2Foxglove/Assets/Scripts/PointCloud/Phase88PointCloudFanoutSource.cs");
            Assert.Contains(P48CamFindMethod(fanoutSource, "BuildFrame")
                    .DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "PointCloudFrame");

            var manualAcc = P48CamParseSingle("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase155and156ManualAcceptance.cs");
            var manualAccCls = manualAcc.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "Phase155and156ManualAcceptance");
            Assert.Contains(manualAccCls.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "StatusMessageUpdateIntervalSeconds"
                     && v.Initializer?.Value.ToString() == "0.5f");
            Assert.Contains(manualAccCls.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "float"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "nextStatusMessageUpdateTime"));
            var manualUpdate = manualAccCls.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Update");
            var cadenceIf = manualUpdate.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(iff => iff.Condition.ToString() == "t >= nextStatusMessageUpdateTime");
            Assert.Contains(cadenceIf.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "statusMessage"
                     && a.Right.ToString() == "\"phase155 frame \" + Time.frameCount");

            var publishPipeline = P48CamParseSingle(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraJpegPublishPipeline.cs");
            Assert.Contains(P48CamFindMethod(publishPipeline, "AllowCaptureByFrameBudget")
                    .DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CameraFrameBudgetPolicy.Evaluate");

            var payloads = P48CamParseSingle(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraJpegWorkerPayloads.cs");
            var encodeReq = P48CamFindMethod(payloads, "EncodeJpegRequest");
            var encodeCall = encodeReq.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "ManagedJpegEncoder.EncodeRgb24");
            Assert.Contains(encodeCall.ArgumentList.Arguments,
                arg => arg.NameColon?.Name.Identifier.ValueText == "flipVertical"
                       && arg.Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Contains(encodeReq.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Convert.ToBase64String");
            var captureIdCtor = payloads.DescendantNodes().OfType<StructDeclarationSyntax>()
                .Single(s => s.Identifier.ValueText == "CameraCaptureIdentity")
                .DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single();
            Assert.Contains(captureIdCtor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "Width" && a.Right.ToString() == "Math.Max(1, width)");
            Assert.Contains(captureIdCtor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "Height" && a.Right.ToString() == "Math.Max(1, height)");

            var diagnostics = P48CamParseSingle(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraPublishDiagnostics.cs");
            Assert.Contains(diagnostics.DescendantNodes().OfType<InterpolatedStringTextSyntax>(),
                t => t.TextToken.ValueText.IndexOf("serializeMs=", StringComparison.Ordinal) >= 0);

            var cameraMain = P48CamParseSingle(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var cameraJpeg = P48CamParseSingle(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs");
            Assert.Contains(cameraMain.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_lastPublishedCaptureUnixNs"));
            Assert.Contains(cameraJpeg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CameraJpegPublishOrderPolicy.ShouldPublish");
            var lateUpdate = P48CamFindMethod(cameraMain, "LateUpdate");
            Assert.Contains(lateUpdate.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "CameraCaptureIdentity"
                      && oc.ArgumentList != null
                      && oc.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "captureRenderTexture.width")
                      && oc.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "captureRenderTexture.height"));
            Assert.Contains(lateUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "OnReadbackComplete"
                       && inv.ArgumentList.Arguments.Count == 2
                       && inv.ArgumentList.Arguments[1].Expression.ToString() == "captureIdentity");
            Assert.Contains(P48CamFindMethod(cameraMain, "OnReadbackComplete")
                    .DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "QueueJpegFrame"
                       && inv.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "identity"));
            Assert.Contains(P48CamFindMethod(cameraJpeg, "QueueJpegFrame")
                    .DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_jpegPublishPipeline.TryQueueFrame"
                       && inv.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "identity"));

            var workerPipeline = P48CamParseSingle(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraJpegPipeline.cs");
            Assert.Contains(workerPipeline.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "EncodeJpegWorkerLoop");

            var rtCsproj = XDocument.Load(P48CamResolveFile(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compileIncludes = rtCsproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => e.Attribute("Include")?.Value?.Replace('\\', '/'))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Phase164_35Validation.cs", compileIncludes);
        }

        /// <summary>
        /// Verifies replay adapter Unity meta GUID, demo/smoke scene lighting and MonoBehaviour wiring,
        /// project identity and Enter Play Mode settings, and runtime project compilation wiring.
        /// </summary>
        [Fact]
        public void UnityDemoScenesMetaAndProjectIdentityContractsHold()
        {
            var metaLines = File.ReadAllLines(P48CamResolveFile(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs.meta"));
            var guidLine = Assert.Single(metaLines.Where(l => l.StartsWith("guid:", StringComparison.Ordinal)));
            var guid = guidLine.Substring("guid:".Length).Trim();
            Assert.True(Guid.TryParseExact(guid, "N", out _));
            Assert.Equal("745c54bef9ea4071a9b783828520c63d", guid);
            Assert.Contains(metaLines, l => string.Equals(l, "MonoImporter:", StringComparison.Ordinal));

            var sampleDocs = P48CamParseUnityYamlDocuments("Unity2Foxglove/Assets/Scenes/SampleScene.unity");
            Assert.Contains(sampleDocs, d =>
                d.Fields.TryGetValue("_lastStatus", out var st) && st == "Reset probe values."
                && d.Fields.TryGetValue("textValue", out var tv) && tv == "hello 115F");
            Assert.Contains(sampleDocs, d =>
                d.Fields.TryGetValue("m_Sun", out var sun) && sun == "{fileID: 410087040}");

            var rvizDocs = P48CamParseUnityYamlDocuments("Unity2Foxglove/Assets/Scenes/RViz2_Smokes.unity");
            Assert.Contains(rvizDocs, d =>
                d.Fields.TryGetValue("m_Sun", out var sun) && sun == "{fileID: 73391073}");

            var smokeDocs = P48CamParseUnityYamlDocuments("Unity2Foxglove/Assets/Scenes/Phase138_Foxglove_MCAP_Smoke.unity");
            Assert.Contains(smokeDocs, d =>
                d.Fields.TryGetValue("m_Sun", out var sun) && sun == "{fileID: 176082739}");

            var acceptanceDocs = P48CamParseUnityYamlDocuments("Unity2Foxglove/Assets/Scenes/Phase110Acceptance.unity");
            foreach (var classId in new[]
                     {
                         "Assembly-CSharp::Phase106Ros2ForUnityAcceptance",
                         "Assembly-CSharp::Phase110Ros2ForUnityStringSmoke",
                     })
            {
                Assert.Contains(acceptanceDocs, d =>
                    d.ClassId == "114"
                    && d.Fields.TryGetValue("m_EditorClassIdentifier", out var id) && id == classId
                    && d.Fields.TryGetValue("m_Enabled", out var en) && en == "1");
            }

            var projDocs = P48CamParseUnityYamlDocuments("Unity2Foxglove/ProjectSettings/ProjectSettings.asset");
            Assert.Contains(projDocs, d =>
                d.HasField("companyName", "CFLab")
                && d.HasField("productName", "Unity2Foxglove")
                && d.HasField("Standalone", "dev.unity2foxglove.demo"));

            var editorDocs = P48CamParseUnityYamlDocuments("Unity2Foxglove/ProjectSettings/EditorSettings.asset");
            Assert.Contains(editorDocs, d =>
                d.Fields.TryGetValue("m_EnterPlayModeOptionsEnabled", out var en) && en == "1"
                && d.Fields.TryGetValue("m_EnterPlayModeOptions", out var opt) && opt == "0");

            var phase17 = P48CamParseSingle("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase17Validation.cs");
            Assert.Contains(phase17.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "Unity2Foxglove/ProjectSettings");

            var rtCsproj = XDocument.Load(P48CamResolveFile(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compileIncludes = rtCsproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => e.Attribute("Include")?.Value?.Replace('\\', '/'))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Phase163_36Validation.cs", compileIncludes);
        }

        private sealed class P48CamYamlDoc
        {
            public string ClassId { get; set; }
            public Dictionary<string, string> Fields { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
            public List<(string Key, string Value)> Entries { get; } = new List<(string Key, string Value)>();
            public bool HasField(string key, string value)
                => Entries.Any(e => string.Equals(e.Key, key, StringComparison.Ordinal)
                                    && string.Equals(e.Value, value, StringComparison.Ordinal));
        }

        private static List<P48CamYamlDoc> P48CamParseUnityYamlDocuments(string relativePath)
        {
            var rawLines = File.ReadAllLines(P48CamResolveFile(relativePath));
            Assert.True(rawLines.Length > 0 && rawLines[0].Length >= 5 && rawLines[0].Substring(0, 5) == "%YAML");
            var docs = new List<P48CamYamlDoc>();
            P48CamYamlDoc current = null;
            foreach (var raw in rawLines)
            {
                if (raw.Length >= 7 && raw.Substring(0, 7) == "--- !u!")
                {
                    var rest = raw.Substring(7);
                    var space = rest.IndexOf(' ');
                    var classId = space > 0 ? rest.Substring(0, space) : rest.Trim();
                    current = new P48CamYamlDoc { ClassId = classId };
                    docs.Add(current);
                    continue;
                }
                if (current == null)
                    continue;
                var trimmed = raw.Trim();
                var colon = trimmed.IndexOf(':');
                if (colon > 0)
                {
                    var key = trimmed.Substring(0, colon).Trim();
                    var value = trimmed.Substring(colon + 1).Trim();
                    if (value.Length > 0)
                    {
                        current.Fields[key] = value;
                        current.Entries.Add((key, value));
                    }
                }
            }
            return docs;
        }

        private static MethodDeclarationSyntax P48CamFindMethod(CompilationUnitSyntax root, string name)
        {
            var matches = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Identifier.ValueText == name)
                .ToList();
            Assert.True(matches.Count == 1, $"Expected 1 method {name}, found {matches.Count}");
            return matches[0];
        }

        private static CompilationUnitSyntax P48CamParseSingle(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P48CamResolveFile(relativePath))).GetCompilationUnitRoot();

        private static string P48CamResolveFile(string relativePath)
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
