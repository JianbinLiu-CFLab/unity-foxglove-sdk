// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 138K validation for video camera dimension and diagnostics rules.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Phase 138K checks for camera H.264/H.265 video path hardening.
    /// </summary>
    public static class Phase138KValidation
    {
        private static int _passed;

        /// <summary>
        /// Runs all validation checks for phase 138K.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 138K: Camera Video Encoder Pipeline ===");
            _passed = 0;

            CameraPublisherCarriesCaptureDimensionsIntoVideoSubmission();
            CameraPublisherUsesCapturedDimensionsForOpenH264Conversion();
            CameraPublisherKeepsVideoFailureOutOfJpegFallback();
            CameraPublisherSurfacesVideoDiagnostics();
            VideoSidecarsCarryCaptureTimestamps();

            Console.WriteLine($"Phase 138K: {_passed} checks passed.");
        }

        private static void CameraPublisherCarriesCaptureDimensionsIntoVideoSubmission()
        {
            var root = CSharpSyntaxTree.ParseText(ReadCameraPublisherPartials()).GetRoot();

            var submitsIdentity = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("SubmitVideoFrame(req, profile, identity)")));
            Check(submitsIdentity,
                "138K-1A: video readback path carries one capture identity into submission");

            var submitMethod = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == "SubmitVideoFrame"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.ReturnType.ToString() == "void");
            var hasExpectedParams = submitMethod != null
                && submitMethod.ParameterList.Parameters.Any(p => p.Type?.ToString() == "CameraVideoOutputProfile" && p.Identifier.ValueText == "profile")
                && submitMethod.ParameterList.Parameters.Any(p => p.Type?.ToString() == "CameraCaptureIdentity" && p.Identifier.ValueText == "identity");
            var hasZeroIdentityCtor = root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Any(ctor => ctor.Type.ToString() == "CameraCaptureIdentity"
                    && ctor.ArgumentList != null
                    && ctor.ArgumentList.Arguments.Count > 0
                    && SyntaxFactory.AreEquivalent(ctor.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("0")));
            Check(hasExpectedParams && !hasZeroIdentityCtor,
                "138K-1B: video submission accepts the captured identity without a legacy reconstruction");
        }

        private static void CameraPublisherUsesCapturedDimensionsForOpenH264Conversion()
        {
            var method = PhaseValidationSourceHelpers.SourceMethod(
                Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs"),
                "public CameraVideoSubmitResult SubmitVideoFrame");

            Check(method.Contains("var captureWidth = identity.Width", StringComparison.Ordinal)
                  && method.Contains("var captureHeight = identity.Height", StringComparison.Ordinal),
                "138K-2A: video conversion dimensions come from captured readback size");
            Check(!method.Contains("Math.Max(1, _width)", StringComparison.Ordinal)
                  && !method.Contains("Math.Max(1, _height)", StringComparison.Ordinal),
                "138K-2B: video submission does not use mutable Inspector dimensions after readback");
        }

        private static void CameraPublisherKeepsVideoFailureOutOfJpegFallback()
        {
            var onReadback = SyntaxFactory.ParseMemberDeclaration(
                PhaseValidationSourceHelpers.SourceMethod(ReadCameraPublisherPartials(), "private void OnReadbackComplete"))
                as MethodDeclarationSyntax;
            var videoIf = onReadback?.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(branch => SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression("publishVideo")));
            var jpegIf = onReadback?.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(branch => SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression("!publishJpegFrame")));

            Check(videoIf != null
                  && jpegIf != null
                  && videoIf.Span.End < jpegIf.SpanStart
                  && videoIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any(r => r.Expression == null),
                "138K-3A: video branch returns before JPEG publish preparation");
            var qualifiedJpegCall = SyntaxFactory.ParseStatement("this.QueueJpegFrame();")
                .DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Single();
            var conditionalJpegCall = SyntaxFactory.ParseStatement("pipeline?.PublishJpegFrame();")
                .DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Single();
            Check(videoIf != null
                  && GetInvokedMethodName(qualifiedJpegCall) == "QueueJpegFrame"
                  && GetInvokedMethodName(conditionalJpegCall) == "PublishJpegFrame"
                  && !videoIf.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                      .Any(call =>
                      {
                          var invoked = GetInvokedMethodName(call);
                          return invoked == "QueueJpegFrame" || invoked == "PublishJpegFrame";
                      }),
                "138K-3B: video failure does not invoke JPEG fallback in the same tick");
        }

        private static void CameraPublisherSurfacesVideoDiagnostics()
        {
            var root = CSharpSyntaxTree.ParseText(ReadCameraPublisherPartials()).GetRoot();
            var diagnostics = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraPublishDiagnostics.cs");

            var hasDiagnosticsField = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Type.ToString() == "CameraPublishDiagnostics"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_diagnostics"));
            Check(hasDiagnosticsField
                  && diagnostics.Contains("[Foxglove][VideoDiag]", StringComparison.Ordinal),
                "138K-4A: video path exposes VideoDiag logs");
            var callsEmitVideoDiag = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("EmitVideoDiagnosticsIfNeeded()")));
            Check(callsEmitVideoDiag
                  && diagnostics.Contains("dimensionMismatch", StringComparison.Ordinal)
                  && diagnostics.Contains("videoSubmitMs", StringComparison.Ordinal)
                  && diagnostics.Contains("videoDrainMs", StringComparison.Ordinal),
                "138K-4B: VideoDiag reports dimension, submit, and drain evidence");
        }

        private static void VideoSidecarsCarryCaptureTimestamps()
        {
            foreach (var path in new[]
            {
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/FfmpegH264EncoderSidecar.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/FfmpegH265EncoderSidecar.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/OpenH264EncoderSidecar.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs"
            })
            {
                var root = CSharpSyntaxTree.ParseText(Read(path)).GetRoot();
                var implementsInterface = root.DescendantNodes().OfType<BaseTypeSyntax>()
                    .Any(b => b.Type.ToString() == "ITimestampedCameraVideoEncoderSidecar");
                Check(implementsInterface,
                    "138K-5A: sidecar carries capture timestamps: " + Path.GetFileName(path));
            }
        }

        private static string ExtractMethod(string source, string signatureStart)
        {
            var start = source.IndexOf(signatureStart, StringComparison.Ordinal);
            if (start < 0)
                return "";

            var brace = source.IndexOf('{', start);
            if (brace < 0)
                return "";

            var depth = 0;
            for (var i = brace; i < source.Length; i++)
            {
                if (source[i] == '{')
                    depth++;
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return source.Substring(start, i - start + 1);
                }
            }

            return source.Substring(start);
        }

        private static string GetInvokedMethodName(InvocationExpressionSyntax call)
            => call.Expression switch
            {
                SimpleNameSyntax simple => simple.Identifier.ValueText,
                MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
                _ => string.Empty
            };

        private static string Read(string path) => PhaseValidationSourceHelpers.ReadRequiredRepoText(path);

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot()
                ?? throw new DirectoryNotFoundException("Could not find repository root for Phase138K validation.");
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string ReadCameraPublisherPartials()
            => Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs")
               + "\n"
               + Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
