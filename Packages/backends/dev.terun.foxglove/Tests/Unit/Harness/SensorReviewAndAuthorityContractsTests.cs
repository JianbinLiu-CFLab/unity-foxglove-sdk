// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class SensorReviewAndAuthorityContractsTests
    {
        private static readonly string SrAuthRepoRoot = SrAuthFindRepoRoot();

        [Fact]
        public void CameraSourceFallbackGenerationOrientationAndIdentityContractsHold()
        {
            var camRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var sourceProp = camRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "SensorCameraSourceCamera");
            Assert.True(sourceProp.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)));
            Assert.Equal("Camera", sourceProp.Type.ToString());
            Assert.True(sourceProp.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "sourceCamera"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "_captureResources.SourceCamera"));
            Assert.True(sourceProp.DescendantNodes().OfType<ReturnStatementSyntax>()
                .Any(r => r.Expression != null
                    && r.Expression.ToString() == "sourceCamera != null ? sourceCamera : GetComponent<Camera>()"));

            Assert.True(camRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_captureResources.RegisterReadback"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "captureIdentity.Generation"));
            Assert.True(camRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "CompletePendingReadback"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "identity.Generation"));
            Assert.True(camRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "CameraCaptureGenerationPolicy.Accepts"));
            Assert.True(camRoot.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Any(oc => oc.Type.ToString() == "CameraCaptureIdentity"));
            Assert.True(camRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "OnReadbackComplete"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "req"
                    && inv.ArgumentList.Arguments[1].ToString() == "captureIdentity"));

            var gateCall = camRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "AllowCameraCaptureByHealthPolicy"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "profile");
            var renderCall = camRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "_captureResources.CaptureCamera.Render"
                    && inv.ArgumentList.Arguments.Count == 0);
            Assert.True(renderCall.SpanStart > gateCall.SpanStart);

            var resRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraCaptureResources.cs");
            var ensureMethod = resRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Ensure");
            var retireCall = ensureMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "RetireRenderTexture" && inv.ArgumentList.Arguments.Count == 0);
            Assert.DoesNotContain(ensureMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ReleaseRetiredRenderTextures"
                    && inv.SpanStart < retireCall.SpanStart);
            var completeReadback = resRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "CompleteReadback");
            var completeCall = completeReadback.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "_readbackGenerations.Complete");
            var releaseCall = completeReadback.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "ReleaseRetiredRenderTextures"
                    && inv.ArgumentList.Arguments.Count == 0);
            Assert.True(completeCall.SpanStart < releaseCall.SpanStart);
            var releaseMethod = resRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "ReleaseRetiredRenderTextures");
            Assert.True(releaseMethod.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "!_readbackGenerations.IsDrained(retired.Generation)"
                    && ifs.Statement is ContinueStatementSyntax));
            Assert.True(resRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && f.Declaration.Type.ToString() == "List<RetiredRenderTexture>"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_retiredRenderTextures")));
            Assert.True(resRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Type.ToString() == "CameraReadbackGenerationTracker"));
            Assert.True(resRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "_sourceCamera == null"));
            Assert.True(resRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "Rgb24Orientation.FlipRowsInPlace"));

            var jpegEncRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Utilities/ManagedJpegEncoder.cs");
            Assert.True(jpegEncRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "Rgb24Orientation"));
            var rawBldRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraRawImageFrameBuilder.cs");
            Assert.True(rawBldRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "Rgb24Orientation"));

            var policyRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Utilities/CameraPipelineHealthPolicy.cs");
            Assert.True(policyRoot.DescendantNodes().OfType<EnumMemberDeclarationSyntax>()
                .Any(em => em.Identifier.ValueText == "VideoInputQueueFull"));
            var vidPipeRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs");
            Assert.True(vidPipeRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Any(p => p.Identifier.ValueText == "InputQueueDepth"));
            var asyncJpegRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraJpegWorkerPayloads.cs");
            Assert.True(asyncJpegRoot.DescendantNodes().OfType<ArgumentSyntax>()
                .Any(a => a.NameColon != null
                    && a.NameColon.Name.Identifier.ValueText == "flipVertical"
                    && a.Expression.ToString() == "true"));
        }

        [Fact]
        public void CameraInfoAuthorityAndOrthographicSuppressionContractsHold()
        {
            var infoRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraInfoPublisher.cs");
            Assert.True(infoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "WarnSourceCameraMismatch"));
            Assert.True(infoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "WarnOrthographicCamera"));
            Assert.True(infoRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "imageSourceCamera"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "imagePublisher?.SensorCameraSourceCamera"));
            Assert.True(infoRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "fallbackCamera"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString().StartsWith("imageSourceCamera == null && _autoFromCamera", StringComparison.Ordinal)));
            Assert.True(infoRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "cam"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "_autoFromCamera ? ResolveSourceCamera() : null"));
            Assert.True(infoRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("CameraInfo is not published for orthographic cameras", StringComparison.Ordinal)));
            Assert.True(infoRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "CameraInfoProjectionPolicy.ShouldSuppressOrthographic"));
            Assert.True(infoRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "CameraInfoAuthorityPolicy.Select"));

            var editorRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs");
            var literals = editorRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();
            Assert.True(literals.Any(s => s.Contains("capture camera is authoritative", StringComparison.Ordinal)));
            Assert.True(literals.Any(s => s.Contains("Orthographic sources are never published as pinhole CameraInfo", StringComparison.Ordinal)));

            var pcPubRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            Assert.True(pcPubRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "SensorTransformAuthorityPolicy.Select"));
        }

        [Fact]
        public void SensorClockGenerationLifecycleAndLidarConfigContractsHold()
        {
            var clockRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveSharedSensorClock.cs");
            Assert.True(clockRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Any(p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Type.ToString() == "int"
                    && p.Identifier.ValueText == "Generation"));

            var imuRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            Assert.True(imuRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.Name.Identifier.ValueText == "SharedSensorClockGeneration"));
            Assert.True(imuRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "SensorGenerationTransition.Apply"));
            Assert.True(imuRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "RetireQueuedSamplesForLifecycleTransition"));
            Assert.True(imuRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_hasEpoch"
                    && a.Right.ToString() == "false"));

            var lidarRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs");
            Assert.True(lidarRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.Name.Identifier.ValueText == "SharedSensorClockGeneration"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "NormalizeSerializedNumericConfiguration"));
            var rebuildCalls = lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(inv => inv.Expression.ToString() == "RebuildScanConfiguration")
                .ToArray();
            Assert.NotEmpty(rebuildCalls);
            Assert.True(lidarRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("Configuration changes during Play are deferred until the component is disabled and re-enabled.", StringComparison.Ordinal)));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => (inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "SetMotionCompensationTransform"
                        || inv.Expression is MemberBindingExpressionSyntax mb && mb.Name.Identifier.ValueText == "SetMotionCompensationTransform")
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "transform"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "LidarScanTiming.NextScanStartPhysSeconds"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "_activeScanStartPhysSeconds"
                    && inv.ArgumentList.Arguments[1].ToString() == "_scanPeriod"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "SensorGenerationTransition.Apply"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "ScanScheduler.DrainPendingScan"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_scanClock.Reset"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_playModeConfigurationWarningGate.Reset"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_playModeConfigurationWarningGate.TryIssue"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "Application.isPlaying && isActiveAndEnabled"));
            var warnCalls = lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(inv => inv.Expression.ToString() == "WarnIfOwnLayerIncludedInRaycastMask")
                .ToArray();
            Assert.True(warnCalls.Any(w => w.SpanStart > rebuildCalls[0].SpanStart));

            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_configurationLifecycle.Activate"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "LidarRuntimeConfiguration"));
            foreach (var prop in new[] { "MaxRangeMeters", "LayerMaskValue", "PublishEmptyFrames" })
            {
                Assert.True(lidarRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Any(ma => ma.ToString() == "_configurationLifecycle.Configuration." + prop));
            }
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_configurationLifecycle.Deactivate"));
        }

        private static SyntaxNode SrAuthParse(string relativePath)
        {
            var full = Path.Combine(SrAuthRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }

        private static string SrAuthFindRepoRoot()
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
    }
}
