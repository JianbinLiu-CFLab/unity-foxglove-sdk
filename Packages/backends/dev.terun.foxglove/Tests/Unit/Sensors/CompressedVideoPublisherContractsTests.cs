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
    public sealed class CompressedVideoPublisherContractsTests
    {
        private static readonly string P42CvRepoRoot = P42CvFindRepoRoot();

        [Fact]
        public void CompressedVideoPublisherContractsHold()
        {
            var compressed = P42CvParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedVideoCameraPublisher.cs");
            var compressedClass = compressed.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "FoxgloveCompressedVideoCameraPublisher");

            Assert.Equal("\"foxglove.CompressedVideo\"", P42CvSingleProperty(compressedClass, "SchemaName").ExpressionBody?.Expression.ToString());
            Assert.Equal("false", P42CvSingleProperty(compressedClass, "SupportsJsonEncoding").ExpressionBody?.Expression.ToString());
            Assert.Equal("true", P42CvSingleProperty(compressedClass, "SupportsProtobufEncoding").ExpressionBody?.Expression.ToString());

            var maxPendingField = compressedClass.Members.OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == "_maxPendingReadbacks");
            Assert.Equal("1", maxPendingField.Initializer?.Value.ToString());

            var awake = P42CvSingleMethod(compressedClass, "Awake");
            Assert.Contains(
                awake.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_topic" && a.Right.ToString() == "\"/unity/camera/video\"");

            var compressedLateUpdate = P42CvSingleMethod(compressedClass, "LateUpdate");
            var drainCall = P42CvFirstCall(compressedLateUpdate, "DrainEncodedAccessUnits");
            var shouldPublishCall = P42CvFirstCall(compressedLateUpdate, "ShouldPublishNow");
            var shouldPrepareCall = P42CvFirstCall(compressedLateUpdate, "ShouldPreparePublishPayload");
            var renderCall = P42CvFirstCall(compressedLateUpdate, "_captureCam.Render");
            var readbackCall = P42CvFirstCall(compressedLateUpdate, "AsyncGPUReadback.Request");
            Assert.True(drainCall.SpanStart < shouldPublishCall.SpanStart);
            Assert.True(shouldPublishCall.SpanStart < shouldPrepareCall.SpanStart);
            Assert.True(shouldPrepareCall.SpanStart < renderCall.SpanStart);
            Assert.True(shouldPrepareCall.SpanStart < readbackCall.SpanStart);

            var drainMethod = P42CvSingleMethod(compressedClass, "DrainEncodedAccessUnits");
            Assert.Contains(
                drainMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CameraCompressedVideoBuilder.Serialize");
            Assert.Contains(
                drainMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PublishProto"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "payload"
                    && (i.ArgumentList.Arguments[1].Expression.ToString() == "unixNs"
                        || i.ArgumentList.Arguments[1].Expression.ToString() == "timestampNs"));
        }

        private static MethodDeclarationSyntax P42CvSingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static PropertyDeclarationSyntax P42CvSingleProperty(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == name);

        private static InvocationExpressionSyntax P42CvFirstCall(SyntaxNode root, string target)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == target)
                .OrderBy(i => i.SpanStart)
                .First();

        private static SyntaxNode P42CvParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(P42CvRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)))).GetRoot();

        private static string P42CvFindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }

            throw new DirectoryNotFoundException("Repository root not found.");
        }
    }
}
