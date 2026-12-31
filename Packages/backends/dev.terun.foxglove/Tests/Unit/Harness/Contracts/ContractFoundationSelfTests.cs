// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness/Contracts
// Purpose: Self-tests for the Plan 233B shared structured contract foundation (positive and fail-closed checks).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using Xunit.Sdk;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Unity.FoxgloveSDK.UnitTests.Harness.Contracts
{
    [Trait("Domain", "Harness")]
    public sealed class ContractFoundationSelfTests
    {
        [Fact]
        public void RoslynNegativeContractAssertCatchesForbiddenCallsAcrossConditionalBranchesAndExceedingSixSymbols()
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

            const string sevenSymbolViolation =
                "public static class SevenSymbols {\n"
                + "    public static void Run() {\n"
                + "#if A && B && !C && !D && !E && !F && !G\n"
                + "        ForbiddenSink.PublishRos2Cdr();\n"
                + "#endif\n"
                + "    }\n"
                + "}\n";
            var sevenTrees = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(sevenSymbolViolation);
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoInvocation(sevenTrees, "PublishRos2Cdr"));

            const string nestedElifElseViolation =
                "public static class NestedEight {\n"
                + "    public static void Run() {\n"
                + "#if A\n"
                + "#if B && !C\n"
                + "        SafeSink.Run();\n"
                + "#elif D && !E && !F && !G && H\n"
                + "        ForbiddenSink.PublishRos2Cdr();\n"
                + "#else\n"
                + "        SafeSink.Run();\n"
                + "#endif\n"
                + "#endif\n"
                + "    }\n"
                + "}\n";
            var nestedTrees = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(nestedElifElseViolation);
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoInvocation(nestedTrees, "PublishRos2Cdr"));

            const string unreachableMutuallyExclusive =
                "public static class DeadBranch {\n"
                + "    public static void Run() {\n"
                + "#if A && !A && B && C && D && E && F && G\n"
                + "        ForbiddenSink.PublishRos2Cdr();\n"
                + "#endif\n"
                + "    }\n"
                + "}\n";
            var deadTrees = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(unreachableMutuallyExclusive);
            RoslynNegativeContractAssert.AssertNoInvocation(deadTrees, "PublishRos2Cdr");

            const string exceededSolverBudget =
                "public static class TooManySymbols {\n"
                + "    public static void Run() {\n"
                + "#if S01 && S02 && S03 && S04 && S05 && S06 && S07 && S08 && S09 && S10 && S11 && S12 && S13 && S14 && S15\n"
                + "        SafeSink.Run();\n"
                + "#endif\n"
                + "    }\n"
                + "}\n";
            Assert.Throws<InvalidOperationException>(() =>
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles(exceededSolverBudget));

            const string inFileDefineViolation =
                "#define A\n"
                + "public static class DefineOverride {\n"
                + "    public static void Run() {\n"
                + "#if (A && F && G && !B) || (!A && B && !C && !D && !E && !F && !G)\n"
                + "        ForbiddenSink.PublishRos2Cdr();\n"
                + "#endif\n"
                + "    }\n"
                + "}\n";
            var defineTrees = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(inFileDefineViolation);
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoInvocation(defineTrees, "PublishRos2Cdr"));

            const string inFileUndefViolation =
                "#undef A\n"
                + "public static class UndefOverride {\n"
                + "    public static void Run() {\n"
                + "#if (!A && B && !C && !D && !E && !F && !G)\n"
                + "        ForbiddenSink.PublishRos2Cdr();\n"
                + "#endif\n"
                + "    }\n"
                + "}\n";
            var undefTrees = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(inFileUndefViolation);
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoInvocation(undefTrees, "PublishRos2Cdr"));

            const string conditionalDefine =
                "#if A\n"
                + "#define B\n"
                + "#endif\n"
                + "public static class ConditionalDefine { public static void Run() {} }\n";
            Assert.Throws<InvalidOperationException>(() =>
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles(conditionalDefine));

            const string conditionalUndef =
                "#if A\n"
                + "#undef B\n"
                + "#endif\n"
                + "public static class ConditionalUndef { public static void Run() {} }\n";
            Assert.Throws<InvalidOperationException>(() =>
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles(conditionalUndef));

            const string malformedSmallSymbolDirective =
                "public static class BadDirective {\n"
                + "#if A\n"
                + "    public static void Run() {}\n"
                + "}\n";
            Assert.Throws<InvalidOperationException>(() =>
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles(malformedSmallSymbolDirective));

            const string cleanSource =
                "public static class Sample {\n"
                + "    public static void Run() { SafeSink.PublishSafe(); }\n"
                + "}\n";
            var cleanTrees = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(cleanSource);
            RoslynNegativeContractAssert.AssertNoInvocation(cleanTrees, "PublishRos2Cdr");
        }

        [Fact]
        public void RoslynNegativeContractAssertEnforcesUsingNormalizationDeclarationsGenericCreationsMutationsAndCallOrder()
        {
            const string source =
                "using System;\n"
                + "using System.Collections.Generic;\n"
                + "using Unity.FoxgloveSDK.Ros2BridgeOther;\n"
                + "public sealed class SampleComponent {\n"
                + "    private bool _enabled = true;\n"
                + "    private int _state = 0;\n"
                + "    private readonly int _brokenReadonly = 5;\n"
                + "    private bool _legacyUnusedFlag;\n"
                + "    private static bool LegacyUnusedHelper() => false;\n"
                + "    public void Alloc() { var xs = new List<string>(); var ys = new System.Collections.Generic.List<int>(); }\n"
                + "    public void TargetTypedAlloc() { List<string> b = new(); Dictionary<int, int> ok = new(); }\n"
                + "    public void UnresolvedTargetTypedAlloc() { Consume(new()); }\n"
                + "    public void CoalesceAssignOnly() {\n"
                + "        string cached = \"existing\";\n"
                + "        cached ??= RestoreManifest();\n"
                + "        ClearState();\n"
                + "        FinalizeExit();\n"
                + "    }\n"
                + "    public void Handle(int kind) {\n"
                + "        switch (kind) {\n"
                + "            case 1:\n"
                + "                _enabled = false;\n"
                + "                break;\n"
                + "            case 2:\n"
                + "                (_enabled, _state) = (false, 1);\n"
                + "                break;\n"
                + "            case 3:\n"
                + "                ref var alias = ref _enabled;\n"
                + "                alias = false;\n"
                + "                break;\n"
                + "            case 4:\n"
                + "                break;\n"
                + "        }\n"
                + "    }\n"
                + "    public void Shutdown(bool skip) {\n"
                + "        if (skip) { EarlyExit(); return; }\n"
                + "        RestoreManifest();\n"
                + "        ClearState();\n"
                + "        FinalizeExit();\n"
                + "    }\n"
                + "    public void DeferredOnly(bool flag) {\n"
                + "        Action deferred = () => RestoreManifest();\n"
                + "        Action anon = delegate { RestoreManifest(); };\n"
                + "        void Local() { RestoreManifest(); }\n"
                + "        var cond = flag ? RestoreManifest() : 0;\n"
                + "        var shortCircuit = flag && RestoreManifest();\n"
                + "        ClearState();\n"
                + "        FinalizeExit();\n"
                + "    }\n"
                + "    public void OutOfOrderDuplicate() {\n"
                + "        ClearState();\n"
                + "        RestoreManifest();\n"
                + "        ClearState();\n"
                + "    }\n"
                + "}\n";

            var root = RoslynNegativeContractAssert.ParseSourceText(source);
            RoslynNegativeContractAssert.AssertNoUsingDirective(new[] { root }, "Unity.FoxgloveSDK.Ros2Bridge");
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoUsingDirective(new[] { root }, "Unity.FoxgloveSDK.Ros2BridgeOther"));

            foreach (var bypassUsing in new[]
            {
                "using global::Unity.FoxgloveSDK.Ros2Bridge;",
                "using Alias = global::Unity.FoxgloveSDK.Ros2Bridge.Helper;",
                "using static global::Unity.FoxgloveSDK.Ros2Bridge.Util;",
                "using @Unity.@FoxgloveSDK.@Ros2Bridge;",
            })
            {
                var bypassRoot = RoslynNegativeContractAssert.ParseSourceText(bypassUsing + "\nclass C {}");
                Assert.Throws<FailException>(() =>
                    RoslynNegativeContractAssert.AssertNoUsingDirective(new[] { bypassRoot }, "Unity.FoxgloveSDK.Ros2Bridge"));
            }

            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(new[] { root }, "_legacyUnusedFlag"));
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(new[] { root }, "LegacyUnusedHelper"));
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(new[] { root }, "CompletelyAbsentSymbol");

            var allocMethod = RoslynNegativeContractAssert.FindMethodsByName(root, "Alloc").Single();
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoObjectCreation(new[] { allocMethod }, "List<string>"));
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoObjectCreation(new[] { allocMethod }, "List<int>"));
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoObjectCreation(new[] { allocMethod }, "List"));
            RoslynNegativeContractAssert.AssertNoObjectCreation(new[] { allocMethod }, "List<double>");

            var targetTypedMethod = RoslynNegativeContractAssert.FindMethodsByName(root, "TargetTypedAlloc").Single();
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoObjectCreation(new[] { targetTypedMethod }, "List<string>"));
            RoslynNegativeContractAssert.AssertNoObjectCreation(new[] { targetTypedMethod }, "HashSet<string>");

            var unresolvedTargetTyped = RoslynNegativeContractAssert.FindMethodsByName(root, "UnresolvedTargetTypedAlloc").Single();
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoObjectCreation(new[] { unresolvedTargetTyped }, "List<string>"));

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
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoAssignmentToIdentifier(sections[1], "_enabled"));
            Assert.Throws<FailException>(() =>
                RoslynNegativeContractAssert.AssertNoAssignmentToIdentifier(sections[2], "_enabled"));
            RoslynNegativeContractAssert.AssertNoAssignmentToIdentifier(sections[3], "_enabled");

            var shutdown = RoslynNegativeContractAssert.FindMethodsByName(root, "Shutdown").Single();
            RoslynNegativeContractAssert.AssertTopLevelCallOrder(
                shutdown.Body, "RestoreManifest", "ClearState", "FinalizeExit");
            Assert.Throws<TrueException>(() =>
                RoslynNegativeContractAssert.AssertTopLevelCallOrder(
                    shutdown.Body, "ClearState", "RestoreManifest"));
            Assert.Throws<TrueException>(() =>
                RoslynNegativeContractAssert.AssertTopLevelCallOrder(
                    shutdown.Body, "EarlyExit", "RestoreManifest"));

            var deferred = RoslynNegativeContractAssert.FindMethodsByName(root, "DeferredOnly").Single();
            Assert.Throws<TrueException>(() =>
                RoslynNegativeContractAssert.AssertTopLevelCallOrder(
                    deferred.Body, "RestoreManifest", "ClearState", "FinalizeExit"));

            var coalesceAssign = RoslynNegativeContractAssert.FindMethodsByName(root, "CoalesceAssignOnly").Single();
            Assert.Throws<TrueException>(() =>
                RoslynNegativeContractAssert.AssertTopLevelCallOrder(
                    coalesceAssign.Body, "RestoreManifest", "ClearState", "FinalizeExit"));

            var duplicate = RoslynNegativeContractAssert.FindMethodsByName(root, "OutOfOrderDuplicate").Single();
            Assert.Throws<TrueException>(() =>
                RoslynNegativeContractAssert.AssertTopLevelCallOrder(
                    duplicate.Body, "RestoreManifest", "ClearState"));

            var missingDirRoot = Path.Combine(Path.GetTempPath(), "plan233b_missing_decomposed_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(missingDirRoot);
            try
            {
                File.WriteAllText(
                    Path.Combine(missingDirRoot, "SamplePartial.cs"),
                    "/// <remarks>Phase192 source sections: MissingSection.cs</remarks>\npublic partial class SamplePartial {}\n");
                Assert.Throws<DirectoryNotFoundException>(() =>
                    RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(missingDirRoot, "SamplePartial.cs"));
            }
            finally
            {
                if (Directory.Exists(missingDirRoot))
                    Directory.Delete(missingDirRoot, recursive: true);
            }

            var decomposedTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.cs");
            var parsedPaths = decomposedTrees
                .Select(t => (t.SyntaxTree.FilePath ?? string.Empty).Replace('\\', '/'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            Assert.Contains(parsedPaths, p => p.EndsWith("/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.Mapping.cs", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(parsedPaths, p => p.EndsWith("/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.Session.cs", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void MarkdownContractDocumentParsesHeadingsCodeBlocksTablesLinksAndIgnoresHtmlCommentsAndEscapes()
        {
            var lines = new[]
            {
                "# Main Guide",
                "",
                "<!-- ## Hidden Heading [Hidden Link](Packages/backends/dev.terun.foxglove/package.json) `hidden-token` -->",
                "<!--",
                "## Multiline Hidden",
                "| Hidden | Row |",
                "| --- | --- |",
                "| `secret` | nope |",
                "-->",
                "Escaped \\[NotALink](Packages/backends/dev.terun.foxglove/package.json) and \\`not-code\\` and \\# NotHeading.",
                "",
                "    ## Indented Code Heading",
                "    [Indented Link](Packages/backends/dev.terun.foxglove/package.json)",
                "    `indented-code-token`",
                "",
                "Inline code `<!-- visible-code -->` stays visible.",
                "Use `dotnet test` and check [SDK Manifest](Packages/backends/dev.terun.foxglove/package.json#section).",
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
            Assert.False(doc.HasHeading("Hidden Heading"));
            Assert.False(doc.HasHeading("Multiline Hidden"));
            Assert.False(doc.HasHeading("NotHeading"));
            Assert.False(doc.HasHeading("Indented Code Heading"));
            Assert.False(doc.HasInlineCodeToken("hidden-token"));
            Assert.False(doc.HasInlineCodeToken("secret"));
            Assert.False(doc.HasInlineCodeToken("not-code"));
            Assert.False(doc.HasInlineCodeToken("indented-code-token"));
            Assert.Contains(doc.CodeBlocks, b => b.Lines.Any(l => string.Equals(l, "## Indented Code Heading", StringComparison.Ordinal)));
            Assert.True(doc.HasInlineCodeToken("<!-- visible-code -->"));
            Assert.True(doc.HasInlineCodeToken("dotnet test"));
            Assert.True(doc.HasInlineCodeToken("--phase189"));
            Assert.Single(doc.Links);
            Assert.True(doc.HasRelativeLink("Packages/backends/dev.terun.foxglove/package.json", verifyExistsOnDisk: true));
            Assert.False(doc.HasRelativeLink("Packages/does-not-exist/package.json", verifyExistsOnDisk: true));
            Assert.Equal(2, doc.TableRows.Count);
            Assert.True(doc.TableRows[0].IsHeader);
            Assert.Equal("`--phase189`", doc.TableRows[1].Cells[0]);
            Assert.True(doc.HasCodeBlockLine("bash", l => l.StartsWith("python Scripts/release/run_ci.py", StringComparison.Ordinal)));
            Assert.Equal(2, doc.GetSectionLines("Next Section").Count(l => !string.IsNullOrWhiteSpace(l)) + 1);
        }

        [Fact]
        public void StructuredConfigContractReadsJsonXmlYamlBlockScalarsAndInvalidatesDynamicPythonConstants()
        {
            using (var pkg = StructuredConfigContract.LoadJsonDocument("Packages/backends/dev.terun.foxglove/package.json"))
            {
                Assert.Equal("dev.terun.foxglove", pkg.RootElement.GetProperty("name").GetString());
            }

            var csproj = StructuredConfigContract.LoadXmlDocument("Packages/backends/dev.terun.foxglove/Tests/Unit/FoxgloveSdk.UnitTests.csproj");
            var compiles = StructuredConfigContract.ExtractMsBuildCompileItems(csproj);
            Assert.NotEmpty(compiles);
            var props = StructuredConfigContract.LoadXmlDocument("Packages/backends/dev.terun.foxglove/Tests/FoxgloveSdk.TestSurface.props");
            var packages = StructuredConfigContract.ExtractMsBuildPackageReferences(props);
            Assert.True(packages.Any(p => string.Equals(p.Key, "Microsoft.CodeAnalysis.CSharp", StringComparison.Ordinal)));

            var yamlScalars = StructuredYamlContract.ParseYamlMappingLines(new[]
            {
                "literal_clip: |",
                "  line1",
                "  line2",
                "literal_strip: |-",
                "  line1",
                "  line2",
                "literal_keep: |+",
                "  line1",
                "",
                "folded_strip: >-",
                "  alpha",
                "  beta",
                "",
                "  gamma",
                "    indented",
                "  delta",
                "folded_clip: >",
                "  one",
                "  two",
            });
            Assert.Equal("line1\nline2\n", yamlScalars.GetScalar("literal_clip"));
            Assert.Equal("line1\nline2", yamlScalars.GetScalar("literal_strip"));
            Assert.Equal("line1\n\n", yamlScalars.GetScalar("literal_keep"));
            Assert.Equal("alpha beta\ngamma\n  indented\ndelta", yamlScalars.GetScalar("folded_strip"));
            Assert.Equal("one two\n", yamlScalars.GetScalar("folded_clip"));
            Assert.Throws<FormatException>(() => StructuredYamlContract.ParseYamlMappingLines(new[]
            {
                "bad: >invalid",
                "  x",
            }));
            Assert.Throws<FormatException>(() => StructuredYamlContract.ParseYamlMappingLines(new[]
            {
                "defaults: &base",
                "  timeout: 10",
            }));
            Assert.Throws<FormatException>(() => StructuredYamlContract.ParseYamlMappingLines(new[]
            {
                "job:",
                "  <<: *base",
            }));
            Assert.Throws<FormatException>(() => StructuredYamlContract.ParseYamlMappingLines(new[]
            {
                "items: [a,",
                "  b]",
            }));
            Assert.Throws<FormatException>(() => StructuredYamlContract.ParseYamlMappingLines(new[]
            {
                "obj: {bad_entry_without_colon}",
            }));
            Assert.Throws<FormatException>(() => StructuredYamlContract.ParseYamlMappingLines(new[]
            {
                "? complex_key",
                ": value",
            }));

            var yamlInlineCommentParent = StructuredYamlContract.ParseYamlMappingLines(new[]
            {
                "jobs: # workflow jobs",
                "  test: # primary job",
                "    runs-on: ubuntu-latest # linux runner",
                "    steps: # job steps",
                "      - run: dotnet test",
            });
            var commentedJobs = yamlInlineCommentParent.GetMapping("jobs");
            Assert.NotNull(commentedJobs);
            var commentedTest = commentedJobs.GetMapping("test");
            Assert.NotNull(commentedTest);
            Assert.Equal("ubuntu-latest", commentedTest.GetScalar("runs-on"));
            var commentedSteps = commentedTest.GetSequence("steps");
            Assert.NotNull(commentedSteps);
            Assert.Single(commentedSteps.Items);

            var workflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/dotnet-tests.yml");
            Assert.True(workflow.Jobs.ContainsKey("linux-xunit"));
            Assert.True(workflow.Jobs["linux-xunit"].Steps.Count > 0);
            Assert.True(workflow.Jobs.ContainsKey("test"));
            Assert.True(workflow.Jobs["test"].Needs.Any(n => string.Equals(n, "linux-xunit", StringComparison.Ordinal)));
            var scopeStep = workflow.Jobs["push-evidence"].Steps
                .Single(s => string.Equals(s.Id, "scope", StringComparison.Ordinal));
            Assert.Equal(
                "python3 -I -B Scripts/release/ci_scope.py --lane dotnet --event \"$EVENT_NAME\" --base \"$BASE_SHA\" --before \"$BEFORE_SHA\" --head \"$HEAD_SHA\" --push-covered \"${PUSH_COVERED:-false}\"",
                scopeStep.Run);
            var nativeJobIf = workflow.Jobs["windows-ros2-native"].IfCondition;
            Assert.Contains("== 'true' && (github.event_name != 'pull_request'", nativeJobIf, StringComparison.Ordinal);
            Assert.Contains("!= 'pull_request'\n    || (github.event.pull_request.head.repo.full_name", nativeJobIf, StringComparison.Ordinal);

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
            Assert.True(pySummary.AllStringLiterals.Count > 0);

            var pyDynamic = StructuredConfigContract.InspectPythonSource(
                "STATIC_OK = ['--a']\n"
                + "OVERWRITTEN = ['--phase189']\n"
                + "OVERWRITTEN = load_other_phases()\n"
                + "MUTATED = ['--x']\n"
                + "MUTATED.append('--y')\n"
                + "CONDITIONAL = 'v1'\n"
                + "if True:\n"
                + "    CONDITIONAL = 'v2'\n"
                + "ALIASED = ['--phase189']\n"
                + "alias_ref = ALIASED\n"
                + "alias_ref.clear()\n"
                + "REBOUND_IMPORT = 'old'\n"
                + "from settings import REBOUND_IMPORT\n"
                + "TOKEN_FLAG = '--device-token'\n");
            Assert.True(pyDynamic.TopLevelStringLists.ContainsKey("STATIC_OK"));
            Assert.False(pyDynamic.TopLevelStringLists.ContainsKey("OVERWRITTEN"));
            Assert.Contains("OVERWRITTEN", pyDynamic.InvalidatedTopLevelNames);
            Assert.False(pyDynamic.TopLevelStringLists.ContainsKey("MUTATED"));
            Assert.Contains("MUTATED", pyDynamic.InvalidatedTopLevelNames);
            Assert.False(pyDynamic.TopLevelStringConstants.ContainsKey("CONDITIONAL"));
            Assert.Contains("CONDITIONAL", pyDynamic.InvalidatedTopLevelNames);
            Assert.False(pyDynamic.TopLevelStringLists.ContainsKey("ALIASED"));
            Assert.Contains("ALIASED", pyDynamic.InvalidatedTopLevelNames);
            Assert.False(pyDynamic.TopLevelStringConstants.ContainsKey("REBOUND_IMPORT"));
            Assert.Contains("REBOUND_IMPORT", pyDynamic.InvalidatedTopLevelNames);
            Assert.Contains("--device-token", pyDynamic.AllStringLiterals);
        }
    }
}
