// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST structural contracts for OpenH264 installer, camera editor, replay preflight, experimental probe, and build helpers.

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
    public sealed class OpenH264InstallerAndProbeStructuralContractTests
    {
        private const string CompressedSha256 = "DAB5F2A872777F9A58B69BFA9FBCF20D9F82F2D6EC91383FD70BFF49BD34AC9F";
        private const string DllSha256 = "2076CB5675EC6C1A4C70E7A2A322552F547B6EEED649D6DFCD9E02A543B24691";

        [Fact]
        public void OpenH264InstallerAndCameraEditorContracts()
        {
            var manifestRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264OfficialBinaryManifest.cs");
            AssertConstStringValue(manifestRoot, "CompressedAssetSha256", CompressedSha256);
            AssertConstStringValue(manifestRoot, "DllSha256", DllSha256);

            var installerRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");
            var installMethod = installerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == "Install" && m.ParameterList.Parameters.Count == 2);
            Assert.NotNull(installMethod);
            var downloadPos = FindNodePosition(installMethod.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "OpenH264OfficialBinaryManifest.DownloadUrl");
            var compressedHashPos = FindNodePosition(installMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is PrefixUnaryExpressionSyntax neg
                    && neg.IsKind(SyntaxKind.LogicalNotExpression)
                    && neg.Operand is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "OpenH264ArtifactHashVerifier.TryVerifySha256"
                    && inv.ArgumentList.Arguments.Count >= 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "safeCompressedDownload"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "OpenH264OfficialBinaryManifest.CompressedAssetSha256"
                    && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                        .Any(r => r.Expression is InvocationExpressionSyntax retInv && retInv.Expression.ToString() == "Fail"));
            var createTempDllPos = FindNodePosition(installMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Expression.ToString() == "safeVersion"
                    && ma.Name.Identifier.ValueText == "TryCreateProtectedFile"
                    && inv.ArgumentList.Arguments.Count > 0
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "tempDllName");
            var decompressPos = FindNodePosition(installMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TryDecompressBZip2"
                    && inv.ArgumentList.Arguments.Count >= 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "safeCompressedDownload"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "safeTempDll");
            var dllHashPos = FindNodePosition(installMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is PrefixUnaryExpressionSyntax neg
                    && neg.IsKind(SyntaxKind.LogicalNotExpression)
                    && neg.Operand is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "OpenH264ArtifactHashVerifier.TryVerifySha256"
                    && inv.ArgumentList.Arguments.Count >= 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "safeTempDll"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "OpenH264OfficialBinaryManifest.DllSha256"
                    && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                        .Any(r => r.Expression is InvocationExpressionSyntax retInv && retInv.Expression.ToString() == "Fail"));
            var publishPos = FindNodePosition(installMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "OpenH264ArtifactPairPublisher.Publish");

            Assert.True(downloadPos < compressedHashPos, "Download URL must precede compressed SHA256 verification.");
            Assert.True(compressedHashPos < createTempDllPos, "Compressed SHA256 verification must precede temp DLL creation.");
            Assert.True(createTempDllPos < decompressPos, "Temp DLL creation must precede decompression.");
            Assert.True(decompressPos < dllHashPos, "Decompression must precede DLL SHA256 verification.");
            Assert.True(dllHashPos < publishPos, "DLL SHA256 verification must precede artifact publication.");

            Assert.Contains(installMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TryDelete"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "tempDll");
            Assert.Contains(GetStringLiterals(installMethod),
                s => s.Contains("compare SHA256 before installing", StringComparison.Ordinal));
            Assert.Contains(installMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "safeVersion.TryDeleteFile"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "compressedDownloadName"
                    && inv.ArgumentList.Arguments[1].Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "_");

            var downloadPart = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/Decomposed/OpenH264OfficialBinaryInstaller/Download.cs");
            Assert.Contains(downloadPart.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FoxgloveEditorProcessRunner.Run");
            Assert.Contains(downloadPart.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "HttpClient");

            var helperPart = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/Decomposed/OpenH264OfficialBinaryInstaller/Helper.cs");
            Assert.Contains(GetStringLiterals(helperPart),
                s => s.Contains("Could not delete temporary OpenH264 installer file", StringComparison.Ordinal));

            var execCheck = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264ExecutableCheck.cs");
            var stdoutVar = execCheck.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .FirstOrDefault(v => v.Identifier.ValueText == "stdoutTask"
                    && v.Initializer?.Value is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "ReadAllBytesAsync");
            Assert.NotNull(stdoutVar);
            var waitCall = execCheck.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "process.WaitForExit");
            Assert.NotNull(waitCall);
            Assert.True(stdoutVar!.SpanStart < waitCall!.SpanStart,
                "stdoutTask drain must start before waiting for process exit.");

            var editorMain = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var editorPaths = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Paths.cs");
            var editorSections = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs");
            var editorWindows = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Windows.cs");

            Assert.Contains(editorWindows.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorGUILayout.LabelField"
                    && inv.ArgumentList.Arguments.Count >= 2
                    && IsStringLiteral(inv.ArgumentList.Arguments[0].Expression, "Compressed SHA256"));
            Assert.Contains(editorWindows.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorGUILayout.LabelField"
                    && inv.ArgumentList.Arguments.Count >= 2
                    && IsStringLiteral(inv.ArgumentList.Arguments[0].Expression, "DLL SHA256"));
            Assert.Contains(editorWindows.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "Task<OpenH264InstallResult>");
            Assert.Contains(editorWindows.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Task.Run"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression is ParenthesizedLambdaExpressionSyntax lam
                    && lam.Body is InvocationExpressionSyntax inner
                    && inner.Expression.ToString() == "OpenH264OfficialBinaryInstaller.Install");
            Assert.Contains(editorWindows.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Kind() == SyntaxKind.AddAssignmentExpression
                    && a.Left.ToString() == "EditorApplication.update"
                    && a.Right.ToString() == "PollInstallTask");
            Assert.Contains(GetStringLiterals(editorWindows), s => s == "Installing...");
            Assert.Contains(editorWindows.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "EditorGUI.DisabledScope"
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.Count == 1
                    && oc.ArgumentList.Arguments[0].Expression.ToString() == "IsInstalling");

            Assert.Contains(editorSections.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.Kind() == SyntaxKind.EqualsExpression
                    && b.Left.ToString() == "_publishRateSource"
                    && b.Right.Kind() == SyntaxKind.NullLiteralExpression);
            Assert.Contains(editorSections.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax b
                    && b.Kind() == SyntaxKind.NotEqualsExpression
                    && b.Left.ToString() == "_publishRateHz"
                    && b.Right.Kind() == SyntaxKind.NullLiteralExpression);

            var buildLabels = GetMethod(editorSections, "BuildCameraOutputModeLabels");
            Assert.Contains(buildLabels.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Enum.GetValues"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression is TypeOfExpressionSyntax t
                    && t.Type.ToString() == "CameraOutputMode");
            Assert.Contains(buildLabels.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CameraVideoOutputProfile.ForMode");
            Assert.Contains(editorMain.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "BuildCameraOutputModeLabels");

            var resolveBrowse = GetMethod(editorPaths, "ResolveBrowseDefaultDirectory");
            Assert.Contains(resolveBrowse.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Directory.Exists"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "current");

            var replayDrawer = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/McapReplayPreflightDrawer.cs");
            Assert.Contains(replayDrawer.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "seen"
                    && v.Initializer?.Value is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "HashSet<string>");
            var drawerResolve = GetMethod(replayDrawer, "ResolveProjectPath");
            Assert.Contains(drawerResolve.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FoxgloveManagerEditor.ResolveProjectPath"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "path");
        }

        [Fact]
        public void OpenH264ProbeAndBuildHelperContracts()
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

            var buildPath = Path.Combine(TestSources.RepoRoot, "Unity2Foxglove", "Assets", "Editor", "FoxgloveBuild.cs");
            var buildText = File.ReadAllText(buildPath);
            var buildRoot = CSharpSyntaxTree.ParseText(buildText, path: buildPath).GetRoot();
            Assert.Contains(buildRoot.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax andExpr
                    && andExpr.Kind() == SyntaxKind.LogicalAndExpression
                    && andExpr.Left.ToString() == "!string.IsNullOrEmpty(outputDir)"
                    && andExpr.Right.ToString() == "!Directory.Exists(outputDir)"
                    && s.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                        .Any(inv => inv.Expression.ToString() == "Directory.CreateDirectory"
                            && inv.ArgumentList.Arguments.Count == 1
                            && inv.ArgumentList.Arguments[0].Expression.ToString() == "outputDir"));
            Assert.Contains(buildRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Path.GetFullPath"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "Path.Combine(Application.dataPath, \"..\")");
            Assert.Contains(buildRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "File.Exists"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "scenePath");
            Assert.Contains(buildRoot.DescendantTrivia().Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)),
                t => t.ToString().Contains("Invoked by Scripts/unity_build/unity_il2cpp.py", StringComparison.Ordinal));
        }

        private static void AssertConstStringValue(SyntaxNode root, string fieldName, string expectedValue)
        {
            var variable = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Where(f => f.Modifiers.Any(SyntaxKind.PublicKeyword) && f.Modifiers.Any(SyntaxKind.ConstKeyword))
                .SelectMany(f => f.Declaration.Variables)
                .FirstOrDefault(v => v.Identifier.ValueText == fieldName);
            Assert.NotNull(variable);
            Assert.True(IsStringLiteral(variable!.Initializer?.Value, expectedValue),
                $"Expected const {fieldName} = \"{expectedValue}\".");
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
