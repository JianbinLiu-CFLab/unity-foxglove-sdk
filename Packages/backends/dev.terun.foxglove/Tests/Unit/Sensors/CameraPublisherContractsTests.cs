// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Roslyn AST contracts for camera publisher output mode, zero-closure video submit, JPEG queue cleanup, diagnostics, and editor reset ordering.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class CameraPublisherContractsTests
    {
        private const string CameraJpegPublisherPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs";
        private const string CameraPublisherPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs";
        private const string CameraVideoPublisherPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs";
        private const string CameraVideoPipelinePath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs";

        [Fact]
        public void CameraPublisherAndVideoSubmitContractsHold()
        {
            var jpegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(CameraJpegPublisherPath);
            foreach (var root in jpegRoots)
            {
                Assert.Empty(root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, "EnsureJpegQueues", StringComparison.Ordinal)));
            }

            var camRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(CameraPublisherPath);
            var resolvedProps = camRoots
                .SelectMany(r => r.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Where(p => string.Equals(p.Identifier.ValueText, "ResolvedOutputMode", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(resolvedProps);
            RoslynNegativeContractAssert.AssertNoInvocation(resolvedProps, "LogWarning", IsDebugReceiver);

            var videoPipelineRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(CameraVideoPipelinePath);
            var submitPipelineMethods = videoPipelineRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "SubmitVideoFrame", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(submitPipelineMethods);
            foreach (var method in submitPipelineMethods)
            {
                Assert.Empty(method.DescendantNodes()
                    .OfType<GenericNameSyntax>()
                    .Where(g => string.Equals(g.Identifier.ValueText, "Func", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Count == 1
                                && g.TypeArgumentList.Arguments[0] is ArrayTypeSyntax arr
                                && arr.ElementType is PredefinedTypeSyntax pt
                                && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)));
            }

            var camVideoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(CameraVideoPublisherPath);
            var submitVideoMethods = camVideoRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "SubmitVideoFrame", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(submitVideoMethods);
            foreach (var method in submitVideoMethods)
            {
                Assert.Empty(method.DescendantNodes()
                    .OfType<LambdaExpressionSyntax>()
                    .Where(l => l.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(c => c.Expression is MemberAccessExpressionSyntax ma
                                  && string.Equals(ma.Name.Identifier.ValueText, "ToArray", StringComparison.Ordinal))));
            }

            RoslynNegativeContractAssert.AssertNoInvocation(camVideoRoots, "CopyTo",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_data", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "destination", StringComparison.Ordinal));
        }

        [Fact]
        public void CameraHealthDiagnosticsSidecarAndModeResetContractsHold()
        {
            var diagRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Diagnostics.cs");
            Assert.NotNull(SingleMethod(diagRoot, "AllowCameraCaptureBySourceRate"));
            Assert.True(diagRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "RecordRateSkip"
                    && inv.ArgumentList.Arguments.Count == 0));

            var camRoot = Parse(CameraPublisherPath);
            var warnField = camRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_cameraHealthLimitWarningIssued"));
            Assert.True(warnField.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.DoesNotContain(warnField.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.ReadOnlyKeyword) || m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("bool", warnField.Declaration.Type.ToString());

            var warnMethod = SingleMethod(diagRoot, "WarnIfCameraHealthLimitsInvalid");
            Assert.True(warnMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "Debug.LogWarning"
                && inv.ArgumentList.Arguments.Any(arg =>
                    arg.Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText.Contains("Camera health queue limits must be positive", StringComparison.Ordinal))));

            var ifaceRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/ICameraVideoEncoderSidecar.cs");
            var props = ifaceRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Select(p => p.Identifier.ValueText)
                .ToArray();
            Assert.Contains("OutputQueueDepth", props);
            Assert.Contains("MaxOutputQueue", props);

            var editorRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var applyBlocks = editorRoot.DescendantNodes().OfType<BlockSyntax>()
                .Where(b => b.Statements.Count >= 3)
                .ToArray();
            Assert.True(applyBlocks.Any(b =>
            {
                for (var i = 0; i <= b.Statements.Count - 3; i++)
                {
                    if (b.Statements[i].ToString() == "ApplyTopicForModeChange(_topic, oldMode, newMode);"
                        && b.Statements[i + 1].ToString() == "ResetFfmpegCheck();"
                        && b.Statements[i + 2].ToString() == "ResetOpenH264Check();")
                        return true;
                }
                return false;
            }));
        }

        private static bool IsDebugReceiver(InvocationExpressionSyntax call)
        {
            if (call.Expression is not MemberAccessExpressionSyntax ma)
                return false;
            var receiver = ma.Expression.ToString();
            return string.Equals(receiver, "Debug", StringComparison.Ordinal)
                   || string.Equals(receiver, "UnityEngine.Debug", StringComparison.Ordinal);
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static SyntaxNode Parse(string relativePath)
        {
            var full = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }
    }
}
