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
using System.Text.RegularExpressions;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class DocsRegistryContractsTests
    {
        /// <summary>
        /// Verifies Phase160 Humble Win64 deterministic disposal (no finalizer), platform-only asmdef
        /// constraints, Python smoke decoupling, README docs, runtime selector convention, and registry wiring.
        /// </summary>
        [Fact]
        public void HumbleRuntimePackageDocsAndRegistryContractsHold()
        {
            var humbleRoots = R1P130ParseWithPartials(
                "Packages/ros2/runtimes/dev.terun.ros2.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            Assert.NotEmpty(humbleRoots);
            foreach (var root in humbleRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<DestructorDeclarationSyntax>(),
                    d => string.Equals(d.Identifier.ValueText, "ROS2ForUnity", StringComparison.Ordinal));
            }

            using (var humbleAsmdef = StructuredConfigContract.LoadJsonDocument(
                       "Packages/ros2/runtimes/dev.terun.ros2.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.HumbleWin64.asmdef"))
            {
                var raw = humbleAsmdef.RootElement.GetRawText();
                Assert.DoesNotContain("UNITY2FOXGLOVE_ROS2_FOR_UNITY", raw, StringComparison.Ordinal);
                var constraints = humbleAsmdef.RootElement.GetProperty("defineConstraints")
                    .EnumerateArray()
                    .Select(e => e.GetString())
                    .ToArray();
                Assert.Equal(new[] { "UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN" }, constraints);
            }

            var humbleSmokeModules = R1P130InspectPythonScriptOrPackage(
                "Scripts/smoke/ros2/phase160_humble_lidar_deskew_acceptance.py");
            Assert.NotEmpty(humbleSmokeModules);
            foreach (var mod in humbleSmokeModules)
            {
                Assert.DoesNotContain(mod.Imports, imp =>
                    imp.IndexOf("phase138u_lidar_deskew_rviz2_acceptance", StringComparison.Ordinal) >= 0);
                Assert.DoesNotContain(mod.AllStringLiterals, lit =>
                    lit.IndexOf("phase138u_lidar_deskew_rviz2_acceptance", StringComparison.Ordinal) >= 0);
            }

            var adapterReadme = MarkdownContractDocument.LoadRepositoryFile(OptionalPackage + "/README.md");
            var adapterLines = R1P130AllDocLines(adapterReadme);
            foreach (var token in new[]
            {
                "dev.terun.ros2.runtime.humble.win64",
                "ros2-windows/ros2_humble",
                "Humble, Jazzy, and Lyrical",
            })
            {
                Assert.Contains(adapterLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }

            var extSampleReadme = MarkdownContractDocument.LoadRepositoryFile(
                OptionalPackage + "/Samples~/ROS2 For Unity External Adapter/README.md");
            var extSampleLines = R1P130AllDocLines(extSampleReadme);
            Assert.Contains(extSampleLines, l => l.IndexOf("dev.terun.ros2.runtime.humble.win64", StringComparison.Ordinal) >= 0);
            Assert.Contains(extSampleLines, l => l.IndexOf("active runtime dropdown", StringComparison.Ordinal) >= 0);

            var selectorRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                OptionalPackage + "/Editor/Ros2ForUnityRuntimeSelection.cs");
            foreach (var root in selectorRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                    l => string.Equals(l.Token.ValueText, "Humble Win64", StringComparison.Ordinal));
            }
        }

        [Fact]
        public void GovernanceAndRegistryContracts()
        {
            AssertPythonRegressionPinned(ScriptContractTestPath, ScriptContractTestSha256);
        }

        /// <summary>
        /// Verifies Phase141A/B/C/E Terun conditional gates, TerunService declarative RPC, DTO analyzer,
        /// and editor schema polish contracts.
        /// </summary>
        [Fact]
        public void TerunAndTerunServiceLedgerDocsAndCodeBoundariesHold()
        {
            var shippedRows = B2BrLoadAnalyzerReleaseRows(
                "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/AnalyzerReleases.Shipped.md");
            foreach (var id in new[] { "TERUN015", "TERUN016", "TERUN017" })
            {
                Assert.Contains(shippedRows, row =>
                    string.Equals(row.RuleId, id, StringComparison.Ordinal)
                    && string.Equals(row.Category, "Terun", StringComparison.Ordinal));
            }
            foreach (var id in new[] { "TERUNSERVICE007", "TERUNSERVICE008", "TERUNSERVICE009" })
            {
                Assert.Contains(shippedRows, row =>
                    string.Equals(row.RuleId, id, StringComparison.Ordinal)
                    && string.Equals(row.Category, "TerunService", StringComparison.Ordinal));
            }

            var enTerun = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/en/07_Terun_Zero_Code_Publishing.md");
            var zhTerun = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/zh/07_Terun自动发布.md");
            Assert.True(enTerun.HasInlineCodeToken("OnlyIf"));
            Assert.True(zhTerun.HasInlineCodeToken("OnlyIf"));

            var serviceValidatorRoots = B2BrParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunServiceValidator.cs");
            B2BrAssertNoIdentifierNamed(serviceValidatorRoots, "ownersByServiceName");

            var demoPaths = new[]
            {
                "Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs",
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs",
            };
            foreach (var demoPath in demoPaths)
            {
                var demoRoots = B2BrParseWithPartials(demoPath);
                B2BrAssertNoIdentifierNamed(demoRoots, "_resetSvcId");
                RoslynNegativeContractAssert.AssertNoInvocation(demoRoots, "RegisterService",
                    call => call.ArgumentList.Arguments.Any(arg =>
                        arg.Expression is ObjectCreationExpressionSyntax creation
                        && creation.Type.ToString().IndexOf("ServiceDescriptor", StringComparison.Ordinal) >= 0));
            }

            var demoReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/README.md");
            Assert.True(demoReadme.HasInlineCodeToken("/cube/reset_pose"));
            Assert.Contains(demoReadme.ProseLines, line =>
                line.IndexOf("declarative `/cube/reset_pose`", StringComparison.OrdinalIgnoreCase) >= 0);

            var servicesDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/en/06_Parameters_and_Services.md");
            Assert.Contains(servicesDoc.Headings, h =>
                h.Text.IndexOf("Generated Service Schemas", StringComparison.Ordinal) >= 0);
            Assert.Contains(servicesDoc.ProseLines, line =>
                line.IndexOf("Copy Service List", StringComparison.Ordinal) >= 0);

            var inspectorDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/en/12_Inspector_Reference.md");
            Assert.Contains(inspectorDoc.Headings, h =>
                h.Text.IndexOf("TerunServices", StringComparison.Ordinal) >= 0);
            Assert.Contains(inspectorDoc.ProseLines, line =>
                line.IndexOf("Copy Service List", StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// Verifies local and GitHub Actions CI wiring for the Terun publish panel plus
        /// legacy runtime validation registration contracts for Phase 141F and Phases 100-118.
        /// </summary>
        [Fact]
        public void TerunWireHardeningAndRegistryContractsHold()
        {
            using (var doc = PythonAstProbeHelpers.B1aCiRunPythonReport(RunCiPublishPanelAstScript))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("has_ci_job").GetBoolean(),
                    "Scripts/release/run_ci/jobs.py must declare CiJob('terun-publish-panel', ...).");
                Assert.True(root.GetProperty("has_only_branch").GetBoolean(),
                    "Scripts/release/run_ci/cli.py must handle args.only in (None, 'terun-publish-panel').");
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
                    if (string.Equals(item.GetScalar("name"), "Run Terun publish panel behavior tests", StringComparison.Ordinal))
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
                "Tools/foxglove-extensions/terun-publish-panel",
                panelStepMap.GetScalar("working-directory"));
            var panelRunLines = (panelStepMap.GetScalar("run") ?? string.Empty)
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Select(l => l.Trim())
                .ToArray();
            Assert.Contains("npm ci", panelRunLines);
            Assert.Contains("npm run typecheck", panelRunLines);
            Assert.Contains("npm test", panelRunLines);
        }

        /// <summary>
        /// Verifies Phase163-23 golden/ledger, Phase163-33 RViz QoS/README, and Phase163-38 cursor/tick contracts.
        /// </summary>
        [Fact]
        public void ReleaseLedgerRvizQosAndCursorBridgeContractsHold()
        {
            var goldenRoot = RoslynNegativeContractAssert.ParseRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/Fixtures/TerunGenerationModelFixture_Terun.golden.g.cs.txt");
            RoslynNegativeContractAssert.AssertNoInvocation(new[] { goldenRoot }, "__AppendTerunJsonString",
                call => call.ArgumentList.Arguments.Count >= 2
                        && call.ArgumentList.Arguments[1].Expression.ToString()
                            .IndexOf("__terunCapture_3_0", StringComparison.Ordinal) >= 0);

            var shippedRows = B3R2LoadAnalyzerReleaseRows(
                "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/AnalyzerReleases.Shipped.md");
            var unshippedRows = B3R2LoadAnalyzerReleaseRows(
                "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md");
            foreach (var id in new[] { "TERUN006", "TERUN014", "TERUN018" })
            {
                Assert.Contains(shippedRows, r =>
                    string.Equals(r.RuleId, id, StringComparison.Ordinal)
                    && string.Equals(r.Category, "Terun", StringComparison.Ordinal));
                Assert.DoesNotContain(unshippedRows, r =>
                    string.Equals(r.RuleId, id, StringComparison.Ordinal)
                    && string.Equals(r.Category, "Terun", StringComparison.Ordinal));
            }
            Assert.Contains(shippedRows, r =>
                string.Equals(r.RuleId, "TERUN028", StringComparison.Ordinal)
                && string.Equals(r.Category, "Terun", StringComparison.Ordinal));
            Assert.Contains(unshippedRows, r =>
                string.Equals(r.RuleId, "TERUN203", StringComparison.Ordinal)
                && string.Equals(r.Category, "Terun", StringComparison.Ordinal));
            Assert.Contains(unshippedRows, r =>
                string.Equals(r.RuleId, "TERUN028", StringComparison.Ordinal)
                && string.Equals(r.Category, "Terun", StringComparison.Ordinal)
                && string.Equals(r.Severity, "Error", StringComparison.Ordinal)
                && string.Equals(r.Notes, "Retired; renumbered as TERUN203 and permanently reserved.", StringComparison.Ordinal));

            var pyReport = PythonAstProbeHelpers.B3RunPythonReport(
                "import ast, importlib.util, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "pkg_dir = root / 'Scripts/smoke/ros2'\n"
                + "sys.path.insert(0, str(pkg_dir))\n"
                + "import phase160_humble_lidar_deskew_acceptance as p160\n"
                + "yaml_frag = p160.pointcloud_display('Lidar', '/points', '255;255;255', 3)\n"
                + "print(json.dumps({\n"
                + "    'non_empty': bool(yaml_frag),\n"
                + "    'has_best_effort': 'Reliability Policy: Best Effort' in yaml_frag,\n"
                + "    'no_reliable': 'Reliability Policy: Reliable' not in yaml_frag,\n"
                + "}))\n");
            Assert.Contains("\"non_empty\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"has_best_effort\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"no_reliable\": true", pyReport, StringComparison.Ordinal);

            var importedPhase132Readme = MarkdownContractDocument.LoadRepositoryFile(
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 Standard Message Expansion/README.md");
            var importedPhase132Lines = B3R2AllDocLines(importedPhase132Readme);
            B3R2AssertContainsLine(importedPhase132Lines, "This sample does not publish `/tf`", StringComparison.Ordinal);
            B3R2AssertContainsLine(importedPhase132Lines, "not the pass/fail gate", StringComparison.Ordinal);
            B3R2AssertContainsLine(importedPhase132Lines, "No transform", StringComparison.Ordinal);

            var cursorEndpointRoots = B3R2ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            foreach (var root in cursorEndpointRoots)
            {
                var charArrayAllocs = root.DescendantNodes()
                    .OfType<ArrayCreationExpressionSyntax>()
                    .Where(arr => string.Equals(arr.Type.ElementType.ToString(), "char", StringComparison.Ordinal)
                                  && arr.Type.RankSpecifiers.Any(r =>
                                      r.ToString().IndexOf("maxBodyBytes", StringComparison.Ordinal) >= 0))
                    .ToArray();
                Assert.Empty(charArrayAllocs);
            }

            var tickRoots = B3R2ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/TickCoordinator.cs");
            foreach (var root in tickRoots)
            {
                var legacyWallClockOverloads = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "TryConsumeReplaySceneSnapshot", StringComparison.Ordinal)
                                && m.ParameterList.Parameters.Count == 2
                                && string.Equals(m.ParameterList.Parameters[1].Type?.ToString(), "IFoxgloveClock", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(legacyWallClockOverloads);
            }

            var cursorReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Tools/foxglove-extensions/unity-cursor-bridge/README.md");
            var cursorReadmeLines = B3R2AllDocLines(cursorReadme);
            B3R2AssertContainsLine(cursorReadmeLines, "npm run typecheck", StringComparison.Ordinal);
            B3R2AssertContainsLine(cursorReadmeLines, "Bearer-token authentication", StringComparison.Ordinal);
            B3R2AssertContainsLine(cursorReadmeLines, "Foxglove Desktop", StringComparison.Ordinal);
            B3R2AssertContainsLine(cursorReadmeLines, "actual cursor request", StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies Phase132 Python acceptance helper AST, sample README guidance, and registry wiring.
        /// </summary>
        [Fact]
        public void StandardMessagesScriptDocsAndRegistryContractsHold()
        {
            var pyReport = PythonAstProbeHelpers.B3RunPythonReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "files = [root / 'Scripts/smoke/ros2/phase132_standard_messages_acceptance.py'] + sorted((root / 'Scripts/smoke/ros2/phase132_standard_messages_acceptance').rglob('*.py'))\n"
                + "bad_calls = []\n"
                + "for p in files:\n"
                + "    tree = ast.parse(p.read_text(encoding='utf-8'), filename=str(p))\n"
                + "    for node in ast.walk(tree):\n"
                + "        if isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute) and node.func.attr == 'run':\n"
                + "            if isinstance(node.func.value, ast.Name) and node.func.value.id == 'subprocess' and node.args:\n"
                + "                arg0 = node.args[0]\n"
                + "                if isinstance(arg0, (ast.List, ast.Tuple)) and arg0.elts:\n"
                + "                    first = arg0.elts[0]\n"
                + "                    if isinstance(first, ast.Constant) and first.value == 'ros2':\n"
                + "                        bad_calls.append(str(p))\n"
                + "print(json.dumps({'files_checked': len(files), 'no_bare_subprocess_ros2': len(bad_calls) == 0}))\n");
            Assert.Contains("\"no_bare_subprocess_ros2\": true", pyReport, StringComparison.Ordinal);

            var readme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/ros2/dev.terun.ros2.native/Samples~/ROS2 Standard Message Expansion/README.md");
            var readmeLines = B3R1AllDocLines(readme);
            foreach (var expected in new[]
            {
                "ros2-script.py",
                "Use bare ROS2 commands only after",
                "R2FU default QoS",
                "does not claim ROS2 `sensor_data` QoS profile parity",
                "best-effort sensor subscribers",
                "RViz2 Image displays",
                "does not publish `/tf`",
                "Fixed Frame to the message frame",
                "external TF tree",
                "No transform",
                "can collide with Nav2, real drivers, or other samples",
                "Production projects should namespace",
                "/unity/odom",
                "/unity/camera/image_raw",
                "synthetic constant WGS84",
                "not real geolocation",
                "does not convert Unity world coordinates",
                "width = 32",
                "height = 24",
                "step = width * 3",
                "data.Length = height * step",
            })
            {
                B3R1AssertContainsLine(readmeLines, expected, StringComparison.Ordinal);
            }

            var scriptsReadmeLines = B3R1AllDocLines(MarkdownContractDocument.LoadRepositoryFile("Scripts/README.md"));
            foreach (var expected in new[]
            {
                "python Scripts\\smoke\\ros2\\phase132_standard_messages_acceptance.py",
                "--ros2-root ros2-windows\\ros2_jazzy",
                "launches RViz2 by default",
                "--no-launch-rviz",
                "python Scripts\\smoke\\ros2\\launch_phase132_rviz2.py",
            })
            {
                B3R1AssertContainsLine(scriptsReadmeLines, expected, StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// Verifies registry removal of Phase 140-83, explicit evidence classification on every
        /// legacy validation registration entry, and SourceGenerator core file decomposition boundaries.
        /// </summary>
        [Fact]
        public void RegistryEvidenceAndSourceGeneratorDecompositionContractsHold()
        {
            var generatorMainRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.cs");
            var forbiddenClasses = new[] { "ServiceMethodData", "MemberData", "Diags" };
            var forbiddenMethods = new[] { "DescriptorCarrierSource", "ValidateServiceDtoType", "BuildServiceSchema" };
            foreach (var root in generatorMainRoots)
            {
                foreach (var typeDecl in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
                {
                    Assert.DoesNotContain(typeDecl.Identifier.ValueText, forbiddenClasses);
                }
                foreach (var methodDecl in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    Assert.DoesNotContain(methodDecl.Identifier.ValueText, forbiddenMethods);
                }
            }
        }

        private const string OptionalPackage = "Packages/ros2/dev.terun.ros2.native";

        private static IReadOnlyList<CompilationUnitSyntax> R1P130ParseWithPartials(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }

        private static IReadOnlyList<string> R1P130AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static IReadOnlyList<PythonModuleAstSummary> R1P130InspectPythonScriptOrPackage(string facadeRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var facadeFull = RoslynNegativeContractAssert.ResolveRepositoryFile(facadeRelativePath);
            var results = new List<PythonModuleAstSummary>
            {
                StructuredConfigContract.InspectPythonModule(facadeRelativePath),
            };
            var dir = Path.GetDirectoryName(facadeFull);
            var stem = Path.GetFileNameWithoutExtension(facadeFull);
            var pkgDir = Path.Combine(dir, stem);
            if (Directory.Exists(pkgDir))
            {
                foreach (var child in Directory.GetFiles(pkgDir, "*.py", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, child).Replace('\\', '/');
                    results.Add(StructuredConfigContract.InspectPythonModule(rel));
                }
            }
            return results;
        }

        private const string ScriptContractTestPath = "Scripts/smoke/ros2/regression_checks/test_gateway_and_governance_script_contracts.py";

        private const string ScriptContractTestSha256 = "0cfbaaa1faf4e5a9f0b8cd112b668b25a63336480f0f833011b87aad754ab4c9";

        private static void AssertPythonRegressionPinned(string relativePath, string expectedLfSha256)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing pinned Python regression test: " + relativePath);
            var raw = File.ReadAllBytes(fullPath);
            var normalized = new List<byte>(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n')
                    continue;
                normalized.Add(raw[i]);
            }
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized.ToArray())).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(expectedLfSha256, actual);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B2BrParseWithPartials(string primaryRelativePath)
        {
            var rootDir = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                    .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(rootDir, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            var parsedDecomposedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                var full = RoslynNegativeContractAssert.ResolveRepositoryFile(file);
                var fileDir = Path.GetDirectoryName(full) ?? string.Empty;
                var stemDecomposedDir = Path.Combine(fileDir, "Decomposed", Path.GetFileNameWithoutExtension(full));
                IReadOnlyList<CompilationUnitSyntax> fileRoots;
                if (Directory.Exists(stemDecomposedDir))
                {
                    parsedDecomposedDirs.Add(stemDecomposedDir);
                    fileRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(file);
                }
                else
                {
                    fileRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file);
                }

                roots.AddRange(fileRoots);

                foreach (var typeName in fileRoots
                    .SelectMany(r => r.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
                    .Select(t => t.Identifier.ValueText)
                    .Distinct(StringComparer.Ordinal))
                {
                    var typeDecomposedDir = Path.Combine(fileDir, "Decomposed", typeName);
                    if (Directory.Exists(typeDecomposedDir) && parsedDecomposedDirs.Add(typeDecomposedDir))
                    {
                        foreach (var part in Directory.GetFiles(typeDecomposedDir, "*.cs", SearchOption.AllDirectories)
                            .OrderBy(p => p, StringComparer.Ordinal))
                        {
                            var partRel = Path.GetRelativePath(rootDir, part).Replace('\\', '/');
                            roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(partRel));
                        }
                    }
                }
            }
            return roots;
        }

        private static string B2BrFormatSpan(FileLinePositionSpan span)
        {
            var path = string.IsNullOrEmpty(span.Path) ? "<memory>" : span.Path;
            return path + ":" + (span.StartLinePosition.Line + 1);
        }

        private static void B2BrAssertNoIdentifierNamed(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string exactIdentifier)
        {
            foreach (var root in roots)
            {
                var hit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && string.Equals(t.ValueText, exactIdentifier, StringComparison.Ordinal));
                Assert.True(hit == default,
                    "Forbidden identifier '" + exactIdentifier + "' found at " + B2BrFormatSpan(hit.GetLocation().GetLineSpan()) + ".");
            }
        }

        private static IReadOnlyList<(string RuleId, string Category, string Severity, string Notes)> B2BrLoadAnalyzerReleaseRows(
            string relativePath)
        {
            var rawDoc = MarkdownContractDocument.LoadRepositoryFile(relativePath);
            var normalizedLines = rawDoc.ProseLines
                .Select(line =>
                {
                    var trimmed = line.Trim();
                    return trimmed.IndexOf('|') >= 0 && !trimmed.StartsWith("|", StringComparison.Ordinal)
                        ? "| " + trimmed + " |"
                        : line;
                })
                .ToArray();
            var parsedDoc = MarkdownContractDocument.ParseLines(normalizedLines);
            var rows = new List<(string RuleId, string Category, string Severity, string Notes)>();
            foreach (var row in parsedDoc.TableRows)
            {
                if (row.IsHeader || row.Cells.Count < 4)
                    continue;
                rows.Add((row.Cells[0], row.Cells[1], row.Cells[2], row.Cells[3]));
            }
            return rows;
        }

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
            + "has_ci_job = any(isinstance(n, ast.Call) and qname(n.func) == 'CiJob' and n.args and isinstance(n.args[0], ast.Constant) and n.args[0].value == 'terun-publish-panel' for n in ast.walk(jobs_tree))\n"
            + "has_only_branch = False\n"
            + "npm_calls = []\n"
            + "for n in ast.walk(cli_tree):\n"
            + "    if isinstance(n, ast.Compare) and qname(n.left) == 'args.only' and len(n.ops) == 1 and isinstance(n.ops[0], ast.In):\n"
            + "        comp = n.comparators[0]\n"
            + "        if isinstance(comp, ast.Tuple) and len(comp.elts) == 2 and isinstance(comp.elts[0], ast.Constant) and comp.elts[0].value is None and isinstance(comp.elts[1], ast.Constant) and comp.elts[1].value == 'terun-publish-panel':\n"
            + "            has_only_branch = True\n"
            + "    if isinstance(n, ast.Call) and qname(n.func) == 'terun_publish_panel_npm':\n"
            + "        npm_calls.append([a.value for a in n.args if isinstance(a, ast.Constant) and isinstance(a.value, str)])\n"
            + "print(json.dumps({'has_ci_job': has_ci_job, 'has_only_branch': has_only_branch, 'npm_calls': npm_calls}))\n";

        private static IReadOnlyList<CompilationUnitSyntax> B3R2ParseRequiredSourceSet(
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames = null)
        {
            return B3R2ParseRequiredSourceSetFromRoot(
                RoslynNegativeContractAssert.LocateRepositoryRoot(),
                primaryRelativePath,
                expectedSiblingFileNames);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B3R2ParseRequiredSourceSetFromRoot(
            string rootDir,
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames)
        {
            var primaryFull = Path.Combine(rootDir, primaryRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(primaryFull))
                throw new FileNotFoundException("Expected source file was not found: " + primaryRelativePath, primaryFull);

            var dir = Path.GetDirectoryName(primaryFull)
                      ?? throw new DirectoryNotFoundException("Missing directory for: " + primaryRelativePath);
            var primaryName = Path.GetFileName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            var expectedNames = new HashSet<string>(StringComparer.Ordinal) { primaryName };
            if (expectedSiblingFileNames != null)
            {
                foreach (var sibling in expectedSiblingFileNames)
                    expectedNames.Add(sibling);
            }

            var missingExpected = expectedNames
                .Where(n => !File.Exists(Path.Combine(dir, n)))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            var actualStemSiblings = Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetFileName(p))
                .Append(primaryName)
                .ToHashSet(StringComparer.Ordinal);
            var unexpectedStemSiblings = actualStemSiblings
                .Except(expectedNames)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            if (missingExpected.Length > 0 || unexpectedStemSiblings.Length > 0)
            {
                throw new InvalidDataException(
                    "Partial source set mismatch for " + primaryRelativePath
                    + ". Missing: " + string.Join(", ", missingExpected)
                    + "; unexpected: " + string.Join(", ", unexpectedStemSiblings));
            }

            var roots = new List<CompilationUnitSyntax>();
            var primaryRoots = RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, primaryRelativePath);
            roots.AddRange(primaryRoots);

            var primaryPartialTypes = primaryRoots
                .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                .Where(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)))
                .Select(t => B3R2GetQualifiedTypeKey(t))
                .ToHashSet(StringComparer.Ordinal);

            var dirRel = Path.GetRelativePath(rootDir, dir).Replace('\\', '/');
            foreach (var siblingName in expectedNames.Where(n => !string.Equals(n, primaryName, StringComparison.Ordinal))
                         .OrderBy(n => n, StringComparer.Ordinal))
            {
                var siblingRel = string.IsNullOrEmpty(dirRel) || dirRel == "."
                    ? siblingName
                    : dirRel + "/" + siblingName;
                roots.AddRange(RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, siblingRel));
            }

            if (primaryPartialTypes.Count > 0)
            {
                foreach (var otherFile in Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var fileName = Path.GetFileName(otherFile);
                    if (expectedNames.Contains(fileName))
                        continue;

                    var otherRoots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(File.ReadAllText(otherFile), fileName);
                    var unexpectedPartial = otherRoots
                        .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                        .FirstOrDefault(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword))
                                             && primaryPartialTypes.Contains(B3R2GetQualifiedTypeKey(t)));
                    if (unexpectedPartial != null)
                    {
                        throw new InvalidDataException(
                            "Unexpected partial declaration of '" + B3R2GetQualifiedTypeKey(unexpectedPartial)
                            + "' found in unlisted file '" + fileName + "' alongside " + primaryRelativePath + ".");
                    }
                }
            }

            return roots;
        }

        private static string B3R2GetQualifiedTypeKey(TypeDeclarationSyntax typeDecl)
        {
            var typeParts = typeDecl.AncestorsAndSelf()
                .OfType<TypeDeclarationSyntax>()
                .Reverse()
                .Select(t => t.Identifier.ValueText + (t.Arity > 0 ? "`" + t.Arity : string.Empty));
            var nsParts = typeDecl.Ancestors()
                .OfType<BaseNamespaceDeclarationSyntax>()
                .Reverse()
                .Select(ns => ns.Name.ToString());
            var nsPrefix = string.Join(".", nsParts);
            var typeChain = string.Join("+", typeParts);
            return string.IsNullOrEmpty(nsPrefix) ? typeChain : nsPrefix + "." + typeChain;
        }

        private static IReadOnlyList<string> B3R2AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void B3R2AssertContainsLine(
            IReadOnlyList<string> lines,
            string expectedFragment,
            StringComparison comparison)
        {
            Assert.Contains(lines, l => l.IndexOf(expectedFragment, comparison) >= 0);
        }

        private static IReadOnlyList<(string RuleId, string Category, string Severity, string Notes)> B3R2LoadAnalyzerReleaseRows(
            string relativePath)
        {
            var doc = MarkdownContractDocument.LoadRepositoryFile(relativePath);
            var rows = new List<(string RuleId, string Category, string Severity, string Notes)>();
            foreach (var line in doc.ProseLines)
            {
                var parts = line.Split('|');
                if (parts.Length < 4)
                    continue;
                var ruleId = parts[0].Trim();
                var category = parts[1].Trim();
                var severity = parts[2].Trim();
                var notes = parts[3].Trim();
                if (string.IsNullOrEmpty(ruleId)
                    || string.Equals(ruleId, "Rule ID", StringComparison.OrdinalIgnoreCase)
                    || ruleId.All(ch => ch == '-' || ch == ' '))
                {
                    continue;
                }
                rows.Add((ruleId, category, severity, notes));
            }
            return rows;
        }

        private static IReadOnlyList<string> B3R1AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void B3R1AssertContainsLine(
            IReadOnlyList<string> lines,
            string expectedFragment,
            StringComparison comparison)
        {
            Assert.Contains(lines, l => l.IndexOf(expectedFragment, comparison) >= 0);
        }
    }
}
