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
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class DemoSceneContractsTests
    {
        /// <summary>
        /// Verifies the CDR generator quaternion guard, the demo scene, project settings, README
        /// and meta GUID contracts, and the SubscriptionRegistry guard.
        /// </summary>
        [Fact]
        public void DemoSceneProjectSettingsCdrGenAndSubscriptionContractsHold()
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
        }

        /// <summary>
        /// Verifies replay adapter Unity meta GUID, demo/smoke scene lighting and MonoBehaviour wiring,
        /// project identity and Enter Play Mode settings, and runtime project compilation wiring.
        /// </summary>
        [Fact]
        public void UnityDemoScenesMetaAndProjectIdentityContractsHold()
        {
            var metaLines = File.ReadAllLines(P48CamResolveFile(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs.meta"));
            var guidLine = Assert.Single(metaLines.Where(l => l.StartsWith("guid:", StringComparison.Ordinal)));
            var guid = guidLine.Substring("guid:".Length).Trim();
            Assert.True(Guid.TryParseExact(guid, "N", out _));
            Assert.Equal("745c54bef9ea4071a9b783828520c63d", guid);
            Assert.Contains(metaLines, l => string.Equals(l, "MonoImporter:", StringComparison.Ordinal));

            var sampleDocs = P48CamParseUnityYamlDocuments("Unity2Foxglove/Assets/Scenes/SampleScene.unity");
            Assert.Contains(sampleDocs, d =>
                d.Fields.TryGetValue("_lastStatus", out var st) && st == "Reset probe values."
                && d.Fields.TryGetValue("textValue", out var tv) && tv == "hello 115F");
            Assert.Contains(sampleDocs, d =>
                d.Fields.TryGetValue("m_Sun", out var sun) && sun == "{fileID: 410087040}");

            var rvizDocs = P48CamParseUnityYamlDocuments("Unity2Foxglove/Assets/Scenes/RViz2_Smokes.unity");
            Assert.Contains(rvizDocs, d =>
                d.Fields.TryGetValue("m_Sun", out var sun) && sun == "{fileID: 73391073}");

            var smokeDocs = P48CamParseUnityYamlDocuments("Unity2Foxglove/Assets/Scenes/ManualAcceptance/VirtualLidarMcapSmoke.unity");
            Assert.Contains(smokeDocs, d =>
                d.Fields.TryGetValue("m_Sun", out var sun) && sun == "{fileID: 176082739}");

            var acceptanceDocs = P48CamParseUnityYamlDocuments("Unity2Foxglove/Assets/Scenes/ManualAcceptance/Ros2ExternalAdapterAcceptance.unity");
            foreach (var classId in new[]
                     {
                         "Assembly-CSharp::Phase106Ros2ForUnityAcceptance",
                         "Assembly-CSharp::Ros2ForUnityStringPublishSample",
                     })
            {
                Assert.Contains(acceptanceDocs, d =>
                    d.ClassId == "114"
                    && d.Fields.TryGetValue("m_EditorClassIdentifier", out var id) && id == classId
                    && d.Fields.TryGetValue("m_Enabled", out var en) && en == "1");
            }

            var projDocs = P48CamParseUnityYamlDocuments("Unity2Foxglove/ProjectSettings/ProjectSettings.asset");
            Assert.Contains(projDocs, d =>
                d.HasField("companyName", "CFLab")
                && d.HasField("productName", "Unity2Foxglove")
                && d.HasField("Standalone", "dev.unity2foxglove.demo"));

            var editorDocs = P48CamParseUnityYamlDocuments("Unity2Foxglove/ProjectSettings/EditorSettings.asset");
            Assert.Contains(editorDocs, d =>
                d.Fields.TryGetValue("m_EnterPlayModeOptionsEnabled", out var en) && en == "1"
                && d.Fields.TryGetValue("m_EnterPlayModeOptions", out var opt) && opt == "0");
        }

        /// <summary>
        /// Verifies Unity project settings, URP pipeline asset, and smoke scene YAML lighting/asset documents.
        /// </summary>
        [Fact]
        public void UnityProjectSettingsAndSmokeSceneAssetContractsHold()
        {
            var editorDocs = P47FxParseUnityYamlDocuments("Unity2Foxglove/ProjectSettings/EditorSettings.asset");
            Assert.Contains(editorDocs, d =>
                d.Fields.TryGetValue("m_ForceAssetUnloadAndGCOnSceneLoad", out var v) && v == "0");

            var urpDocs = P47FxParseUnityYamlDocuments("Unity2Foxglove/Assets/Settings/PC_RPAsset.asset");
            Assert.Contains(urpDocs, d =>
                d.Fields.TryGetValue("m_RequireOpaqueTexture", out var v) && v == "0");

            var gfxDocs = P47FxParseUnityYamlDocuments("Unity2Foxglove/ProjectSettings/GraphicsSettings.asset");
            Assert.Contains(gfxDocs, d =>
                d.Fields.TryGetValue("m_LightmapStripping", out var lm) && lm == "1"
                && d.Fields.TryGetValue("m_FogStripping", out var fog) && fog == "1");

            var smokeDocs = P47FxParseUnityYamlDocuments("Unity2Foxglove/Assets/Scenes/ManualAcceptance/VirtualLidarMcapSmoke.unity");
            Assert.Contains(smokeDocs, d => d.ClassId == "21");
            Assert.Contains(smokeDocs, d =>
                d.Fields.TryGetValue("m_Name", out var name) && name == "Vehicle"
                && d.Fields.TryGetValue("m_Layer", out var layer) && layer == "2");

            foreach (var scenePath in new[]
            {
                "Unity2Foxglove/Assets/Scenes/ManualAcceptance/VirtualLidarMcapSmoke.unity",
                "Unity2Foxglove/Assets/Scenes/ManualAcceptance/Ros2ExternalAdapterAcceptance.unity",
                "Unity2Foxglove/Assets/Scenes/RViz2_Smokes.unity",
            })
            {
                var lightingDocs = P47FxParseUnityYamlDocuments(scenePath);
                Assert.True(lightingDocs.Any(d => d.Fields.TryGetValue("m_AmbientMode", out var v) && v == "3"),
                    scenePath + " must use color ambient (m_AmbientMode: 3)");
                Assert.True(lightingDocs.Any(d => d.Fields.TryGetValue("m_EnableBakedLightmaps", out var v) && v == "0"),
                    scenePath + " must disable baked lightmaps without lighting data");
                Assert.True(lightingDocs.Any(d =>
                        d.Fields.TryGetValue("m_LightingDataAsset", out var v)
                        && v == "{fileID: 20201, guid: 0000000000000000f000000000000000, type: 0}"),
                    scenePath + " must not reference a baked lighting data asset");
            }
        }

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
                         "Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/Scenes/FullDemoVisualization.unity",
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
                "Unity2Foxglove/Assets/Scripts/Terun/TerunTriggerTelemetrySmoke.cs");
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
                            .Any(t => Regex.IsMatch(t.TextToken.ValueText, @"^\[TerunTriggerSmoke\]", RegexOptions.CultureInvariant))));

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
            var supportingHeading = ledger.Headings.Single(h => h.Level == 2 && string.Equals(h.Text, "Supporting historical checks", StringComparison.Ordinal));
            var checksHeading = ledger.Headings.Single(h => h.Level == 2 && string.Equals(h.Text, "Automated closure checks", StringComparison.Ordinal));
            Assert.True(registerHeading.LineNumber < supportingHeading.LineNumber,
                "Reconstructed finding register must precede Supporting historical checks.");
            Assert.True(supportingHeading.LineNumber < checksHeading.LineNumber,
                "Supporting historical checks must precede Automated closure checks.");

            var dataRows = ledger.TableRows
                .Where(r => !r.IsHeader
                    && r.Cells.Count >= 4
                    && r.LineNumber > registerHeading.LineNumber
                    && r.LineNumber < supportingHeading.LineNumber)
                .ToArray();
            Assert.Equal(12, dataRows.Length);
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

        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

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
                // Narrow exact path+value exemption ONLY for the Unity Cloud projectName, which must match the
                // name of the cloud project; every other path or value fails closed.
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

        private sealed class P48CamYamlDoc
        {
            public string ClassId { get; set; }
            public Dictionary<string, string> Fields { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
            public List<(string Key, string Value)> Entries { get; } = new List<(string Key, string Value)>();
            public bool HasField(string key, string value)
                => Entries.Any(e => string.Equals(e.Key, key, StringComparison.Ordinal)
                                    && string.Equals(e.Value, value, StringComparison.Ordinal));
        }

        private static List<P48CamYamlDoc> P48CamParseUnityYamlDocuments(string relativePath)
        {
            var rawLines = File.ReadAllLines(P48CamResolveFile(relativePath));
            Assert.True(rawLines.Length > 0 && rawLines[0].Length >= 5 && rawLines[0].Substring(0, 5) == "%YAML");
            var docs = new List<P48CamYamlDoc>();
            P48CamYamlDoc current = null;
            foreach (var raw in rawLines)
            {
                if (raw.Length >= 7 && raw.Substring(0, 7) == "--- !u!")
                {
                    var rest = raw.Substring(7);
                    var space = rest.IndexOf(' ');
                    var classId = space > 0 ? rest.Substring(0, space) : rest.Trim();
                    current = new P48CamYamlDoc { ClassId = classId };
                    docs.Add(current);
                    continue;
                }
                if (current == null)
                    continue;
                var trimmed = raw.Trim();
                var colon = trimmed.IndexOf(':');
                if (colon > 0)
                {
                    var key = trimmed.Substring(0, colon).Trim();
                    var value = trimmed.Substring(colon + 1).Trim();
                    if (value.Length > 0)
                    {
                        current.Fields[key] = value;
                        current.Entries.Add((key, value));
                    }
                }
            }
            return docs;
        }

        private static string P48CamResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }

        private sealed class P47FxYamlDoc
        {
            public string ClassId { get; set; }
            public Dictionary<string, string> Fields { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        private static List<P47FxYamlDoc> P47FxParseUnityYamlDocuments(string relativePath)
        {
            var rawLines = File.ReadAllLines(P47FxResolveFile(relativePath));
            Assert.True(rawLines.Length > 0 && rawLines[0].Length >= 5 && rawLines[0].Substring(0, 5) == "%YAML");
            var docs = new List<P47FxYamlDoc>();
            P47FxYamlDoc current = null;
            foreach (var raw in rawLines)
            {
                if (raw.Length >= 7 && raw.Substring(0, 7) == "--- !u!")
                {
                    var rest = raw.Substring(7);
                    var space = rest.IndexOf(' ');
                    var classId = space > 0 ? rest.Substring(0, space) : rest.Trim();
                    current = new P47FxYamlDoc { ClassId = classId };
                    docs.Add(current);
                    continue;
                }
                if (current == null)
                    continue;
                var trimmed = raw.Trim();
                var colon = trimmed.IndexOf(':');
                if (colon > 0)
                {
                    var key = trimmed.Substring(0, colon).Trim();
                    var value = trimmed.Substring(colon + 1).Trim();
                    if (value.Length > 0)
                        current.Fields[key] = value;
                }
            }
            return docs;
        }

        private static string P47FxResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }

        private static bool U1DrrHasGenericTypeArgument(InvocationExpressionSyntax invocation, string expectedTypeArg)
        {
            GenericNameSyntax generic = invocation.Expression as GenericNameSyntax;
            if (generic == null && invocation.Expression is MemberAccessExpressionSyntax ma)
                generic = ma.Name as GenericNameSyntax;
            return generic != null
                && generic.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), expectedTypeArg, StringComparison.Ordinal));
        }
    }
}
