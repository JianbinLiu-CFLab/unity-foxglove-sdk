// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, isolated Python AST, and C++ token contracts for health probes, frame recycling, and build scripts.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for U2R2 health probes, interlocked frame recycling,
    /// demo scale bounds, runtime validation harness counters, RemoteGateway PDB opt-in,
    /// and Draco non-finite XYZ rejection.
    /// </summary>
    [Trait("Domain", "UnityReview")]
    [Trait("Domain", "Harness")]
    public sealed class HealthRecycleAndBuildArtifactContractsTests
    {
        /// <summary>
        /// Verifies U2R2 health probe bounded waiting and request ID prefix, interlocked
        /// PackedPointCloudFrame recycling, demo scale bounds clamping, and validation counters.
        /// </summary>
        [Fact]
        public void HealthProbeRecycleAndDemoBoundsContractsHold()
        {
            var probe = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeU2R2HealthProbe.cs");
            var prefixField = probe.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == "RequestIdPrefix");
            var prefixDecl = Assert.IsType<FieldDeclarationSyntax>(prefixField.Parent.Parent);
            Assert.Contains(prefixDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(prefixDecl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("string", prefixDecl.Declaration.Type.ToString());
            Assert.Equal("u2r2-health-", Assert.IsType<LiteralExpressionSyntax>(prefixField.Initializer?.Value).Token.ValueText);
            Assert.Contains(probe.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.AddExpression)
                    && b.Left.ToString() == "RequestIdPrefix"
                    && b.Right is InvocationExpressionSyntax inv
                    && inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Expression.ToString() == "Guid.NewGuid()");
            var waitOrCancel = FindMethod(probe, "WaitOrCancel");
            Assert.Contains(waitOrCancel.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "task.Wait"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "timeoutMs"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "cancellationToken");

            var frame = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PackedPointCloudFrame.cs");
            Assert.Contains(frame.Usings, u => u.Name.ToString() == "System.Threading");
            var recycledField = frame.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == "_dataRecycled");
            var recycledDecl = Assert.IsType<FieldDeclarationSyntax>(recycledField.Parent.Parent);
            Assert.Equal("int", recycledDecl.Declaration.Type.ToString());
            Assert.Contains(recycledDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            var recycle = FindMethod(frame, "RecycleData");
            Assert.Contains(recycle.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.Exchange"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_dataRecycled"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "1");

            var mouseDrag = ParseTree("Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scripts/MouseDragCube.cs");
            Assert.Contains(mouseDrag.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Mathf.Clamp"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "FoxgloveDemoSetup.ScaleMinimum"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "FoxgloveDemoSetup.ScaleMaximum");

            var systemInfo = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/SystemInfoPublisherValidation.cs");
            Assert.Contains(systemInfo.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Phase16Validation.FindRepoRoot"
                    && i.ArgumentList.Arguments.Count == 0);
            Assert.Contains(systemInfo.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "CheckCounter"
                    && c.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && c.Modifiers.Any(m => m.IsKind(SyntaxKind.SealedKeyword)));

            var registry = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/ValidationRegistryDescriptiveNamesValidation.cs");
            Assert.Contains(registry.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                    && SyntaxFactory.AreEquivalent(
                        b,
                        SyntaxFactory.ParseExpression("cleanPurposeEntries * 100 >= registryEntries * 80")));
        }

        /// <summary>
        /// Verifies build_foxglove_c_win64.py keeps PDB opt-in and records copied artifacts,
        /// and draco_probe_encoder.cpp includes cmath and rejects non-finite XYZ values in code.
        /// </summary>
        [Fact]
        public void RemoteGatewayPdbOptInAndDracoNonFiniteContractsHold()
        {
            const string pyProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])
tree = ast.parse((repo / 'Scripts/remotegateway/build_foxglove_c_win64.py').read_text(encoding='utf-8'))

def const_str(node):
    return node.value if isinstance(node, ast.Constant) and isinstance(node.value, str) else None

top = {
    n.targets[0].id: n.value
    for n in tree.body
    if isinstance(n, ast.Assign) and len(n.targets) == 1 and isinstance(n.targets[0], ast.Name)
}
approved = top['APPROVED_ARTIFACTS']
assert isinstance(approved, ast.Tuple) and tuple(const_str(e) for e in approved.elts) == ('foxglove.dll', 'foxglove.dll.lib')
assert const_str(top['PDB_ARTIFACT']) == 'foxglove.pdb'

fns = {n.name: n for n in tree.body if isinstance(n, ast.FunctionDef)}
sel = fns['selected_artifacts']
assert len(sel.args.args) == 1 and sel.args.args[0].arg == 'include_pdb'
assert sel.args.args[0].annotation is not None and ast.unparse(sel.args.args[0].annotation) == 'bool'

parse_args = fns['parse_args']
assert any(
    isinstance(n, ast.Call) and ast.unparse(n.func) == 'parser.add_argument'
    and n.args and const_str(n.args[0]) == '--include-pdb'
    for n in ast.walk(parse_args)
)

write_manifest = fns['write_manifest']
assert any(
    isinstance(d, ast.Dict)
    and any(const_str(k) == 'artifacts' and isinstance(v, ast.Name) and v.id == 'artifacts'
            for k, v in zip(d.keys, d.values))
    for d in ast.walk(write_manifest)
)
print('OK')
";
            var repoRoot = Path.GetDirectoryName(ResolveFile("README.md"));
            var (exitCode, stdout, stderr) = RunPythonProbe(pyProbe, repoRoot);
            Assert.True(exitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"RemoteGateway PDB opt-in probe failed (exit={exitCode}): stdout={stdout} stderr={stderr}");

            var cppSource = File.ReadAllText(ResolveFile("Scripts/native/draco_probe/draco_probe_encoder.cpp"));
            var (tokens, strings, directives) = LexCpp(cppSource);
            Assert.Contains(directives, d => d == "#include <cmath>");
            var expectedSequence = new[] { "std", "::", "isfinite", "(", "xyz", "[", "i", "]", ")" };
            Assert.True(ContainsTokenSequence(tokens, expectedSequence),
                "Missing std::isfinite(xyz[i]) token sequence in draco_probe_encoder.cpp");
            Assert.Contains(strings, s => s.Contains("non-finite XYZ value", StringComparison.Ordinal));
        }

        private static bool ContainsTokenSequence(IReadOnlyList<string> tokens, IReadOnlyList<string> sequence)
        {
            for (var i = 0; i <= tokens.Count - sequence.Count; i++)
            {
                var matched = true;
                for (var j = 0; j < sequence.Count; j++)
                {
                    if (!string.Equals(tokens[i + j], sequence[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }

                if (matched)
                    return true;
            }

            return false;
        }

        private static (List<string> Tokens, List<string> Strings, List<string> Directives) LexCpp(string source)
        {
            var tokens = new List<string>();
            var strings = new List<string>();
            var directives = new List<string>();
            var i = 0;
            var atLineStart = true;
            while (i < source.Length)
            {
                var ch = source[i];
                if (ch == '\r' || ch == '\n')
                {
                    atLineStart = true;
                    i++;
                    continue;
                }
                if (char.IsWhiteSpace(ch))
                {
                    i++;
                    continue;
                }
                if (ch == '/' && i + 1 < source.Length && source[i + 1] == '/')
                {
                    i += 2;
                    while (i < source.Length && source[i] != '\n')
                        i++;
                    continue;
                }
                if (ch == '/' && i + 1 < source.Length && source[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/'))
                        i++;
                    i = Math.Min(i + 2, source.Length);
                    continue;
                }
                if (atLineStart && ch == '#')
                {
                    var start = i;
                    while (i < source.Length && source[i] != '\r' && source[i] != '\n')
                        i++;
                    directives.Add(source.Substring(start, i - start).Trim());
                    atLineStart = false;
                    continue;
                }
                atLineStart = false;
                if (ch == '"')
                {
                    i++;
                    var sb = new StringBuilder();
                    while (i < source.Length && source[i] != '"')
                    {
                        if (source[i] == '\\' && i + 1 < source.Length)
                        {
                            sb.Append(source[i + 1]);
                            i += 2;
                        }
                        else
                        {
                            sb.Append(source[i++]);
                        }
                    }
                    if (i < source.Length)
                        i++;
                    strings.Add(sb.ToString());
                    continue;
                }
                if (ch == ':' && i + 1 < source.Length && source[i + 1] == ':')
                {
                    tokens.Add("::");
                    i += 2;
                    continue;
                }
                if (char.IsLetter(ch) || ch == '_')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_'))
                        i++;
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                tokens.Add(ch.ToString());
                i++;
            }

            return (tokens, strings, directives);
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath)
        {
            var text = File.ReadAllText(ResolveFile(relativePath));
            return CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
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
