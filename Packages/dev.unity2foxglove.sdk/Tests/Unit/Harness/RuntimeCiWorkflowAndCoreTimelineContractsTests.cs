// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-B1a structured workflow, Python AST, registry, XML, and Roslyn contracts for Phase 100-118 and FoxRunWireHardening.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Structured workflow, Python AST, MSBuild XML, PhaseValidationRegistry, and Roslyn AST
    /// contracts replacing raw source-text assertions in <c>FoxRunWireHardeningValidation</c>,
    /// <c>FoxServiceDtoGraphWalkerConvergenceValidation</c>, and <c>Phase100</c> through <c>Phase118</c>.
    /// </summary>
    [Trait("Phase", "233-B1a")]
    [Trait("Domain", "Harness")]
    public sealed class RuntimeCiWorkflowAndCoreTimelineContractsTests
    {
        private const string RunCiPublishPanelAstScript =
            "import ast, json, pathlib, sys\n"
            + "root = pathlib.Path(sys.argv[1])\n"
            + "def qname(node):\n"
            + "    if isinstance(node, ast.Name): return node.id\n"
            + "    if isinstance(node, ast.Attribute):\n"
            + "        p = qname(node.value)\n"
            + "        return (p + '.' + node.attr) if p else node.attr\n"
            + "    return ''\n"
            + "jobs_tree = ast.parse((root / 'Scripts/release/run_ci/jobs.py').read_text(encoding='utf-8'))\n"
            + "cli_tree = ast.parse((root / 'Scripts/release/run_ci/cli.py').read_text(encoding='utf-8'))\n"
            + "has_ci_job = any(isinstance(n, ast.Call) and qname(n.func) == 'CiJob' and n.args and isinstance(n.args[0], ast.Constant) and n.args[0].value == 'foxrun-publish-panel' for n in ast.walk(jobs_tree))\n"
            + "has_only_branch = False\n"
            + "npm_calls = []\n"
            + "for n in ast.walk(cli_tree):\n"
            + "    if isinstance(n, ast.Compare) and qname(n.left) == 'args.only' and len(n.ops) == 1 and isinstance(n.ops[0], ast.In):\n"
            + "        comp = n.comparators[0]\n"
            + "        if isinstance(comp, ast.Tuple) and len(comp.elts) == 2 and isinstance(comp.elts[0], ast.Constant) and comp.elts[0].value is None and isinstance(comp.elts[1], ast.Constant) and comp.elts[1].value == 'foxrun-publish-panel':\n"
            + "            has_only_branch = True\n"
            + "    if isinstance(n, ast.Call) and qname(n.func) == 'foxrun_publish_panel_npm':\n"
            + "        npm_calls.append([a.value for a in n.args if isinstance(a, ast.Constant) and isinstance(a.value, str)])\n"
            + "print(json.dumps({'has_ci_job': has_ci_job, 'has_only_branch': has_only_branch, 'npm_calls': npm_calls}))\n";

        /// <summary>
        /// Verifies local and GitHub Actions CI wiring for the FoxRun publish panel plus
        /// PhaseValidationRegistry registration contracts for Phase 141F and Phases 100-118.
        /// </summary>
        [Fact]
        public void FoxRunWireHardeningAndRegistryContractsHold()
        {
            using (var doc = B1aCiRunPythonReport(RunCiPublishPanelAstScript))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("has_ci_job").GetBoolean(),
                    "Scripts/release/run_ci/jobs.py must declare CiJob('foxrun-publish-panel', ...).");
                Assert.True(root.GetProperty("has_only_branch").GetBoolean(),
                    "Scripts/release/run_ci/cli.py must handle args.only in (None, 'foxrun-publish-panel').");
                var npmCalls = root.GetProperty("npm_calls")
                    .EnumerateArray()
                    .Select(arr => string.Join(" ", arr.EnumerateArray().Select(e => e.GetString() ?? string.Empty)))
                    .ToArray();
                Assert.Contains("ci", npmCalls);
                Assert.Contains("run typecheck", npmCalls);
                Assert.Contains("test", npmCalls);
            }

            var workflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/dotnet-tests.yml");
            StructuredYamlMapping panelStepMap = null;
            foreach (var job in workflow.Jobs.Values)
            {
                var stepsSeq = job.Raw.GetSequence("steps");
                if (stepsSeq == null)
                    continue;
                foreach (var item in stepsSeq.Items.OfType<StructuredYamlMapping>())
                {
                    if (string.Equals(item.GetScalar("name"), "Run FoxRun publish panel behavior tests", StringComparison.Ordinal))
                    {
                        panelStepMap = item;
                        break;
                    }
                }
                if (panelStepMap != null)
                    break;
            }

            Assert.NotNull(panelStepMap);
            Assert.Equal(
                "Tools/foxglove-extensions/foxrun-publish-panel",
                panelStepMap.GetScalar("working-directory"));
            var panelRunLines = (panelStepMap.GetScalar("run") ?? string.Empty)
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Select(l => l.Trim())
                .ToArray();
            Assert.Contains("npm ci", panelRunLines);
            Assert.Contains("npm run typecheck", panelRunLines);
            Assert.Contains("npm test", panelRunLines);

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            Assert.Equal("FoxServiceDtoGraphWalkerConvergenceValidation.Validate",
                PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase141f").TargetMethodExpression);
            Assert.Equal("Phase100Validation.Validate",
                PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase100").TargetMethodExpression);
            Assert.Equal("Phase105Validation.Validate",
                PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase105").TargetMethodExpression);
            Assert.Equal("Phase111FValidation.Validate",
                PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase111f").TargetMethodExpression);
            Assert.Equal("Phase113Validation.Validate",
                PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase113").TargetMethodExpression);
            Assert.Equal("Phase114Validation.Validate",
                PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase114").TargetMethodExpression);
            Assert.Equal("Phase115HValidation.Validate",
                PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase115h").TargetMethodExpression);
            Assert.Equal("Phase117Validation.Validate",
                PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase117").TargetMethodExpression);
            Assert.Equal("Phase118Validation.Validate",
                PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase118").TargetMethodExpression);

            var idx100 = B1aCiIndexOfTarget(entries, "Phase100Validation.Validate");
            var idx105 = B1aCiIndexOfTarget(entries, "Phase105Validation.Validate");
            Assert.True(idx100 >= 0 && idx105 > idx100,
                "Phase105Validation must execute after Phase100Validation in PhaseValidationRegistry.");
        }

        /// <summary>
        /// Verifies Phase 100, Phase 105, and Phase 111F negative Roslyn AST and MSBuild project boundaries.
        /// </summary>
        [Fact]
        public void Phase100To111FNegativeBoundaryContractsHold()
        {
            var writerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeFrameWriter.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                writerRoots,
                "Write",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "stream", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(arg =>
                        string.Equals(arg.Expression.ToString(), "frame.Payload", StringComparison.Ordinal)));

            var transformRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(transformRoots, "PublishRos2Transform");

            var programRoots = B1aCiParseDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Program.cs");
            var retiredFlags = new HashSet<string>(StringComparer.Ordinal)
            {
                "--phase101", "--phase102", "--phase103", "--phase104",
            };
            foreach (var root in programRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                        lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && retiredFlags.Contains(lit.Token.ValueText))
                    || root.DescendantNodes().OfType<InterpolatedStringTextSyntax>().Any(text =>
                        retiredFlags.Any(flag => text.TextToken.ValueText.IndexOf(flag, StringComparison.Ordinal) >= 0)),
                    "Program.cs must remain detached from superseded --phase101..--phase104 flags.");
            }

            var runtimeCsproj = StructuredConfigContract.LoadXmlDocument(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var compileIncludes = StructuredConfigContract.ExtractMsBuildCompileItems(runtimeCsproj)
                .Select(item => item.Include.Replace('\\', '/'))
                .ToArray();
            foreach (var retiredFile in new[] { "Phase101Validation.cs", "Phase102Validation.cs", "Phase103Validation.cs", "Phase104Validation.cs" })
            {
                Assert.DoesNotContain(compileIncludes, inc => inc.EndsWith(retiredFile, StringComparison.Ordinal));
            }

            const string r2fuScripts = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts";

            var r2fuRuntimeRoots = B1aCiParseDecomposedAcrossProfiles(r2fuScripts + "/ROS2ForUnity.cs");
            foreach (var root in r2fuRuntimeRoots)
                Assert.Empty(root.DescendantNodes().OfType<DestructorDeclarationSyntax>());

            var r2fuNodeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(r2fuScripts + "/ROS2Node.cs");
            foreach (var root in r2fuNodeRoots)
                Assert.Empty(root.DescendantNodes().OfType<DestructorDeclarationSyntax>());

            var r2fuCompRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(r2fuScripts + "/ROS2UnityComponent.cs");
            foreach (var root in r2fuCompRoots)
                Assert.Empty(RoslynNegativeContractAssert.FindMethodsByName(root, "OnDisable"));

            var r2fuCoreRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(r2fuScripts + "/ROS2UnityCore.cs");
            foreach (var root in r2fuCoreRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(field =>
                        field.Modifiers.Any(mod => mod.IsKind(SyntaxKind.VolatileKeyword))
                        && string.Equals(field.Declaration.Type.ToString(), "bool", StringComparison.Ordinal)
                        && field.Declaration.Variables.Any(v =>
                            string.Equals(v.Identifier.ValueText, "cachedOk", StringComparison.Ordinal))),
                    "ROS2UnityCore must keep cachedOk non-volatile.");
            }

            var timeUtilsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(r2fuScripts + "/Time/TimeUtils.cs");
            foreach (var root in timeUtilsRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<CastExpressionSyntax>().Any(cast =>
                        string.Equals(cast.Type.ToString(), "uint", StringComparison.Ordinal)
                        && cast.Expression.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>().Any(bin =>
                            bin.IsKind(SyntaxKind.ModuloExpression)
                            && string.Equals(bin.Left.ToString(), "nanosec", StringComparison.Ordinal))),
                    "TimeUtils must avoid direct (uint)(nanosec % ...) modulo casts.");
            }

            var sensorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(r2fuScripts + "/Sensor.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(sensorRoots, "clockSubscriber");
        }

        /// <summary>
        /// Verifies Phase 113, Phase 114, and Phase 118 negative Roslyn AST isolation boundaries.
        /// </summary>
        [Fact]
        public void Phase113To118NegativeBoundaryContractsHold()
        {
            var schemaWriterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxRunSchemaInfoWriter.cs");
            var writerForbidden = new[]
            {
                "FoxRunManifestHasher", "WriteCanonical", "SHA256",
                "generatedAtUtc", "MCAP", "replay", "typed-publisher",
            };
            B1aCiAssertNoIdentifierOrStringMatches(schemaWriterRoots, writerForbidden, "FoxRunSchemaInfoWriter");

            var playModeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestPlayModeHook.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                playModeRoots,
                "GenerateSourceFiles",
                inv => inv.ArgumentList.Arguments.Count == 0);
            var playModeHandlers = playModeRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "OnPlayModeStateChanged"))
                .ToArray();
            Assert.NotEmpty(playModeHandlers);
            RoslynNegativeContractAssert.AssertNoInvocation(
                playModeHandlers,
                "Refresh",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "AssetDatabase", StringComparison.Ordinal));

            var metadataRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunSchemaMcapMetadata.cs");
            var metadataForbidden = new[]
            {
                "McapRecorder", "McapReplayEngine", "ReplayController", "RecordingController", "generatedAtUtc",
            };
            B1aCiAssertNoIdentifierOrStringMatches(metadataRoots, metadataForbidden, "FoxRunSchemaMcapMetadata");

            var validatorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayFileValidator.cs");
            var validateMethods = validatorRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "ValidateReplayFileForLoad"))
                .ToArray();
            Assert.NotEmpty(validateMethods);
            B1aCiAssertNoIdentifierOrStringMatches(
                validateMethods,
                new[] { "FoxRun", "foxglove.foxrun.schema" },
                "ReplayFileValidator.ValidateReplayFileForLoad");

            var perfRunnerRoots = B1aCiParseDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Performance/PerformanceRunner.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(perfRunnerRoots, "_activeThresholds");
        }

        private static int B1aCiIndexOfTarget(IReadOnlyList<PhaseRegistryEntry> entries, string targetExpr)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].TargetMethodExpression, targetExpr, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        private static void B1aCiAssertNoIdentifierOrStringMatches(
            IEnumerable<SyntaxNode> scopes,
            IReadOnlyList<string> forbiddenTokens,
            string contextName)
        {
            foreach (var scope in scopes)
            {
                foreach (var idToken in scope.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)))
                {
                    foreach (var token in forbiddenTokens)
                    {
                        Assert.False(
                            idToken.ValueText.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0,
                            contextName + " must not declare or reference forbidden identifier token '" + token + "': " + idToken.ValueText);
                    }
                }
                foreach (var lit in scope.DescendantNodesAndSelf().OfType<LiteralExpressionSyntax>())
                {
                    if (!lit.IsKind(SyntaxKind.StringLiteralExpression))
                        continue;
                    foreach (var token in forbiddenTokens)
                    {
                        Assert.False(
                            lit.Token.ValueText.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0,
                            contextName + " must not embed forbidden string token '" + token + "'.");
                    }
                }
                foreach (var text in scope.DescendantNodesAndSelf().OfType<InterpolatedStringTextSyntax>())
                {
                    foreach (var token in forbiddenTokens)
                    {
                        Assert.False(
                            text.TextToken.ValueText.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0,
                            contextName + " must not embed forbidden interpolated string token '" + token + "'.");
                    }
                }
            }
        }

        internal static IReadOnlyList<CompilationUnitSyntax> B1aCiParseDecomposedAcrossProfiles(string relativeFacadePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var facadeFullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativeFacadePath);
            var trees = new List<CompilationUnitSyntax>();
            trees.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(relativeFacadePath));
            var decomposedDir = Path.Combine(
                Path.GetDirectoryName(facadeFullPath) ?? string.Empty,
                "Decomposed",
                Path.GetFileNameWithoutExtension(facadeFullPath));
            if (Directory.Exists(decomposedDir))
            {
                foreach (var full in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                    .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, full).Replace('\\', '/');
                    trees.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(rel));
                }
            }
            return trees;
        }

        internal static JsonDocument B1aCiRunPythonReport(string pythonScript)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = B1aCiLocatePython();
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(pythonScript);
            psi.ArgumentList.Add(repoRoot);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEndAsync();
                var stderr = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python AST inspection timed out.");
                }
                var outputText = stdout.GetAwaiter().GetResult();
                var errorText = stderr.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "Python AST inspection failed: " + errorText);
                return JsonDocument.Parse(outputText);
            }
        }

        private static string B1aCiLocatePython()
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
                        if (proc != null && proc.WaitForExit(5000) && proc.ExitCode == 0)
                            return candidate;
                    }
                }
                catch
                {
                }
            }
            throw new InvalidOperationException("Neither python3 nor python was found on PATH.");
        }
    }
}
