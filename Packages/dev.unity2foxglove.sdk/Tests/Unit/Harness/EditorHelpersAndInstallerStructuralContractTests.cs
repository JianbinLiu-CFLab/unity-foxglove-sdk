// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, JSON, and XML structural contracts for Phase 163-26 editor native helpers, certificates, settings, and installers.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class EditorHelpersAndInstallerStructuralContractTests
    {
        private const string BuilderCiTestPath = "Scripts/smoke/ros2/regression_checks/test_r2fu_builder_and_ci_contracts.py";
        private const string BuilderCiTestModule = "Scripts.smoke.ros2.regression_checks.test_r2fu_builder_and_ci_contracts";
        private const string BuilderCiTestSha256 = "8336839b0f2488715b4863ab09bed41e15ade2347fc89e4ad4f95413c7e8d1fc";

        private static readonly string[] ZenohSymbols = { "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR", "UNITY_EDITOR_WIN" };

        [Fact]
        public void Phase163_26EditorHelpersAndInstallersContracts()
        {
            var certGen = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs");
            AssertConstString(certGen, "RelativeCertificateDirectory", "UserSettings/Unity2Foxglove/Certificates");
            Assert.Contains(certGen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Path.Combine"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "ProjectRoot"
                     && i.ArgumentList.Arguments[1].ToString() == "RelativeCertificateDirectory");
            AssertInvokedMethodWithArg(certGen, "TryDelete", "keyPath");
            AssertInvokedMethodWithArg(certGen, "TryDelete", "configPath");

            var gitignorePath = Path.Combine(TestSources.RepoRoot, ".gitignore");
            Assert.Contains(File.ReadAllLines(gitignorePath), line => line.Replace('\\', '/').Trim().EndsWith("UserSettings/", StringComparison.Ordinal));

            var manifest = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryManifest.cs");
            var installer = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");
            var verifier = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Shared/OpenH264/OpenH264ArtifactHashVerifier.cs");
            var location = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264InstallLocation.cs");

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

            var setup = ParseCSharp("Unity2Foxglove/Assets/Editor/Phase162LocalZenohPlaySetup.cs", ZenohSymbols);
            var autoCfg = GetMethod(setup, "AutoConfigureFromCommandLine");
            var tryCfg = GetMethod(setup, "TryConfigureAndPlay");
            Assert.Contains(autoCfg.AttributeLists.SelectMany(al => al.Attributes),
                a => a.Name.ToString() == "InitializeOnLoadMethod");
            var commandLineDecl = Assert.Single(autoCfg.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "commandLine");
            var commandLineInit = Assert.IsType<InvocationExpressionSyntax>(commandLineDecl.Initializer?.Value);
            Assert.Equal("string.Join", commandLineInit.Expression.ToString());
            Assert.Contains(commandLineInit.ArgumentList.Arguments,
                a => a.Expression.ToString() == "Environment.GetCommandLineArgs()");
            var cmdGuard = Assert.Single(autoCfg.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is PrefixUnaryExpressionSyntax notExpr
                     && notExpr.IsKind(SyntaxKind.LogicalNotExpression)
                     && notExpr.Operand is InvocationExpressionSyntax containsCall
                     && containsCall.Expression is MemberAccessExpressionSyntax ma
                     && ma.Expression.ToString() == "commandLine"
                     && ma.Name.Identifier.ValueText == "Contains"
                     && containsCall.ArgumentList.Arguments.Count == 2
                     && containsCall.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax tokenLit
                     && tokenLit.IsKind(SyntaxKind.StringLiteralExpression)
                     && tokenLit.Token.ValueText == "Phase162LocalZenohPlaySetup.ConfigureAndPlay"
                     && containsCall.ArgumentList.Arguments[1].Expression.ToString() == "StringComparison.Ordinal");
            Assert.True(
                cmdGuard.Statement is ReturnStatementSyntax
                || (cmdGuard.Statement is BlockSyntax guardBlock
                    && guardBlock.Statements.Count == 1
                    && guardBlock.Statements[0] is ReturnStatementSyntax),
                "AutoConfigureFromCommandLine must return immediately when the explicit command-line token is absent.");
            var autoExitCall = autoCfg.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "SessionState.SetBool"
                            && i.ArgumentList.Arguments.Count == 2
                            && i.ArgumentList.Arguments[0].ToString() == "AutoExitKey");
            var configureCall = autoCfg.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => IsInvokedMethodName(i.Expression, "ConfigureAndPlay"));
            Assert.True(cmdGuard.Span.End < autoExitCall.SpanStart);
            Assert.True(cmdGuard.Span.End < configureCall.SpanStart);
            Assert.Contains(setup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SessionState.GetBool"
                     && i.ArgumentList.Arguments[0].ToString() == "PlayRequestedKey"
                     && i.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(setup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SessionState.SetBool"
                     && i.ArgumentList.Arguments[0].ToString() == "PlayRequestedKey"
                     && i.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            AssertGenericInvocation(setup, "GetComponent", "FoxRunRos2TransportProvider");
            AssertGenericInvocation(setup, "AddComponent", "FoxRunRos2TransportProvider");
            AssertInvokedMethod(setup, "ConfigureFoxRunTransports");
            AssertMemberAccess(setup, "FoxRunRos2TransportProvider.IdValue");
            Assert.DoesNotContain(setup.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "_ros2NativeEnabled");
            AssertInvokedMethod(setup, "CaptureEnvironmentBeforeOverride");
            AssertInvokedMethod(setup, "RestoreEnvironmentAfterOverride");
            AssertInvokedMethodWithArg(setup, "RestoreEnvironmentVariable", "\"ROS_DOMAIN_ID\"");
            AssertInvokedMethodWithArg(setup, "RestoreEnvironmentVariable", "\"RMW_IMPLEMENTATION\"");
            AssertInvokedMethod(setup, "SetConfigValue", receiver: "EditorUserSettings");
            AssertIdentifierToken(setup, "PreviousCommunicationModeKey");
            AssertHasStringLiteralContaining(setup, "for Phase162 Lyrical Zenoh acceptance");
            AssertHasStringLiteralContaining(setup, "configure PointCloud2 Native output");
            AssertHasStringLiteralContaining(setup, "configure FoxgloveManager output mode");
            Assert.Contains(tryCfg.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Block.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => IsInvokedMethodName(i.Expression, "RestoreEnvironmentAfterOverride"))
                     && c.Block.DescendantNodes().OfType<ThrowStatementSyntax>().Any(t => t.Expression == null));

            var settingsPath = Path.Combine(TestSources.RepoRoot, "Unity2Foxglove/ProjectSettings/Unity2FoxgloveRos2ForUnitySettings.json".Replace('/', Path.DirectorySeparatorChar));
            var settingsJson = JObject.Parse(File.ReadAllText(settingsPath));
            Assert.True(settingsJson.ContainsKey("activeRuntimePackage"));
            foreach (var strVal in settingsJson.Descendants().OfType<JValue>().Where(v => v.Type == JTokenType.String).Select(v => (string)v))
            {
                Assert.DoesNotContain("C:\\", strVal, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("D:\\", strVal, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("/Users/", strVal, StringComparison.Ordinal);
                Assert.DoesNotContain("/home/", strVal, StringComparison.Ordinal);
            }

            AssertProcessTimeoutGuard("Packages/dev.unity2foxglove.sdk/Editor/Shared/Process/FoxgloveEditorProcessRunner.cs", "Math.Max(1, timeoutMs)");
            AssertProcessTimeoutGuard("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264ExecutableCheck.cs", "Math.Max(500, timeoutMs)");

            var diagnostics = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");
            AssertInvokedMethod(diagnostics, "GetTransportStatsForRepaint");
            Assert.Contains(diagnostics.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "EditorGUILayout.LongField"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax labelLit
                     && labelLit.IsKind(SyntaxKind.StringLiteralExpression)
                     && labelLit.Token.ValueText == "Queued Bytes"
                     && i.ArgumentList.Arguments[1].Expression.ToString() == "stats.TotalQueuedBytes");
            AssertInvokedMethod(diagnostics, "LabelField", receiver: "EditorGUILayout");
            AssertNoInvokedMethod(diagnostics, "Format", receiver: "string");

            var editorDir = Path.Combine(TestSources.RepoRoot, "Packages/dev.unity2foxglove.sdk/Editor/Manager".Replace('/', Path.DirectorySeparatorChar));
            var hasStatsSnapshot = Directory.GetFiles(editorDir, "FoxgloveManagerEditor*.cs")
                .Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p)).GetCompilationUnitRoot())
                .Any(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(i => i.Expression.ToString() == "manager.GetTransportStatsSnapshot"));
            Assert.True(hasStatsSnapshot, "FoxgloveManagerEditor sources must invoke manager.GetTransportStatsSnapshot().");

            var buildRoot = ParseCSharp("Unity2Foxglove/Assets/Editor/FoxgloveBuild.cs");
            var buildMethod = GetMethod(buildRoot, "BuildIl2Cpp");
            var prevBackendDecl = Assert.Single(buildMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "previousScriptingBackend"
                     && v.Initializer?.Value is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "PlayerSettings.GetScriptingBackend"
                     && inv.ArgumentList.Arguments.Count == 1
                     && inv.ArgumentList.Arguments[0].Expression.ToString() == "namedTarget");
            var prevStrippingDecl = Assert.Single(buildMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "previousManagedStrippingLevel"
                     && v.Initializer?.Value is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "PlayerSettings.GetManagedStrippingLevel"
                     && inv.ArgumentList.Arguments.Count == 1
                     && inv.ArgumentList.Arguments[0].Expression.ToString() == "namedTarget");
            var finallyBlock = Assert.Single(buildMethod.DescendantNodes().OfType<TryStatementSyntax>(),
                t => t.Finally != null
                     && t.Finally.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(
                         i => i.Expression.ToString() == "PlayerSettings.SetScriptingBackend"
                              && i.ArgumentList.Arguments.Count == 2
                              && i.ArgumentList.Arguments[0].Expression.ToString() == "namedTarget"
                              && i.ArgumentList.Arguments[1].Expression.ToString() == "previousScriptingBackend")
                     && t.Finally.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(
                         i => i.Expression.ToString() == "PlayerSettings.SetManagedStrippingLevel"
                              && i.ArgumentList.Arguments.Count == 2
                              && i.ArgumentList.Arguments[0].Expression.ToString() == "namedTarget"
                              && i.ArgumentList.Arguments[1].Expression.ToString() == "previousManagedStrippingLevel"));
            Assert.True(prevBackendDecl.Span.End < finallyBlock.SpanStart);
            Assert.True(prevStrippingDecl.Span.End < finallyBlock.SpanStart);

            var csprojPath = Path.Combine(TestSources.RepoRoot, "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj".Replace('/', Path.DirectorySeparatorChar));
            Assert.Contains(XDocument.Load(csprojPath).Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => e.Attribute("Include")?.Value == "Phase163_26Validation.cs");

            AssertPythonRegressionPinnedAndRegistered(BuilderCiTestPath, BuilderCiTestModule, BuilderCiTestSha256);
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

        private static CompilationUnitSyntax ParseCSharp(string relativePath, params string[] symbols)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected C# file: " + relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: symbols);
            var mainRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
            var decomposedDir = Path.Combine(
                Path.GetDirectoryName(fullPath) ?? string.Empty,
                "Decomposed",
                Path.GetFileNameWithoutExtension(fullPath));
            if (!Directory.Exists(decomposedDir))
                return mainRoot;

            var parts = Directory.GetFiles(decomposedDir, "*.cs").OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p), options).GetCompilationUnitRoot())
                .ToArray();
            var usings = mainRoot.Usings.AddRange(parts.SelectMany(p => p.Usings));
            var members = mainRoot.Members.AddRange(parts.SelectMany(p => p.Members));
            return SyntaxFactory.CompilationUnit(mainRoot.Externs, usings, mainRoot.AttributeLists, members);
        }

        private static void AssertPythonRegressionPinnedAndRegistered(string relativePath, string moduleName, string expectedLfSha256)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing pinned Python regression test: " + relativePath);
            var raw = File.ReadAllBytes(fullPath);
            var normalized = new List<byte>(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n')
                    continue;
                normalized.Add(raw[i]);
            }
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized.ToArray())).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(expectedLfSha256, actual);

            var invPath = Path.Combine(TestSources.RepoRoot, "Scripts", "release", "regression_inventory.py");
            var inPortableLane = false;
            var registered = false;
            var expectedEntry = "\"" + moduleName + "\",";
            foreach (var rawLine in File.ReadAllLines(invPath))
            {
                var trimmed = rawLine.Trim();
                if (trimmed == "\"portable-regression-tooling\": (") { inPortableLane = true; continue; }
                if (!inPortableLane) continue;
                if (trimmed == "),") break;
                if (trimmed == expectedEntry) registered = true;
            }
            Assert.True(registered, $"Module {moduleName} must remain registered in portable-regression-tooling lane.");
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
            => Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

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
    }
}
