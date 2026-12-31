// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Enforce test placement (R1), batch-word naming (R2), no forwarding (R3), and CI coverage (R4).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Guards SDK and Bridge unit test placement, batch-word filenames, cross-class test forwarding,
    /// and xUnit project execution in <c>.github/workflows/dotnet-tests.yml</c>.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class TestPlacementContractTests
    {
        private static readonly IReadOnlyDictionary<string, int> SdkLegacyCounts =
            new Dictionary<string, int>(StringComparer.Ordinal);

        private static readonly IReadOnlyDictionary<string, int> BridgeLegacyCounts =
            new Dictionary<string, int>(StringComparer.Ordinal);

        private const int LegacyBatchWordCount = 0;

        // Composite conformance vectors executed by name via Scripts/validation/conformance/run_conformance.py.
        private static readonly HashSet<string> AllowedForwardingMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "TerunConformanceVectorTests.DeclarationDefaultsVector",
            "TerunConformanceVectorTests.DualHostVector",
            "TerunConformanceVectorTests.SharedEmitterVector",
            "TerunConformanceVectorTests.OutputFanoutVector",
            "TerunConformanceVectorTests.InputAdmissionVector",
            "TerunConformanceVectorTests.OwnershipVector",
            "TerunConformanceVectorTests.LifecycleVector",
            "TerunConformanceVectorTests.SchemaReplayVector",
            "TerunConformanceVectorTests.AotGeneratedSourceVector",
        };

        /// <summary>Verifies R1: tracked unit test files live in allowed domain directories and legacy counts only shrink.</summary>
        [Fact]
        public void UnitTestsLiveInAllowedDomains()
        {
            var repoRoot = LocateRepoRoot();
            var tracked = ListTrackedFiles(repoRoot, TestPlacementRules.SdkUnitRoot, TestPlacementRules.BridgeUnitRoot)
                .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
                .ToArray();
            var violations = TestPlacementRules.EvaluatePlacement(tracked, SdkLegacyCounts, BridgeLegacyCounts);
            Assert.True(violations.Count == 0, string.Join("\n", violations));
        }

        /// <summary>Verifies R2: unit test filenames do not introduce batch words and the legacy total only shrinks.</summary>
        [Fact]
        public void UnitTestFilenamesAvoidBatchWords()
        {
            var repoRoot = LocateRepoRoot();
            var tracked = ListTrackedFiles(repoRoot, TestPlacementRules.SdkUnitRoot, TestPlacementRules.BridgeUnitRoot)
                .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
                .ToArray();
            var violations = TestPlacementRules.EvaluateBatchWordNames(tracked, LegacyBatchWordCount);
            Assert.True(violations.Count == 0, string.Join("\n", violations));
        }

        /// <summary>Verifies R3: test methods do not forward to another test class's test method.</summary>
        [Fact]
        public void TestMethodsDoNotForwardToOtherTestClasses()
        {
            var repoRoot = LocateRepoRoot();
            var tracked = ListTrackedFiles(repoRoot, TestPlacementRules.SdkUnitRoot, TestPlacementRules.BridgeUnitRoot)
                .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
                .ToArray();
            var documents = tracked
                .Select(path => new KeyValuePair<string, string>(path, File.ReadAllText(Path.Combine(repoRoot, path))))
                .ToArray();
            var violations = TestPlacementRules.EvaluateForwarding(documents, AllowedForwardingMethods);
            Assert.True(violations.Count == 0, string.Join("\n", violations));
        }

        /// <summary>Verifies R4: every tracked csproj with an xUnit PackageReference runs under dotnet test in dotnet-tests.yml.</summary>
        [Fact]
        public void AllXunitProjectsRunInDotnetTestsWorkflow()
        {
            var repoRoot = LocateRepoRoot();
            var projects = ListTrackedFiles(repoRoot, "*.csproj")
                .Where(path => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                .Select(path => new KeyValuePair<string, string>(path, File.ReadAllText(Path.Combine(repoRoot, path))))
                .ToArray();
            var workflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/dotnet-tests.yml");
            var violations = TestPlacementRules.EvaluateWorkflowCoverage(projects, workflow);
            Assert.True(violations.Count == 0, string.Join("\n", violations));
        }

        /// <summary>Verifies R1 flags unknown folders, root additions, and stale counts while allowing valid domains.</summary>
        [Fact]
        public void PlacementRuleReportsViolationsAndAcceptsAllowedPaths()
        {
            var sdkCounts = new Dictionary<string, int>(StringComparer.Ordinal) { { "Harness", 1 }, { "(root)", 1 } };
            var bridgeCounts = new Dictionary<string, int>(StringComparer.Ordinal) { { "(root)", 0 } };

            Assert.Empty(TestPlacementRules.EvaluatePlacement(
                new[]
                {
                    TestPlacementRules.SdkUnitRoot + "Mcap/ReaderTests.cs",
                    TestPlacementRules.SdkUnitRoot + "Sensors/LidarTests.cs",
                    TestPlacementRules.SdkUnitRoot + "Harness/GuardTests.cs",
                    TestPlacementRules.SdkUnitRoot + "RootTests.cs",
                    TestPlacementRules.BridgeUnitRoot + "Runtime/ConnectionTests.cs",
                },
                sdkCounts,
                bridgeCounts));

            var unknown = TestPlacementRules.EvaluatePlacement(
                new[]
                {
                    TestPlacementRules.SdkUnitRoot + "Misc/BadTests.cs",
                    TestPlacementRules.SdkUnitRoot + "Harness/GuardTests.cs",
                    TestPlacementRules.SdkUnitRoot + "RootTests.cs",
                },
                sdkCounts,
                bridgeCounts);
            Assert.Contains(unknown, message => message.Contains("Misc", StringComparison.Ordinal) && message.Contains("CONTRIBUTING.md", StringComparison.Ordinal));
            Assert.DoesNotContain(unknown, message => message.Contains("Fixtures", StringComparison.Ordinal) || message.Contains("TestHelpers", StringComparison.Ordinal));

            var harnessIncrease = TestPlacementRules.EvaluatePlacement(
                new[]
                {
                    TestPlacementRules.SdkUnitRoot + "Harness/GuardTests.cs",
                    TestPlacementRules.SdkUnitRoot + "Harness/ExtraGuardTests.cs",
                    TestPlacementRules.SdkUnitRoot + "RootTests.cs",
                },
                sdkCounts,
                bridgeCounts);
            Assert.Contains(harnessIncrease, message => message.Contains("Harness", StringComparison.Ordinal) && message.Contains("increased", StringComparison.Ordinal));

            var emptyLegacy = new Dictionary<string, int>(StringComparer.Ordinal);
            Assert.Empty(TestPlacementRules.EvaluatePlacement(
                new[]
                {
                    TestPlacementRules.SdkUnitRoot + "Harness/GuardTests.cs",
                    TestPlacementRules.SdkUnitRoot + "Harness/ExtraGuardTests.cs",
                },
                emptyLegacy,
                emptyLegacy));
            var closedOut = TestPlacementRules.EvaluatePlacement(
                new[]
                {
                    TestPlacementRules.SdkUnitRoot + "Decomposed/OldTests.cs",
                    TestPlacementRules.SdkUnitRoot + "SdkRosBoundaryValidation/OldTests.cs",
                    TestPlacementRules.SdkUnitRoot + "RootTests.cs",
                    TestPlacementRules.BridgeUnitRoot + "Ros2BridgeRuntimeValidation/OldTests.cs",
                    TestPlacementRules.BridgeUnitRoot + "RootTests.cs",
                },
                emptyLegacy,
                emptyLegacy);
            Assert.Contains(closedOut, message => message.Contains("Decomposed", StringComparison.Ordinal));
            Assert.Contains(closedOut, message => message.Contains("SdkRosBoundaryValidation", StringComparison.Ordinal));
            Assert.Contains(closedOut, message => message.Contains("Ros2BridgeRuntimeValidation", StringComparison.Ordinal));
            Assert.Equal(5, closedOut.Count);

            var rootIncrease = TestPlacementRules.EvaluatePlacement(
                new[]
                {
                    TestPlacementRules.SdkUnitRoot + "Harness/GuardTests.cs",
                    TestPlacementRules.SdkUnitRoot + "RootOneTests.cs",
                    TestPlacementRules.SdkUnitRoot + "RootTwoTests.cs",
                },
                sdkCounts,
                bridgeCounts);
            Assert.Contains(rootIncrease, message => message.Contains("(root)", StringComparison.Ordinal));

            var stale = TestPlacementRules.EvaluatePlacement(
                new[] { TestPlacementRules.SdkUnitRoot + "RootTests.cs" },
                sdkCounts,
                bridgeCounts);
            Assert.Contains(stale, message => message.Contains("Harness", StringComparison.Ordinal) && message.Contains("lower", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Verifies R2 is case-sensitive, catches batch words, and rejects stale ceilings.</summary>
        [Fact]
        public void BatchWordRuleIsCaseSensitiveAndEnforcesExactCeiling()
        {
            Assert.Empty(TestPlacementRules.EvaluateBatchWordNames(
                new[]
                {
                    TestPlacementRules.SdkUnitRoot + "Terun/PreviewSceneTests.cs",
                    TestPlacementRules.SdkUnitRoot + "Mcap/McapReaderReviewTests.cs",
                },
                ceiling: 1));

            var increased = TestPlacementRules.EvaluateBatchWordNames(
                new[]
                {
                    TestPlacementRules.SdkUnitRoot + "Mcap/McapReaderReviewTests.cs",
                    TestPlacementRules.BridgeUnitRoot + "Runtime/BridgeClosureTests.cs",
                },
                ceiling: 1);
            Assert.Contains(increased, message => message.Contains("Review", StringComparison.Ordinal) && message.Contains("CONTRIBUTING.md", StringComparison.Ordinal));

            var stale = TestPlacementRules.EvaluateBatchWordNames(
                new[] { TestPlacementRules.SdkUnitRoot + "Terun/PreviewSceneTests.cs" },
                ceiling: 1);
            Assert.Contains(stale, message => message.Contains("lower", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Verifies R3 catches inline, local-variable, profile-branch, and custom *Fact/*Theory forwarding.</summary>
        [Fact]
        public void ForwardingRuleCatchesInlineAndLocalVariableCallsAndAcceptsCompliantTests()
        {
            const string targetDoc =
                "using Xunit; namespace Demo { public class TargetTests { [Fact] public void ChecksThing() {} } }";
            const string compliantDoc =
                "using Xunit; namespace Demo { public class OwnerTests { [Fact] public void OwnCheck() { var helper = new Helper(); helper.Run(); } } public class Helper { public void Run() {} } }";
            const string inlineDoc =
                "using Xunit; namespace Demo { public class InlineCallerTests { [Fact] public void CallsTarget() => new TargetTests().ChecksThing(); } }";
            const string localVarDoc =
                "using Xunit; namespace Demo { public class LocalCallerTests { [Fact] public void CallsTarget() { var target = new TargetTests(); target.ChecksThing(); } } }";
            const string customFactDoc =
                "using Xunit; namespace Demo { public class CustomFactTests { [" + "LinuxOnlyFact] public void CallsTarget() => new TargetTests().ChecksThing(); } }";

            Assert.Empty(TestPlacementRules.EvaluateForwarding(
                new[]
                {
                    new KeyValuePair<string, string>("TargetTests.cs", targetDoc),
                    new KeyValuePair<string, string>("OwnerTests.cs", compliantDoc),
                },
                new HashSet<string>(StringComparer.Ordinal)));

            var inlineViolations = TestPlacementRules.EvaluateForwarding(
                new[]
                {
                    new KeyValuePair<string, string>("TargetTests.cs", targetDoc),
                    new KeyValuePair<string, string>("InlineCallerTests.cs", inlineDoc),
                },
                new HashSet<string>(StringComparer.Ordinal));
            Assert.Contains(inlineViolations, message => message.Contains("InlineCallerTests.CallsTarget", StringComparison.Ordinal) && message.Contains("CONTRIBUTING.md", StringComparison.Ordinal));

            var localViolations = TestPlacementRules.EvaluateForwarding(
                new[]
                {
                    new KeyValuePair<string, string>("TargetTests.cs", targetDoc),
                    new KeyValuePair<string, string>("LocalCallerTests.cs", localVarDoc),
                },
                new HashSet<string>(StringComparer.Ordinal));
            Assert.Contains(localViolations, message => message.Contains("LocalCallerTests.CallsTarget", StringComparison.Ordinal));

            var customFactViolations = TestPlacementRules.EvaluateForwarding(
                new[]
                {
                    new KeyValuePair<string, string>("TargetTests.cs", targetDoc),
                    new KeyValuePair<string, string>("CustomFactTests.cs", customFactDoc),
                },
                new HashSet<string>(StringComparer.Ordinal));
            Assert.Single(customFactViolations, message => message.Contains("CustomFactTests.CallsTarget", StringComparison.Ordinal));

            Assert.Empty(TestPlacementRules.EvaluateForwarding(
                new[]
                {
                    new KeyValuePair<string, string>("TargetTests.cs", targetDoc),
                    new KeyValuePair<string, string>("InlineCallerTests.cs", inlineDoc),
                },
                new HashSet<string>(StringComparer.Ordinal) { "InlineCallerTests.CallsTarget" }));

            const string defaultBranchDoc =
                "using Xunit; namespace Demo { #if !MANAGER_PRODUCTION_BOUNDARY\n public class DefaultBranchTests { [Fact] public void CallsTarget() => new TargetTests().ChecksThing(); } #endif\n }";
            const string boundaryBranchDoc =
                "using Xunit; namespace Demo { #if MANAGER_PRODUCTION_BOUNDARY\n public class BoundaryBranchTests { [Fact] public void CallsTarget() => new TargetTests().ChecksThing(); } #endif\n }";
            const string nonNativeBranchDoc =
                "using Xunit; namespace Demo { #if !UNITY2FOXGLOVE_ROS2_FOR_UNITY\n public class NonNativeBranchTests { [Fact] public void CallsTarget() => new TargetTests().ChecksThing(); } #endif\n }";

            var branchViolations = TestPlacementRules.EvaluateForwarding(
                new[]
                {
                    new KeyValuePair<string, string>("TargetTests.cs", targetDoc),
                    new KeyValuePair<string, string>("DefaultBranchTests.cs", defaultBranchDoc),
                    new KeyValuePair<string, string>("BoundaryBranchTests.cs", boundaryBranchDoc),
                    new KeyValuePair<string, string>("NonNativeBranchTests.cs", nonNativeBranchDoc),
                },
                new HashSet<string>(StringComparer.Ordinal));
            Assert.Single(branchViolations, message => message.Contains("DefaultBranchTests.CallsTarget", StringComparison.Ordinal));
            Assert.Single(branchViolations, message => message.Contains("BoundaryBranchTests.CallsTarget", StringComparison.Ordinal));
            Assert.Single(branchViolations, message => message.Contains("NonNativeBranchTests.CallsTarget", StringComparison.Ordinal));
        }

        /// <summary>Verifies R4 ignores XML comments mentioning xunit and requires enabled direct dotnet test steps.</summary>
        [Fact]
        public void WorkflowCoverageRuleChecksPackageReferenceAndDotnetTestSteps()
        {
            const string xunitProject =
                "<Project><ItemGroup><PackageReference Include=\"xunit\" Version=\"2.9.2\" /></ItemGroup></Project>";
            const string commentOnlyProject =
                "<Project><!-- Same compile surface as the xUnit lane. --></Project>";

            var coveredWorkflow = SingleStepWorkflow(
                "linux-xunit",
                string.Empty,
                string.Empty,
                "dotnet test --no-restore Tests/Alpha/Alpha.csproj --logger trx");

            Assert.Empty(TestPlacementRules.EvaluateWorkflowCoverage(
                new[]
                {
                    new KeyValuePair<string, string>("Tests/Alpha/Alpha.csproj", xunitProject),
                    new KeyValuePair<string, string>("Scripts/Probe/Probe.csproj", commentOnlyProject),
                },
                coveredWorkflow));

            var restoreOnlyWorkflow = SingleStepWorkflow(
                "linux-xunit",
                string.Empty,
                string.Empty,
                "dotnet restore Tests/Alpha/Alpha.csproj");
            var missing = TestPlacementRules.EvaluateWorkflowCoverage(
                new[] { new KeyValuePair<string, string>("Tests/Alpha/Alpha.csproj", xunitProject) },
                restoreOnlyWorkflow);
            Assert.Contains(missing, message => message.Contains("Tests/Alpha/Alpha.csproj", StringComparison.Ordinal) && message.Contains("dotnet test", StringComparison.Ordinal));

            var echoedWorkflow = SingleStepWorkflow("linux-xunit", string.Empty, string.Empty, "echo dotnet test Tests/Alpha/Alpha.csproj");
            Assert.Contains(
                TestPlacementRules.EvaluateWorkflowCoverage(
                    new[] { new KeyValuePair<string, string>("Tests/Alpha/Alpha.csproj", xunitProject) },
                    echoedWorkflow),
                message => message.Contains("Tests/Alpha/Alpha.csproj", StringComparison.Ordinal));

            var disabledStepWorkflow = SingleStepWorkflow("linux-xunit", string.Empty, "false", "dotnet test Tests/Alpha/Alpha.csproj");
            Assert.Contains(
                TestPlacementRules.EvaluateWorkflowCoverage(
                    new[] { new KeyValuePair<string, string>("Tests/Alpha/Alpha.csproj", xunitProject) },
                    disabledStepWorkflow),
                message => message.Contains("Tests/Alpha/Alpha.csproj", StringComparison.Ordinal));

            var disabledExprStepWorkflow = SingleStepWorkflow("linux-xunit", string.Empty, "${{ false }}", "dotnet test Tests/Alpha/Alpha.csproj");
            Assert.Contains(
                TestPlacementRules.EvaluateWorkflowCoverage(
                    new[] { new KeyValuePair<string, string>("Tests/Alpha/Alpha.csproj", xunitProject) },
                    disabledExprStepWorkflow),
                message => message.Contains("Tests/Alpha/Alpha.csproj", StringComparison.Ordinal));

            var disabledJobWorkflow = SingleStepWorkflow("linux-xunit", "false", string.Empty, "dotnet test Tests/Alpha/Alpha.csproj");
            Assert.Contains(
                TestPlacementRules.EvaluateWorkflowCoverage(
                    new[] { new KeyValuePair<string, string>("Tests/Alpha/Alpha.csproj", xunitProject) },
                    disabledJobWorkflow),
                message => message.Contains("Tests/Alpha/Alpha.csproj", StringComparison.Ordinal));
        }

        private static GitHubWorkflowModel SingleStepWorkflow(string jobId, string jobIf, string stepIf, string run)
            => new GitHubWorkflowModel(
                "dotnet tests",
                new StructuredYamlMapping(Array.Empty<KeyValuePair<string, StructuredYamlNode>>()),
                new Dictionary<string, GitHubWorkflowJob>(StringComparer.Ordinal)
                {
                    {
                        jobId,
                        new GitHubWorkflowJob(
                            jobId,
                            jobId,
                            Array.Empty<string>(),
                            Array.Empty<string>(),
                            jobIf,
                            new[]
                            {
                                new GitHubWorkflowStep(string.Empty, "Step", string.Empty, run, stepIf, null, null),
                            },
                            null)
                    },
                });

        private static string LocateRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, ".github", "workflows", "dotnet-tests.yml")))
                    return dir.FullName;
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private static IReadOnlyList<string> ListTrackedFiles(string repoRoot, params string[] pathspecs)
        {
            var info = new ProcessStartInfo("git")
            {
                WorkingDirectory = repoRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            info.ArgumentList.Add("ls-files");
            info.ArgumentList.Add("--");
            foreach (var spec in pathspecs)
                info.ArgumentList.Add(spec);

            using var process = Process.Start(info)
                ?? throw new InvalidOperationException("Failed to start git ls-files.");
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"git ls-files failed ({process.ExitCode}): {stderr}");

            return stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Replace('\\', '/'))
                .ToArray();
        }
    }
}
