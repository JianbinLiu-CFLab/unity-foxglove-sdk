// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R6 (R2FU active runtime selector, Lyrical Zenoh closure, Phase143 ROS-free core, Phase163_19 CDR generator, Phase163_36 demo scene/project settings, and Phase163_4 SubscriptionRegistry).

using System;
using System.Collections.Generic;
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
    /// Enforces multi-profile Roslyn AST, Markdown, YAML, JSON, Python AST, and Phase Registry
    /// contracts replacing source-text assertions in R2fuActiveRuntimeSelectorValidation,
    /// R2fuLyricalRuntimePackageValidation, Phase143, Phase163_19, Phase163_36, and Phase163_4
    /// validations (Wave 233-R6).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class R2fuActiveSelectorLyricalAndDemoSceneClosureContractsTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";
        private const string R2fuRoot = "Packages/dev.unity2foxglove.ros2forunity";
        private const string LyricalRoot = "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64";

        /// <summary>
        /// Verifies R2FU active runtime selector, Lyrical Zenoh README/runtime/lifecycle,
        /// Phase143 ROS-free package manifest, and PhaseValidationRegistry contracts.
        /// </summary>
        [Fact]
        public void ActiveRuntimeSelectorAndLyricalZenohClosureContractsHold()
        {
            var selectionRoots = R6SelParseWithPartials(
                R2fuRoot + "/Editor/Ros2ForUnityRuntimeSelection.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                selectionRoots,
                "UnescapeDataString",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "Uri", StringComparison.Ordinal));
            foreach (var forbidden in new[]
            {
                "KnownRuntimes",
                "KnownRuntimeDescriptors",
                "JazzyWin64CompileSymbol",
                "LyricalWin64CompileSymbol",
                "SaveActiveRuntimePackage",
                "EditorPrefs",
            })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(selectionRoots, forbidden);
            }
            R6SelAssertNoTokenOrLiteral(selectionRoots, "Unity2FoxgloveRos2ForUnitySettings.json", StringComparison.Ordinal);

            var installerRoots = R6SelParseWithPartials(
                R2fuRoot + "/Editor/Ros2ForUnityRuntimeDefineInstaller.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(installerRoots, "RuntimeCompileSymbols");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                installerRoots,
                "CompileSymbol",
                n => n is MemberAccessExpressionSyntax ma
                     && ma.Expression.ToString().EndsWith("SelectedRuntime", StringComparison.Ordinal));

            using (var coreEditorAsmdef = StructuredConfigContract.LoadJsonDocument(
                       CoreRoot + "/Editor/Unity.FoxgloveSDK.Editor.asmdef"))
            {
                R6SelAssertJsonContainsNoFragment(coreEditorAsmdef.RootElement, "Unity2Foxglove.Ros2ForUnity", StringComparison.Ordinal);
            }

            var setupDrawerRoots = R6SelParseWithPartials(
                R2fuRoot + "/Editor/Ros2ForUnityManagerSetupDrawer.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                setupDrawerRoots,
                "GetType",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "Type", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(setupDrawerRoots, "GetMethod");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(setupDrawerRoots, "TargetInvocationException");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                setupDrawerRoots,
                "Message",
                n => n is MemberAccessExpressionSyntax ma
                     && (ma.Expression.ToString().EndsWith("InnerException", StringComparison.Ordinal)
                         || string.Equals(ma.Expression.ToString(), "exception", StringComparison.Ordinal)));

            var selectorInspectorRoots = R6SelParseWithPartials(
                R2fuRoot + "/Editor/Ros2ForUnityRuntimeSelectorInspector.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                selectorInspectorRoots,
                "Button",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "GUILayout", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count > 0
                       && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.StringLiteralExpression)
                       && lit.Token.ValueText.StartsWith("Use", StringComparison.Ordinal));

            var r2fuReadme = MarkdownContractDocument.LoadRepositoryFile(R2fuRoot + "/README.md");
            var r2fuProse = string.Join("\n", r2fuReadme.ProseLines);
            Assert.Contains("candidate runtime packages", r2fuProse, StringComparison.Ordinal);
            Assert.Contains("exactly one active runtime", r2fuProse, StringComparison.Ordinal);
            Assert.True(
                r2fuReadme.HasInlineCodeToken("Packages/manifest.json")
                || r2fuProse.IndexOf("manifest.json", StringComparison.Ordinal) >= 0,
                "R2FU README must document manifest.json runtime switching.");
            Assert.Contains("ROS2 For Unity Runtime", r2fuProse, StringComparison.Ordinal);
            Assert.Contains("package reimport", r2fuProse, StringComparison.Ordinal);
            Assert.Contains("After an Editor session has loaded one ROS2 runtime", r2fuProse, StringComparison.Ordinal);

            foreach (var zenohReadmePath in new[]
            {
                R2fuRoot + "/README.md",
                R2fuRoot + "/Samples~/ROS2 For Unity External Adapter/README.md",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 For Unity External Adapter/README.md",
            })
            {
                var doc = MarkdownContractDocument.LoadRepositoryFile(zenohReadmePath);
                var prose = string.Join("\n", doc.ProseLines);
                var codeText = string.Join("\n", doc.CodeBlocks.SelectMany(b => b.Lines));
                var allStructuredText = prose + "\n" + codeText + "\n" + string.Join("\n", doc.InlineCodeTokens);
                Assert.Contains("FastDDS and Zenoh are separate ROS2 communication modes", prose, StringComparison.Ordinal);
                Assert.Contains("They do not discover or exchange topics with each other", prose, StringComparison.Ordinal);
                Assert.Contains("RMW_IMPLEMENTATION=rmw_zenoh_cpp", allStructuredText, StringComparison.Ordinal);
                Assert.Contains("RMW_IMPLEMENTATION=rmw_fastrtps_cpp", allStructuredText, StringComparison.Ordinal);
                Assert.Contains("rmw_zenohd", allStructuredText, StringComparison.Ordinal);
                Assert.Contains("does not bridge FastDDS traffic", prose, StringComparison.Ordinal);
            }

            var lyricalRuntimeRoots = R6SelParseWithPartials(
                LyricalRoot + "/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var windowsBlocks = lyricalRuntimeRoots
                .SelectMany(r => r.DescendantNodes().OfType<ConstructorDeclarationSyntax>())
                .Where(c => string.Equals(c.Identifier.ValueText, "ROS2ForUnity", StringComparison.Ordinal))
                .SelectMany(c => c.DescendantNodes().OfType<IfStatementSyntax>())
                .Where(s => string.Equals(s.Condition.ToString(), "GetOS() == Platform.Windows", StringComparison.Ordinal) && s.Else != null)
                .Select(s => s.Statement)
                .ToArray();
            Assert.NotEmpty(windowsBlocks);
            foreach (var dupCall in new[]
            {
                "SetStandaloneRosDistro",
                "SetStandalonePrefixPath",
                "SetStandaloneRmwImplementation",
                "SetStandaloneRcutilsConsoleMode",
            })
            {
                RoslynNegativeContractAssert.AssertNoInvocation(windowsBlocks, dupCall);
            }

            var lyricalCompRoots = R6SelParseWithPartials(
                LyricalRoot + "/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs");
            var awakeMethods = lyricalCompRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Awake"))
                .ToArray();
            Assert.NotEmpty(awakeMethods);
            foreach (var awake in awakeMethods)
            {
                Assert.DoesNotContain(
                    awake.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => string.Equals(a.Left.ToString(), "runtimeShutdownRequested", StringComparison.Ordinal)
                         && a.Right is LiteralExpressionSyntax lit
                         && lit.IsKind(SyntaxKind.FalseLiteralExpression));
            }
            var startMethods = lyricalCompRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Start"))
                .ToArray();
            Assert.NotEmpty(startMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(startMethods, "StartExecutor");

            using (var sdkPkg = StructuredConfigContract.LoadJsonDocument(CoreRoot + "/package.json"))
            {
                R6SelAssertJsonContainsNoFragment(sdkPkg.RootElement, "rclcpp", StringComparison.OrdinalIgnoreCase);
                R6SelAssertJsonContainsNoFragment(sdkPkg.RootElement, "Ros2ForUnity", StringComparison.Ordinal);
            }

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(entries);

            var p146a = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase146a");
            Assert.Equal("Ci", p146a.Kind);
            Assert.Equal("R2fuActiveRuntimeSelectorValidation.Validate", p146a.TargetMethodExpression);

            var p162 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase162");
            Assert.Equal("Ci", p162.Kind);
            Assert.Equal("R2fuLyricalRuntimePackageValidation.ValidatePhase162", p162.TargetMethodExpression);

            PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase138");
            PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase138b");
        }

        /// <summary>
        /// Verifies Phase163_19 CDR generator quaternion guard, Phase163_36 demo scene/project
        /// settings/README/meta GUID contracts, and Phase163_4 SubscriptionRegistry guard.
        /// </summary>
        [Fact]
        public void DemoSceneProjectSettingsCdrGenAndSubscriptionClosureContractsHold()
        {
            var cdrGenAst = StructuredConfigContract.InspectPythonModule("Scripts/schema/generate_ros2_cdr_serializers.py");
            Assert.DoesNotContain(
                cdrGenAst.AllStringLiterals,
                lit => lit.IndexOf("value?.W ?? 1.0", StringComparison.Ordinal) >= 0);

            var metaLines = File.ReadAllLines(
                RoslynNegativeContractAssert.ResolveRepositoryFile(
                    CoreRoot + "/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs.meta"));
            var metaMap = StructuredYamlContract.ParseYamlMappingLines(metaLines);
            var adapterGuid = metaMap.GetScalar("guid");
            Assert.False(string.IsNullOrWhiteSpace(adapterGuid));
            Assert.NotEqual("b3d0f1e2a4b5c6d7e8f9a0b1c2d3e4f5", adapterGuid);

            var sampleSceneDocs = StructuredYamlContract.LoadUnityYamlDocuments("Unity2Foxglove/Assets/Scenes/SampleScene.unity");
            Assert.NotEmpty(sampleSceneDocs);
            foreach (var doc in sampleSceneDocs)
            {
                R6SelAssertYamlContainsNoFragment(doc.Root, "Randomized probe values.", StringComparison.Ordinal);
                R6SelAssertYamlContainsNoFragment(doc.Root, "random 334", StringComparison.Ordinal);
            }

            var projectDocs = StructuredYamlContract.LoadUnityYamlDocuments("Unity2Foxglove/ProjectSettings/ProjectSettings.asset");
            Assert.NotEmpty(projectDocs);
            foreach (var doc in projectDocs)
            {
                R6SelAssertYamlContainsNoFragment(doc.Root, "DefaultCompany", StringComparison.Ordinal, exemptKey: null);
                R6SelAssertYamlContainsNoFragment(doc.Root, "com.Unity-Technologies.com.unity.template", StringComparison.Ordinal, exemptKey: null);
                // Unity Cloud projectName sync drift is tracked separately as known failure --phase163-36;
                // every player/package identity field must remain free of the misspelled name.
                R6SelAssertYamlContainsNoFragment(doc.Root, "Untiy2Foxglove", StringComparison.Ordinal, exemptKey: "projectName");
            }
            var playerSettings = projectDocs
                .Select(d => d.Root.GetMapping("PlayerSettings"))
                .FirstOrDefault(m => m != null);
            Assert.NotNull(playerSettings);
            Assert.Equal("CFLab", playerSettings.GetScalar("companyName"));
            Assert.Equal("Unity2Foxglove", playerSettings.GetScalar("productName"));
            Assert.Equal("Unity2Foxglove", playerSettings.GetScalar("metroPackageName"));
            Assert.Equal("Unity2Foxglove", playerSettings.GetScalar("metroApplicationDescription"));
            Assert.Equal("Unity2Foxglove", playerSettings.GetScalar("metroTileShortName"));

            var demoReadme = MarkdownContractDocument.LoadRepositoryFile("Unity2Foxglove/README.md");
            var demoProse = string.Join(" ", demoReadme.ProseLines);
            Assert.Contains("Lyrical Win64 runtime package", demoProse, StringComparison.Ordinal);
            Assert.Contains("To use Humble or Jazzy instead", demoProse, StringComparison.Ordinal);
            Assert.Contains("Only `Assets/Scenes/SampleScene.unity` is included", demoProse, StringComparison.Ordinal);
            Assert.Contains("Editor/manual smoke scenes", demoProse, StringComparison.Ordinal);

            var subRegRoots = R6SelParseWithPartials(
                CoreRoot + "/Runtime/Core/Registries/SubscriptionRegistry.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(subRegRoots, "RemoveEmptyClientEntriesLocked");

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var p16319 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase163-19");
            Assert.Equal("Phase163_19Validation.Validate", p16319.TargetMethodExpression);

            var p16336 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase163-36");
            Assert.Equal("Ci", p16336.Kind);
            Assert.Equal("Phase163_36Validation.Validate", p16336.TargetMethodExpression);
        }

        private static void R6SelAssertYamlContainsNoFragment(
            StructuredYamlNode node,
            string fragment,
            StringComparison comparison,
            string exemptKey = null)
        {
            if (node is StructuredYamlScalar scalar)
            {
                Assert.False(
                    scalar.Value.IndexOf(fragment, comparison) >= 0,
                    "Forbidden YAML scalar fragment '" + fragment + "': " + scalar.Value);
            }
            else if (node is StructuredYamlSequence seq)
            {
                foreach (var item in seq.Items)
                    R6SelAssertYamlContainsNoFragment(item, fragment, comparison, exemptKey);
            }
            else if (node is StructuredYamlMapping map)
            {
                foreach (var kv in map.Entries)
                {
                    Assert.False(
                        kv.Key.IndexOf(fragment, comparison) >= 0,
                        "Forbidden YAML key fragment '" + fragment + "': " + kv.Key);
                    if (exemptKey != null && string.Equals(kv.Key, exemptKey, StringComparison.Ordinal))
                        continue;
                    R6SelAssertYamlContainsNoFragment(kv.Value, fragment, comparison, exemptKey);
                }
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> R6SelParseWithPartials(string primaryRelativePath)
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

        private static void R6SelAssertNoTokenOrLiteral(
            IEnumerable<SyntaxNode> nodes,
            string fragment,
            StringComparison comparison)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, comparison) >= 0,
                            "Forbidden AST token/literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
        }

        private static void R6SelAssertJsonContainsNoFragment(
            JsonElement element,
            string fragment,
            StringComparison comparison)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.False(
                            prop.Name.IndexOf(fragment, comparison) >= 0,
                            "Forbidden JSON key fragment '" + fragment + "': " + prop.Name);
                        R6SelAssertJsonContainsNoFragment(prop.Value, fragment, comparison);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        R6SelAssertJsonContainsNoFragment(item, fragment, comparison);
                    break;
                case JsonValueKind.String:
                    var val = element.GetString() ?? string.Empty;
                    Assert.False(
                        val.IndexOf(fragment, comparison) >= 0,
                        "Forbidden JSON string fragment '" + fragment + "': " + val);
                    break;
            }
        }
    }
}
