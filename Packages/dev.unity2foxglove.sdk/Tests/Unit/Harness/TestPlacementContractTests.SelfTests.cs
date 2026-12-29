// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Synthetic self-tests for TestPlacementContractTests rules R1-R4.

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed partial class TestPlacementContractTests
    {
        /// <summary>Verifies R1 flags unknown folders, root additions, and stale counts while allowing valid domains.</summary>
        [Fact]
        public void PlacementRuleReportsViolationsAndAcceptsAllowedPaths()
        {
            var sdkCounts = new Dictionary<string, int>(StringComparer.Ordinal) { { "Harness", 1 }, { "(root)", 1 } };
            var bridgeCounts = new Dictionary<string, int>(StringComparer.Ordinal) { { "(root)", 0 } };

            Assert.Empty(EvaluatePlacement(
                new[]
                {
                    SdkUnitRoot + "Mcap/ReaderTests.cs",
                    SdkUnitRoot + "Sensors/LidarTests.cs",
                    SdkUnitRoot + "Harness/GuardTests.cs",
                    SdkUnitRoot + "RootTests.cs",
                    BridgeUnitRoot + "Runtime/ConnectionTests.cs",
                },
                sdkCounts,
                bridgeCounts));

            var unknown = EvaluatePlacement(
                new[]
                {
                    SdkUnitRoot + "Misc/BadTests.cs",
                    SdkUnitRoot + "Harness/GuardTests.cs",
                    SdkUnitRoot + "RootTests.cs",
                },
                sdkCounts,
                bridgeCounts);
            Assert.Contains(unknown, message => message.Contains("Misc", StringComparison.Ordinal) && message.Contains("CONTRIBUTING.md", StringComparison.Ordinal));
            Assert.DoesNotContain(unknown, message => message.Contains("Fixtures", StringComparison.Ordinal) || message.Contains("TestHelpers", StringComparison.Ordinal));

            var harnessIncrease = EvaluatePlacement(
                new[]
                {
                    SdkUnitRoot + "Harness/GuardTests.cs",
                    SdkUnitRoot + "Harness/ExtraGuardTests.cs",
                    SdkUnitRoot + "RootTests.cs",
                },
                sdkCounts,
                bridgeCounts);
            Assert.Contains(harnessIncrease, message => message.Contains("Plan 245 T3", StringComparison.Ordinal) && message.Contains("TestPlacementContractTests.cs", StringComparison.Ordinal));

            var rootIncrease = EvaluatePlacement(
                new[]
                {
                    SdkUnitRoot + "Harness/GuardTests.cs",
                    SdkUnitRoot + "RootOneTests.cs",
                    SdkUnitRoot + "RootTwoTests.cs",
                },
                sdkCounts,
                bridgeCounts);
            Assert.Contains(rootIncrease, message => message.Contains("(root)", StringComparison.Ordinal));

            var stale = EvaluatePlacement(
                new[] { SdkUnitRoot + "RootTests.cs" },
                sdkCounts,
                bridgeCounts);
            Assert.Contains(stale, message => message.Contains("Harness", StringComparison.Ordinal) && message.Contains("lower", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Verifies R2 is case-sensitive, catches batch words, and rejects stale ceilings.</summary>
        [Fact]
        public void BatchWordRuleIsCaseSensitiveAndEnforcesExactCeiling()
        {
            Assert.Empty(EvaluateBatchWordNames(
                new[]
                {
                    SdkUnitRoot + "Terun/PreviewSceneTests.cs",
                    SdkUnitRoot + "Mcap/McapReaderReviewTests.cs",
                },
                ceiling: 1));

            var increased = EvaluateBatchWordNames(
                new[]
                {
                    SdkUnitRoot + "Mcap/McapReaderReviewTests.cs",
                    BridgeUnitRoot + "Runtime/BridgeClosureTests.cs",
                },
                ceiling: 1);
            Assert.Contains(increased, message => message.Contains("Review", StringComparison.Ordinal) && message.Contains("CONTRIBUTING.md", StringComparison.Ordinal));

            var stale = EvaluateBatchWordNames(
                new[] { SdkUnitRoot + "Terun/PreviewSceneTests.cs" },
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
                "using Xunit; namespace Demo { public class CustomFactTests { [LinuxOnlyFact] public void CallsTarget() => new TargetTests().ChecksThing(); } }";

            Assert.Empty(EvaluateForwarding(
                new[]
                {
                    new KeyValuePair<string, string>("TargetTests.cs", targetDoc),
                    new KeyValuePair<string, string>("OwnerTests.cs", compliantDoc),
                },
                new HashSet<string>(StringComparer.Ordinal)));

            var inlineViolations = EvaluateForwarding(
                new[]
                {
                    new KeyValuePair<string, string>("TargetTests.cs", targetDoc),
                    new KeyValuePair<string, string>("InlineCallerTests.cs", inlineDoc),
                },
                new HashSet<string>(StringComparer.Ordinal));
            Assert.Contains(inlineViolations, message => message.Contains("InlineCallerTests.CallsTarget", StringComparison.Ordinal) && message.Contains("CONTRIBUTING.md", StringComparison.Ordinal));

            var localViolations = EvaluateForwarding(
                new[]
                {
                    new KeyValuePair<string, string>("TargetTests.cs", targetDoc),
                    new KeyValuePair<string, string>("LocalCallerTests.cs", localVarDoc),
                },
                new HashSet<string>(StringComparer.Ordinal));
            Assert.Contains(localViolations, message => message.Contains("LocalCallerTests.CallsTarget", StringComparison.Ordinal));

            var customFactViolations = EvaluateForwarding(
                new[]
                {
                    new KeyValuePair<string, string>("TargetTests.cs", targetDoc),
                    new KeyValuePair<string, string>("CustomFactTests.cs", customFactDoc),
                },
                new HashSet<string>(StringComparer.Ordinal));
            Assert.Single(customFactViolations, message => message.Contains("CustomFactTests.CallsTarget", StringComparison.Ordinal));

            Assert.Empty(EvaluateForwarding(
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

            var branchViolations = EvaluateForwarding(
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

            Assert.Empty(EvaluateWorkflowCoverage(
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
            var missing = EvaluateWorkflowCoverage(
                new[] { new KeyValuePair<string, string>("Tests/Alpha/Alpha.csproj", xunitProject) },
                restoreOnlyWorkflow);
            Assert.Contains(missing, message => message.Contains("Tests/Alpha/Alpha.csproj", StringComparison.Ordinal) && message.Contains("dotnet test", StringComparison.Ordinal));

            var echoedWorkflow = SingleStepWorkflow("linux-xunit", string.Empty, string.Empty, "echo dotnet test Tests/Alpha/Alpha.csproj");
            Assert.Contains(
                EvaluateWorkflowCoverage(
                    new[] { new KeyValuePair<string, string>("Tests/Alpha/Alpha.csproj", xunitProject) },
                    echoedWorkflow),
                message => message.Contains("Tests/Alpha/Alpha.csproj", StringComparison.Ordinal));

            var disabledStepWorkflow = SingleStepWorkflow("linux-xunit", string.Empty, "false", "dotnet test Tests/Alpha/Alpha.csproj");
            Assert.Contains(
                EvaluateWorkflowCoverage(
                    new[] { new KeyValuePair<string, string>("Tests/Alpha/Alpha.csproj", xunitProject) },
                    disabledStepWorkflow),
                message => message.Contains("Tests/Alpha/Alpha.csproj", StringComparison.Ordinal));

            var disabledExprStepWorkflow = SingleStepWorkflow("linux-xunit", string.Empty, "${{ false }}", "dotnet test Tests/Alpha/Alpha.csproj");
            Assert.Contains(
                EvaluateWorkflowCoverage(
                    new[] { new KeyValuePair<string, string>("Tests/Alpha/Alpha.csproj", xunitProject) },
                    disabledExprStepWorkflow),
                message => message.Contains("Tests/Alpha/Alpha.csproj", StringComparison.Ordinal));

            var disabledJobWorkflow = SingleStepWorkflow("linux-xunit", "false", string.Empty, "dotnet test Tests/Alpha/Alpha.csproj");
            Assert.Contains(
                EvaluateWorkflowCoverage(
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
    }
}
