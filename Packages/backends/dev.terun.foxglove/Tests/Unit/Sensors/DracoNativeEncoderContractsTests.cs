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
    public sealed class DracoNativeEncoderContractsTests
    {
        private static readonly string PcPoolRepoRoot = PcPoolFindRepoRoot();

        [Fact]
        public void DracoNativeEncoderAndMsgPackContractsHold()
        {
            var dracoRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/PointCloud/DracoPointCloudNativeEncoder.cs");
            var tryEncode = PcPoolFindMethod(dracoRoot, "TryEncode");
            var tryEncodeLidar = PcPoolFindMethod(dracoRoot, "TryEncodeVirtualLidarPoints");
            var tryEncodeCap = PcPoolFindMethod(dracoRoot, "TryEncodeWithCapacity");

            foreach (var method in new[] { tryEncode, tryEncodeLidar })
            {
                Assert.True(method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "ArrayPool<float>.Shared.Rent"));
                Assert.True(method.DescendantNodes().OfType<TryStatementSyntax>()
                    .Any(t => t.Finally != null && t.Finally.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(inv => inv.Expression.ToString() == "ArrayPool<float>.Shared.Return")));
            }

            var tryEncodeCalls = tryEncode.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            var validateCalls = tryEncodeCalls
                .Where(inv => (inv.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "ValidateInputBudget"
                    || inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "ValidateInputBudget")
                    && inv.ArgumentList.Arguments.Count > 0)
                .Select(inv => inv.SpanStart)
                .ToArray();
            var scratchCalls = tryEncodeCalls
                .Where(inv => inv.Expression.ToString() == "ArrayPool<float>.Shared.Rent"
                    || (inv.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "FillXyzArray")
                    || (inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "FillXyzArray"))
                .Select(inv => inv.SpanStart)
                .ToArray();
            Assert.NotEmpty(validateCalls);
            Assert.NotEmpty(scratchCalls);
            Assert.True(scratchCalls.Min() > validateCalls.Max(),
                "DracoPointCloudNativeEncoder.TryEncode must validate input budget before allocating or filling XYZ scratch.");
            Assert.True(dracoRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "PointCloudPackedDataBuilder.MaxPackedDataBytes"));

            Assert.True(tryEncode.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Any(b => b.IsKind(SyntaxKind.MultiplyExpression)
                    && b.Left.ToString() == "pointCount"
                    && b.Right.ToString() == "XyzBytesPerPoint"));
            Assert.True(tryEncodeLidar.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Any(b => b.IsKind(SyntaxKind.MultiplyExpression)
                    && b.Left.ToString() == "validCount"
                    && b.Right.ToString() == "XyzBytesPerPoint"));
            Assert.True(tryEncodeCap.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "GCHandle.Alloc"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "xyz"
                    && inv.ArgumentList.Arguments[1].ToString() == "GCHandleType.Pinned"));

            var dracoPubRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs");
            var publishDraco = PcPoolFindMethod(dracoPubRoot, "PublishCompletedDracoPayload");
            var policyCall = publishDraco.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "DracoWebSocketPublicationPolicy.Publish");
            Assert.Equal(3, policyCall.ArgumentList.Arguments.Count);
            Assert.True(policyCall.ArgumentList.Arguments[1].DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "TryPublishComponentMessagePackDraco"));
            Assert.True(policyCall.ArgumentList.Arguments[2].DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "PublishProto"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && inv.ArgumentList.Arguments[0].ToString() == "result.WebSocketPayload"));
        }

        private static bool PcPoolHasNamedBoolArg(InvocationExpressionSyntax inv, string name, string value)
            => inv.ArgumentList.Arguments.Any(a => a.NameColon != null
                && a.NameColon.Name.Identifier.ValueText == name
                && a.Expression.ToString() == value);

        private static MethodDeclarationSyntax PcPoolFindMethod(SyntaxNode scope, string name, int? paramCount = null)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name
                    && (paramCount == null || m.ParameterList.Parameters.Count == paramCount.Value));

        private static SyntaxNode PcPoolParse(string relativePath)
            => CSharpSyntaxTree.ParseText(PcPoolReadText(relativePath)).GetRoot();

        private static string PcPoolReadText(string relativePath)
        {
            var full = Path.Combine(PcPoolRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string PcPoolFindRepoRoot()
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
