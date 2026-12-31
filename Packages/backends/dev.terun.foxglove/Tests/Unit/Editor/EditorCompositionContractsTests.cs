// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Editor
// Purpose: Consolidated Editor contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Text;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Editor
{
    [Trait("Domain", "Editor")]
    public sealed class EditorCompositionContractsTests
    {
        /// <summary>
        /// Verifies Phase173-090 through Phase173-095 review negative boundaries.
        /// </summary>
        [Fact]
        public void EditorNegativeContractsHold()
        {
            var manifestSerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapOfficialManifestSerializer.cs");
            foreach (var root in manifestSerRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<BinaryExpressionSyntax>(), b =>
                    b.IsKind(SyntaxKind.GreaterThanExpression)
                    && SyntaxFactory.AreEquivalent(b.Left, SyntaxFactory.ParseExpression("seconds"))
                    && SyntaxFactory.AreEquivalent(b.Right, SyntaxFactory.ParseExpression("long.MaxValue")));
            }

            var jazzyClockRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2ScalableTimeSource.cs");
            foreach (var root in jazzyClockRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    string.Equals(f.Declaration.Type.ToString(), "Thread", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "mainThread", StringComparison.Ordinal)));
            }

            var pcDiagRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Diagnostics.cs");
            var logTiming = pcDiagRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "LogPackedPointCloudWorkerTiming"))
                .ToArray();
            Assert.NotEmpty(logTiming);
            foreach (var method in logTiming)
            {
                Assert.DoesNotContain(method.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(), arr =>
                    string.Equals(arr.Type.ElementType.ToString(), "object", StringComparison.Ordinal));
            }

            var triggerEmitterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/TriggerEmitter.cs");
            var emitApply = triggerEmitterRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "EmitApplyMethods"))
                .ToArray();
            Assert.NotEmpty(emitApply);
            foreach (var method in emitApply)
            {
                Assert.DoesNotContain(method.ParameterList.Parameters, p =>
                    p.Type != null && p.Type.DescendantNodesAndSelf().OfType<GenericNameSyntax>()
                        .Any(g => string.Equals(g.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)));
            }

            var pcSmokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/PointCloud/PointCloudSmokeSource.cs");
            var buildFrame = pcSmokeRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "BuildFrame"))
                .ToArray();
            Assert.NotEmpty(buildFrame);
            RoslynNegativeContractAssert.AssertNoObjectCreation(buildFrame, "PointCloudFrame");
            U2RevAssertNoGenericObjectCreation(buildFrame, "List", "PointCloudPoint");

            var mgrDiagRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");
            var drawTransport = mgrDiagRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "DrawTransportHealth"))
                .ToArray();
            Assert.NotEmpty(drawTransport);
            foreach (var method in drawTransport)
            {
                Assert.DoesNotContain(method.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>(), interp =>
                    interp.Contents.OfType<InterpolatedStringTextSyntax>().Any(t => string.Equals(t.TextToken.ValueText, "#", StringComparison.Ordinal))
                    && interp.Contents.OfType<InterpolationSyntax>().Any(i => string.Equals(i.Expression.ToString(), "c.ClientId", StringComparison.Ordinal)));
            }

            var replayBehRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ReplayChannelBehavior.cs");
            foreach (var root in replayBehRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<CatchClauseSyntax>(), c => c.Declaration == null);
            }

            var descReaderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/TerunGenerationDescriptorJsonReader.cs");
            foreach (var root in descReaderRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<CastExpressionSyntax>(), cast =>
                    string.Equals(cast.Type.ToString(), "JObject", StringComparison.Ordinal)
                    && string.Equals(cast.Expression.ToString(), "typeToken", StringComparison.Ordinal));
            }

            var policyEmitterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/PolicyEmitter.cs");
            foreach (var root in policyEmitterRoots)
            {
                Assert.DoesNotContain(root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken)),
                    t => Regex.IsMatch(t.ValueText, @"default:\s*return\s+true;", RegexOptions.CultureInvariant));
            }

            var scanLayoutRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanLayout.cs");
            var buildLayout = scanLayoutRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Build"))
                .ToArray();
            Assert.NotEmpty(buildLayout);
            foreach (var method in buildLayout)
            {
                Assert.DoesNotContain(method.DescendantNodes().OfType<ReturnStatementSyntax>(), ret =>
                    ret.Expression != null && SyntaxFactory.AreEquivalent(ret.Expression, SyntaxFactory.ParseExpression("default")));
            }
            foreach (var root in scanLayoutRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<BinaryExpressionSyntax>(), b =>
                    SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("column < 0 || column >= rawColumns")));
            }

            U2RevAssertLyricalValidatorTestsNoAssertSpecLoader();

            var gwControllerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/FoxgloveRemoteGatewayController.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(gwControllerRoots, "_deviceToken");

            var procRunnerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/Process/FoxgloveEditorProcessRunner.cs");
            foreach (var root in procRunnerRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<CatchClauseSyntax>(),
                    c => c.Declaration == null && c.Block.Statements.Count == 0);
            }

            var metaPath = RoslynNegativeContractAssert.ResolveRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Runtime/Transport/Common/TransportStats.cs.meta");
            var metaMap = StructuredYamlContract.ParseYamlMappingLines(File.ReadAllLines(metaPath));
            Assert.Null(metaMap.GetMapping("DefaultImporter"));
            Assert.NotNull(metaMap.GetMapping("MonoImporter"));
            Assert.NotEqual("a2b3c4d5e6f7a8b9c0d1e2f3a4b5c6d7", metaMap.GetScalar("guid"));

            var mgrPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            foreach (var root in mgrPubRoots)
            {
                Assert.DoesNotContain(root.DescendantTokens().Where(t =>
                    t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken)),
                    t => Regex.IsMatch(t.ValueText, "Ros2Bridge", RegexOptions.CultureInvariant));
            }

            var guardHelperRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Harness/R2fuGuardHelperOptimizationTests.cs");
            foreach (var root in guardHelperRoots)
            {
                var lits = root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                    .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                    .Select(l => l.Token.ValueText)
                    .ToArray();
                Assert.DoesNotContain("Unity2Foxglove.sln", lits);
                Assert.DoesNotContain(".git", lits);
            }
        }

        /// <summary>
        /// Verifies split Python facades/sections, MessagePackInputDispatchEmitter composition,
        /// FoxgloveRuntime member order, and Ros2ForUnitySubscriptionHub split methods.
        /// </summary>
        [Fact]
        public void SplitPythonAndDecomposedCsharpSourceCompositionContractsHold()
        {
            const string pyProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])

def defs_in(paths):
    funcs, classes, assigns, strs = set(), set(), set(), set()
    for p in paths:
        tree = ast.parse(p.read_text(encoding='utf-8'))
        for n in ast.walk(tree):
            if isinstance(n, ast.FunctionDef):
                funcs.add(n.name)
            elif isinstance(n, ast.ClassDef):
                classes.add(n.name)
            elif isinstance(n, ast.Name):
                assigns.add(n.id)
            elif isinstance(n, ast.Constant) and isinstance(n.value, str):
                strs.add(n.value)
    return funcs, classes, assigns, strs

cdr_f, _, _, _ = defs_in(sorted((repo / 'Scripts/schema/generate_ros2_cdr_serializers').glob('*.py')))
for fn in ('capacity_hint_for_schema', 'writer_for_field', 'generate_serializers'):
    assert fn in cdr_f, f'Missing CDR function {fn}'

_, st_c, _, _ = defs_in([repo / 'Scripts/schema/regression_checks/test_schema_tooling/schema_tests.py'])
assert 'SchemaToolingTests' in st_c

_, _, conf_n, _ = defs_in([repo / 'Scripts/mcap/conformance/run_phase121_conformance.py'] + sorted((repo / 'Scripts/mcap/conformance/run_phase121_conformance').glob('*.py')) if (repo / 'Scripts/mcap/conformance/run_phase121_conformance').exists() else [repo / 'Scripts/mcap/conformance/run_phase121_conformance.py'])
assert 'OFFICIAL_REPOSITORY_URL' in conf_n

for stem in ('phase128_rviz2_acceptance', 'phase129_pointcloud2_acceptance', 'phase130_markerarray_acceptance'):
    d = repo / 'Scripts/smoke/ros2' / stem
    paths = [repo / 'Scripts/smoke/ros2' / f'{stem}.py'] + (sorted(d.glob('*.py')) if d.exists() else [])
    _, _, names, strs = defs_in(paths)
    assert 'pixi' in names or any('pixi' in s for s in strs), f'Missing pixi in {stem}'

d131 = repo / 'Scripts/smoke/ros2/phase131_standard_visualization_acceptance'
p131 = [repo / 'Scripts/smoke/ros2/phase131_standard_visualization_acceptance.py'] + (sorted(d131.glob('*.py')) if d131.exists() else [])
assert '_ros2_windows_env' in '\n'.join(p.read_text(encoding='utf-8') for p in p131)

d_env = repo / 'Scripts/smoke/ros2/_ros2_windows_env'
env_paths = [repo / 'Scripts/smoke/ros2/_ros2_windows_env.py'] + (sorted(d_env.glob('*.py')) if d_env.exists() else [])
env_f, _, _, _ = defs_in(env_paths)
assert 'ros2_opt_bin_paths' in env_f
print('OK')
";
            P49CmpAssertPythonProbe(pyProbe, "split Python facade/section AST contract");

            var mpEmitterFacade = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/MessagePackInputDispatchEmitter.cs");
            foreach (var section in new[]
                     {
                         "MessagePackInputDispatchEmitter.Core.cs",
                         "MessagePackInputDispatchEmitter.Readers.cs",
                         "MessagePackInputDispatchEmitter.Shapes.cs",
                     })
            {
                Assert.True(File.Exists(P49CmpResolveFile(
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/Decomposed/MessagePackInputDispatchEmitter/" + section)));
            }
            var mpSectionTrees = new[]
            {
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/MessagePackInputDispatchEmitter.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/Decomposed/MessagePackInputDispatchEmitter/MessagePackInputDispatchEmitter.Core.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/Decomposed/MessagePackInputDispatchEmitter/MessagePackInputDispatchEmitter.Readers.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/Decomposed/MessagePackInputDispatchEmitter/MessagePackInputDispatchEmitter.Shapes.cs",
            }.Select(p => P49CmpParseSingle(p)).ToList();
            var mpAllLits = mpSectionTrees
                .SelectMany(t => t.DescendantTokens())
                .Where(tok => tok.IsKind(SyntaxKind.StringLiteralToken) || tok.IsKind(SyntaxKind.InterpolatedStringTextToken))
                .Select(tok => tok.ValueText)
                .ToList();
            Assert.Contains(mpAllLits, s => s.IndexOf("IFoxgloveTransactionalInputSource", StringComparison.Ordinal) >= 0);
            Assert.Contains(mpAllLits, s => s.IndexOf("FoxgloveMsgPackReader", StringComparison.Ordinal) >= 0);

            var runtimeLifecycle = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.Lifecycle.cs");
            var runtimeCore = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.cs");
            Assert.Contains(runtimeLifecycle.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.Identifier.ValueText == "Start");
            Assert.Contains(runtimeCore.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Modifiers.Any(SyntaxKind.InternalKeyword)
                     && c.Modifiers.Any(SyntaxKind.StaticKeyword)
                     && c.Identifier.ValueText == "ClientEventGenerationGate");

            var subHubScanning = P49CmpParseSingle(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/Decomposed/TerunRos2SubscriptionHub/TerunRos2SubscriptionHub.Scanning.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "UNITY_EDITOR_WIN");
            Assert.Contains(subHubScanning.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && m.ReturnType.ToString() == "void"
                     && m.Identifier.ValueText == "ScanAndReconcile"
                     && m.ParameterList.Parameters.Count == 0);
        }

        private static void U2RevAssertNoGenericObjectCreation(
            IEnumerable<SyntaxNode> nodes,
            string genericTypeName,
            params string[] expectedTypeArgs)
        {
            foreach (var node in nodes)
            {
                foreach (var creation in node.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
                {
                    if (U2RevMatchesGenericTypeSyntax(creation.Type, genericTypeName, expectedTypeArgs))
                    {
                        throw new InvalidOperationException(
                            "Forbidden generic object creation '" + creation.Type + "': " + creation);
                    }
                }

                foreach (var implicitNew in node.DescendantNodes().OfType<ImplicitObjectCreationExpressionSyntax>())
                {
                    if (implicitNew.Parent is EqualsValueClauseSyntax eq
                        && eq.Parent is VariableDeclaratorSyntax decl
                        && decl.Parent is VariableDeclarationSyntax varDecl
                        && U2RevMatchesGenericTypeSyntax(varDecl.Type, genericTypeName, expectedTypeArgs))
                    {
                        throw new InvalidOperationException(
                            "Forbidden target-typed generic object creation '" + varDecl.Type + "': " + varDecl);
                    }
                }
            }
        }

        private static bool U2RevMatchesGenericTypeSyntax(
            TypeSyntax typeSyntax,
            string genericTypeName,
            string[] expectedTypeArgs)
        {
            var generic = U2RevExtractRightmostGenericName(typeSyntax);
            if (generic == null
                || !string.Equals(generic.Identifier.ValueText, genericTypeName, StringComparison.Ordinal)
                || generic.TypeArgumentList.Arguments.Count != expectedTypeArgs.Length)
            {
                return false;
            }

            for (var i = 0; i < expectedTypeArgs.Length; i++)
            {
                var actualArg = U2RevExtractRightmostTypeName(generic.TypeArgumentList.Arguments[i]);
                if (!string.Equals(actualArg, expectedTypeArgs[i], StringComparison.Ordinal))
                    return false;
            }

            return true;
        }

        private static GenericNameSyntax U2RevExtractRightmostGenericName(TypeSyntax typeSyntax)
        {
            if (typeSyntax is GenericNameSyntax g)
                return g;
            if (typeSyntax is QualifiedNameSyntax q)
                return q.Right as GenericNameSyntax;
            if (typeSyntax is AliasQualifiedNameSyntax a)
                return a.Name as GenericNameSyntax;
            return null;
        }

        private static string U2RevExtractRightmostTypeName(TypeSyntax typeSyntax)
        {
            if (typeSyntax is SimpleNameSyntax s)
                return s.Identifier.ValueText;
            if (typeSyntax is QualifiedNameSyntax q)
                return q.Right.Identifier.ValueText;
            if (typeSyntax is AliasQualifiedNameSyntax a)
                return a.Name.Identifier.ValueText;
            return typeSyntax?.ToString() ?? string.Empty;
        }

        private static void U2RevAssertLyricalValidatorTestsNoAssertSpecLoader()
        {
            var pyPaths = new[]
            {
                "Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package.py",
                "Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package/foundation.py",
                "Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package/layout_metadata_tests.py",
                "Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package/public_boundary_tests.py",
            }.Select(p => RoslynNegativeContractAssert.ResolveRepositoryFile(p)).ToArray();

            const string script =
                "import ast, pathlib, sys\n"
                + "for p in sys.argv[1:]:\n"
                + "    tree = ast.parse(pathlib.Path(p).read_text(encoding='utf-8'), filename=p)\n"
                + "    for node in ast.walk(tree):\n"
                + "        if isinstance(node, ast.Assert):\n"
                + "            if isinstance(node.test, ast.Compare) and len(node.test.ops) == 1 and isinstance(node.test.ops[0], ast.IsNot):\n"
                + "                if isinstance(node.test.left, ast.Attribute) and node.test.left.attr == 'loader':\n"
                + "                    raise AssertionError(f'Forbidden assert spec.loader is not None in {p}:{node.lineno}')\n"
                + "print('OK')\n";

            var python = U2RevLocatePythonExecutable();
            var psi = new ProcessStartInfo(python)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            foreach (var p in pyPaths)
                psi.ArgumentList.Add(p);
            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python AST validation timed out after 30s.");
                }

                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0 && string.Equals(stdout.Trim(), "OK", StringComparison.Ordinal), stderr);
            }
        }

        private static string U2RevLocatePythonExecutable()
        {
            foreach (var candidate in new[] { "python3", "python" })
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("--version");
                    using (var proc = Process.Start(psi))
                    {
                        if (proc == null)
                            continue;
                        var outTask = proc.StandardOutput.ReadToEndAsync();
                        var errTask = proc.StandardError.ReadToEndAsync();
                        if (proc.WaitForExit(5000) && proc.ExitCode == 0)
                        {
                            outTask.GetAwaiter().GetResult();
                            errTask.GetAwaiter().GetResult();
                            return candidate;
                        }
                        try { proc.Kill(entireProcessTree: true); } catch { }
                    }
                }
                catch
                {
                }
            }

            throw new InvalidOperationException("Neither python3 nor python was found on PATH.");
        }

        private static CompilationUnitSyntax P49CmpParseSingle(string relativePath, params string[] symbols)
        {
            var options = symbols != null && symbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(File.ReadAllText(P49CmpResolveFile(relativePath)), options)
                .GetCompilationUnitRoot();
        }

        private static void P49CmpAssertPythonProbe(string script, string label)
        {
            var repoRoot = Path.GetDirectoryName(P49CmpResolveFile("README.md"));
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
            Assert.True(proc.ExitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"{label} failed (exit={proc.ExitCode}): stdout={stdout} stderr={stderr}");
        }

        private static string P49CmpResolveFile(string relativePath)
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
