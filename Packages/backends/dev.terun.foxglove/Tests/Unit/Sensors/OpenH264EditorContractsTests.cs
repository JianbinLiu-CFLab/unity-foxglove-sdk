// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class OpenH264EditorContractsTests
    {
        private const string CompressedSha256 = "DAB5F2A872777F9A58B69BFA9FBCF20D9F82F2D6EC91383FD70BFF49BD34AC9F";
        private const string DllSha256 = "2076CB5675EC6C1A4C70E7A2A322552F547B6EEED649D6DFCD9E02A543B24691";

        [Fact]
        public void OpenH264OfficialInstallerContractsHold()
        {
            var manifest = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264OfficialBinaryManifest.cs");
            var installer = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");
            var verifier = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Shared/OpenH264/OpenH264ArtifactHashVerifier.cs");
            var location = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264InstallLocation.cs");

            var downloadUrl = Assert.Single(manifest.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "DownloadUrl"));
            Assert.StartsWith("https://ciscobinary.openh264.org/",
                Assert.IsType<LiteralExpressionSyntax>(downloadUrl.Declaration.Variables.Single().Initializer?.Value).Token.ValueText,
                StringComparison.Ordinal);
            AssertFieldExists(manifest, "CompressedAssetSha256");
            AssertFieldExists(manifest, "DllSha256");

            var urlRef = installer.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .First(ma => ma.ToString() == "OpenH264OfficialBinaryManifest.DownloadUrl");
            var compressedHashGuard = installer.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition is PrefixUnaryExpressionSyntax neg
                            && neg.IsKind(SyntaxKind.LogicalNotExpression)
                            && neg.Operand is InvocationExpressionSyntax i
                            && i.Expression.ToString() == "OpenH264ArtifactHashVerifier.TryVerifySha256"
                            && i.ArgumentList.Arguments.Count >= 2
                            && i.ArgumentList.Arguments[0].Expression.ToString() == "safeCompressedDownload"
                            && i.ArgumentList.Arguments[1].Expression.ToString() == "OpenH264OfficialBinaryManifest.CompressedAssetSha256"
                            && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                                .Any(r => r.Expression is InvocationExpressionSyntax ret && ret.Expression.ToString() == "Fail"));
            var decompCall = installer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => IsInvokedMethodName(i.Expression, "TryDecompressBZip2")
                            && i.ArgumentList.Arguments.Count >= 2
                            && i.ArgumentList.Arguments[0].ToString() == "safeCompressedDownload"
                            && i.ArgumentList.Arguments[1].ToString() == "safeTempDll");
            var dllHashGuard = installer.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition is PrefixUnaryExpressionSyntax neg
                            && neg.IsKind(SyntaxKind.LogicalNotExpression)
                            && neg.Operand is InvocationExpressionSyntax i
                            && i.Expression.ToString() == "OpenH264ArtifactHashVerifier.TryVerifySha256"
                            && i.ArgumentList.Arguments.Count >= 2
                            && i.ArgumentList.Arguments[0].Expression.ToString() == "safeTempDll"
                            && i.ArgumentList.Arguments[1].Expression.ToString() == "OpenH264OfficialBinaryManifest.DllSha256"
                            && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                                .Any(r => r.Expression is InvocationExpressionSyntax ret && ret.Expression.ToString() == "Fail"));
            Assert.True(urlRef.Span.End < compressedHashGuard.SpanStart);
            Assert.True(decompCall.Span.End < dllHashGuard.SpanStart);
            Assert.Contains(installer.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "CancellationTokenSource" && oc.ArgumentList?.Arguments.Single().ToString() == "DownloadBodyTimeoutMs");
            AssertInvokedMethod(installer, "WriteFromStream", receiver: "destination");
            Assert.NotNull(GetMethod(installer, "CombineDecompressErrors"));
            AssertHasStringLiteralContaining(installer, "bzip2 failed: ");
            AssertHasStringLiteralContaining(installer, "Python bz2 failed: ");

            AssertIdentifierToken(verifier, "expectedSha256");
            AssertInvokedMethod(verifier, "IsSha256Hex");
            AssertMemberAccess(verifier, "StringComparison.OrdinalIgnoreCase");

            foreach (var name in new[] { "GetFinalDllPath", "GetFinalHelperPath", "IsAllowedInstallRoot" })
            {
                Assert.NotNull(GetMethod(location, name));
                Assert.Contains(installer.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                    ma => ma.ToString() == "OpenH264InstallLocation." + name);
            }

            AssertProcessTimeoutGuard("Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264ExecutableCheck.cs", "Math.Max(500, timeoutMs)");
        }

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

            var downloadPart = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264OfficialBinaryInstaller.Download.cs");
            Assert.Contains(downloadPart.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FoxgloveEditorProcessRunner.Run");
            Assert.Contains(downloadPart.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "HttpClient");

            var helperPart = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264OfficialBinaryInstaller.Helper.cs");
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
        }

        private static void AssertProcessTimeoutGuard(string relativePath, string timeoutExpr)
        {
            var root = ParseCSharp(relativePath);
            Assert.Contains(root.DescendantNodes().OfType<UsingStatementSyntax>(),
                u => u.Declaration?.Variables.Any(v => v.Identifier.ValueText == "process"
                                                       && v.Initializer?.Value is ObjectCreationExpressionSyntax oc
                                                       && oc.Type.ToString() == "Process") == true);
            Assert.Contains(root.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is PrefixUnaryExpressionSyntax u
                     && u.IsKind(SyntaxKind.LogicalNotExpression)
                     && u.Operand is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "process.WaitForExit"
                     && inv.ArgumentList.Arguments.Single().ToString() == timeoutExpr
                     && s.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(
                         i => IsInvokedMethodName(i.Expression, "TryKill")
                              && i.ArgumentList.Arguments.Count == 1
                              && i.ArgumentList.Arguments[0].Expression.ToString() == "process"));
        }

        private static void AssertFieldExists(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

        private static void AssertConstString(SyntaxNode root, string name, string expected)
        {
            var field = Assert.Single(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));
            Assert.True(field.Modifiers.Any(SyntaxKind.ConstKeyword));
            var lit = Assert.IsType<LiteralExpressionSyntax>(field.Declaration.Variables.Single().Initializer?.Value);
            Assert.Equal(expected, lit.Token.ValueText);
        }

        private static void AssertGenericInvocation(SyntaxNode root, string methodName, string genericArg)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => ExtractGenericName(i.Expression) is GenericNameSyntax g
                     && g.Identifier.ValueText == methodName
                     && g.TypeArgumentList.Arguments.Count == 1
                     && g.TypeArgumentList.Arguments[0].ToString() == genericArg);

        private static GenericNameSyntax ExtractGenericName(ExpressionSyntax expr) => expr switch
        {
            GenericNameSyntax gen => gen,
            MemberAccessExpressionSyntax ma => ma.Name as GenericNameSyntax,
            MemberBindingExpressionSyntax mb => mb.Name as GenericNameSyntax,
            _ => null
        };

        private static void AssertInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertInvokedMethodWithArg(SyntaxNode root, string methodName, string argText)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == argText));

        private static void AssertNoInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertMemberAccess(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == expected);

        private static void AssertIdentifierToken(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertHasStringLiteralContaining(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains(expected, StringComparison.Ordinal));

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };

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

        private static CompilationUnitSyntax ParseCSharp(string relativePath, params string[] symbols)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected C# file: " + relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: symbols);
            var mainRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetCompilationUnitRoot();
            var decomposedDir = Path.Combine(
                Path.GetDirectoryName(fullPath) ?? string.Empty,
                "Decomposed",
                Path.GetFileNameWithoutExtension(fullPath));
            var partPaths = Directory.Exists(decomposedDir)
                ? Directory.GetFiles(decomposedDir, "*.cs").OrderBy(p => p, StringComparer.Ordinal).ToArray()
                : Directory.GetFiles(
                    Path.GetDirectoryName(fullPath) ?? string.Empty,
                    Path.GetFileNameWithoutExtension(fullPath) + ".*.cs",
                    SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            if (partPaths.Length == 0)
                return mainRoot;

            var parts = partPaths
                .Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p), options, path: p).GetCompilationUnitRoot())
                .ToArray();
            var usings = mainRoot.Usings.AddRange(parts.SelectMany(p => p.Usings));
            var members = mainRoot.Members.AddRange(parts.SelectMany(p => p.Members));
            return SyntaxFactory.CompilationUnit(mainRoot.Externs, usings, mainRoot.AttributeLists, members);
        }
    }
}
