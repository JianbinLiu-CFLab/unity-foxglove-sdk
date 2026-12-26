// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness/Contracts
// Purpose: Self-tests for the Plan 233B shared structured contract foundation (positive and fail-closed checks).

using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using Xunit.Sdk;

namespace Unity.FoxgloveSDK.UnitTests.Harness.Contracts
{
    [Trait("Domain", "Harness")]
    public sealed class ContractFoundationSelfTests
    {
        [Fact]
        public void RoslynNegativeContractAssertCatchesForbiddenCallsAcrossConditionalBranches()
        {
            const string guardedViolation =
                "public static class Sample {\n"
                + "    public static void Run() {\n"
                + "#if UNITY_5_3_OR_NEWER && UNITY_STANDALONE_WIN && !UNITY_EDITOR\n"
                + "        ForbiddenSink.PublishRos2Cdr();\n"
                + "#endif\n"
                + "    }\n"
                + "}\n";

            var trees = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(guardedViolation);
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoInvocation(trees, "PublishRos2Cdr"));

            const string cleanSource =
                "public static class Sample {\n"
                + "    public static void Run() { SafeSink.PublishSafe(); }\n"
                + "}\n";
            var cleanTrees = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(cleanSource);
            RoslynNegativeContractAssert.AssertNoInvocation(cleanTrees, "PublishRos2Cdr");
        }

        [Fact]
        public void RoslynNegativeContractAssertEnforcesUsingScopeBranchMutationFieldAndCallOrder()
        {
            const string source =
                "using System;\n"
                + "using Unity.FoxgloveSDK.Ros2BridgeOther;\n"
                + "public sealed class SampleComponent {\n"
                + "    private bool _enabled = true;\n"
                + "    private readonly int _brokenReadonly = 5;\n"
                + "    public void Handle(int kind) {\n"
                + "        switch (kind) {\n"
                + "            case 1:\n"
                + "                _enabled = false;\n"
                + "                break;\n"
                + "            case 2:\n"
                + "                break;\n"
                + "        }\n"
                + "    }\n"
                + "    public void Shutdown(bool skip) {\n"
                + "        if (skip) { EarlyExit(); return; }\n"
                + "        RestoreManifest();\n"
                + "        ClearState();\n"
                + "        FinalizeExit();\n"
                + "    }\n"
                + "}\n";

            var root = RoslynNegativeContractAssert.ParseSourceText(source);
            RoslynNegativeContractAssert.AssertNoUsingDirective(new[] { root }, "Unity.FoxgloveSDK.Ros2Bridge");
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoUsingDirective(new[] { root }, "Unity.FoxgloveSDK.Ros2BridgeOther"));

            var cls = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single();
            RoslynNegativeContractAssert.AssertFieldContract(
                cls,
                "_enabled",
                "bool",
                requiredModifiers: new[] { SyntaxKind.PrivateKeyword },
                forbiddenModifiers: new[] { SyntaxKind.ReadOnlyKeyword, SyntaxKind.ConstKeyword },
                expectedInitializerExpression: "true");
            Assert.Throws<FalseException>(() =>
                RoslynNegativeContractAssert.AssertFieldContract(
                    cls,
                    "_brokenReadonly",
                    "int",
                    forbiddenModifiers: new[] { SyntaxKind.ReadOnlyKeyword },
                    expectedInitializerExpression: "5"));

            var sections = root.DescendantNodes().OfType<SwitchSectionSyntax>().ToArray();
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoAssignmentToIdentifier(sections[0], "_enabled"));
            RoslynNegativeContractAssert.AssertNoAssignmentToIdentifier(sections[1], "_enabled");

            var shutdown = RoslynNegativeContractAssert.FindMethodsByName(root, "Shutdown").Single();
            RoslynNegativeContractAssert.AssertTopLevelCallOrder(
                shutdown.Body, "RestoreManifest", "ClearState", "FinalizeExit");
            Assert.Throws<TrueException>(() =>
                RoslynNegativeContractAssert.AssertTopLevelCallOrder(
                    shutdown.Body, "ClearState", "RestoreManifest"));
            Assert.Throws<TrueException>(() =>
                RoslynNegativeContractAssert.AssertTopLevelCallOrder(
                    shutdown.Body, "EarlyExit", "RestoreManifest"));
        }

        [Fact]
        public void MarkdownContractDocumentParsesHeadingsCodeBlocksTablesLinksAndInlineTokens()
        {
            var lines = new[]
            {
                "# Main Guide",
                "",
                "Use `dotnet test` and check [SDK Manifest](Packages/dev.unity2foxglove.sdk/package.json#section).",
                "",
                "## Commands",
                "| Flag | Mode |",
                "| --- | --- |",
                "| `--phase189` | CI |",
                "",
                "```bash",
                "python Scripts/release/run_ci.py --quick",
                "```",
                "",
                "## Next Section",
                "Done.",
            };

            var doc = MarkdownContractDocument.ParseLines(lines, RoslynNegativeContractAssert.LocateRepositoryRoot());
            Assert.True(doc.HasHeading("Main Guide", level: 1));
            Assert.True(doc.HasHeading("Commands", level: 2));
            Assert.True(doc.HasInlineCodeToken("dotnet test"));
            Assert.True(doc.HasInlineCodeToken("--phase189"));
            Assert.True(doc.HasRelativeLink("Packages/dev.unity2foxglove.sdk/package.json", verifyExistsOnDisk: true));
            Assert.False(doc.HasRelativeLink("Packages/does-not-exist/package.json", verifyExistsOnDisk: true));
            Assert.Equal(2, doc.TableRows.Count);
            Assert.True(doc.TableRows[0].IsHeader);
            Assert.Equal("`--phase189`", doc.TableRows[1].Cells[0]);
            Assert.True(doc.HasCodeBlockLine("bash", l => l.StartsWith("python Scripts/release/run_ci.py", System.StringComparison.Ordinal)));
            Assert.Equal(2, doc.GetSectionLines("Next Section").Count(l => !string.IsNullOrWhiteSpace(l)) + 1);
        }

        [Fact]
        public void StructuredConfigContractReadsJsonXmlWorkflowUnityYamlAndPythonAst()
        {
            using (var pkg = StructuredConfigContract.LoadJsonDocument("Packages/dev.unity2foxglove.sdk/package.json"))
            {
                Assert.Equal("dev.unity2foxglove.sdk", pkg.RootElement.GetProperty("name").GetString());
            }

            var csproj = StructuredConfigContract.LoadXmlDocument("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var compiles = StructuredConfigContract.ExtractMsBuildCompileItems(csproj);
            Assert.True(compiles.Any(c => string.Equals(c.Include, "PhaseValidationRegistry.cs", System.StringComparison.Ordinal)));
            var packages = StructuredConfigContract.ExtractMsBuildPackageReferences(csproj);
            Assert.True(packages.Any(p => string.Equals(p.Key, "Microsoft.CodeAnalysis.CSharp", System.StringComparison.Ordinal)));

            var workflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/dotnet-tests.yml");
            Assert.True(workflow.Jobs.ContainsKey("linux-source-text-inventory"));
            Assert.True(workflow.Jobs["linux-source-text-inventory"].Steps.Count > 0);
            Assert.True(workflow.Jobs.ContainsKey("test"));
            Assert.True(workflow.Jobs["test"].Needs.Any(n => string.Equals(n, "linux-source-text-inventory", System.StringComparison.Ordinal)));

            var unityDocs = StructuredYamlContract.ParseUnityYamlLines(new[]
            {
                "%YAML 1.1",
                "%TAG !u! tag:unity3d.com,2011:",
                "--- !u!114 &123456",
                "MonoBehaviour:",
                "  m_Enabled: 1",
                "  m_Script: {fileID: 11500000, guid: abcdef0123456789abcdef0123456789, type: 3}",
            });
            var monoDoc = Assert.Single(unityDocs);
            Assert.Equal("114", monoDoc.ClassId);
            Assert.Equal("123456", monoDoc.FileId);
            var monoMap = monoDoc.Root.GetMapping("MonoBehaviour");
            Assert.NotNull(monoMap);
            Assert.Equal("1", monoMap.GetScalar("m_Enabled"));
            Assert.Equal("abcdef0123456789abcdef0123456789", monoMap.GetMapping("m_Script")?.GetScalar("guid"));

            var pySummary = StructuredConfigContract.InspectPythonModule("Scripts/release/run_ci.py");
            Assert.True(pySummary.Functions.Count > 0);
            Assert.True(pySummary.Imports.Count > 0);
        }

        [Fact]
        public void PhaseRegistryReflectionContractExtractsRealRegistryMetadata()
        {
            var defaultEntries = PhaseRegistryReflectionContract.LoadEntriesFromSourceAst();
            var allEntries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            Assert.True(defaultEntries.Count >= 200);
            Assert.True(allEntries.Count >= defaultEntries.Count);
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(allEntries);

            var phase189 = PhaseRegistryReflectionContract.RequireFlagEntry(allEntries, "--phase189");
            Assert.Equal("Ci", phase189.Kind);
            Assert.True(phase189.IncludeInDefault);
            Assert.True(phase189.HasEvidence("Behavior"));

            var phase120 = PhaseRegistryReflectionContract.RequireFlagEntry(allEntries, "--phase120");
            Assert.Equal("Local", phase120.Kind);
            Assert.False(phase120.IncludeInDefault);
            Assert.True(phase120.HasEvidence("Conformance"));

            var phase179 = PhaseRegistryReflectionContract.RequireFlagEntry(allEntries, "--phase179");
            Assert.Equal("Ci", phase179.Kind);
            Assert.True(phase179.HasEvidence("Behavior"));
            Assert.True(phase179.HasEvidence("Structural"));
            Assert.DoesNotContain(defaultEntries, e => string.Equals(e.Flag, "--phase179", System.StringComparison.Ordinal));
        }
    }
}
