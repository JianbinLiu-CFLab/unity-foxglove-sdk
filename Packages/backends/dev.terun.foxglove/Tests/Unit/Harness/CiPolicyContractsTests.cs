// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Consolidated Harness contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class CiPolicyContractsTests
    {
        /// <summary>
        /// Verifies Phase 163-57 and 163-58 GitHub workflow and local run_ci isolation contracts.
        /// </summary>
        [Fact]
        public void nd16358CiConformanceAndIsolationContractsHold()
        {
            var dotnetWorkflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/dotnet-tests.yml");
            var allSteps = dotnetWorkflow.Jobs.Values.SelectMany(j => j.Steps).ToArray();

            var conformanceStep = allSteps.FirstOrDefault(s =>
                (s.Name ?? string.Empty).Contains("Run official MCAP differential conformance", StringComparison.Ordinal));
            Assert.NotNull(conformanceStep);
            Assert.Contains("run_phase121_conformance.py", conformanceStep.Run ?? string.Empty, StringComparison.Ordinal);
            Assert.Contains("--release-blocking", conformanceStep.Run ?? string.Empty, StringComparison.Ordinal);

            Assert.Contains(allSteps, s => (s.Name ?? string.Empty).Contains("Run Manager production-boundary xUnit lane", StringComparison.Ordinal));
            Assert.Contains(allSteps, s => (s.Name ?? string.Empty).Contains("Run xUnit unit tests", StringComparison.Ordinal));

            var report = PythonAstProbeHelpers.B1cRunPythonAstReport(
                "import ast, contextlib, importlib.util, io, json, pathlib, sys\n"
                + "from unittest import mock\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "files = [root / 'Scripts/release/run_ci.py'] + sorted((root / 'Scripts/release/run_ci').glob('*.py'))\n"
                + "lits, names, funcs, restore_sig_ok, restore_star_ok = set(), set(), {}, False, False\n"
                + "props_calls = {}\n"
                + "restore_calls = []\n"
                + "mcap_cmd_args = []\n"
                + "def qname(n):\n"
                + "    if isinstance(n, ast.Name): return n.id\n"
                + "    if isinstance(n, ast.Attribute):\n"
                + "        p = qname(n.value)\n"
                + "        return (p + '.' + n.attr) if p else n.attr\n"
                + "    return ''\n"
                + "for f in files:\n"
                + "    tree = ast.parse(f.read_text(encoding='utf-8'), filename=str(f))\n"
                + "    for n in ast.walk(tree):\n"
                + "        if isinstance(n, ast.Constant) and isinstance(n.value, str):\n"
                + "            lits.add(n.value)\n"
                + "        elif isinstance(n, ast.Name):\n"
                + "            names.add(n.id)\n"
                + "        elif isinstance(n, ast.Attribute):\n"
                + "            qn = qname(n)\n"
                + "            if qn: names.add(qn)\n"
                + "        elif isinstance(n, ast.FunctionDef):\n"
                + "            funcs[n.name] = [a.arg for a in n.args.args]\n"
                + "            if n.name == 'restore_with_ignoring_failed_sources':\n"
                + "                for a in n.args.args:\n"
                + "                    if a.arg == 'msbuild_props' and a.annotation is not None:\n"
                + "                        restore_sig_ok = True\n"
                + "                for sub in ast.walk(n):\n"
                + "                    if isinstance(sub, ast.Starred) and isinstance(sub.value, ast.Name) and sub.value.id == 'msbuild_props':\n"
                + "                        restore_star_ok = True\n"
                + "        elif isinstance(n, ast.Assign):\n"
                + "            if len(n.targets) == 1 and isinstance(n.targets[0], ast.Name) and isinstance(n.value, ast.Call):\n"
                + "                if qname(n.value.func) == 'dotnet_msbuild_props' and n.value.args and isinstance(n.value.args[0], ast.Constant):\n"
                + "                    props_calls[n.targets[0].id] = n.value.args[0].value\n"
                + "            if len(n.targets) == 1 and isinstance(n.targets[0], ast.Subscript) and isinstance(n.value, ast.Call):\n"
                + "                sub_t = n.targets[0]\n"
                + "                if isinstance(sub_t.slice, ast.Constant) and sub_t.slice.value == 'mcap-conformance-differential':\n"
                + "                    if qname(n.value.func) == 'run' and n.value.args and isinstance(n.value.args[0], (ast.List, ast.Tuple)):\n"
                + "                        mcap_cmd_args.extend(el.value for el in n.value.args[0].elts if isinstance(el, ast.Constant) and isinstance(el.value, str))\n"
                + "        elif isinstance(n, ast.Call) and qname(n.func) == 'restore_with_ignoring_failed_sources':\n"
                + "            arg_repr = [a.value if isinstance(a, ast.Constant) else qname(a) for a in n.args]\n"
                + "            restore_calls.append(arg_repr)\n"
                + "sys.path.insert(0, str(root))\n"
                + "sys.path.insert(0, str(root / 'Scripts/release'))\n"
                + "spec = importlib.util.spec_from_file_location('b1c_run_ci_probe', root / 'Scripts/release/run_ci.py')\n"
                + "mod = importlib.util.module_from_spec(spec)\n"
                + "sys.modules['b1c_run_ci_probe'] = mod\n"
                + "spec.loader.exec_module(mod)\n"
                + "observed = {}\n"
                + "def fake_run(cmd, label, **kwargs):\n"
                + "    observed['cmd'] = [str(x) for x in cmd]\n"
                + "    observed['label'] = label\n"
                + "    return True\n"
                + "with mock.patch.object(mod, 'run', side_effect=fake_run):\n"
                + "    with mock.patch.object(sys, 'argv', ['run_ci.py', '--only', 'mcap-conformance']):\n"
                + "        with contextlib.redirect_stdout(io.StringIO()):\n"
                + "            rc = mod.main()\n"
                + "live_cmd = observed.get('cmd', [])\n"
                + "p57_ast_cmd_ok = any('run_phase121_conformance.py' in s for s in mcap_cmd_args) and '--release-blocking' in mcap_cmd_args\n"
                + "p57_live_cmd_ok = rc == 0 and any('run_phase121_conformance.py' in s for s in live_cmd) and '--release-blocking' in live_cmd\n"
                + "has_props_fields = all(any(k in s for s in lits) for k in ('BaseOutputPath', 'BaseIntermediateOutputPath', 'MSBuildProjectExtensionsPath', 'RestoreOutputPath'))\n"
                + "print(json.dumps({\n"
                + "    'p57_conformance': p57_ast_cmd_ok and p57_live_cmd_ok,\n"
                + "    'p57_dual': all(k in lits for k in ('dotnet', 'xunit', 'xUnit unit tests')),\n"
                + "    'p58_run_root': 'UNITY2FOXGLOVE_CI_RUN_ID' in lits and 'uuid.uuid4' in names and 'ISOLATED_DOTNET_ROOT' in names and 'dotnet_msbuild_props' in funcs and has_props_fields,\n"
                + "    'p58_restore_helper': 'restore_with_ignoring_failed_sources' in funcs and restore_sig_ok and restore_star_ok,\n"
                + "    'p58_suite_props': props_calls.get('ANALYZER_PROPS') == 'analyzer' and props_calls.get('UNIT_TEST_PROPS') == 'unit-tests',\n"
                + "    'p58_restore_calls': (\n"
                + "        ['SOURCE_GENERATOR_PROJ', 'Restore Roslyn analyzer project', 'ANALYZER_PROPS'] in restore_calls\n"
                + "        and ['UNIT_TESTS_PROJ', 'Restore xUnit unit test project', 'UNIT_TEST_PROPS'] in restore_calls\n"
                + "    ),\n"
                + "    'p58_analyzer_isolated': 'ANALYZER_OUTPUT_DIR' in names and '--build-output-dir' in lits and 'build/SourceGenerators/Release/netstandard2.0' not in lits,\n"
                + "    'p58_xunit_isolated': 'UNIT_TEST_RESULTS_DIR' in names and 'build/ci' in lits and 'build/TestResults/Unit' not in lits,\n"
                + "}))\n");
            Assert.Contains("\"p57_conformance\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p57_dual\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p58_run_root\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p58_restore_helper\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p58_suite_props\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p58_restore_calls\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p58_analyzer_isolated\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"p58_xunit_isolated\": true", report, StringComparison.Ordinal);
        }

        [Fact]
        public void DataLoaderPerformanceHarnessContracts()
        {
            var result = ParseCSharp("Packages/backends/dev.terun.foxglove/Tests/Performance/PerformanceResult.cs");
            var propNames = result.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Select(p => p.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var expected in new[]
            {
                "fixtureKind", "fixturePath", "channelCount", "schemaCount",
                "selectedChannelCount", "selectedTopicCount", "queryStartTimeNs",
                "queryEndTimeNs", "returnedMessageCount", "backfillHitCount", "fixtureBytes",
                "thresholdsEvaluated", "thresholdNotes"
            })
            {
                Assert.Contains(expected, propNames);
            }

            var runnerFiles = new[]
            {
                "Packages/backends/dev.terun.foxglove/Tests/Performance/PerformanceRunner.cs",
                "Packages/backends/dev.terun.foxglove/Tests/Performance/Decomposed/PerformanceRunner/ResolveElapsedMilliseconds.cs",
                "Packages/backends/dev.terun.foxglove/Tests/Performance/Decomposed/PerformanceRunner/RunMcapDataLoaderInitializeIndexed.cs",
                "Packages/backends/dev.terun.foxglove/Tests/Performance/Decomposed/PerformanceRunner/RunMcapRecord.cs"
            }.Select(path => ParseCSharp(path)).ToList();

            var runnerStrings = runnerFiles.SelectMany(r => GetStringLiterals(r)).ToHashSet(StringComparer.Ordinal);
            foreach (var scenario in new[]
            {
                "McapDataLoaderInitializeIndexed",
                "McapDataLoaderInitializeDirect",
                "McapDataLoaderIterateAllIndexed",
                "McapDataLoaderIterateTopicFilterIndexed",
                "McapDataLoaderIterateTimeWindowIndexed",
                "McapDataLoaderIterateAllDirect",
                "McapDataLoaderBackfillIndexed",
                "McapDataLoaderBackfillSparse"
            })
            {
                Assert.Contains(scenario, runnerStrings);
            }

            var allCalls = runnerFiles.SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>()).ToList();
            Assert.Contains(allCalls, inv => inv.Expression.ToString() == "Path.Combine"
                && inv.ArgumentList.Arguments.Count == 4
                && inv.ArgumentList.Arguments[0].Expression.ToString() == "RepoRoot"
                && IsStringLiteral(inv.ArgumentList.Arguments[1].Expression, "build")
                && IsStringLiteral(inv.ArgumentList.Arguments[2].Expression, "performance")
                && IsStringLiteral(inv.ArgumentList.Arguments[3].Expression, "fixtures"));
            var runnerMethods = runnerFiles.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var methodName in new[]
            {
                "CreateDataLoaderIndexedFixture",
                "CreateDataLoaderDirectFixture",
                "CreateDataLoaderSparseFixture",
                "RunThresholdSelfTest",
                "ResolveThresholdConfigForMode"
            })
            {
                Assert.Contains(methodName, runnerMethods);
            }
            Assert.Contains(allCalls, inv => inv.Expression.ToString() == "ApplyThresholds"
                && inv.ArgumentList.Arguments.Count == 2);
            var runnerVars = runnerFiles.SelectMany(r => r.DescendantNodes().OfType<VariableDeclaratorSyntax>())
                .Select(v => v.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("passPathOk", runnerVars);
            var runnerProps = runnerFiles.SelectMany(r => r.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Select(p => p.Identifier.ValueText)
                .Concat(runnerFiles.SelectMany(r => r.DescendantNodes().OfType<AssignmentExpressionSyntax>())
                    .Select(a => a.Left.ToString()))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("maxAllocatedBytesPerMessage", runnerProps);
            Assert.Contains("minMessagesPerSecond", runnerProps);
            var runnerIdentifiers = runnerFiles.SelectMany(r => r.DescendantTokens())
                .Where(t => t.IsKind(SyntaxKind.IdentifierToken))
                .Select(t => t.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.DoesNotContain("_activeThresholds", runnerIdentifiers);

            var program = ParseCSharp("Packages/backends/dev.terun.foxglove/Tests/Performance/Program.cs");
            var programStrings = GetStringLiterals(program).ToList();
            Assert.Contains(programStrings, s => s == "--thresholds");
            Assert.Contains(programStrings, s => s == "--threshold-self-test");
            Assert.Contains(programStrings, s => s.Contains("Performance thresholds:", StringComparison.Ordinal));
            Assert.Contains(program.DescendantNodes().OfType<InterpolatedStringTextSyntax>(),
                t => t.TextToken.ValueText.Contains("could not be loaded; using built-in", StringComparison.Ordinal));

            var thresholdsPath = Path.Combine(TestSources.RepoRoot, "Packages", "backends", "dev.terun.foxglove", "Tests", "Performance", "performance-thresholds.json");
            var obj = JObject.Parse(File.ReadAllText(thresholdsPath, Encoding.UTF8));
            var defaults = Assert.IsType<JObject>(obj["defaults"]);
            Assert.IsType<JObject>(obj["scenarios"]);
            var modes = Assert.IsType<JObject>(obj["modes"]);
            Assert.NotNull(modes["full"]);
            foreach (var key in new[] { "maxElapsedMs", "minMessagesPerSecond", "maxAllocatedBytesTotal", "maxGen0Collections", "maxGen1Collections" })
            {
                Assert.NotNull(defaults[key]);
            }
        }

        /// <summary>
        /// Verifies --serve CI guarding, performance threshold metadata scoping, and math stubs
        /// in the performance benchmark project.
        /// </summary>
        [Fact]
        public void ServeCiGuardAndPerformanceScopeMetadataContractsHold()
        {
            var perfResult = ParseTree("Packages/backends/dev.terun.foxglove/Tests/Performance/PerformanceResult.cs");
            Assert.Contains(perfResult.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Type.ToString() == "string"
                    && p.Identifier.ValueText == "transportScope");
            Assert.Contains(perfResult.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Type.ToString() == "string"
                    && p.Identifier.ValueText == "calibratedOn");

            var perfRunner = ParseTree("Packages/backends/dev.terun.foxglove/Tests/Performance/PerformanceRunner.cs");
            var defaultScope = FindFieldDeclarator(perfRunner, "DefaultTransportScope");
            Assert.NotNull(defaultScope.Initializer);
            Assert.Contains("FakePerformanceTransport serialization/dispatch path only", ExtractString(defaultScope.Initializer.Value), StringComparison.Ordinal);

            var perfProgram = ParseTree("Packages/backends/dev.terun.foxglove/Tests/Performance/Program.cs");
            Assert.Contains(GatherStringValues(perfProgram),
                s => s.IndexOf("Performance transport:", StringComparison.Ordinal) >= 0);
            Assert.Contains(perfProgram.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "thresholdCalibratedOn");

            var thresholdsText = File.ReadAllText(ResolveFile("Packages/backends/dev.terun.foxglove/Tests/Performance/performance-thresholds.json"));
            using (var doc = JsonDocument.Parse(thresholdsText))
            {
                var scope = doc.RootElement.GetProperty("transportScope").GetString();
                var calibrated = doc.RootElement.GetProperty("calibratedOn").GetString();
                Assert.Contains("excludes ManagedWsBackend sockets and TLS", scope, StringComparison.Ordinal);
                Assert.False(string.IsNullOrWhiteSpace(calibrated));
            }

            var perfCsproj = XDocument.Load(ResolveFile("Packages/backends/dev.terun.foxglove/Tests/Performance/FoxgloveSdk.Performance.csproj"));
            Assert.Contains(
                perfCsproj.Descendants().Where(e => e.Name.LocalName == "Compile").Select(e => (string)e.Attribute("Include")),
                inc => inc != null && inc.Replace('\\', '/').EndsWith("UnityEngineMathTypes.cs", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies the dotnet workflow package lane, MCAP upload warning mode, analyzer long-path
        /// ordering, Win64 typesupport validation, and performance threshold Gen2 ceilings.
        /// </summary>
        [Fact]
        public void orkflowAndPerformanceThresholdContractsHold()
        {
            var workflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/dotnet-tests.yml");

            var allSteps = workflow.Jobs.Values.SelectMany(job => job.Steps).ToArray();
            Assert.True(
                allSteps.Any(step => U3WfHasRunLine(step.Run, "python3 -B Scripts/release/run_ci.py --only packages")),
                "dotnet-tests.yml must run Scripts/release/run_ci.py --only packages.");

            using (var cliCheck = U3WfRunPythonJsonQuery(CliValidationAstScript, "Scripts/release/run_ci/cli.py"))
            {
                Assert.True(cliCheck.RootElement.GetProperty("has_script").GetBoolean(),
                    "run_ci/cli.py must invoke Scripts/package/validate_local_entrypoints.py.");
                Assert.True(cliCheck.RootElement.GetProperty("has_result_assign").GetBoolean(),
                    "run_ci/cli.py must assign results['validate-entrypoints'].");
            }

            var uploadStep = Assert.Single(
                allSteps.Where(step => string.Equals(step.Name, "Upload MCAP differential report", StringComparison.Ordinal)));
            Assert.NotNull(uploadStep.With);
            Assert.Equal("warn", uploadStep.With.GetScalar("if-no-files-found"));
            Assert.NotEqual("error", uploadStep.With.GetScalar("if-no-files-found"));

            Assert.True(workflow.Jobs.TryGetValue("analyzer-freshness", out var analyzerJob),
                "dotnet-tests.yml must define the analyzer-freshness job.");
            var longPathIndex = U3WfFindStepIndex(
                analyzerJob.Steps,
                step => string.Equals(step.Name, "Enable Git long-path support", StringComparison.Ordinal));
            var checkoutIndex = U3WfFindStepIndex(
                analyzerJob.Steps,
                step => step.Uses.StartsWith("actions/checkout@", StringComparison.Ordinal));
            Assert.True(longPathIndex >= 0, "analyzer-freshness must include Enable Git long-path support.");
            Assert.True(checkoutIndex >= 0, "analyzer-freshness must include actions/checkout.");
            Assert.True(longPathIndex < checkoutIndex, "Git long-path support must be enabled before checkout.");
            Assert.True(
                U3WfHasRunLine(analyzerJob.Steps[longPathIndex].Run, "git config --global core.longpaths true"),
                "Enable Git long-path support step must set core.longpaths true.");

            var win64Step = Assert.Single(
                analyzerJob.Steps.Where(step =>
                    string.Equals(step.Name, "Validate Phase181 Win64 custom ROS2 typesupport identities", StringComparison.Ordinal)));
            Assert.True(
                U3WfHasRunSegment(
                    win64Step.Run,
                    "validate_terun_custom_typesupport_addon.py --distro lyrical --require-rmw rmw_zenoh_cpp"),
                "Win64 typesupport validation step must validate lyrical rmw_zenoh_cpp.");

            using (var thresholds = StructuredConfigContract.LoadJsonDocument(
                "Packages/backends/dev.terun.foxglove/Tests/Performance/performance-thresholds.json"))
            {
                U3WfAssertNoJsonIntPropertyEquals(thresholds.RootElement, "maxGen2Collections", 1000);
            }
        }

        private static IEnumerable<string> GetStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText);

        private static bool IsStringLiteral(ExpressionSyntax expression, string expected)
            => expression is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static SyntaxNode ParseCSharp(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), path: fullPath).GetRoot();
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

        private static string ExtractString(ExpressionSyntax expr)
        {
            return expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression)
                ? lit.Token.ValueText
                : null;
        }

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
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

        private const string CliValidationAstScript =
            "import ast, json, pathlib, sys\n"
            + "tree = ast.parse(pathlib.Path(sys.argv[1]).read_text(encoding='utf-8'), filename=sys.argv[1])\n"
            + "has_script = False\n"
            + "has_result_assign = False\n"
            + "for n in ast.walk(tree):\n"
            + "    if isinstance(n, ast.Constant) and n.value == 'Scripts/package/validate_local_entrypoints.py':\n"
            + "        has_script = True\n"
            + "    if isinstance(n, ast.Assign):\n"
            + "        for t in n.targets:\n"
            + "            if isinstance(t, ast.Subscript) and isinstance(t.value, ast.Name) and t.value.id == 'results':\n"
            + "                sl = t.slice\n"
            + "                if isinstance(sl, ast.Constant) and sl.value == 'validate-entrypoints':\n"
            + "                    has_result_assign = True\n"
            + "print(json.dumps({'has_script': has_script, 'has_result_assign': has_result_assign}))\n";

        private static bool U3WfHasRunLine(string runScript, string exactCommandLine)
        {
            if (string.IsNullOrEmpty(runScript))
                return false;
            var lines = runScript.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            return lines.Any(line => string.Equals(line.Trim(), exactCommandLine, StringComparison.Ordinal));
        }

        private static bool U3WfHasRunSegment(string runScript, string requiredSegment)
        {
            if (string.IsNullOrEmpty(runScript))
                return false;
            var lines = runScript.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            return lines.Any(line => line.IndexOf(requiredSegment, StringComparison.Ordinal) >= 0);
        }

        private static int U3WfFindStepIndex(IReadOnlyList<GitHubWorkflowStep> steps, Func<GitHubWorkflowStep, bool> predicate)
        {
            for (var i = 0; i < steps.Count; i++)
            {
                if (predicate(steps[i]))
                    return i;
            }
            return -1;
        }

        private static void U3WfAssertNoJsonIntPropertyEquals(JsonElement element, string propertyName, int forbiddenValue)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in element.EnumerateObject())
                {
                    if (string.Equals(prop.Name, propertyName, StringComparison.Ordinal)
                        && prop.Value.ValueKind == JsonValueKind.Number
                        && prop.Value.TryGetInt32(out var intVal))
                    {
                        Assert.NotEqual(forbiddenValue, intVal);
                    }
                    U3WfAssertNoJsonIntPropertyEquals(prop.Value, propertyName, forbiddenValue);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                    U3WfAssertNoJsonIntPropertyEquals(item, propertyName, forbiddenValue);
            }
        }

        private static JsonDocument U3WfRunPythonJsonQuery(string pythonScript, string relativeTargetPath)
        {
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativeTargetPath);
            var pythonExe = U3WfLocatePython();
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
            psi.ArgumentList.Add(fullPath);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEndAsync();
                var stderr = proc.StandardError.ReadToEndAsync();
                Assert.True(proc.WaitForExit(30000), "Python AST query timed out for " + relativeTargetPath);
                var outputText = stdout.GetAwaiter().GetResult();
                var errorText = stderr.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "Python AST query failed: " + errorText);
                return JsonDocument.Parse(outputText);
            }
        }

        private static string U3WfLocatePython()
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
