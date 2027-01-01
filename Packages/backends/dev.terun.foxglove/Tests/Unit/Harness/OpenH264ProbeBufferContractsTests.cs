// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class OpenH264ProbeBufferContractsTests
    {
        /// <summary>
        /// Verifies OpenH264 probe publisher reuses capture/readback buffers and caches probe layout
        /// while the sidecar retains its defensive copy ownership boundary.
        /// </summary>
        [Fact]
        public void OpenH264ProbeReusesBuffersAndKeepsSidecarCopy()
        {
            var pub = ParseTree("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbePublisher.cs");
            VerifyInstanceField(pub, "_rgbBuffer", "byte[]", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(pub, "_i420Buffer", "byte[]", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(pub, "_captureCameraDirty", "bool", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(pub, "_cachedProbeLayoutValid", "bool", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(pub, "_cachedProbeLayoutSourceWidth", "int", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(pub, "_cachedProbeLayoutSourceHeight", "int", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(pub, "_cachedProbeI420Bytes", "int", SyntaxKind.PrivateKeyword);
            Assert.NotNull(pub.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "EnsureFrameBuffers"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.ReturnType.ToString() == "void"
                    && m.ParameterList.Parameters.Count == 2
                    && m.ParameterList.Parameters[0].Type?.ToString() == "int"
                    && m.ParameterList.Parameters[1].Type?.ToString() == "int"));

            var readback = FindMethod(pub, "OnReadbackComplete");
            Assert.Contains(readback.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "rgbData" && v.Initializer?.Value.ToString() == "request.GetData<byte>()");
            Assert.True(HasCall(readback, "EnsureFrameBuffers", "rgbData.Length", "i420Bytes"));
            Assert.True(HasCall(readback, "rgbData.CopyTo", "_rgbBuffer"));
            Assert.Contains(readback.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryConvertRgb24ToI420"
                    && i.ArgumentList.Arguments.Count >= 4
                    && i.ArgumentList.Arguments[0].ToString() == "_rgbBuffer"
                    && i.ArgumentList.Arguments[1].ToString() == "width"
                    && i.ArgumentList.Arguments[2].ToString() == "height"
                    && i.ArgumentList.Arguments[3].ToString() == "_i420Buffer");
            Assert.True(HasCall(readback, "sidecar.TrySubmitFrame", "_i420Buffer", "renderUnixNs"));

            var ensure = FindMethod(pub, "EnsureCaptureResources");
            Assert.True(HasCall(ensure, "SyncCaptureCameraIfDirty", "width", "height"));
            var sync = FindMethod(pub, "SyncCaptureCameraIfDirty");
            Assert.Contains(sync.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.DescendantNodesAndSelf().OfType<PrefixUnaryExpressionSyntax>()
                    .Any(u => u.IsKind(SyntaxKind.LogicalNotExpression) && u.Operand.ToString() == "_captureCameraDirty"));
            Assert.True(HasCall(sync, "_captureCamera.CopyFrom", "_sourceCamera"));

            var layout = FindMethod(pub, "TryGetProbeFrameLayout");
            Assert.Contains(layout.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression) && b.Left.ToString() == "_cachedProbeLayoutSourceWidth" && b.Right.ToString() == "_width");
            Assert.Contains(layout.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression) && b.Left.ToString() == "_cachedProbeLayoutSourceHeight" && b.Right.ToString() == "_height");
            Assert.Contains(layout.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "_cachedProbeLayoutValid");
            Assert.Contains(layout.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "OpenH264ProbeSidecarOptions.TryComputeFrameByteCount");

            var sidecar = ParseTree("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs");
            var submit = sidecar.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "TrySubmitFrame" && m.ParameterList.Parameters.Count == 2);
            Assert.Contains(submit.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "copy" && v.Initializer?.Value.ToString() == "new byte[i420Frame.Length]");
            Assert.True(HasCall(submit, "Buffer.BlockCopy", "i420Frame", "0", "copy", "0", "i420Frame.Length"));
            Assert.True(HasCall(submit, "_inputFrames.Enqueue", "new ProbeInputFrame(copy, timestampNs)"));
        }

        private static void VerifyInstanceField(SyntaxNode root, string fieldName, string expectedType, params SyntaxKind[] requiredModifiers)
        {
            var declarator = FindFieldDeclarator(root, fieldName);
            var decl = Assert.IsType<FieldDeclarationSyntax>(declarator.Parent.Parent);
            Assert.Equal(expectedType, decl.Declaration.Type.ToString());
            Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            foreach (var modifier in requiredModifiers)
                Assert.Contains(decl.Modifiers, m => m.IsKind(modifier));
        }

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && i.ArgumentList.Arguments.Count == expectedArgs.Length
                    && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok));
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath)
        {
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveFile(relativePath))).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
        }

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
            var sidecarOptions = ParseCSharp("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecarOptions.cs");
            AssertConstIntField(sidecarOptions, "MaxDimension");
            AssertConstIntField(sidecarOptions, "MaxFrameBytes");

            var computeBytes = GetMethod(sidecarOptions, "TryComputeFrameByteCount");
            Assert.Contains(computeBytes.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.Kind() == SyntaxKind.MultiplyExpression
                    && b.Left.ToString() == "(long)width"
                    && b.Right.ToString() == "height");
            Assert.Contains(computeBytes.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.Kind() == SyntaxKind.GreaterThanExpression
                    && b.Left.ToString() == "bytes"
                    && b.Right.ToString() == "MaxFrameBytes");

            Assert.Contains(sidecarOptions.DescendantNodes().OfType<IfStatementSyntax>(),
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

            AssertPublicReadWriteProperty(sidecarOptions, "HelperExecutablePath", "string");
            AssertPublicReadWriteProperty(sidecarOptions, "MaxOutputQueue", "int");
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
