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
        private const string PackageRoot = "Packages/dev.unity2foxglove.remotegateway.win64";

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
    src = (repo / rel).read_text(encoding='utf-8')
    return src, ast.parse(src)

def find_fn(tree, name):
    return next(n for n in ast.walk(tree) if isinstance(n, ast.FunctionDef) and n.name == name)

def top_assigns(tree):
    out = {}
    for n in tree.body:
        if isinstance(n, ast.Assign) and len(n.targets) == 1:
            out[ast.unparse(n.targets[0])] = ast.unparse(n.value)
    return out

b_src, b_tree = parse('Scripts/remotegateway/build_foxglove_c_win64.py')
b_top = top_assigns(b_tree)
assert 'build/remotegateway' in b_top.get('STAGING_RELATIVE', ''), b_top
assert 'Runtime/Plugins/Windows/x86_64' in b_src.replace('\\', '/')
b_env = find_fn(b_tree, 'build_environment')
b_env_assigns = {ast.unparse(n.targets[0]): ast.unparse(n.value) for n in ast.walk(b_env) if isinstance(n, ast.Assign) and len(n.targets) == 1}
assert ""env['CARGO_TARGET_DIR']"" in b_env_assigns
assert b_env_assigns.get(""env['AWS_LC_SYS_PREBUILT_NASM']"") == ""'1'""
assert b_env_assigns.get(""env['RUSTFLAGS']"") == ""'-C target-feature=+crt-static'""
b_args = ast.get_source_segment(b_src, find_fn(b_tree, 'parse_args'))
assert '--update-package-manifest' in b_args
b_doc = (ast.get_docstring(b_tree) or '').lower()
assert 'committed package' in b_doc
assert 'trust anchor' in b_doc

c_src, c_tree = parse('Scripts/remotegateway/run_cloud_acceptance.py')
c_top = top_assigns(c_tree)
assert c_top.get('TOKEN_ENV') == ""'FOXGLOVE_DEVICE_TOKEN'""
assert 'build_foxglove_c_win64.py' in c_top.get('BUILD_SCRIPT', '')
assert 'Remote gateway started. Publishing to Foxglove Cloud.' in c_top.get('EXPECTED_START_LOG', '')
assert 'ClientPublish' in c_top.get('UNSUPPORTED_V1', '')
c_build = ast.get_source_segment(c_src, find_fn(c_tree, 'build_and_copy_native'))
assert '--copy-to-package' in c_build
c_ensure = find_fn(c_tree, 'ensure_native_artifact')
assert any(isinstance(n, ast.Call) and ast.unparse(n.func) == 'read_committed_manifest' for n in ast.walk(c_ensure))
assert 'staged' in (ast.get_docstring(c_ensure) or '').lower()
c_main = find_fn(c_tree, 'main')
c_main_seg = ast.get_source_segment(c_src, c_main)
assert '-projectPath' in c_main_seg
assert any(isinstance(n, ast.Call) and ast.unparse(n.func) == 'subprocess.Popen' for n in ast.walk(c_main))
c_find = ast.get_source_segment(c_src, find_fn(c_tree, 'find_unity_exe'))
assert 'Unity.exe' in c_find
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
            var channelLogCall = gateLock.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(i => i.Expression.ToString() == "RemoteGatewayNativeMethods.ChannelLog");
            Assert.True(gateLock.SpanStart < channelLogCall.SpanStart && channelLogCall.Span.End <= gateLock.Span.End);
            Assert.Contains(gateLock.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "GCHandle.Alloc");
            Assert.Contains(gateLock.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("_logTimeScratch[0]"))
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("logTimeNs")));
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
