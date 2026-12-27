// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R6 (R2FU active runtime selector, Lyrical Zenoh closure, Phase143 ROS-free core, Phase163_19 CDR generator, Phase163_36 demo scene/project settings, and Phase163_4 SubscriptionRegistry).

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
                       && R6SelIsTypeReceiverNamed(ma.Expression, "Uri"));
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
                       && R6SelIsTypeReceiverNamed(ma.Expression, "Type"));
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
                       && R6SelIsTypeReceiverNamed(ma.Expression, "GUILayout")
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
            R6SelAssertCdrGeneratorContracts(RoslynNegativeContractAssert.LocateRepositoryRoot());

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
            R6SelAssertSampleSceneComponentBindings(sampleSceneDocs);

            var projectDocs = StructuredYamlContract.LoadUnityYamlDocuments("Unity2Foxglove/ProjectSettings/ProjectSettings.asset");
            R6SelAssertProjectSettingsIdentityContracts(projectDocs);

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

        /// <summary>
        /// Verifies RED/GREEN mutation detection for split generate_ros2_cdr_serializers modules,
        /// all five SampleScene MonoBehaviour manager/topic bindings (163-36B-5), and exact
        /// path+value projectName exemption with plain, quoted, and inline-comment YAML scalars.
        /// </summary>
        [Fact]
        public void R6CdrSplitPackageSampleSceneBindingsAndYamlExemptionMutationsAreCaught()
        {
            var tempRepo = Path.Combine(Path.GetTempPath(), "r6sel_mut_" + Guid.NewGuid().ToString("N"));
            try
            {
                var schemaDir = Path.Combine(tempRepo, "Scripts", "schema");
                var pkgDir = Path.Combine(schemaDir, "generate_ros2_cdr_serializers");
                Directory.CreateDirectory(pkgDir);
                File.WriteAllText(Path.Combine(schemaDir, "generate_ros2_cdr_serializers.py"), "from .generate_ros2_cdr_serializers import *\n");
                File.WriteAllText(Path.Combine(pkgDir, "__init__.py"), "from . import serialization as _s0\nfrom . import cli as _s1\n");
                var serPath = Path.Combine(pkgDir, "serialization.py");
                const string cleanSer = "def emit_quat():\n    return 'value.W'\n";
                File.WriteAllText(serPath, cleanSer);
                File.WriteAllText(Path.Combine(pkgDir, "cli.py"), "def main():\n    return 0\n");

                R6SelAssertCdrGeneratorContracts(tempRepo);

                File.WriteAllText(serPath, "def emit_quat():\n    return 'value?.W ?? 1.0'\n");
                var litEx = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R6SelAssertCdrGeneratorContracts(tempRepo));
                Assert.Contains("FORBIDDEN_CDR_QUATERNION_FALLBACK", litEx.Message, StringComparison.Ordinal);

                File.Delete(serPath);
                var missingEx = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R6SelAssertCdrGeneratorContracts(tempRepo));
                Assert.Contains("MISSING_PKG_SECTION", missingEx.Message, StringComparison.Ordinal);
                File.WriteAllText(serPath, cleanSer);
                R6SelAssertCdrGeneratorContracts(tempRepo);
            }
            finally
            {
                if (Directory.Exists(tempRepo))
                    Directory.Delete(tempRepo, recursive: true);
            }

            const string cleanSceneYaml =
                "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n"
                + "--- !u!114 &1\nMonoBehaviour:\n  m_EditorClassIdentifier: Unity.FoxgloveSDK.Proto::Unity.FoxgloveSDK.Components.FoxgloveCameraPublisher\n  _manager: {fileID: 346350281}\n  _topic: /unity/camera\n"
                + "--- !u!114 &2\nMonoBehaviour:\n  m_EditorClassIdentifier: Unity.FoxgloveSDK.Proto::Unity.FoxgloveSDK.Components.FoxglovePointCloudPublisher\n  _manager: {fileID: 346350281}\n  _topic: /unity/point_cloud\n"
                + "--- !u!114 &3\nMonoBehaviour:\n  m_EditorClassIdentifier: Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveSceneCubePublisher\n  _manager: {fileID: 346350281}\n  _topic: /scene\n"
                + "--- !u!114 &4\nMonoBehaviour:\n  m_EditorClassIdentifier: Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveTransformPublisher\n  _manager: {fileID: 346350281}\n  _topic: /tf\n"
                + "--- !u!114 &5\nMonoBehaviour:\n  m_EditorClassIdentifier: Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveReplayObjectAdapter\n  _manager: {fileID: 346350281}\n";
            R6SelAssertSampleSceneComponentBindings(StructuredYamlContract.ParseUnityYamlLines(cleanSceneYaml.Split('\n')));

            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                R6SelAssertSampleSceneComponentBindings(
                    StructuredYamlContract.ParseUnityYamlLines(
                        cleanSceneYaml.Replace("_topic: /unity/camera", "_topic: /wrong/camera").Split('\n'))));
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                R6SelAssertSampleSceneComponentBindings(
                    StructuredYamlContract.ParseUnityYamlLines(
                        cleanSceneYaml.Replace("_manager: {fileID: 346350281}\n  _topic: /tf", "_manager: {fileID: 0}\n  _topic: /tf").Split('\n'))));

            const string baseProjectYaml =
                "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n"
                + "--- !u!129 &1\nPlayerSettings:\n"
                + "  companyName: CFLab\n"
                + "  productName: Unity2Foxglove\n"
                + "  metroPackageName: Unity2Foxglove\n"
                + "  metroApplicationDescription: Unity2Foxglove\n"
                + "  metroTileShortName: Unity2Foxglove\n"
                + "  projectName: Untiy2Foxglove\n";
            R6SelAssertProjectSettingsIdentityContracts(StructuredYamlContract.ParseUnityYamlLines(baseProjectYaml.Split('\n')));

            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                R6SelAssertProjectSettingsIdentityContracts(
                    StructuredYamlContract.ParseUnityYamlLines(
                        (baseProjectYaml + "--- !u!129 &2\nOtherSettings:\n  projectName: Untiy2Foxglove\n").Split('\n'))));
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                R6SelAssertProjectSettingsIdentityContracts(
                    StructuredYamlContract.ParseUnityYamlLines(
                        baseProjectYaml.Replace("projectName: Untiy2Foxglove", "projectName: Untiy2Foxglove_extra").Split('\n'))));
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                R6SelAssertProjectSettingsIdentityContracts(
                    StructuredYamlContract.ParseUnityYamlLines(
                        baseProjectYaml.Replace("productName: Unity2Foxglove", "productName: Untiy2Foxglove").Split('\n'))));

            foreach (var yamlVariant in new[]
            {
                "projectName: Untiy2Foxglove",
                "projectName: 'Untiy2Foxglove'",
                "projectName: \"Untiy2Foxglove\"",
                "projectName: Untiy2Foxglove # Unity Cloud",
            })
            {
                var docs = StructuredYamlContract.ParseUnityYamlLines(
                    baseProjectYaml.Replace("projectName: Untiy2Foxglove", yamlVariant).Split('\n'));
                var ps = docs.Select(d => d.Root.GetMapping("PlayerSettings")).FirstOrDefault(m => m != null);
                Assert.NotNull(ps);
                Assert.Equal("Untiy2Foxglove", ps.GetScalar("projectName"));
            }
        }

        private static readonly (string EditorClassId, string ManagerFileId, string Topic)[] R6SelExpectedSampleSceneBindings =
        {
            ("Unity.FoxgloveSDK.Proto::Unity.FoxgloveSDK.Components.FoxgloveCameraPublisher", "346350281", "/unity/camera"),
            ("Unity.FoxgloveSDK.Proto::Unity.FoxgloveSDK.Components.FoxglovePointCloudPublisher", "346350281", "/unity/point_cloud"),
            ("Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveSceneCubePublisher", "346350281", "/scene"),
            ("Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveTransformPublisher", "346350281", "/tf"),
            ("Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveReplayObjectAdapter", "346350281", null),
        };

        private static void R6SelAssertSampleSceneComponentBindings(IReadOnlyList<UnityYamlDocument> sampleSceneDocs)
        {
            var monoBehaviours = sampleSceneDocs
                .Where(d => string.Equals(d.ClassId, "114", StringComparison.Ordinal))
                .Select(d => d.Root.GetMapping("MonoBehaviour"))
                .Where(m => m != null)
                .ToArray();
            Assert.NotEmpty(monoBehaviours);

            foreach (var expected in R6SelExpectedSampleSceneBindings)
            {
                var match = monoBehaviours.FirstOrDefault(mb =>
                    string.Equals(mb.GetScalar("m_EditorClassIdentifier"), expected.EditorClassId, StringComparison.Ordinal)
                    && string.Equals(mb.GetMapping("_manager")?.GetScalar("fileID"), expected.ManagerFileId, StringComparison.Ordinal)
                    && (expected.Topic == null
                        || string.Equals(mb.GetScalar("_topic"), expected.Topic, StringComparison.Ordinal)));
                Assert.True(
                    match != null,
                    "Missing SampleScene MonoBehaviour binding for " + expected.EditorClassId
                    + " (_manager.fileID=" + expected.ManagerFileId
                    + (expected.Topic != null ? ", _topic=" + expected.Topic : string.Empty) + ").");
            }
        }

        private static void R6SelAssertProjectSettingsIdentityContracts(IReadOnlyList<UnityYamlDocument> projectDocs)
        {
            Assert.NotEmpty(projectDocs);
            foreach (var doc in projectDocs)
            {
                R6SelAssertYamlContainsNoFragment(doc.Root, "DefaultCompany", StringComparison.Ordinal);
                R6SelAssertYamlContainsNoFragment(doc.Root, "com.Unity-Technologies.com.unity.template", StringComparison.Ordinal);
                // Narrow exact path+value exemption ONLY for the pre-existing Unity Cloud projectName typo
                // tracked by ci_safe_known_failures.txt (--phase163-36); every other path or value fails closed.
                R6SelAssertYamlContainsNoFragment(
                    doc.Root,
                    "Untiy2Foxglove",
                    StringComparison.Ordinal,
                    exactExemptPath: "PlayerSettings.projectName",
                    exactExemptValue: "Untiy2Foxglove");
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
        }

        private static bool R6SelIsTypeReceiverNamed(ExpressionSyntax expr, string typeSimpleName)
        {
            var terminal = expr switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
                _ => null,
            };
            return string.Equals(terminal, typeSimpleName, StringComparison.Ordinal);
        }

        private static void R6SelAssertCdrGeneratorContracts(string repoRoot)
        {
            const string script =
                "import ast, pathlib, sys\n"
                + "repo = pathlib.Path(sys.argv[1])\n"
                + "rel = 'Scripts/schema/generate_ros2_cdr_serializers.py'\n"
                + "p = repo / rel\n"
                + "if not p.is_file(): sys.exit('MISSING_PY_FILE:' + rel)\n"
                + "pkg = p.parent / p.stem\n"
                + "if not pkg.is_dir(): sys.exit('MISSING_PKG_DIR:' + rel)\n"
                + "init_py = pkg / '__init__.py'\n"
                + "if not init_py.is_file(): sys.exit('MISSING_PKG_INIT:' + rel)\n"
                + "init_tree = ast.parse(init_py.read_text(encoding='utf-8'), filename=str(init_py))\n"
                + "declared, seen = [], set()\n"
                + "for stmt in init_tree.body:\n"
                + "    if isinstance(stmt, ast.ImportFrom) and stmt.level == 1:\n"
                + "        if stmt.module:\n"
                + "            m = stmt.module.split('.')[0]\n"
                + "            if m != '__init__':\n"
                + "                if m in seen: sys.exit('DUPLICATE_PKG_SECTION:' + m)\n"
                + "                seen.add(m); declared.append(m)\n"
                + "        else:\n"
                + "            for al in stmt.names:\n"
                + "                if al.name == '*': sys.exit('STAR_PKG_SECTION')\n"
                + "                if al.name == '__init__': continue\n"
                + "                if al.name in seen: sys.exit('DUPLICATE_PKG_SECTION:' + al.name)\n"
                + "                seen.add(al.name); declared.append(al.name)\n"
                + "if not declared: sys.exit('EMPTY_PKG_SECTIONS')\n"
                + "files = [p, init_py]\n"
                + "declared_rel = set()\n"
                + "for name in declared:\n"
                + "    sec = pkg / (name + '.py')\n"
                + "    if not sec.is_file(): sys.exit('MISSING_PKG_SECTION:' + name)\n"
                + "    declared_rel.add(name + '.py')\n"
                + "    files.append(sec)\n"
                + "main_py = pkg / '__main__.py'\n"
                + "if main_py.is_file(): files.append(main_py)\n"
                + "actual_rel = {x.relative_to(pkg).as_posix() for x in pkg.rglob('*.py') if x.relative_to(pkg).as_posix() not in ('__init__.py', '__main__.py')}\n"
                + "if actual_rel != declared_rel: sys.exit('PKG_SECTION_MISMATCH')\n"
                + "for f in files:\n"
                + "    tree = ast.parse(f.read_text(encoding='utf-8'), filename=str(f))\n"
                + "    for n in ast.walk(tree):\n"
                + "        if isinstance(n, ast.Constant) and isinstance(n.value, str) and 'value?.W ?? 1.0' in n.value:\n"
                + "            sys.exit('FORBIDDEN_CDR_QUATERNION_FALLBACK:' + f.name)\n";

            R6SelRunPythonScript(script, repoRoot);
        }

        private static void R6SelRunPythonScript(string script, string repoRoot)
        {
            string pythonExe = null;
            foreach (var candidate in OperatingSystem.IsWindows() ? new[] { "python", "python3" } : new[] { "python3", "python" })
            {
                try
                {
                    var probe = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    probe.ArgumentList.Add("--version");
                    using (var p = Process.Start(probe))
                    {
                        if (p == null)
                            continue;
                        var pOut = p.StandardOutput.ReadToEndAsync();
                        var pErr = p.StandardError.ReadToEndAsync();
                        if (!p.WaitForExit(5000))
                        {
                            try { p.Kill(entireProcessTree: true); } catch { }
                            continue;
                        }
                        _ = pOut.GetAwaiter().GetResult();
                        _ = pErr.GetAwaiter().GetResult();
                        if (p.ExitCode == 0)
                        {
                            pythonExe = candidate;
                            break;
                        }
                    }
                }
                catch
                {
                }
            }
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for split-module AST check.");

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
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    Assert.Fail("Python split-module AST check timed out after 30000 ms.");
                }
                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "Split Python CDR generator AST check failed: " + stderr + stdout);
            }
        }

        private static void R6SelAssertYamlContainsNoFragment(
            StructuredYamlNode node,
            string fragment,
            StringComparison comparison,
            string exactExemptPath = null,
            string exactExemptValue = null,
            string currentPath = "")
        {
            if (node is StructuredYamlScalar scalar)
            {
                if (exactExemptPath != null
                    && string.Equals(currentPath, exactExemptPath, StringComparison.Ordinal)
                    && string.Equals(scalar.Value, exactExemptValue, StringComparison.Ordinal))
                {
                    return;
                }
                Assert.False(
                    scalar.Value.IndexOf(fragment, comparison) >= 0,
                    "Forbidden YAML scalar fragment '" + fragment + "' at '" + currentPath + "': " + scalar.Value);
            }
            else if (node is StructuredYamlSequence seq)
            {
                for (var i = 0; i < seq.Items.Count; i++)
                    R6SelAssertYamlContainsNoFragment(
                        seq.Items[i],
                        fragment,
                        comparison,
                        exactExemptPath,
                        exactExemptValue,
                        currentPath + "[" + i + "]");
            }
            else if (node is StructuredYamlMapping map)
            {
                foreach (var kv in map.Entries)
                {
                    var childPath = string.IsNullOrEmpty(currentPath) ? kv.Key : currentPath + "." + kv.Key;
                    Assert.False(
                        kv.Key.IndexOf(fragment, comparison) >= 0,
                        "Forbidden YAML key fragment '" + fragment + "' at '" + childPath + "': " + kv.Key);
                    R6SelAssertYamlContainsNoFragment(
                        kv.Value,
                        fragment,
                        comparison,
                        exactExemptPath,
                        exactExemptValue,
                        childPath);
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
