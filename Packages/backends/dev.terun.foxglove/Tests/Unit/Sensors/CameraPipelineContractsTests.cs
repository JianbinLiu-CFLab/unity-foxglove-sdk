// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Consolidated Sensors contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class CameraPipelineContractsTests
    {
        [Fact]
        public void CameraInfoAndBridgeProviderNegativeContractsHold()
        {
            var cameraInfoTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraInfoPublisher.cs");
            var ordinaryCalls = cameraInfoTrees
                .SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(inv => IsMethodName(inv, "PublishOrdinaryTransport"))
                .ToArray();
            Assert.NotEmpty(ordinaryCalls);
            foreach (var call in ordinaryCalls)
            {
                Assert.True(call.ArgumentList.Arguments.Count >= 2,
                    "PublishOrdinaryTransport must specify a logical schema name argument.");
                var secondArgExpr = call.ArgumentList.Arguments[1].Expression;
                var forbiddenSchemaId = secondArgExpr.DescendantNodesAndSelf()
                    .OfType<IdentifierNameSyntax>()
                    .FirstOrDefault(id => string.Equals(id.Identifier.ValueText, "SchemaName", StringComparison.Ordinal));
                Assert.Null(forbiddenSchemaId);
            }

            var providerTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.cs");
            var providerPaths = providerTrees
                .Select(t => (t.SyntaxTree.FilePath ?? string.Empty).Replace('\\', '/'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            Assert.Contains(providerPaths, p => p.EndsWith("/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.Mapping.cs", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(providerPaths, p => p.EndsWith("/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.Session.cs", StringComparison.OrdinalIgnoreCase));
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(providerTrees, "_ros2BridgeEnabled");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(providerTrees, "TerunEndpoint");
            RoslynNegativeContractAssert.AssertNoInvocation(providerTrees, "TryMapFoxgloveSchema");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(providerTrees, "TryMapFoxgloveSchema");
        }

        /// <summary>
        /// Verifies dirty-gated capture camera sync, reusable video RGB scratch handoff,
        /// worker-owned JPEG readback buffers, and known-type cache in the CameraInfo inspector.
        /// </summary>
        [Fact]
        public void CameraCaptureDirtySyncScratchReuseAndInspectorCacheHold()
        {
            var captureRoot = ParseTree_S02(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraCaptureResources.cs");
            var dirtyField = FindFieldDeclarator(captureRoot, "_captureCameraDirty");
            var dirtyDecl = (FieldDeclarationSyntax)dirtyField.Parent.Parent;
            Assert.Contains(dirtyDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("bool", dirtyDecl.Declaration.Type.ToString());
            Assert.Equal("true", dirtyField.Initializer.Value.ToString());

            var lastSourceField = FindFieldDeclarator(captureRoot, "_lastCopiedSourceCamera");
            var lastSourceDecl = (FieldDeclarationSyntax)lastSourceField.Parent.Parent;
            Assert.Contains(lastSourceDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("Camera", lastSourceDecl.Declaration.Type.ToString());

            var ensure = FindMethod(captureRoot, "Ensure");
            var ensureSourceNullIf = ensure.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.ToString() == "_sourceCamera == null");
            Assert.NotNull(ensureSourceNullIf);
            var syncCall = ensure.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "SyncCaptureCameraIfDirty"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "width"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "height");
            var targetTexAssign = ensure.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.Left.ToString() == "_captureCamera.targetTexture"
                    && a.Right.ToString() == "_captureRenderTexture");
            Assert.True(syncCall.SpanStart < targetTexAssign.SpanStart);

            var sync = FindMethod(captureRoot, "SyncCaptureCameraIfDirty");
            var syncGuard = sync.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Statement is ReturnStatementSyntax
                    && s.Condition.DescendantNodesAndSelf().OfType<PrefixUnaryExpressionSyntax>()
                        .Any(p => p.IsKind(SyntaxKind.LogicalNotExpression) && p.Operand.ToString() == "_captureCameraDirty"));
            Assert.Contains(syncGuard.Condition.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Mathf.Approximately"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_lastFieldOfView"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "_sourceCamera.fieldOfView");
            Assert.Contains(syncGuard.Condition.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "_lastBackgroundColor"
                    && b.Right.ToString() == "_sourceCamera.backgroundColor");
            var copyFromCall = sync.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "_captureCamera.CopyFrom"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_sourceCamera");
            var clearDirtyAssign = sync.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.Left.ToString() == "_captureCameraDirty" && a.Right.ToString() == "false");
            Assert.True(syncGuard.SpanStart < copyFromCall.SpanStart && copyFromCall.SpanStart < clearDirtyAssign.SpanStart);

            var cleanup = FindMethod(captureRoot, "Cleanup");
            Assert.Contains(cleanup.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_captureCameraDirty" && a.Right.ToString() == "true");
            Assert.Contains(cleanup.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_lastCopiedSourceCamera" && a.Right.ToString() == "null");

            var destroyHelper = FindMethod(captureRoot, "DestroyUnityObject");
            var destroyIf = destroyHelper.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.ToString() == "Application.isPlaying");
            Assert.NotNull(destroyIf.Else);
            Assert.Contains(destroyIf.Else.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Object.DestroyImmediate"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "target");

            var videoPipeRoot = ParseTree_S02(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs");
            var rgbScratchField = FindFieldDeclarator(videoPipeRoot, "_rgbScratch");
            var rgbScratchDecl = (FieldDeclarationSyntax)rgbScratchField.Parent.Parent;
            Assert.Contains(rgbScratchDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("byte[]", rgbScratchDecl.Declaration.Type.ToString());

            var submit = FindMethod(videoPipeRoot, "SubmitVideoFrame");
            var reallocIf = submit.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition is BinaryExpressionSyntax bin
                    && bin.IsKind(SyntaxKind.LogicalOrExpression)
                    && bin.Left.ToString() == "_rgbScratch == null"
                    && bin.Right.ToString() == "_rgbScratch.Length != frameBytes.Length");
            Assert.Contains(reallocIf.Statement.DescendantNodesAndSelf().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_rgbScratch" && a.Right.ToString() == "new byte[frameBytes.Length]");
            var copyToScratch = submit.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "frameBytes.CopyTo"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_rgbScratch");
            var ownedVar = submit.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "ownedFrameBytes"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "_rgbScratch");
            Assert.True(reallocIf.SpanStart < copyToScratch.SpanStart && copyToScratch.SpanStart < ownedVar.SpanStart);

            var pubVideoRoot = ParseTree_S02(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");
            var readbackStruct = pubVideoRoot.DescendantNodes().OfType<StructDeclarationSyntax>()
                .First(s => s.Identifier.ValueText == "CameraVideoReadbackFrameBytesSource");
            var dataField = FindFieldDeclarator(readbackStruct, "_data");
            var dataDecl = (FieldDeclarationSyntax)dataField.Parent.Parent;
            Assert.Contains(dataDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(dataDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.Equal("NativeArray<byte>", dataDecl.Declaration.Type.ToString());

            var pubJpegRoot = ParseTree_S02(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs");
            var queueJpeg = FindMethod(pubJpegRoot, "QueueJpegFrame");
            Assert.Contains(queueJpeg.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.CoalesceAssignmentExpression)
                    && a.Left.ToString() == "frameBytes"
                    && a.Right.ToString() == "req.GetData<byte>().ToArray()");

            var jpegPipeRoot = ParseTree_S02(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraJpegPublishPipeline.cs");
            var tryQueue = FindMethod(jpegPipeRoot, "TryQueueFrame");
            var nullGuard = tryQueue.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.ToString() == "frameBytes == null"
                    && s.Statement is ReturnStatementSyntax ret
                    && ret.Expression.ToString() == "false");
            var requestVar = tryQueue.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "request"
                    && v.Initializer != null
                    && v.Initializer.Value is ObjectCreationExpressionSyntax creation
                    && creation.Type.ToString() == "JpegEncodeRequest"
                    && creation.ArgumentList.Arguments.Count >= 2
                    && creation.ArgumentList.Arguments[0].Expression.ToString() == "frameBytes"
                    && creation.ArgumentList.Arguments[1].Expression.ToString() == "identity");
            Assert.True(nullGuard.SpanStart < requestVar.SpanStart);

            var infoEditorRoot = ParseTree_S02(CoreRoot + "/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs");
            var cacheField = FindFieldDeclarator(infoEditorRoot, "ObjectFieldTypeCache");
            var cacheEntries = cacheField.Initializer.Value.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Where(a => a.Left is ImplicitElementAccessSyntax)
                .ToDictionary(
                    a => StringLiteralValue(((ImplicitElementAccessSyntax)a.Left).ArgumentList.Arguments[0].Expression),
                    a => a.Right.ToString(),
                    StringComparer.Ordinal);
            Assert.Equal("typeof(FoxgloveManager)", cacheEntries["_manager"]);
            Assert.Equal("typeof(Camera)", cacheEntries["_sourceCamera"]);
            Assert.Equal("typeof(FoxgloveCameraPublisher)", cacheEntries["_imagePublisher"]);
            Assert.Equal("typeof(SensorUnitProfile)", cacheEntries["_sensorUnitProfile"]);

            var getObjFieldType = FindMethod(infoEditorRoot, "GetObjectFieldType");
            Assert.Contains(getObjFieldType.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ObjectFieldTypeCache.TryGetValue"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "property.name"
                    && i.ArgumentList.Arguments[1].ToString() == "out var knownType");
        }

        /// <summary>
        /// Verifies the camera publisher editor and FFmpeg help window expose manual-only setup,
        /// GPL encoder warnings, check/reveal controls, and legal links.
        /// </summary>
        [Fact]
        public void CameraEditorManualFfmpegHelpUxContractsHold()
        {
            var editorStrings = new List<string>();
            var editorCalls = new List<string>();
            var editorMethods = new List<string>();
            foreach (var rel in new[]
            {
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Paths.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Windows.cs",
            })
            {
                var tree = ParseTree_S12(rel, "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN");
                editorStrings.AddRange(GatherStringValues(tree));
                editorCalls.AddRange(tree.DescendantNodes().OfType<InvocationExpressionSyntax>().Select(i => i.Expression.ToString()));
                editorMethods.AddRange(tree.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.ValueText));
            }

            Assert.Contains("FFmpeg Help...", editorStrings);
            Assert.Contains("DrawFfmpegHelpAction", editorMethods);
            Assert.Contains("FfmpegHelpWindow.ShowWindow", editorCalls);
            Assert.Contains(editorStrings, s => s.IndexOf("does not bundle, download, install, or modify PATH", StringComparison.Ordinal) >= 0);
            Assert.Contains(editorStrings, s => s.IndexOf("GPL", StringComparison.Ordinal) >= 0);
            Assert.Contains(editorStrings, s => s.IndexOf("libx264", StringComparison.Ordinal) >= 0);
            Assert.Contains(editorStrings, s => s.IndexOf("libx265", StringComparison.Ordinal) >= 0);
            Assert.Contains("Manual Download", editorStrings);
            Assert.Contains("Open FFmpeg Legal", editorStrings);
            Assert.Contains("Check FFmpeg", editorStrings);
            Assert.Contains("Reveal Folder", editorStrings);
            Assert.Contains(editorStrings, s => s.IndexOf("Use ...", StringComparison.Ordinal) >= 0
                && s.IndexOf("FFmpeg Help", StringComparison.Ordinal) >= 0);
        }

        private static bool IsMethodName(InvocationExpressionSyntax invocation, string expectedName)
        {
            if (invocation.Expression is IdentifierNameSyntax id)
                return string.Equals(id.Identifier.ValueText, expectedName, StringComparison.Ordinal);
            if (invocation.Expression is MemberAccessExpressionSyntax access)
                return string.Equals(access.Name.Identifier.ValueText, expectedName, StringComparison.Ordinal);
            if (invocation.Expression is MemberBindingExpressionSyntax binding)
                return string.Equals(binding.Name.Identifier.ValueText, expectedName, StringComparison.Ordinal);
            return false;
        }

        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        private static string RepoRoot
        {
            get
            {
                var dir = AppContext.BaseDirectory;
                while (!string.IsNullOrEmpty(dir))
                {
                    if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                        return dir;
                    dir = Path.GetDirectoryName(dir);
                }
                throw new DirectoryNotFoundException("Could not locate repository root.");
            }
        }

        private static SyntaxNode ParseTree_S02(string relativePath, params string[] symbols)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var text = File.ReadAllText(fullPath);
            var activeSymbols = symbols != null && symbols.Length > 0
                ? symbols
                : new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" };
            return CSharpSyntaxTree.ParseText(text, CSharpParseOptions.Default.WithPreprocessorSymbols(activeSymbols)).GetRoot();
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);

        private static string StringLiteralValue(ExpressionSyntax expr)
            => expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression)
                ? lit.Token.ValueText
                : string.Empty;

        private static List<string> GatherStringValues(SyntaxNode root)
        {
            var results = new List<string>();
            foreach (var token in root.DescendantTokens())
            {
                if (token.IsKind(SyntaxKind.StringLiteralToken)
                    || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                {
                    results.Add(token.ValueText);
                }
            }

            return results;
        }

        private static CompilationUnitSyntax ParseTree_S12(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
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
    }
}
