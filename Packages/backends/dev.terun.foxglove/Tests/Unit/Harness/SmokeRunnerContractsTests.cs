// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Consolidated Harness contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class SmokeRunnerContractsTests
    {
        /// <summary>
        /// Verifies the string smoke batch acceptance driver, topic/node constants,
        /// direct-mode wiring, inbound count reporting, and Python contract pin.
        /// </summary>
        [Fact]
        public void StringSmokeBatchAcceptanceContractsHold()
        {
            AssertPinnedScriptHash();

            var root = ParseSyntax(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase110StringSmokeBatchAcceptance.cs",
                EditorR2fuWinSymbols);

            AssertStringConst(root, "ScenePath", "Assets/Scenes/ManualAcceptance/Ros2ExternalAdapterAcceptance.unity");
            AssertStringConst(root, "NodeName", "unity2foxglove_phase110");
            AssertStringConst(root, "OutTopic", "/unity2foxglove/ros2forunity/string/out");
            AssertStringConst(root, "InTopic", "/unity2foxglove/ros2forunity/string/in");
            AssertStringConst(root, "DirectModeTrueToken", "DIRECT_MODE=True");
            AssertStringConst(root, "DirectModeFalseToken", "DIRECT_MODE=False");

            var directField = FindFieldVar(root, "_directMode");
            var directDecl = (FieldDeclarationSyntax)directField.Parent.Parent;
            Assert.Contains(directDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(directDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(directDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("bool", directDecl.Declaration.Type.ToString());

            var runnerCtor = root.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "BatchRunner");
            Assert.Contains(runnerCtor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_directMode"
                    && a.Right is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "ReadBool"
                    && inv.ArgumentList.Arguments.Count == 2
                    && ExtractStringLiteral(inv.ArgumentList.Arguments[0].Expression) == "UNITY2FOXGLOVE_PHASE110_STRING_SMOKE_DIRECT");

            var start = FindDeclaredMethod(root, "Start");
            Assert.Contains(start.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.Log"
                    && i.ArgumentList.Arguments.ToString().Contains("UNITY2FOXGLOVE_PHASE110_INITIAL_PATH_CLEAN=", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.ToString().Contains("!ContainsMachineRosPath(runner._initialPath)", StringComparison.Ordinal));
            Assert.Contains(start.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "ContainsMachineRosPath(runner._initialPath)");

            var configure = FindDeclaredMethod(root, "ConfigureSmoke");
            Assert.Contains(configure.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("FindFirstObjectByType<Ros2ForUnityStringPublishSample>", StringComparison.Ordinal));

            var tick = FindDeclaredMethod(root, "Tick");
            Assert.Contains(tick.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "received"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "_smoke.ReceivedCount");
            Assert.Contains(tick.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Pass"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "received");

            var pass = FindDeclaredMethod(root, "Pass");
            Assert.Contains(pass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.Log"
                    && i.ArgumentList.Arguments.ToString().Contains("UNITY2FOXGLOVE_PHASE110_STRING_SMOKE_GREEN", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.ToString().Contains("\" received=\" + received", StringComparison.Ordinal));

        }

        /// <summary>
        /// Verifies distro-neutral Phase127 smoke runtime root checks, idempotent cleanup warnings,
        /// Phase132 CameraInfo distortion arrays, and thread-safe R2FU custom publisher token reuse.
        /// </summary>
        [Fact]
        public void RealProjectSmokeAndTypedPublisherBindingContractsHold()
        {
            var p127 = ParseTree(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var p127Strings = GatherStringValues(p127);
            Assert.Contains(p127Strings, s => s.IndexOf("dev.terun.ros2.runtime.", StringComparison.Ordinal) >= 0);
            Assert.Contains(p127Strings, s => s.IndexOf("/runtime/ros2forunity", StringComparison.Ordinal) >= 0);
            var cleanedUp = FindFieldDeclarator(p127, "_cleanedUp");
            var cleanedDecl = Assert.IsType<FieldDeclarationSyntax>(cleanedUp.Parent.Parent);
            Assert.DoesNotContain(cleanedDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.NotNull(cleanedUp.Initializer);
            Assert.True(cleanedUp.Initializer.Value.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Contains(p127.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "_cleanedUp");
            Assert.True(HasCall(p127, "WarnCleanupFailure", "\"subscription\"", "ex"));

            foreach (var rel in new[]
            {
                "Packages/ros2/dev.terun.ros2.native/Samples~/ROS2 Standard Message Expansion/Ros2StandardCameraSampleSource.cs",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 Standard Message Expansion/Ros2StandardCameraSampleSource.cs",
            })
            {
                var tree = ParseTree(rel, "UNITY_5_3_OR_NEWER", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
                Assert.Contains(tree.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "D" && a.Right.ToString() == "new double[5]");
            }

            var binding = ParseTree(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2CustomPublisherBinding.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");

            var tryStart = FindMethod(binding, "TryStart");
            Assert.True(HasCall(tryStart, "_backend.Register<TEnvelope>", "_contract", "_qos"));
            Assert.Contains(tryStart.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_token" && a.Right.ToString() == "registration.Token");

            var publish = FindMethod(binding, "PublishPayload");
            Assert.True(HasCall(publish, "Volatile.Read", "ref _token"));
            Assert.True(HasCall(publish, "_backend.TryPublish", "token", "mapped"));
        }

        /// <summary>
        /// Verifies core smoke loader module and source caching, shared loader exclusion wiring in
        /// the missing-helper test, and runtime csproj inclusion.
        /// </summary>
        [Fact]
        public void CoreSmokeLoaderAndSourceCacheContractsHold()
        {
            var foundationPath = ResolveFile_S58("Scripts/smoke/test_core_smoke_scripts/foundation.py");
            var testPath = ResolveFile_S58("Scripts/smoke/test_core_smoke_scripts/phase110_fetch_tests.py");
            const string smokeCacheProbe = @"
import ast, pathlib, sys
foundation_tree = ast.parse(pathlib.Path(sys.argv[1]).read_text(encoding='utf-8'))
module_assigns = {
    (ast.unparse(n.targets[0]), ast.unparse(n.value))
    for n in foundation_tree.body
    if isinstance(n, ast.Assign) and len(n.targets) == 1
}
assert ('_MODULE_CACHE', '{}') in module_assigns, 'missing _MODULE_CACHE = {}'
assert ('_SOURCE_CACHE', '{}') in module_assigns, 'missing _SOURCE_CACHE = {}'
fns = {n.name: n for n in foundation_tree.body if isinstance(n, ast.FunctionDef)}
assert 'read_source' in fns and 'read_repo_source' in fns, 'missing read_source/read_repo_source'
loader_fn = fns['load_smoke_module']
loader_stmts = {ast.unparse(n) for n in ast.walk(loader_fn) if isinstance(n, ast.Assign)}
assert 'cached = _MODULE_CACHE.get(path)' in loader_stmts, 'missing cache lookup in load_smoke_module'
assert 'sys.modules[name] = cached' in loader_stmts, 'missing cache hit registration in load_smoke_module'
assert '_MODULE_CACHE[path] = module' in loader_stmts, 'missing cache store in load_smoke_module'

test_tree = ast.parse(pathlib.Path(sys.argv[2]).read_text(encoding='utf-8'))
target_fn = next(
    (
        n for n in ast.walk(test_tree)
        if isinstance(n, ast.FunctionDef)
        and n.name == 'test_phase110_import_does_not_exit_when_ros2_env_helper_is_missing'
    ),
    None,
)
assert target_fn is not None, 'missing test_phase110_import_does_not_exit_when_ros2_env_helper_is_missing'
calls = [
    n for n in ast.walk(target_fn)
    if isinstance(n, ast.Call)
    and isinstance(n.func, ast.Name)
    and n.func.id == 'load_smoke_module'
]
assert any(
    {kw.arg: ast.unparse(kw.value) for kw in c.keywords if kw.arg is not None}.get('include_sibling_path') == 'False'
    and {kw.arg: ast.unparse(kw.value) for kw in c.keywords if kw.arg is not None}.get('excluded_paths') == ""(SMOKE / 'ros2',)""
    for c in calls
), f'missing expected load_smoke_module exclusions inside target test function: {[ast.unparse(c) for c in calls]}'
print('OK')
";
            var (probeExit, probeOut, probeErr) = RunPythonProbe(smokeCacheProbe, foundationPath, testPath);
            Assert.True(
                probeExit == 0 && probeOut.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"Core smoke loader AST probe failed (exit={probeExit}): stdout={probeOut} stderr={probeErr}");

        }

        private const string SmokeScriptRelPath =
            "Scripts/smoke/ros2/regression_checks/test_ros2_smoke_rviz_and_bridge_script_contracts.py";

        private const string SmokeScriptSha256 =
            "5285c917315612359fa64d917b269a9e9ebb8c4b3139c06e246c6bdce9e25b67";

        private static readonly string[] EditorR2fuWinSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
        };

        private static void AssertPinnedScriptHash()
        {
            var raw = File.ReadAllBytes(ResolveRepoFile(SmokeScriptRelPath));
            var normalized = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(raw).Replace("\r\n", "\n"));
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized)).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(SmokeScriptSha256, actual);
        }

        private static void AssertStringConst(CompilationUnitSyntax root, string fieldName, string expected)
        {
            var variable = FindFieldVar(root, fieldName);
            var decl = (FieldDeclarationSyntax)variable.Parent.Parent;
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.NotNull(variable.Initializer);
            Assert.Equal(expected, ExtractStringLiteral(variable.Initializer.Value));
        }

        private static string ExtractStringLiteral(ExpressionSyntax expression)
        {
            var literal = Assert.IsType<LiteralExpressionSyntax>(expression);
            Assert.True(literal.IsKind(SyntaxKind.StringLiteralExpression));
            return literal.Token.ValueText;
        }

        private static MethodDeclarationSyntax FindDeclaredMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static VariableDeclaratorSyntax FindFieldVar(SyntaxNode root, string fieldName)
        {
            return root.DescendantNodes()
                .OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == fieldName);
        }

        private static CompilationUnitSyntax ParseSyntax(string relativePath, string[] preprocessorSymbols)
        {
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveRepoFile(relativePath)).Replace("\r\n", "\n"), options).GetCompilationUnitRoot();
        }

        private static string ResolveRepoFile(string relativePath)
        {
            return Path.Combine(FindRepoRootDirectory(), relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string FindRepoRootDirectory()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current != null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return current.FullName;
                current = current.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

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

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && (expectedArgs.Length == 0
                        || (i.ArgumentList.Arguments.Count == expectedArgs.Length
                            && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok))));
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

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile_S55(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string ResolveFile_S55(string relativePath)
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

        private static (int ExitCode, string Stdout, string Stderr) RunPythonProbe(string code, params string[] scriptPaths)
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            (int ExitCode, string Stdout, string Stderr)? lastResult = null;
            Exception lastError = null;
            foreach (var candidate in candidates)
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
                    psi.ArgumentList.Add("-I");
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add(code);
                    foreach (var path in scriptPaths)
                        psi.ArgumentList.Add(path);
                    using var proc = Process.Start(psi);
                    if (proc == null)
                        continue;
                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(30000))
                    {
                        try { proc.Kill(entireProcessTree: true); } catch { }
                        Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                        return (-1, stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty,
                            "Timed out waiting for " + candidate);
                    }

                    Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                    var stdout = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty;
                    var stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
                    if (proc.ExitCode == 9009)
                    {
                        lastResult = (proc.ExitCode, stdout, stderr);
                        continue;
                    }

                    return (proc.ExitCode, stdout, stderr);
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            if (lastResult.HasValue)
                return lastResult.Value;
            throw new InvalidOperationException("Could not launch python/python3 for structural contract probe.", lastError);
        }

        private static string ResolveFile_S58(string relativePath)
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
