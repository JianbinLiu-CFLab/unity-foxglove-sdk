// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Consolidated Sensors contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class OpenH264ProbeContractsTests
    {
        [Fact]
        public void SafeProcessHealthAndHygieneContracts()
        {
            var cert = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs");
            var openSslBackend = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Certificates/OpenSslLocalDevCertificateBackend.cs");
            var monoBackend = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Certificates/MonoSecurityLocalDevCertificateBackend.cs");
            AssertFieldExists(openSslBackend, "OpenSslToolTimeoutMs");
            AssertInvokedMethod(openSslBackend, "Run", receiver: "FoxgloveEditorProcessRunner");
            Assert.Contains(openSslBackend.DescendantNodes().OfType<InterpolatedStringTextSyntax>(),
                t => t.TextToken.ValueText.Contains("timed out after", StringComparison.Ordinal));
            AssertMemberAccess(openSslBackend, "result.Stderr");
            AssertMemberAccess(openSslBackend, "result.Stdout");
            Assert.NotNull(GetMethod(openSslBackend, "RequiresLegacyPkcs12Option"));
            AssertAssignment(openSslBackend, "Arguments", "\"version\"");
            AssertHasStringLiteralContaining(openSslBackend, " -legacy");
            Assert.NotNull(GetMethod(cert, "IsSafeDnsName"));
            AssertHasStringLiteralContaining(cert, "letters, digits, dots, or hyphens");
            Assert.NotNull(GetMethod(monoBackend, "ParametersMatch"));
            Assert.Contains(monoBackend.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "ParametersMatch")
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "method.GetParameters()", "args" }));

            var options = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeHealthOptions.cs");
            var runner = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeHealthRunner.cs");
            var cmdRunner = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Diagnostics/IRos2BridgeCommandRunner.cs");
            var probe = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeU2R2HealthProbe.cs");
            var drawer = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2Bridge/Ros2BridgeHealthDrawer.cs");
            Assert.Contains(options.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Type.ToString() == "CancellationToken" && p.Identifier.ValueText == "CancellationToken");
            AssertMemberAccess(runner, "options.CancellationToken");
            Assert.Contains(cmdRunner.DescendantNodes().OfType<ParameterSyntax>(),
                p => p.Type?.ToString() == "CancellationToken" && p.Identifier.ValueText == "cancellationToken");
            AssertIdentifierToken(cmdRunner, "WaitForExitOrCancellation");
            AssertIdentifierToken(probe, "WaitOrCancel");
            AssertHasStringLiteral(drawer, "Cancel ROS2 Bridge Check");
            Assert.Contains(drawer.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression) && a.Left.ToString() == "AssemblyReloadEvents.beforeAssemblyReload");
            Assert.Contains(drawer.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression) && a.Left.ToString() == "AssemblyReloadEvents.beforeAssemblyReload");
            AssertInvokedMethod(drawer, "CancelHealthCheck");
            AssertInvokedMethod(drawer, "RelinquishHealthCheck");
            var relinquish = GetMethod(drawer, "RelinquishHealthCheck");
            AssertLocalInitialized(relinquish, "cancellation", "_cancellation");
            AssertAssignment(relinquish, "_cancellation", "null");
            var completedIf = Assert.Single(relinquish.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "task == null || task.IsCompleted");
            AssertInvokedMethod(completedIf.Statement, "Dispose", receiver: "cancellation");
            var continueWithCall = Assert.Single(relinquish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "task.ContinueWith");
            AssertInvokedMethod(continueWithCall, "Dispose", receiver: "cancellation");
            AssertMemberAccess(continueWithCall, "TaskContinuationOptions.ExecuteSynchronously");

            var pkgCppBytes = File.ReadAllBytes(RepoFullPath("Packages/backends/dev.terun.foxglove/Editor/Native/OpenH264/openh264_probe_encoder.cpp"));
            var scriptCppBytes = File.ReadAllBytes(RepoFullPath("Scripts/native/openh264_probe/openh264_probe_encoder.cpp"));
            Assert.Equal(Sha256Hex(pkgCppBytes), Sha256Hex(scriptCppBytes));
            AssertFileContainsAll("Packages/backends/dev.terun.foxglove/Editor/Native/OpenH264/openh264_probe_encoder.cpp",
                "#include \"codec_ver.h\"",
                "WelsGetCodecVersion",
                "OPENH264_MAJOR",
                "std::numeric_limits<int>::max()",
                "ERANGE",
                "std::numeric_limits<uint32_t>::max()");
            const string headerRoot = "Packages/backends/dev.terun.foxglove/Editor/Native/OpenH264/v2.6.0/";
            var recordedHashes = MarkdownContractDocument.LoadRepositoryFile(headerRoot + "HEADER_PROVENANCE.md").TableRows
                .Where(row => !row.IsHeader && row.Cells[0].Trim('`').EndsWith(".h", StringComparison.Ordinal))
                .ToDictionary(row => row.Cells[0].Trim('`'), row => row.Cells[1].Trim('`'), StringComparer.Ordinal);
            var actualHashes = Directory.GetFiles(RepoFullPath(headerRoot + "include"), "*.h", SearchOption.AllDirectories)
                .ToDictionary(
                    path => Path.GetRelativePath(RepoFullPath(headerRoot), path).Replace('\\', '/'),
                    path => Sha256Hex(File.ReadAllBytes(path)),
                    StringComparer.Ordinal);
            Assert.NotEmpty(actualHashes);
            Assert.Equal(
                actualHashes.OrderBy(entry => entry.Key, StringComparer.Ordinal),
                recordedHashes.OrderBy(entry => entry.Key, StringComparer.Ordinal));

            var paths = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidencePaths.cs");
            var generator = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/SchemaManifest/Unity2FoxgloveSchemaManifestGenerator.cs");
            var settings = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidenceSettings.cs");
            var prefs = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2Bridge/Ros2BridgeEditorPrefs.cs");
            AssertMemberAccess(paths, "StringComparison.OrdinalIgnoreCase");
            AssertIdentifierToken(paths, "ProjectAssetsRoot");
            Assert.Contains(paths.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "normalized" && a.Right.ToString().Contains("\"Assets/\" + fullCandidate.Substring", StringComparison.Ordinal));
            var genClass = Assert.Single(generator.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "Unity2FoxgloveSchemaManifestGenerator");
            Assert.True(genClass.Modifiers.Any(SyntaxKind.InternalKeyword) && genClass.Modifiers.Any(SyntaxKind.StaticKeyword));
            AssertInvokedMethod(settings, "RecordObject", receiver: "Undo");
            AssertInvokedMethod(settings, "ApplyModifiedProperties");
            AssertNoInvokedMethod(settings, "ApplyModifiedPropertiesWithoutUndo");
            AssertFieldExists(prefs, "LegacyRos2ExecutablePathKeys");
            Assert.NotNull(GetMethod(prefs, "MigrateLegacyRos2ExecutablePath"));
            Assert.Contains(prefs.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "EditorPrefs.DeleteKey"
                     && i.ArgumentList.Arguments.Single().ToString() == "key");
        }

        private static string RepoFullPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string Sha256Hex(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static void AssertFileContainsAll(string relativePath, params string[] expected)
        {
            var content = File.ReadAllText(RepoFullPath(relativePath));
            foreach (var needle in expected)
                Assert.Contains(needle, content, StringComparison.Ordinal);
        }

        private static CompilationUnitSyntax ParseCSharp(string relativePath, params string[] symbols)
        {
            var fullPath = RepoFullPath(relativePath);
            Assert.True(File.Exists(fullPath), "Missing C# file: " + relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: symbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
            => Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static void AssertFieldExists(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

        private static void AssertLocalInitialized(SyntaxNode root, string name, string initText)
            => Assert.Contains(root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == name && v.Initializer?.Value.ToString() == initText);

        private static void AssertAssignment(SyntaxNode root, string left, string right)
            => Assert.Contains(root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Left.ToString() == left && a.Right.ToString() == right);

        private static void AssertInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertNoInvokedMethod(SyntaxNode root, string methodName)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName));

        private static void AssertMemberAccess(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == expected);

        private static void AssertIdentifierToken(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertHasStringLiteral(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == expected);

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
