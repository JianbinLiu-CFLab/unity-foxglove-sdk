// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-U1 structured contracts for Unity demo runtime/scenes/Workstream G ledger, Phase173-087 review guards, runtime stop cleanup, and clean editor restart relay.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Enforces structured Roslyn AST, Unity YAML, and Markdown contracts replacing source-text
    /// assertions in UnityDemoRuntimeScriptTests, Phase173087ReviewTests, RuntimeStateReviewTests,
    /// FoxgloveRuntimeSourceCompositionTests, and Ros2ForUnityEditorRestartRelayTests (Wave 233-U1).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class UnitDemoReviewAndRestartNegativeContractsTests
    {
        /// <summary>
        /// Verifies Full Demo setup/TestLog lookup guards, scene YAML bindings, manual smoke script
        /// contracts, and the Workstream G structured closure ledger.
        /// </summary>
        [Fact]
        public void UnityDemoRuntimeSceneAndLedgerContractsHold()
        {
            var demoSetupRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                demoSetupRoots,
                "FindGameObjectWithTag",
                inv => inv.ArgumentList.Arguments.Any(a =>
                    a.Expression is LiteralExpressionSyntax lit && string.Equals(lit.Token.ValueText, "Player", StringComparison.Ordinal)));
            foreach (var root in demoSetupRoots)
            {
                Assert.DoesNotContain(root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken)),
                    t => Regex.IsMatch(t.ValueText, "using Player-tagged fallback object", RegexOptions.CultureInvariant));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(
                demoSetupRoots,
                "Find",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "GameObject", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a =>
                        a.Expression is LiteralExpressionSyntax lit && string.Equals(lit.Token.ValueText, "Cube", StringComparison.Ordinal)));

            var testLogRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/TestLog.cs");
            foreach (var root in testLogRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && string.Equals(f.Declaration.Type.ToString(), "Vector3", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "position", StringComparison.Ordinal)));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(
                testLogRoots,
                "Find",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "GameObject", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a =>
                        a.Expression is LiteralExpressionSyntax lit && string.Equals(lit.Token.ValueText, "Cube", StringComparison.Ordinal)));

            var sampleSceneDocs = StructuredYamlContract.LoadUnityYamlDocuments("Unity2Foxglove/Assets/Scenes/SampleScene.unity");
            var demoSetupMonoBehaviours = sampleSceneDocs
                .Select(d => d.Root.GetMapping("MonoBehaviour"))
                .Where(m => m != null && string.Equals(m.GetScalar("m_EditorClassIdentifier"), "Assembly-CSharp::FoxgloveDemoSetup", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(demoSetupMonoBehaviours);
            foreach (var mb in demoSetupMonoBehaviours)
            {
                var managerFileId = mb.GetMapping("_manager")?.GetScalar("fileID") ?? "0";
                var cubeFileId = mb.GetMapping("_cube")?.GetScalar("fileID") ?? "0";
                Assert.False(
                    string.Equals(managerFileId, "0", StringComparison.Ordinal)
                    && string.Equals(cubeFileId, "0", StringComparison.Ordinal),
                    "FoxgloveDemoSetup in SampleScene.unity must not leave both _manager and _cube unbound.");
            }

            foreach (var scenePath in new[]
                     {
                         "Unity2Foxglove/Assets/Scenes/SampleScene.unity",
                         "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scenes/FullDemoVisualization.unity",
                     })
            {
                var docs = StructuredYamlContract.LoadUnityYamlDocuments(scenePath);
                Assert.NotEmpty(docs);
                Assert.DoesNotContain(docs, d =>
                    string.Equals(d.Root.GetMapping("GameObject")?.GetScalar("m_Name"), "Phase147ManualProbe", StringComparison.Ordinal));
            }

            var phase127Roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs");
            foreach (var root in phase127Roots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(), ca =>
                    string.Equals(ca.Expression.ToString(), "method", StringComparison.Ordinal)
                    && ca.WhenNotNull is InvocationExpressionSyntax inv
                    && inv.Expression is MemberBindingExpressionSyntax mb
                    && string.Equals(mb.Name.Identifier.ValueText, "Invoke", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count == 2
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "_ros2Unity", StringComparison.Ordinal)
                    && string.Equals(inv.ArgumentList.Arguments[1].Expression.ToString(), "null", StringComparison.Ordinal));
            }

            var triggerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/FoxRun/FoxRunTriggerTelemetrySmoke.cs");
            foreach (var root in triggerRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && string.Equals(f.Declaration.Type.ToString(), "int", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "fixedCounter", StringComparison.Ordinal)));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(
                triggerRoots,
                "Log",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "Debug", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a =>
                        a.Expression is InterpolatedStringExpressionSyntax interp
                        && interp.Contents.OfType<InterpolatedStringTextSyntax>()
                            .Any(t => Regex.IsMatch(t.TextToken.ValueText, @"^\[FoxRunTriggerSmoke\]", RegexOptions.CultureInvariant))));

            var phase109Roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityContext.cs");
            foreach (var propName in new[] { "IsAvailable", "Status", "StatusMessage" })
            {
                var props = phase109Roots
                    .SelectMany(r => r.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                    .Where(p => string.Equals(p.Identifier.ValueText, propName, StringComparison.Ordinal))
                    .ToArray();
                Assert.NotEmpty(props);
                RoslynNegativeContractAssert.AssertNoInvocation(props, "TryEnsureReady");
                RoslynNegativeContractAssert.AssertNoInvocation(
                    props,
                    "AddComponent",
                    inv => U1DrrHasGenericTypeArgument(inv, "ROS2UnityComponent"));
            }

            var ledger = MarkdownContractDocument.LoadRepositoryFile("docs/research-workstream-g-closure.md");
            Assert.Contains(ledger.ProseLines, l => Regex.IsMatch(l, "reconstructed closure mapping", RegexOptions.CultureInvariant));
            Assert.True(ledger.HasInlineCodeToken("140-27A-1"));
            Assert.True(ledger.HasInlineCodeToken("140-27F-4"));
            Assert.Contains(ledger.ProseLines, l => Regex.IsMatch(l, @"original validation checks use the `140-27A-1` through `140-27F-4` namespace", RegexOptions.CultureInvariant));
            Assert.True(ledger.HasHeading("Reconstructed finding register", 2));
            Assert.True(ledger.HasHeading("Supporting historical checks", 2));
            Assert.True(ledger.HasHeading("Automated closure checks", 2));
            var registerHeading = ledger.Headings.Single(h => h.Level == 2 && string.Equals(h.Text, "Reconstructed finding register", StringComparison.Ordinal));
            var checksHeading = ledger.Headings.Single(h => h.Level == 2 && string.Equals(h.Text, "Automated closure checks", StringComparison.Ordinal));
            Assert.True(registerHeading.LineNumber < checksHeading.LineNumber);

            var dataRows = ledger.TableRows.Where(r => !r.IsHeader && r.Cells.Count >= 4).ToArray();
            var expectedMappings = new[]
            {
                ("Phase140-27/P2-1", "P2", "Closed", "140-27A-1"),
                ("Phase140-27/P2-4", "P2", "Closed", "140-27C-1, 140-27C-2"),
                ("Phase140-27/P3-1", "P3", "Closed", "140-27D-2"),
                ("Phase140-27/P3-2", "P3", "Closed", "140-27A-2"),
                ("Phase140-27/P3-5", "P3", "Closed", "140-27E-2"),
                ("Phase140-27/P3-6", "P3", "Closed", "140-27D-1"),
            };
            foreach (var (finding, sev, state, orig) in expectedMappings)
            {
                Assert.Contains(dataRows, row =>
                    string.Equals(row.Cells[0], finding, StringComparison.Ordinal)
                    && string.Equals(row.Cells[1], sev, StringComparison.Ordinal)
                    && string.Equals(row.Cells[2], state, StringComparison.Ordinal)
                    && string.Equals(row.Cells[3], orig, StringComparison.Ordinal));
            }

            var findingIds = dataRows.Select(r => r.Cells[0]).ToHashSet(StringComparer.Ordinal);
            foreach (var finding in new[]
                     {
                         "Phase140-27/P2-1", "Phase140-27/P2-2", "Phase140-27/P2-3",
                         "Phase140-27/P2-4", "Phase140-27/P2-5", "Phase140-27/P2-6",
                         "Phase140-27/P3-1", "Phase140-27/P3-2", "Phase140-27/P3-3",
                         "Phase140-27/P3-4", "Phase140-27/P3-5", "Phase140-27/P3-6",
                     })
            {
                Assert.Contains(finding, findingIds);
            }

            var supportingSection = ledger.GetSectionLines("Supporting historical checks");
            var supportingIds = new[] { "140-27A-3", "140-27A-4", "140-27E-4", "140-27F-3", "140-27F-4" };
            foreach (var sup in supportingIds)
            {
                Assert.Contains(supportingSection, line => line.TrimStart().StartsWith("- `" + sup + "`", StringComparison.Ordinal));
            }

            var allProvenanceChecks = dataRows
                .SelectMany(r => r.Cells[3].Split(',').Select(s => s.Trim()).Where(s => s.Length > 0))
                .Concat(supportingSection
                    .Select(line => Regex.Match(line.TrimStart(), @"^- `(?<id>140-27[A-F]-\d+)`", RegexOptions.CultureInvariant))
                    .Where(m => m.Success)
                    .Select(m => m.Groups["id"].Value))
                .ToArray();
            foreach (var checkId in new[]
                     {
                         "140-27A-1", "140-27A-2", "140-27A-3", "140-27A-4",
                         "140-27B-1", "140-27B-2", "140-27C-1", "140-27C-2",
                         "140-27C-3", "140-27D-1", "140-27D-2", "140-27E-1",
                         "140-27E-2", "140-27E-3", "140-27E-4", "140-27E-5",
                         "140-27F-1", "140-27F-2", "140-27F-3", "140-27F-4",
                     })
            {
                Assert.Single(allProvenanceChecks, id => string.Equals(id, checkId, StringComparison.Ordinal));
            }
        }

        /// <summary>
        /// Verifies Phase173-087 review guards (cached URL regex, samples doc headings, replay test
        /// reflection removal, MCAP reader disposal, editor symbol wrapper), runtime stop cleanup state
        /// assignment, sensor serializer path hygiene, and clean editor restart delegation.
        /// </summary>
        [Fact]
        public void Phase173087ReviewAndRuntimeStopNegativeContractsHold()
        {
            var wsOptionsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/ManagedWebSocketOptions.cs");
            var redactMethods = wsOptionsRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "RedactUrl"))
                .ToArray();
            Assert.NotEmpty(redactMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                redactMethods,
                "Replace",
                inv => inv.Expression is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "Regex", StringComparison.Ordinal));

            var samplesDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/03_Samples_and_Demo_Project.md");
            Assert.False(samplesDoc.HasHeading("5. ROS2 Bridge Sample", 2));
            Assert.True(samplesDoc.HasHeading("5. Repository Demo Project", 2));
            Assert.True(samplesDoc.HasHeading("6. Sample Promotion Rule", 2));

            var replayHelperRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Replay/McapReplayHelperExtractionTests.cs");
            RoslynNegativeContractAssert.AssertNoTypeReference(replayHelperRoots, "BindingFlags");
            RoslynNegativeContractAssert.AssertNoInvocation(replayHelperRoots, "GetField");

            var mcapDirectRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Mcap/McapDirectMessageRecordsTests.cs");
            foreach (var root in mcapDirectRoots)
            {
                var readerCreations = root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(c => string.Equals(c.Type.ToString(), "McapReader", StringComparison.Ordinal))
                    .ToArray();
                Assert.NotEmpty(readerCreations);
                foreach (var creation in readerCreations)
                {
                    var localDecl = creation.Ancestors().OfType<LocalDeclarationStatementSyntax>().FirstOrDefault();
                    var usingStmt = creation.Ancestors().OfType<UsingStatementSyntax>().FirstOrDefault();
                    Assert.True(
                        (localDecl != null && localDecl.UsingKeyword.IsKind(SyntaxKind.UsingKeyword)) || usingStmt != null,
                        "Every McapReader instance in McapDirectMessageRecordsTests must be disposed via using.");
                }
            }
            RoslynNegativeContractAssert.AssertNoInvocation(
                mcapDirectRoots,
                "True",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "Assert", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a =>
                        a.Expression is BinaryExpressionSyntax b
                        && b.IsKind(SyntaxKind.EqualsExpression)
                        && string.Equals(b.Left.ToString(), "summary.Statistics.MessageCount", StringComparison.Ordinal)));

            var installerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeDefineInstaller.cs");
            var forEditorMethods = installerRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ReconcileCompileSymbolForEditor"))
                .ToArray();
            Assert.NotEmpty(forEditorMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                forEditorMethods,
                "ReconcileCompileSymbol",
                inv => inv.ArgumentList.Arguments.Count == 0);

            var runtimeFiles = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.Lifecycle.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.Publishing.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.RecordingAndReplay.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.RuntimeAndSchema.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.ReplaySuppression.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.SchemaRegistration.cs",
            };
            var runtimeRoots = U1DrrParseAllAcrossProfiles(runtimeFiles);
            foreach (var root in runtimeRoots)
            {
                var assignments = root.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Where(a => string.Equals(a.Left.ToString(), "_stopCleanupComplete", StringComparison.Ordinal))
                    .ToArray();
                foreach (var assignment in assignments)
                {
                    Assert.False(
                        SyntaxFactory.AreEquivalent(assignment.Right, SyntaxFactory.ParseExpression("firstFailure == null")),
                        "_stopCleanupComplete must not be inferred from firstFailure == null.");
                    Assert.False(
                        SyntaxFactory.AreEquivalent(assignment.Right, SyntaxFactory.ParseExpression("_session == null")),
                        "_stopCleanupComplete must not be inferred from _session == null.");
                }
            }

            var sensorOptRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2bridge/Tests/Unit/Harness/SensorRos2OptimizationTests.cs");
            foreach (var root in sensorOptRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                    l => string.Equals(l.Token.ValueText, "Scripts/schema/generate_ros2_cdr_serializers.py", StringComparison.Ordinal));
            }

            var selectionRoots = U1DrrParseDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");
            var restartMethods = selectionRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "RestartEditorInCleanProcess"))
                .ToArray();
            Assert.NotEmpty(restartMethods);
            foreach (var restart in restartMethods)
            {
                Assert.DoesNotContain(restart.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a =>
                    string.Equals(a.Left.ToString(), "FileName", StringComparison.Ordinal)
                    && string.Equals(a.Right.ToString(), "editorExecutable", StringComparison.Ordinal));
                Assert.DoesNotContain(restart.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a =>
                    string.Equals(a.Left.ToString(), "Arguments", StringComparison.Ordinal)
                    && a.Right.DescendantTokens().Any(t =>
                        (t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                        && t.ValueText.StartsWith("-projectPath ", StringComparison.Ordinal)));
            }
        }

        private static bool U1DrrHasGenericTypeArgument(InvocationExpressionSyntax invocation, string expectedTypeArg)
        {
            GenericNameSyntax generic = invocation.Expression as GenericNameSyntax;
            if (generic == null && invocation.Expression is MemberAccessExpressionSyntax ma)
                generic = ma.Name as GenericNameSyntax;
            return generic != null
                && generic.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), expectedTypeArg, StringComparison.Ordinal));
        }

        private static IReadOnlyList<CompilationUnitSyntax> U1DrrParseAllAcrossProfiles(IEnumerable<string> relativePaths)
        {
            var result = new List<CompilationUnitSyntax>();
            foreach (var path in relativePaths)
                result.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(path));
            return result;
        }

        private static IReadOnlyList<CompilationUnitSyntax> U1DrrParseDecomposedAcrossProfiles(string facadeRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var facadeFull = RoslynNegativeContractAssert.ResolveRepositoryFile(facadeRelativePath);
            var files = new List<string> { facadeRelativePath };
            var dir = Path.GetDirectoryName(facadeFull);
            var stem = Path.GetFileNameWithoutExtension(facadeFull);
            var decomposedDir = Path.Combine(dir, "Decomposed", stem);
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }
            return U1DrrParseAllAcrossProfiles(files);
        }
    }
}
