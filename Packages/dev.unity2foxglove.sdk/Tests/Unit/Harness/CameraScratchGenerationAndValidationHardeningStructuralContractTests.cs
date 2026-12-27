// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, JSON, and XML contracts for camera scratch reuse, code-generation writers, transform caching, and validation hardening.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for camera capture scratch reuse, FoxRun generation
    /// writers, transform pose caching, sensor assembly metadata, and validation hardening.
    /// </summary>
    public sealed class CameraScratchGenerationAndValidationHardeningStructuralContractTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";

        /// <summary>
        /// Verifies dirty-gated capture camera sync, reusable video RGB scratch handoff,
        /// worker-owned JPEG readback buffers, and known-type cache in the CameraInfo inspector.
        /// </summary>
        [Fact]
        public void CameraCaptureDirtySyncScratchReuseAndInspectorCacheHold()
        {
            var captureRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraCaptureResources.cs");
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

            var videoPipeRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs");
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

            var pubVideoRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");
            var readbackStruct = pubVideoRoot.DescendantNodes().OfType<StructDeclarationSyntax>()
                .First(s => s.Identifier.ValueText == "CameraVideoReadbackFrameBytesSource");
            var dataField = FindFieldDeclarator(readbackStruct, "_data");
            var dataDecl = (FieldDeclarationSyntax)dataField.Parent.Parent;
            Assert.Contains(dataDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(dataDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.Equal("NativeArray<byte>", dataDecl.Declaration.Type.ToString());

            var pubJpegRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs");
            var queueJpeg = FindMethod(pubJpegRoot, "QueueJpegFrame");
            Assert.Contains(queueJpeg.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.CoalesceAssignmentExpression)
                    && a.Left.ToString() == "frameBytes"
                    && a.Right.ToString() == "req.GetData<byte>().ToArray()");

            var jpegPipeRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraJpegPublishPipeline.cs");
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

            var infoEditorRoot = ParseTree(CoreRoot + "/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs");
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
        /// Verifies Play Mode schema-info refresh signaling, build link.xml type-list reuse,
        /// length-first streaming equality writes, and schema-info indentation and string builders.
        /// </summary>
        [Fact]
        public void FoxRunGenerationWritersStreamCompareAndReuseTypeLists()
        {
            var hookRoot = ParseTree(CoreRoot + "/Editor/FoxRun/FoxrunManifestPlayModeHook.cs");
            var onPlayState = FindMethod(hookRoot, "OnPlayModeStateChanged");
            var refreshVar = onPlayState.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "refresh"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "FoxrunCodeGenerator.GenerateManifestFilesOnlyWithResult()");
            var changedIf = onPlayState.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.ToString() == "refresh.SchemaInfoChanged");
            Assert.True(refreshVar.SpanStart < changedIf.SpanStart);

            var buildRoot = ParseTree(CoreRoot + "/Editor/FoxRun/FoxrunBuildPreprocess.cs");
            var onPreprocess = FindMethod(buildRoot, "OnPreprocessBuild");
            var genAssign = onPreprocess.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.Left.ToString() == "files"
                    && a.Right.ToString() == "FoxrunCodeGenerator.GenerateSourceFiles(out manifest, out foxRunTypes)");
            var ensureLinkCall = onPreprocess.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "EnsureFoxRunLinkXml"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "linkPath"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "foxRunTypes");
            Assert.True(genAssign.SpanStart < ensureLinkCall.SpanStart);

            var ensureLink = FindMethod(buildRoot, "EnsureFoxRunLinkXml");
            Assert.Contains(ensureLink.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "types"
                    && a.Right is BinaryExpressionSyntax bin
                    && bin.IsKind(SyntaxKind.CoalesceExpression)
                    && bin.Left.ToString() == "types"
                    && bin.Right is ObjectCreationExpressionSyntax creation
                    && creation.Type.ToString().StartsWith("List<", StringComparison.Ordinal));
            Assert.Contains(ensureLink.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FoxrunCodeGenerator.EmitLinkXml"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "types");

            AssertLengthFirstStreamingWrite(FindMethod(buildRoot, "WriteTextIfChanged"), returnsFalse: false);

            var codegenRoot = ParseTree(CoreRoot + "/Editor/FoxRun/FoxrunCodeGenerator.cs");
            var genWithTypes = codegenRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "GenerateSourceFiles" && m.ParameterList.Parameters.Count == 2);
            Assert.Contains(genWithTypes.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "foxRunTypes" && a.Right.ToString() == "editorScan.FoxRunTypes");

            var scannerRoot = ParseTree(CoreRoot + "/Editor/FoxRun/FoxrunAssemblyScanner.cs");
            var scanBoth = FindMethod(scannerRoot, "ScanFoxRunMembersAndServices");
            Assert.Contains(scanBoth.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "foxRunTypes.Add"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "(asm.GetName().Name, ns, type.Name)");

            var schemaWriterRoot = ParseTree(CoreRoot + "/Editor/FoxRun/FoxRunSchemaInfoWriter.cs");
            Assert.Contains(schemaWriterRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "WriteGeneratedInfoFilesWithResult");
            var writeResultClass = schemaWriterRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxRunSchemaInfoWriteResult");
            foreach (var propName in new[] { "SourceChanged", "AnyChanged" })
            {
                Assert.Contains(writeResultClass.Members.OfType<PropertyDeclarationSyntax>(),
                    p => p.Identifier.ValueText == propName
                        && p.Type.ToString() == "bool"
                        && p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)));
            }

            AssertLengthFirstStreamingWrite(FindMethod(schemaWriterRoot, "WriteIfChanged"), returnsFalse: true);

            var indentsField = FindFieldDeclarator(schemaWriterRoot, "Indents");
            var indentsDecl = (FieldDeclarationSyntax)indentsField.Parent.Parent;
            Assert.Contains(indentsDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(indentsDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Contains(indentsDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.Equal("string[]", indentsDecl.Declaration.Type.ToString());

            var indentMethod = FindMethod(schemaWriterRoot, "Indent");
            var condExpr = indentMethod.DescendantNodes().OfType<ConditionalExpressionSyntax>().First();
            Assert.Equal("Indents[level]", condExpr.WhenTrue.ToString());
            Assert.Equal("new string(' ', level * 4)", condExpr.WhenFalse.ToString());

            Assert.Contains(schemaWriterRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "AppendIndentedStringLiteralLine");
            var appendLiteral = FindMethod(schemaWriterRoot, "AppendStringLiteral");
            var quoteAppends = appendLiteral.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "sb.Append"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "'\"'");
            Assert.True(quoteAppends >= 2);
        }

        /// <summary>
        /// Verifies transform single-resolve and cached fallback name handling, closed-form rigid
        /// inverse math, maze camera early exit, and maze DFS neighbour-list reuse.
        /// </summary>
        [Fact]
        public void TransformPoseCachingRigidInverseAndMazeDemoAllocationsHold()
        {
            var transformRoot = ParseTree(
                CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR");
            var update = FindMethod(transformRoot, "Update");
            var resolveCall = update.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "ResolveTransform"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].ToString() == "out var pos"
                    && i.ArgumentList.Arguments[1].ToString() == "out var rot");
            var protoCall = update.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "CreateProtobufTransform"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "unixNs"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "pos"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "rot");
            Assert.True(resolveCall.SpanStart < protoCall.SpanStart);

            var resolveChild = FindMethod(transformRoot, "ResolveChildFrameId");
            Assert.Contains(resolveChild.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("string", resolveChild.ReturnType.ToString());
            Assert.Contains("_cachedGameObjectName", CollectIdentifiers(resolveChild));
            Assert.DoesNotContain(resolveChild.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => IsGameObjectNameAccess(m));

            var resolveParent = FindMethod(transformRoot, "ResolveParentFrameId");
            Assert.Contains(resolveParent.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("string", resolveParent.ReturnType.ToString());

            Assert.NotNull(FindFieldDeclarator(transformRoot, "_childFrameIdCacheValid"));
            var cachedNameField = FindFieldDeclarator(transformRoot, "_cachedGameObjectName");
            var cachedNameDecl = (FieldDeclarationSyntax)cachedNameField.Parent.Parent;
            Assert.Contains(cachedNameDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("string", cachedNameDecl.Declaration.Type.ToString());

            foreach (var lifecycleName in new[] { "Awake", "OnEnable", "OnValidate" })
            {
                var lifecycle = FindMethod(transformRoot, lifecycleName);
                Assert.Contains(lifecycle.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => i.Expression.ToString() == "RefreshGameObjectNameCache"
                        && i.ArgumentList.Arguments.Count == 0);
            }

            var refreshName = FindMethod(transformRoot, "RefreshGameObjectNameCache");
            Assert.Contains(refreshName.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "gameObject.name");

            var convRoot = ParseTree(
                CoreRoot + "/Runtime/Sensors/CoordinateConverterFloat3.cs",
                "UNITY_5_3_OR_NEWER");
            var rigid = convRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "RigidWorldToLocal"
                    && m.ParameterList.Parameters.Count == 2);
            var invRot = rigid.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "inverseRotation"
                    && v.Initializer != null
                    && v.Initializer.Value is InvocationExpressionSyntax inv
                    && (inv.Expression.ToString() == "UnityEngine.Quaternion.Inverse"
                        || inv.Expression.ToString() == "Quaternion.Inverse")
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "rotation");
            var invPos = rigid.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "inversePosition"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "inverseRotation * -position");
            Assert.True(invRot.SpanStart < invPos.SpanStart);

            var mazeCamRoot = ParseTree(CoreRoot + "/Samples~/Virtual LiDAR Maze Demo/Phase138MazeCameraFollow.cs");
            Assert.NotNull(FindFieldDeclarator(mazeCamRoot, "_hasLastTargetPose"));
            var lateUpdate = FindMethod(mazeCamRoot, "LateUpdate");
            var skipIf = lateUpdate.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Statement is ReturnStatementSyntax
                    && CollectIdentifiers(s.Condition).Contains("_hasLastTargetPose"));
            Assert.Contains(skipIf.Condition.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "_target.position"
                    && b.Right.ToString() == "_lastTargetPosition");
            Assert.Contains(skipIf.Condition.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "_target.rotation"
                    && b.Right.ToString() == "_lastTargetRotation");
            var firstTransformWrite = lateUpdate.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.Left.ToString() == "transform.position");
            Assert.True(skipIf.SpanStart < firstTransformWrite.SpanStart);

            var mazeBuilderRoot = ParseTree(CoreRoot + "/Samples~/Virtual LiDAR Maze Demo/Phase138MazeBuilder.cs");
            var build = FindMethod(mazeBuilderRoot, "Build");
            var neighboursVar = build.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "neighbours"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "new List<(int, int, int)>(4)");
            var dfsLoop = build.DescendantNodes().OfType<WhileStatementSyntax>()
                .First(w => w.Condition.ToString() == "stack.Count > 0");
            Assert.True(neighboursVar.SpanStart < dfsLoop.SpanStart);
            Assert.Contains(dfsLoop.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "neighbours.Clear"
                    && i.ArgumentList.Arguments.Count == 0);
        }

        /// <summary>
        /// Verifies sensor assembly metadata, stateless float3 coordinate converter signatures,
        /// companion architecture and allocation test coverage, and validation-hardening contracts.
        /// </summary>
        [Fact]
        public void SensorAssemblyDemoCoverageAndValidationHardeningContractsHold()
        {
            var asmdefPath = Path.Combine(
                RepoRoot,
                CoreRoot,
                "Runtime",
                "Sensors",
                "Unity.FoxgloveSDK.Sensors.asmdef");
            using (var json = JsonDocument.Parse(File.ReadAllText(asmdefPath)))
            {
                var root = json.RootElement;
                Assert.Equal("Unity.FoxgloveSDK.Sensors", root.GetProperty("name").GetString());
                Assert.True(root.GetProperty("autoReferenced").GetBoolean());
                var refs = root.GetProperty("references").EnumerateArray()
                    .Select(e => e.GetString())
                    .ToHashSet(StringComparer.Ordinal);
                Assert.Contains("Unity.FoxgloveSDK", refs);
                Assert.Contains("Unity.FoxgloveSDK.Proto", refs);
                var excludes = root.GetProperty("excludePlatforms").EnumerateArray()
                    .Select(e => e.GetString())
                    .ToHashSet(StringComparer.Ordinal);
                Assert.Contains("WebGL", excludes);
            }

            var convRoot = ParseTree(
                CoreRoot + "/Runtime/Sensors/CoordinateConverterFloat3.cs",
                "UNITY_5_3_OR_NEWER");
            var convClass = convRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "CoordinateConverterFloat3");
            Assert.Contains(convClass.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Contains(convClass.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            AssertPublicStaticMethod(convClass, "float3", "UnityToFoxglovePosition", "float3 pos");
            AssertPublicStaticMethod(convClass, "float3", "FoxgloveToUnityPosition", "float3 pos");
            AssertPublicStaticMethod(convClass, "float4x4", "ToFloat4x4", "this Matrix4x4 matrix");

            var expTestsRoot = ParseTree(CoreRoot + "/Tests/Unit/Architecture/UnityDemoEditorExperimentalTests.cs");
            var expStrings = CollectStringLiterals(expTestsRoot);
            Assert.Contains(expStrings, s => s.EndsWith("OpenH264ProbePublisher.cs", StringComparison.Ordinal));
            Assert.Contains(expStrings, s => s.EndsWith("OpenH264ProbeSidecar.cs", StringComparison.Ordinal));
            var expMethods = expTestsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("ProbePublisherHidesInternalCaptureCamera", expMethods);
            Assert.Contains("ProbeSidecarStopCapturesLifecycleStateAtomically", expMethods);

            var sampleTestsRoot = ParseTree(CoreRoot + "/Tests/Unit/Architecture/UnityDemoSamplesAssetsTests.cs");
            var sampleMethods = sampleTestsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var methodName in new[]
            {
                "MazeDemoBootstrapAndSceneBuilderUseTheSameSensorFieldOverrides",
                "MazeDemoOverviewCameraPublisherHasExplicitManager",
                "MazeDemoVehicleAutoWanderDoesNotRaycastAgainstItself",
                "MazeDemoPrimitiveColoringDoesNotCloneMaterials",
            })
                Assert.Contains(methodName, sampleMethods);

            var allocFiles = new[]
            {
                CoreRoot + "/Tests/Unit/Sensors/PointCloudHotPathAllocationTests.cs",
                CoreRoot + "/Tests/Unit/Decomposed/Sensors/PointCloudHotPathAllocationTests/PackedPointCloudFrameTracksValidCountSeparatelyFromPublishedPointSlots.cs",
                CoreRoot + "/Tests/Unit/Decomposed/Sensors/PointCloudHotPathAllocationTests/PointCloudPackedByteBufferPoolRemovesEmptyExactSizeBuckets.cs",
            };
            var allocFragmentDir = Path.Combine(
                RepoRoot,
                CoreRoot.Replace('/', Path.DirectorySeparatorChar),
                "Tests",
                "Unit",
                "Decomposed",
                "Sensors",
                "PointCloudHotPathAllocationTests");
            var expectedAllocFragments = allocFiles.Skip(1)
                .Select(f => Path.GetRelativePath(allocFragmentDir, Path.Combine(RepoRoot, f.Replace('/', Path.DirectorySeparatorChar))))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var actualAllocFragments = Directory.GetFiles(allocFragmentDir, "*.cs", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(allocFragmentDir, p))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert.True(expectedAllocFragments.SetEquals(actualAllocFragments),
                "Registered PointCloudHotPathAllocationTests fragment set mismatch.");
            var allocRoots = allocFiles.Select(f => ParseTree(f)).ToList();
            var allocMethods = allocRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .ToDictionary(m => m.Identifier.ValueText, m => m, StringComparer.Ordinal);
            var ownedArrayTest = allocMethods["PointCloud2BuilderUsesOwnedArrayWithoutPooledFrameData"];
            Assert.Contains(ownedArrayTest.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => (i.Expression.ToString() == "Assert.DoesNotContain"
                        && i.ArgumentList.Arguments.Count >= 1
                        && StringLiteralValue(i.ArgumentList.Arguments[0].Expression) == "stream.ToArray()")
                    || (i.Expression is MemberAccessExpressionSyntax ma
                        && ma.Name.Identifier.ValueText == "EnforcePointCloud2OwnedArrayContract"));
            Assert.Contains("PointCloud2BuilderPacksOnlyValidPointsIntoExactSizedData", allocMethods.Keys);
            Assert.Contains("DracoEncoderUsesPooledXyzWithoutSizingOutputFromRentalLength", allocMethods.Keys);
            var u2SensorsRoot = ParseTree(CoreRoot + "/Tests/Unit/Harness/UnitSensorsAndFoxRunNegativeContractsTests.cs");
            var enforceDraco = FindMethod(u2SensorsRoot, "EnforceDracoEncoderPooledXyzContract");
            Assert.Contains(enforceDraco.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText == "checked(pointCount * 3)");
            Assert.Contains(enforceDraco.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText == "xyz.Length");
            var poolContractRoot = ParseTree(CoreRoot + "/Tests/Unit/Harness/PointCloudPoolAndPackingContractsTests.cs");
            var dracoContract = FindMethod(poolContractRoot, "DracoNativeEncoderAndMsgPackContractsHold");
            Assert.Contains(dracoContract.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Assert.True"
                    && i.Ancestors().OfType<ForEachStatementSyntax>()
                        .Any(fe => fe.Expression.ToString() == "new[] { tryEncode, tryEncodeLidar }")
                    && i.DescendantNodes().OfType<BinaryExpressionSyntax>()
                        .Any(b => b.IsKind(SyntaxKind.NotEqualsExpression)
                            && b.Left.ToString() == "t.Finally"
                            && b.Right.IsKind(SyntaxKind.NullLiteralExpression))
                    && i.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(fi => fi.Expression.ToString() == "t.Finally.DescendantNodes")
                    && i.DescendantNodes().OfType<BinaryExpressionSyntax>()
                        .Any(b => b.IsKind(SyntaxKind.EqualsExpression)
                            && b.Left.ToString() == "inv.Expression.ToString()"
                            && StringLiteralValue(b.Right) == "ArrayPool<float>.Shared.Return"));

            var typeNamesRoot = ParseTree(CoreRoot + "/Editor/Shared/FoxServiceDtoValidation/FoxServiceDtoTypeNames.cs");
            var normalizeMethod = FindMethod(typeNamesRoot, "NormalizeGenericContractName");
            var switchArms = normalizeMethod.DescendantNodes().OfType<SwitchExpressionArmSyntax>()
                .ToDictionary(
                    arm => arm.Pattern is ConstantPatternSyntax cp ? StringLiteralValue(cp.Expression) : string.Empty,
                    arm => StringLiteralValue(arm.Expression),
                    StringComparer.Ordinal);
            Assert.Equal("System.Collections.Generic.List<T>", switchArms["System.Collections.Generic.List`1"]);
            Assert.Equal("System.Collections.Generic.Dictionary<TKey, TValue>", switchArms["System.Collections.Generic.Dictionary`2"]);

            var dtoAnalyzerRoot = ParseTree(CoreRoot + "/Tests/Runtime/FoxServiceDtoSerializationAnalyzerValidation.cs");
            Assert.Contains(CollectStringLiterals(dtoAnalyzerRoot),
                s => s.StartsWith("141D-11b", StringComparison.Ordinal));

            var methodExtractRoot = ParseTree(CoreRoot + "/Tests/Runtime/Phase100Validation.cs");
            var extractMethod = FindMethod(methodExtractRoot, "ExtractMethodBody");
            Assert.Contains(extractMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PhaseValidationSourceHelpers.SourceMethod"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "source"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "methodName");

            var delimRoot = ParseTree(CoreRoot + "/Tests/Runtime/Phase113Validation.cs");
            Assert.Contains(delimRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "HasBalancedGeneratedSourceDelimiters"
                    && i.ArgumentList.Arguments.Count == 1
                    && StringLiteralValue(i.ArgumentList.Arguments[0].Expression) == "class C { void M() { var value = $\"value={x}\"; } }");
            Assert.Contains(delimRoot.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax bin
                    && bin.IsKind(SyntaxKind.LogicalAndExpression)
                    && bin.Left.ToString() == "c == '$'"
                    && bin.Right.ToString() == "next == '\"'");

            var repoRootHelper = ParseTree(CoreRoot + "/Tests/Runtime/Decomposed/FoxServiceDtoGraphWalkerConvergenceValidation/PrivateJsonNameShadowFixtureSource.cs");
            Assert.Contains(repoRootHelper.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Phase16Validation.FindRepoRoot"
                    && i.ArgumentList.Arguments.Count == 0);

            var overloadHelper = ParseTree(CoreRoot + "/Tests/Runtime/Decomposed/Phase108Validation/IsForbiddenR2fuArtifact.cs");
            Assert.Contains(overloadHelper.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ParametersMatch"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "candidate.GetParameters()"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "args");
            var paramsMatch = FindMethod(overloadHelper, "ParametersMatch");
            Assert.Equal(2, paramsMatch.ParameterList.Parameters.Count);
            Assert.Equal("ParameterInfo[]", paramsMatch.ParameterList.Parameters[0].Type.ToString());
            Assert.Equal("parameters", paramsMatch.ParameterList.Parameters[0].Identifier.ValueText);

            var cleanupCheckRoot = ParseTree(CoreRoot + "/Tests/Runtime/Phase112Validation.cs");
            Assert.Contains(cleanupCheckRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryDeleteDirectory"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "tempRoot");
            var tryDelete = FindMethod(cleanupCheckRoot, "TryDeleteDirectory");
            Assert.Contains(CollectStringLiterals(tryDelete),
                s => s.Contains("Failed to delete temporary directory", StringComparison.Ordinal));

            var optionalEditorRoot = ParseTree(CoreRoot + "/Tests/Runtime/Phase107Validation.cs");
            var optionalEditorStrings = CollectStringLiterals(optionalEditorRoot);
            Assert.Contains(optionalEditorStrings, s => s.StartsWith("107-A8a", StringComparison.Ordinal));
            Assert.Contains(optionalEditorStrings, s => s.StartsWith("107-A8h", StringComparison.Ordinal));

            var manifestWriterRoot = ParseTree(CoreRoot + "/Editor/FoxRun/FoxrunManifestWriter.cs");
            Assert.Contains(manifestWriterRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "WriteIfChanged"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "Path.Combine(outputDirectory, ManifestHashFileName)"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "manifest.GlobalManifestHash + \"\\n\"");

            var schemaPolishRoot = ParseTree(CoreRoot + "/Tests/Runtime/FoxServiceEditorSchemaPolishValidation.cs");
            var schemaPolishStrings = CollectStringLiterals(schemaPolishRoot);
            Assert.Contains(schemaPolishStrings,
                s => s.StartsWith("141E-3b", StringComparison.Ordinal)
                    && s.Contains("generated service descriptor arguments use regular string literals", StringComparison.Ordinal));

            var membersRoot = ParseTree(CoreRoot + "/Editor/Shared/FoxServiceDtoValidation/FoxServiceDtoReflectionMembers.cs");
            var memberOrder = FindMethod(membersRoot, "MemberOrder");
            Assert.Contains(memberOrder.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                c => c.Condition.ToString() == "token > 0"
                    && c.WhenTrue.ToString() == "token"
                    && c.WhenFalse.ToString() == "int.MaxValue");
            Assert.Contains(memberOrder.DescendantNodes().OfType<CatchFilterClauseSyntax>(),
                f => CollectIdentifiers(f.FilterExpression).Contains("NotSupportedException"));

            var csprojPath = Path.Combine(RepoRoot, CoreRoot, "Tests", "Runtime", "FoxgloveSdk.Tests.csproj");
            var doc = XDocument.Load(csprojPath);
            var compiles = doc.Descendants().Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var expected in new[]
            {
                "Phase163_35Validation.cs",
                "Phase163_50Validation.cs",
                "Phase164_15Validation.cs",
                "Phase164_24Validation.cs",
                "Phase164_34Validation.cs",
            })
                Assert.Contains(expected, compiles);
        }

        private static void AssertLengthFirstStreamingWrite(MethodDeclarationSyntax method, bool returnsFalse)
        {
            var existingVar = method.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "existing"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "new FileInfo(path)");
            var earlyExit = method.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Statement is ReturnStatementSyntax ret
                    && (returnsFalse ? ret.Expression != null && ret.Expression.ToString() == "false" : ret.Expression == null));
            Assert.True(existingVar.SpanStart < earlyExit.SpanStart);
            Assert.Contains(earlyExit.Condition.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "existing.Length"
                    && b.Right.ToString() == "bytes.Length");
            Assert.Contains(earlyExit.Condition.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FileContentEquals"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "path"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "bytes");
        }

        private static void AssertPublicStaticMethod(
            ClassDeclarationSyntax owner,
            string returnType,
            string name,
            string parameterText)
        {
            Assert.Contains(owner.Members.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == name
                    && m.ReturnType.ToString() == returnType
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].ToString() == parameterText);
        }

        private static string RepoRoot
        {
            get
            {
                var dir = AppContext.BaseDirectory;
                while (!string.IsNullOrEmpty(dir))
                {
                    if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                        return dir;
                    dir = Path.GetDirectoryName(dir);
                }
                throw new DirectoryNotFoundException("Could not locate repository root.");
            }
        }

        private static SyntaxNode ParseTree(string relativePath, params string[] symbols)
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

        private static HashSet<string> CollectIdentifiers(SyntaxNode scope)
            => scope.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Select(i => i.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static bool IsGameObjectNameAccess(MemberAccessExpressionSyntax access)
        {
            if (access.Name.Identifier.ValueText != "name")
                return false;

            var receiver = UnwrapParentheses(access.Expression);
            if (receiver is IdentifierNameSyntax id && id.Identifier.ValueText == "gameObject")
                return true;

            return receiver is MemberAccessExpressionSyntax inner
                && inner.Name.Identifier.ValueText == "gameObject";
        }

        private static ExpressionSyntax UnwrapParentheses(ExpressionSyntax expression)
        {
            while (expression is ParenthesizedExpressionSyntax paren)
                expression = paren.Expression;
            return expression;
        }

        private static HashSet<string> CollectStringLiterals(SyntaxNode scope)
            => scope.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
    }
}
