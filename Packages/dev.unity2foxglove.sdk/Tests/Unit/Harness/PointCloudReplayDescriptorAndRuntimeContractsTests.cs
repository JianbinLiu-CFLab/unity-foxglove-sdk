// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, isolated Python AST, and csproj XML contracts for Phase 173-093 review regressions.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts covering Phase 173-093 regression guards across runtime,
    /// editor, descriptor reader, smoke script, naming validation, and runtime selection files.
    /// </summary>
    [Trait("Phase", "173-093")]
    [Trait("Domain", "Review")]
    public sealed class PointCloudReplayDescriptorAndRuntimeContractsTests
    {
        /// <summary>
        /// Verifies point cloud smoke buffer reuse, manager client-label caching, JSON catch
        /// narrowing, replay trace subsystem reset, and protected OpenH264 install roots.
        /// </summary>
        [Fact]
        public void PointCloudManagerReplayAndOpenH264ContractsHold()
        {
            var pcSource = ParseTree("Unity2Foxglove/Assets/Scripts/PointCloud/PointCloudSmokeSource.cs");
            var bufField = pcSource.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == "_frameBuffers");
            var bufDecl = Assert.IsType<FieldDeclarationSyntax>(bufField.Parent.Parent);
            Assert.Equal("PointCloudFrame[]", bufDecl.Declaration.Type.ToString());
            Assert.Contains(bufDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(bufDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            var buildFrame = FindMethod(pcSource, "BuildFrame");
            Assert.Contains(buildFrame.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "frame.Points.Clear" && i.ArgumentList.Arguments.Count == 0);
            Assert.Contains(buildFrame.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "frame.Points.Capacity");

            var diag = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");
            Assert.Contains(diag.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables),
                v => v.Identifier.ValueText == "_transportClientLabelCache");
            FindMethod(diag, "GetTransportClientLabel");
            var drawTransport = FindMethod(diag, "DrawTransportHealth");
            Assert.Contains(drawTransport.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "GetTransportClientLabel"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "c");

            var replayBehavior = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayChannelBehavior.cs");
            Assert.Contains(replayBehavior.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Declaration?.Type.ToString() == "JsonException");

            var trace = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/FoxgloveReplayTrace.cs", "UNITY_5_3_OR_NEWER");
            Assert.Contains(trace.DescendantTrivia(descendIntoTrivia: true)
                .Select(t => t.GetStructure()).OfType<IfDirectiveTriviaSyntax>(),
                d => SyntaxFactory.AreEquivalent(d.Condition, SyntaxFactory.ParseExpression("UNITY_5_3_OR_NEWER")));
            var reset = FindMethod(trace, "ResetForSubsystemRegistration");
            Assert.Contains(reset.AttributeLists.SelectMany(a => a.Attributes),
                a => (a.Name.ToString() == "RuntimeInitializeOnLoadMethod"
                        || a.Name.ToString() == "UnityEngine.RuntimeInitializeOnLoadMethod")
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Count == 1
                    && a.ArgumentList.Arguments[0].Expression.ToString() == "UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration");
            Assert.Contains(reset.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("Volatile.Write(ref _enabled, 0)")));
            Assert.Contains(reset.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("Interlocked.Exchange(ref _ordinal, 0)")));
            Assert.Contains(reset.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("Interlocked.Exchange(ref _lines, 0)")));

            var installLoc = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264InstallLocation.cs");
            var memberTexts = installLoc.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Select(m => m.ToString()).ToArray();
            foreach (var expected in new[]
            {
                "Environment.SpecialFolder.Windows",
                "Environment.SpecialFolder.System",
                "Environment.SpecialFolder.SystemX86",
                "Environment.SpecialFolder.CommonApplicationData",
                "EditorApplication.applicationPath",
            })
            {
                Assert.Contains(memberTexts, m => m == expected);
            }
        }

        /// <summary>
        /// Verifies FoxRun descriptor JSON type guards, smoke stdout forwarding, shared source
        /// helper wiring, and multiple-runtime selection diagnostics.
        /// </summary>
        [Fact]
        public void DescriptorSmokeNamingAndRuntimeSelectionContractsHold()
        {
            var reader = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxRunGenerationDescriptorJsonReader.cs");
            Assert.Contains(reader.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.AsExpression)
                    && SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("typeToken as JObject")));
            Assert.Contains(reader.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.AsExpression)
                    && SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("memberToken as JObject")));
            var readerLiterals = GatherStringLiterals(reader);
            Assert.Contains(readerLiterals, s => s == "FoxRun generation descriptor 'types' entries must be JSON objects.");
            Assert.Contains(readerLiterals, s => s == "FoxRun generation descriptor 'members' entries must be JSON objects.");

            const string pyProbe = @"
import ast, pathlib, sys
src = (pathlib.Path(sys.argv[1]) / 'Scripts/smoke/mcap/ros2_cdr_mcap_inspect.py').read_text(encoding='utf-8')
tree = ast.parse(src)
fn = next(n for n in ast.walk(tree) if isinstance(n, ast.FunctionDef) and n.name == 'run_dotnet')
if_node = next(n for n in fn.body if isinstance(n, ast.If) and ast.unparse(n.test) == 'result.stdout')
assert any(
    isinstance(c, ast.Call)
    and ast.unparse(c) == ""print(result.stdout, file=sys.stderr if result.returncode != EXIT_SUCCESS else sys.stdout, end='')""
    for stmt in if_node.body
    for c in ast.walk(stmt)
)
assert any(
    isinstance(c, ast.Call)
    and ast.unparse(c.func) == 'print'
    and any(kw.arg == 'file' and ast.unparse(kw.value) == 'sys.stderr' for kw in c.keywords)
    for c in ast.walk(fn)
)
print('OK')
";
            var repoRoot = Path.GetDirectoryName(ResolveFile("README.md"));
            var (exitCode, stdout, stderr) = RunPythonProbe(pyProbe, repoRoot);
            Assert.True(exitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"MCAP inspect Python AST probe failed (exit={exitCode}): stdout={stdout} stderr={stderr}");

            var naming = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/ValidationNamingGuardsValidation.cs");
            Assert.Contains(naming.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PhaseValidationSourceHelpers.ReadRequiredRepoText");

            var repoReaders = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/PhaseValidationSourceHelpers/RepositoryReaders.cs");
            FindMethod(repoReaders, "FindRequiredRepoRoot");

            var locator = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/TestRepoRootLocator.cs");
            Assert.Contains(GatherStringLiterals(locator), s => s == "Unity2Foxglove");
            Assert.Contains(locator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Path.Combine"
                    && i.ArgumentList.Arguments.Count == 4
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "\"Packages\""
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "\"dev.unity2foxglove.sdk\""
                    && i.ArgumentList.Arguments[3].Expression.ToString() == "\"package.json\"");

            var csproj = XDocument.Load(ResolveFile("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.Contains(csproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => (string)e.Attribute("Include") == "TestRepoRootLocator.cs");

            var selection = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs", "UNITY_EDITOR");
            Assert.Contains(selection.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanExpression)
                    && SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("activePackages.Length > 1")));
            Assert.Contains(GatherStringLiterals(selection),
                s => s.Contains("Multiple ROS2 For Unity runtime packages are resolved in the Unity manifest", StringComparison.Ordinal));

            var sessionComm = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Editor/Decomposed/Ros2ForUnityRuntimeSelection/SessionAndCommunication.cs", "UNITY_EDITOR");
            FindMethod(sessionComm, "BindActiveRuntimeForPlayMode");
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static string[] GatherStringLiterals(SyntaxNode root)
        {
            return root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();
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

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var text = File.ReadAllText(ResolveFile(relativePath));
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(text, options).GetCompilationUnitRoot();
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
