// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class CameraCapturePipelineContractsTests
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
        public void ManagedJpegEncoderUsesArrayPoolContractHolds()
        {
            var jpegRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Utilities/ManagedJpegEncoder.cs");
            Assert.True(jpegRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "ArrayPool<byte>.Shared.Rent"));
            Assert.True(jpegRoot.DescendantNodes().OfType<FinallyClauseSyntax>().Any(fc =>
                fc.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "ArrayPool<byte>.Shared.Return")));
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
