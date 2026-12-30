// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class ReviewGuardsAndWorkflowContractsTests
    {
        private static readonly string ReviewWorkflowRepoRoot = ReviewWorkflowFindRepoRoot();

        [Fact]
        public void ReviewMetaLayoutLyricalAndProcessContractsHold()
        {
            var metaLines = ReviewWorkflowReadText("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/Rgb24ToNv12Converter.cs.meta")
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            var topYaml = ReviewWorkflowParseTopYaml(metaLines);
            Assert.Equal("640722833a8543f8b17e6094047f29c0", topYaml["guid"]);
            var monoImporter = ReviewWorkflowParseChildYaml(metaLines, "MonoImporter");
            Assert.Equal("2", monoImporter["serializedVersion"]);
            Assert.Equal("0", monoImporter["executionOrder"]);

            var layoutRoot = ReviewWorkflowParse("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanLayout.cs");
            var buildLayout = layoutRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Build");
            var buildDoc = string.Join("\n", buildLayout.GetLeadingTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                .Select(t => t.ToFullString()));
            Assert.True(buildDoc.IndexOf("non-null layout", StringComparison.Ordinal) >= 0);
            var nullBranch = buildLayout.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(i => i.Condition.ToString() == "scanPattern == null");
            var nullReturn = nullBranch.DescendantNodes().OfType<ReturnStatementSyntax>().Single();
            var nullCreation = Assert.IsType<ObjectCreationExpressionSyntax>(nullReturn.Expression);
            Assert.Equal("VirtualLidarScanLayout", nullCreation.Type.ToString());
            Assert.NotNull(nullCreation.ArgumentList);
            var creationArgs = nullCreation.ArgumentList.Arguments.Select(a => a.ToString()).ToArray();
            Assert.True(creationArgs.Contains("Array.Empty<int>()", StringComparer.Ordinal));
            Assert.True(creationArgs.Contains("Array.Empty<int[]>()", StringComparer.Ordinal));

            ReviewWorkflowRunPythonProbe(@"
import ast
from pathlib import Path

root = Path(r'''" + ReviewWorkflowRepoRoot + @"''')
impl = ast.parse((root / 'Scripts/ros2forunity/windows/lyrical/validate_r2fu_runtime_package/implementation_lyrical.py').read_text(encoding='utf-8'))
run_checks = next((n for n in ast.walk(impl) if isinstance(n, ast.FunctionDef) and n.name == 'run_checks'), None)
if run_checks is None:
    raise AssertionError('run_checks missing')
has_deps_call = any(
    isinstance(n, ast.Call)
    and isinstance(n.func, ast.Name) and n.func.id == 'check_managed_deps_consistency'
    and len(n.args) == 1 and isinstance(n.args[0], ast.Name) and n.args[0].id == 'results'
    for n in ast.walk(run_checks)
)
if not has_deps_call:
    raise AssertionError('run_checks does not call check_managed_deps_consistency(results)')

foundation = ast.parse((root / 'Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package/foundation.py').read_text(encoding='utf-8'))
loader_fn = next((n for n in ast.walk(foundation) if isinstance(n, ast.FunctionDef) and n.name == 'load_validator_module'), None)
if loader_fn is None:
    raise AssertionError('load_validator_module missing')
has_none_guard = any(
    isinstance(n, ast.If) and isinstance(n.test, ast.Compare)
    and isinstance(n.test.left, ast.Attribute) and isinstance(n.test.left.value, ast.Name)
    and n.test.left.value.id == 'spec' and n.test.left.attr == 'loader'
    and len(n.test.ops) == 1 and isinstance(n.test.ops[0], ast.Is)
    and len(n.test.comparators) == 1 and isinstance(n.test.comparators[0], ast.Constant) and n.test.comparators[0].value is None
    for n in ast.walk(loader_fn)
)
if not has_none_guard:
    raise AssertionError('load_validator_module lacks if spec.loader is None:')

layout_tests = ast.parse((root / 'Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package/layout_metadata_tests.py').read_text(encoding='utf-8'))
has_manifest_assign = any(
    isinstance(n, ast.Assign)
    and len(n.targets) == 1 and ast.unparse(n.targets[0]) == 'self.validator.MANIFEST'
    and ast.unparse(n.value) == 'manifest'
    for n in ast.walk(layout_tests)
)
if not has_manifest_assign:
    raise AssertionError('self.validator.MANIFEST = manifest missing')
if not any(isinstance(n, ast.FunctionDef) and n.name == 'test_managed_deps_reject_spurious_service_msgs_for_visualization_packets' for n in ast.walk(layout_tests)):
    raise AssertionError('test_managed_deps_reject_spurious_service_msgs_for_visualization_packets missing')
print('OK')
");

            var procRoot = ReviewWorkflowParse("Packages/backends/dev.terun.foxglove/Editor/Shared/Process/FoxgloveEditorProcessRunner.cs");
            var killField = procRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "KillProcessTreeMethod"));
            Assert.Equal("MethodInfo", killField.Declaration.Type.ToString());
            Assert.True(procRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "KillProcessTreeMethod.Invoke"
                && inv.ArgumentList.Arguments.Count == 2
                && inv.ArgumentList.Arguments[0].ToString() == "process"
                && inv.ArgumentList.Arguments[1].ToString() == "new object[] { true }"));
            Assert.True(ReviewWorkflowHasLogWarningPrefix(procRoot, "Failed to drain process output streams"));
            Assert.True(ReviewWorkflowHasLogWarningPrefix(procRoot, "Failed to kill timed-out process"));

            var emitterComments = string.Join("\n", ReviewWorkflowParse("Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/TopicMetadataEmitter.cs")
                .DescendantTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToFullString()));
            Assert.True(emitterComments.IndexOf("Process-lifetime generator helper", StringComparison.Ordinal) >= 0);
            Assert.True(emitterComments.IndexOf("Unity profiles that do not expose the newer SHA256.HashData API", StringComparison.Ordinal) >= 0);
        }

        [Fact]
        public void PublisherCachingInspectorPerformanceAndIdentityContractsHold()
        {
            var protoPubRoot = ReviewWorkflowParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/ProtobufPublisher.cs");
            var schemaField = protoPubRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_cachedSchemaName"));
            Assert.True(schemaField.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Equal("string", schemaField.Declaration.Type.ToString());
            Assert.True(protoPubRoot.DescendantNodes().OfType<IfStatementSyntax>().Any(i =>
                i.Condition.ToString() == "_cachedSchemaName != null"
                && i.Statement is ReturnStatementSyntax ret
                && ret.Expression != null
                && ret.Expression.ToString() == "_cachedSchemaName"));

            var genericPubRoot = ReviewWorkflowParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisher.cs");
            Assert.True(genericPubRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_warnedMissingMsgPackPayload")));
            Assert.True(genericPubRoot.DescendantNodes().OfType<IfStatementSyntax>().Any(i =>
                i.Condition.ToString() == "!_warnedMissingMsgPackPayload"
                && i.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    inv.Expression.ToString() == "Debug.LogWarning"
                    && inv.ArgumentList.Arguments.Any(a =>
                        a.Expression is InterpolatedStringExpressionSyntax interp
                        && interp.Contents.OfType<InterpolatedStringTextSyntax>()
                            .Any(t => t.TextToken.ValueText.IndexOf("selected MsgPack encoding but did not provide a MessagePack payload", StringComparison.Ordinal) >= 0)))));

            var lidarEditorRoot = ReviewWorkflowParse("Packages/backends/dev.terun.foxglove/Editor/Sensors/VirtualLidarEditor.cs");
            foreach (var fieldName in new[]
                     {
                         "_profileSource",
                         "_metadataJson",
                         "_customPixelsPerColumn",
                         "_overrideTIl",
                         "_maxRaycastCommandsPerFixedUpdate"
                     })
            {
                Assert.True(lidarEditorRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Any(f => f.Declaration.Type.ToString() == "SerializedProperty"
                        && f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName)),
                    "Missing SerializedProperty field: " + fieldName);
            }
            var onInspectorGui = lidarEditorRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "OnInspectorGUI");
            Assert.True(onInspectorGui.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "DrawProfileSection" && inv.ArgumentList.Arguments.Count == 0));
            Assert.True(onInspectorGui.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "DrawTIlSection" && inv.ArgumentList.Arguments.Count == 0));

            var runnerRoot = ReviewWorkflowParse("Packages/backends/dev.terun.foxglove/Tests/Performance/PerformanceRunner.cs");
            Assert.True(runnerRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left.ToString() == "maxGen2Collections"
                && a.Right is ConditionalExpressionSyntax cond
                && cond.Condition.ToString() == "isFull"
                && cond.WhenTrue.ToString() == "50"
                && cond.WhenFalse.ToString() == "10"));

            var protoUtilComments = string.Join("\n", ReviewWorkflowParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/FoxgloveProtoBuilderUtil.cs")
                .DescendantTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                .Select(t => t.ToFullString()));
            Assert.True(protoUtilComments.IndexOf("Returns a fresh mutable object", StringComparison.Ordinal) >= 0);
            Assert.True(protoUtilComments.IndexOf("do not replace with a shared cached instance", StringComparison.Ordinal) >= 0);
        }

        private static bool ReviewWorkflowHasLogWarningPrefix(SyntaxNode root, string prefix)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "LogWarning"
                && inv.ArgumentList.Arguments.Count == 1
                && ReviewWorkflowStartsWithLiteral(inv.ArgumentList.Arguments[0].Expression, prefix));

        private static bool ReviewWorkflowStartsWithLiteral(ExpressionSyntax expr, string prefix)
        {
            if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
                return lit.Token.ValueText.StartsWith(prefix, StringComparison.Ordinal);
            if (expr is BinaryExpressionSyntax bin && bin.IsKind(SyntaxKind.AddExpression))
                return ReviewWorkflowStartsWithLiteral(bin.Left, prefix);
            return false;
        }

        private static Dictionary<string, string> ReviewWorkflowParseTopYaml(string[] lines)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var raw in lines)
            {
                if (raw.Length == 0 || char.IsWhiteSpace(raw[0]))
                    continue;
                var sep = raw.IndexOf(':');
                if (sep > 0)
                    dict[raw.Substring(0, sep).Trim()] = raw.Substring(sep + 1).Trim();
            }
            return dict;
        }

        private static Dictionary<string, string> ReviewWorkflowParseChildYaml(string[] lines, string section)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            var inSection = false;
            foreach (var raw in lines)
            {
                if (raw.Length == 0)
                    continue;
                if (!char.IsWhiteSpace(raw[0]))
                {
                    inSection = string.Equals(raw.Trim(), section + ":", StringComparison.Ordinal);
                    continue;
                }
                if (!inSection)
                    continue;
                var sep = raw.IndexOf(':');
                if (sep > 0)
                    dict[raw.Substring(0, sep).Trim()] = raw.Substring(sep + 1).Trim();
            }
            return dict;
        }

        private static void ReviewWorkflowRunPythonProbe(string script)
        {
            var psi = new ProcessStartInfo
            {
                FileName = ReviewWorkflowFindPython(),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            using var proc = Process.Start(psi);
            Assert.NotNull(proc);
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            Assert.True(proc.ExitCode == 0, $"Python probe failed ({proc.ExitCode}): {stderr}\n{stdout}");
            Assert.Equal("OK", stdout.Trim());
        }

        private static string ReviewWorkflowFindPython()
        {
            foreach (var candidate in new[] { "python3", "python" })
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("--version");
                    using var proc = Process.Start(psi);
                    if (proc != null && proc.WaitForExit(5000) && proc.ExitCode == 0)
                        return candidate;
                }
                catch
                {
                }
            }
            throw new FileNotFoundException("No python interpreter found on PATH.");
        }

        private static SyntaxNode ReviewWorkflowParse(string relativePath)
            => CSharpSyntaxTree.ParseText(ReviewWorkflowReadText(relativePath)).GetRoot();

        private static string ReviewWorkflowReadText(string relativePath)
        {
            var full = Path.Combine(ReviewWorkflowRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string ReviewWorkflowFindRepoRoot()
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
