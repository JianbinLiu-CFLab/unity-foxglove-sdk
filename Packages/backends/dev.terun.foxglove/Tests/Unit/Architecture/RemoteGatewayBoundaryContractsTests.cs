// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Architecture
// Purpose: JSON, isolated Python AST, and Roslyn AST contracts for RemoteGateway optional package boundaries.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    /// <summary>
    /// Verifies structural contracts for RemoteGateway asmdef boundaries, native artifact
    /// manifest fields, build/acceptance scripts, and channel registry publish locking.
    /// </summary>
    [Trait("Phase", "171")]
    [Trait("Domain", "Architecture")]
    public sealed class RemoteGatewayBoundaryContractsTests
    {
        private const string PackageRoot = "Packages/backends/dev.terun.foxglove.gateway.win64";

        /// <summary>
        /// Verifies the RemoteGateway asmdef references only core SDK on Editor and
        /// WindowsStandalone64, and the native manifest pins remote-access and crt-static.
        /// </summary>
        [Fact]
        public void RemoteGatewayAsmdefAndManifestContractsHold()
        {
            using var asmdef = JsonDocument.Parse(File.ReadAllText(ResolveFile(PackageRoot + "/Runtime/Unity.FoxgloveSDK.RemoteGateway.asmdef")));
            var aRoot = asmdef.RootElement;
            Assert.Equal("Unity.FoxgloveSDK.RemoteGateway", aRoot.GetProperty("name").GetString());
            var refs = aRoot.GetProperty("references").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Contains("Unity.FoxgloveSDK", refs);
            var platforms = aRoot.GetProperty("includePlatforms").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Contains("WindowsStandalone64", platforms);
            Assert.Contains("Editor", platforms);

            using var manifest = JsonDocument.Parse(File.ReadAllText(ResolveFile(PackageRoot + "/Runtime/Plugins/Windows/x86_64/foxglove-gateway-native-artifact.json")));
            var mRoot = manifest.RootElement;
            Assert.Contains("remote-access", mRoot.GetProperty("features").GetString(), StringComparison.Ordinal);
            Assert.Contains("crt-static", mRoot.GetProperty("rustflags").GetString(), StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies the RemoteGateway build and cloud acceptance scripts stage outputs outside
        /// Packages, preserve the committed manifest trust anchor, and inherit the token env var.
        /// </summary>
        [Fact]
        public void BuildAndCloudAcceptanceScriptsContractsHold()
        {
            const string pyProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])

def parse(rel):
    return ast.parse((repo / rel).read_text(encoding='utf-8'))

def find_fn(tree, name):
    return next(n for n in ast.walk(tree) if isinstance(n, ast.FunctionDef) and n.name == name)

def top_assign_nodes(tree):
    out = {}
    for n in tree.body:
        if isinstance(n, ast.Assign) and len(n.targets) == 1 and isinstance(n.targets[0], ast.Name):
            out[n.targets[0].id] = n.value
    return out

def const_str(node):
    return node.value if isinstance(node, ast.Constant) and isinstance(node.value, str) else None

def str_constants(node):
    return [n.value for n in ast.walk(node) if isinstance(n, ast.Constant) and isinstance(n.value, str)]

def is_call(node, name):
    return isinstance(node, ast.Call) and ast.unparse(node.func) == name

b_tree = parse('Scripts/remotegateway/build_foxglove_c_win64.py')
b_top = top_assign_nodes(b_tree)
assert 'build/remotegateway' in (const_str(b_top.get('STAGING_RELATIVE')) or ''), b_top
assert 'Runtime/Plugins/Windows/x86_64' in (const_str(b_top.get('PACKAGE_PLUGIN_RELATIVE')) or '').replace('\\', '/')
b_env = find_fn(b_tree, 'build_environment')
b_env_assigns = {ast.unparse(n.targets[0]): n.value for n in ast.walk(b_env) if isinstance(n, ast.Assign) and len(n.targets) == 1}
assert ""env['CARGO_TARGET_DIR']"" in b_env_assigns
assert const_str(b_env_assigns.get(""env['AWS_LC_SYS_PREBUILT_NASM']"")) == '1'
assert const_str(b_env_assigns.get(""env['RUSTFLAGS']"")) == '-C target-feature=+crt-static'
b_parse_args = find_fn(b_tree, 'parse_args')
assert any(
    is_call(n, 'parser.add_argument') and n.args and const_str(n.args[0]) == '--update-package-manifest'
    for n in ast.walk(b_parse_args)
)
b_doc = (ast.get_docstring(b_tree) or '').lower()
assert 'committed package' in b_doc
assert 'trust anchor' in b_doc

c_tree = parse('Scripts/remotegateway/run_cloud_acceptance.py')
c_top = top_assign_nodes(c_tree)
assert const_str(c_top.get('TOKEN_ENV')) == 'FOXGLOVE_DEVICE_TOKEN'
assert 'build_foxglove_c_win64.py' in str_constants(c_top['BUILD_SCRIPT'])
assert 'Remote gateway started. Publishing to Foxglove Cloud.' in (const_str(c_top.get('EXPECTED_START_LOG')) or '')
assert 'ClientPublish' in (const_str(c_top.get('UNSUPPORTED_V1')) or '')
c_build = find_fn(c_tree, 'build_and_copy_native')
c_sub_runs = [n for n in ast.walk(c_build) if is_call(n, 'subprocess.run')]
assert any(
    n.args
    and isinstance(n.args[0], ast.List)
    and any(const_str(e) == '--copy-to-package' for e in n.args[0].elts)
    and any(is_call(e, 'str') and len(e.args) == 1 and isinstance(e.args[0], ast.Name) and e.args[0].id == 'BUILD_SCRIPT' for e in n.args[0].elts)
    for n in c_sub_runs
)
c_ensure = find_fn(c_tree, 'ensure_native_artifact')
assert any(is_call(n, 'read_committed_manifest') for n in ast.walk(c_ensure))
assert 'staged' in (ast.get_docstring(c_ensure) or '').lower()
c_main = find_fn(c_tree, 'main')
c_cmd_assigns = [
    n.value for n in ast.walk(c_main)
    if isinstance(n, ast.Assign) and len(n.targets) == 1 and isinstance(n.targets[0], ast.Name) and n.targets[0].id == 'command'
]
assert any(
    isinstance(v, ast.BinOp) and isinstance(v.op, ast.Add) and isinstance(v.left, ast.List)
    and any(const_str(e) == '-projectPath' for e in v.left.elts)
    for v in c_cmd_assigns
)
assert any(
    is_call(n, 'subprocess.Popen') and n.args and isinstance(n.args[0], ast.Name) and n.args[0].id == 'command'
    for n in ast.walk(c_main)
)
c_find = find_fn(c_tree, 'find_unity_exe')
assert any(
    is_call(n, 'root.glob') and n.args and (const_str(n.args[0]) or '').endswith('Unity.exe')
    for n in ast.walk(c_find)
)
print('OK')
";
            var repoRoot = Path.GetDirectoryName(ResolveFile("README.md"));
            var (exitCode, stdout, stderr) = RunPythonProbe(pyProbe, repoRoot);
            Assert.True(exitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"RemoteGateway Python AST probe failed (exit={exitCode}): stdout={stdout} stderr={stderr}");
        }

        /// <summary>
        /// Verifies RemoteGatewayChannelRegistry holds _gate around pinning _logTimeScratch and
        /// calling ChannelLog, then clears the scratch slot before releasing the lock.
        /// </summary>
        [Fact]
        public void ChannelRegistryLockingContractsHold()
        {
            var root = CSharpSyntaxTree.ParseText(
                File.ReadAllText(ResolveFile(PackageRoot + "/Runtime/RemoteGatewayChannelRegistry.cs")))
                .GetCompilationUnitRoot();
            VerifyPrivateReadOnlyField(root, "_gate", "object", null);
            VerifyPrivateReadOnlyField(root, "_logTimeScratch", "ulong[]", "new ulong[1]");

            var publish = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Publish"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.InternalKeyword))
                    && m.ReturnType.ToString() == "bool");
            var gateLock = publish.DescendantNodes().OfType<LockStatementSyntax>()
                .Single(l => l.Expression.ToString() == "_gate");
            var logTimeHandleDecl = gateLock.Statement.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Initializer?.Value is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "GCHandle.Alloc"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "_logTimeScratch"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "GCHandleType.Pinned");
            var logTimeHandleName = logTimeHandleDecl.Identifier.ValueText;
            var scratchAssign = gateLock.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("_logTimeScratch[0]"))
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("logTimeNs")));
            var tryStmt = gateLock.Statement.DescendantNodes().OfType<TryStatementSyntax>()
                .Single(t => t.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(i => i.Expression.ToString() == "RemoteGatewayNativeMethods.ChannelLog"));
            var channelLogCall = tryStmt.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(i => i.Expression.ToString() == "RemoteGatewayNativeMethods.ChannelLog");
            Assert.True(scratchAssign.SpanStart < channelLogCall.SpanStart);
            Assert.True(logTimeHandleDecl.SpanStart < tryStmt.SpanStart);
            Assert.NotNull(tryStmt.Finally);
            var freeCall = tryStmt.Finally.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(i => i.Expression.ToString() == logTimeHandleName + ".Free"
                    && i.ArgumentList.Arguments.Count == 0);
            var clearScratch = tryStmt.Finally.Block.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("_logTimeScratch[0]"))
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("0UL")));
            Assert.True(freeCall.SpanStart < clearScratch.SpanStart);
            Assert.True(clearScratch.Span.End <= gateLock.Span.End);
        }

        private static void VerifyPrivateReadOnlyField(
            SyntaxNode root,
            string fieldName,
            string expectedType,
            string expectedInitializer)
        {
            var declarator = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == fieldName);
            var decl = Assert.IsType<FieldDeclarationSyntax>(declarator.Parent.Parent);
            Assert.Equal(expectedType, decl.Declaration.Type.ToString());
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            if (expectedInitializer != null)
            {
                Assert.NotNull(declarator.Initializer);
                Assert.True(SyntaxFactory.AreEquivalent(
                    declarator.Initializer.Value,
                    SyntaxFactory.ParseExpression(expectedInitializer)));
            }
        }

        private static (int ExitCode, string Stdout, string Stderr) RunPythonProbe(string script, string repoRoot)
        {
            var python = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "python" : "python3";
            var psi = new ProcessStartInfo(python)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);
            using var proc = Process.Start(psi);
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            return (proc.ExitCode, stdout, stderr);
        }

        private static string ResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }
    }
}
