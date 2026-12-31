// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class OpenH264ProbeBufferContractsTests
    {
        [Fact]
        public void OpenH264ProbeBufferContractsHold()
        {
            var probePub = ParseCSharp("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbePublisher.cs");
            Assert.Contains(probePub.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>(),
                u => u.Kind() == SyntaxKind.PostIncrementExpression
                    && u.Operand.ToString() == "_captureGeneration");
            Assert.Contains(probePub.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax b
                    && b.Kind() == SyntaxKind.NotEqualsExpression
                    && b.Left.ToString() == "generation"
                    && b.Right.ToString() == "_captureGeneration");

            var onDisable = GetMethod(probePub, "OnDisable");
            Assert.True(onDisable.Modifiers.Any(SyntaxKind.ProtectedKeyword)
                && onDisable.Modifiers.Any(SyntaxKind.OverrideKeyword));
            Assert.Contains(onDisable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CleanupResources");
            var onDestroy = GetMethod(probePub, "OnDestroy");
            Assert.True(onDestroy.Modifiers.Any(SyntaxKind.PrivateKeyword));
            Assert.Contains(onDestroy.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CleanupResources");

            foreach (var dimField in new[] { "_width", "_height" })
            {
                var field = probePub.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .FirstOrDefault(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == dimField));
                Assert.NotNull(field);
                Assert.Contains(field!.AttributeLists.SelectMany(al => al.Attributes),
                    attr => attr.Name.ToString() == "Range"
                        && attr.ArgumentList != null
                        && attr.ArgumentList.Arguments.Count == 2
                        && attr.ArgumentList.Arguments[0].Expression.ToString() == "2"
                        && attr.ArgumentList.Arguments[1].Expression.ToString() == "OpenH264ProbeSidecarOptions.MaxDimension");
            }

            Assert.Contains(probePub.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TryGetProbeFrameLayout");
            var ensureBuffers = GetMethod(probePub, "EnsureFrameBuffers");
            Assert.Contains(ensureBuffers.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                ac => ac.Type.ToString() == "byte[i420Bytes]");
            Assert.Contains(probePub.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EnsureCaptureResources"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "width"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "height");
            Assert.Contains(probePub.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Rgb24ToI420Converter.TryConvertRgb24ToI420");

            var sidecar = ParseCSharp("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs");
            AssertConstIntField(sidecar, "MaxDimension");
            AssertConstIntField(sidecar, "MaxFrameBytes");

            var computeBytes = GetMethod(sidecar, "TryComputeFrameByteCount");
            Assert.Contains(computeBytes.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.Kind() == SyntaxKind.MultiplyExpression
                    && b.Left.ToString() == "(long)width"
                    && b.Right.ToString() == "height");
            Assert.Contains(computeBytes.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.Kind() == SyntaxKind.GreaterThanExpression
                    && b.Left.ToString() == "bytes"
                    && b.Right.ToString() == "MaxFrameBytes");

            Assert.Contains(sidecar.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is PrefixUnaryExpressionSyntax p
                    && p.Kind() == SyntaxKind.LogicalNotExpression
                    && p.Operand is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "TryComputeFrameByteCount"
                    && inv.ArgumentList.Arguments.Count == 4
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "Width"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "Height");

            Assert.Contains(sidecar.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax orExpr
                    && orExpr.Kind() == SyntaxKind.LogicalOrExpression
                    && orExpr.Left.ToString() == "length <= 0"
                    && orExpr.Right.ToString() == "length > MaxAccessUnitBytes");

            var waitWorkerPos = FindNodePosition(sidecar.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "WaitForWorkerTasks");
            var stopDisposePos = FindNodePosition(sidecar.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                ca => ca.Expression.ToString() == "stop"
                    && ca.WhenNotNull is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == ".Dispose");
            Assert.True(waitWorkerPos < stopDisposePos,
                "WaitForWorkerTasks must run before disposing cancellation state.");

            AssertVolatileReadProperty(sidecar, "FramesSubmitted", "_framesSubmitted");
            AssertInterlockedIncrement(sidecar, "_framesSubmitted");
            AssertInterlockedIncrement(sidecar, "_droppedInputFrames");
            AssertInterlockedIncrement(sidecar, "_accessUnitsReceived");

            AssertPublicReadWriteProperty(sidecar, "HelperExecutablePath", "string");
            AssertPublicReadWriteProperty(sidecar, "MaxOutputQueue", "int");
        }

        private static void AssertConstIntField(SyntaxNode root, string fieldName)
        {
            Assert.Contains(root.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                    && f.Declaration.Type.ToString() == "int"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
        }

        private static void AssertVolatileReadProperty(SyntaxNode root, string propertyName, string fieldName)
        {
            var prop = root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .FirstOrDefault(p => p.Identifier.ValueText == propertyName);
            Assert.NotNull(prop);
            Assert.Contains(prop!.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Volatile.Read"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "ref " + fieldName);
        }

        private static void AssertInterlockedIncrement(SyntaxNode root, string fieldName)
        {
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Interlocked.Increment"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "ref " + fieldName);
        }

        private static void AssertPublicReadWriteProperty(SyntaxNode root, string propertyName, string typeName)
        {
            var prop = root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .FirstOrDefault(p => p.Identifier.ValueText == propertyName
                    && p.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && p.Type.ToString() == typeName);
            Assert.NotNull(prop);
            Assert.NotNull(prop!.AccessorList);
            Assert.Contains(prop.AccessorList!.Accessors, a => a.IsKind(SyntaxKind.GetAccessorDeclaration) && !a.Modifiers.Any());
            Assert.Contains(prop.AccessorList.Accessors, a => a.IsKind(SyntaxKind.SetAccessorDeclaration) && !a.Modifiers.Any());
        }

        private static int FindNodePosition<T>(IEnumerable<T> nodes, Func<T, bool> predicate) where T : SyntaxNode
        {
            var node = nodes.FirstOrDefault(predicate);
            Assert.NotNull(node);
            return node!.SpanStart;
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method!;
        }

        private static IEnumerable<string> GetStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText);

        private static bool IsStringLiteral(ExpressionSyntax expression, string expected)
            => expression is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static SyntaxNode ParseCSharp(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), path: fullPath).GetRoot();
        }
    }
}
