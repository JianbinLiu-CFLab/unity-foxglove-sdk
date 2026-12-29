// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R1 (Phase 179 Terun native ROS2 subscription boundary, ownership probe, sample docs, and CI gates).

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
    /// Enforces Roslyn AST, Markdown, YAML, XML, and Python AST contracts replacing source-text
    /// assertions in TerunRos2NativeSubscriptionValidation and its decomposed sections (Wave 233-R1).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class TerunRos2NativeSubAndCiContractsTests
    {
        private const string CorePackageRoot = "Packages/dev.unity2foxglove.sdk";
        private const string NativeRoot = "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native";

        /// <summary>
        /// Verifies Manager restart snapshot preservation, legacy migration/attribute neutrality,
        /// closed-generic native dispatch emitter, diagnostic semantic ranges, native host lifecycle,
        /// and core Inspector/catalog Provider neutrality.
        /// </summary>
        [Fact]
        public void Phase179NativeSubscriptionHubAndCoreNeutralityContractsHold()
        {
            var serverRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CorePackageRoot + "/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var stopServerMethods = serverRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "StopServer"))
                .ToArray();
            Assert.NotEmpty(stopServerMethods);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(stopServerMethods, "EndTerunSubscriptionSession");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(stopServerMethods, "EndTerunPublishSession");

            var providerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CorePackageRoot + "/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                providerRoots,
                "IsNullOrWhiteSpace",
                inv => inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "_terunSubscribeTransportId", StringComparison.Ordinal));

            var migrationRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CorePackageRoot + "/Runtime/Components/Manager/FoxgloveManager.TerunPolicyMigration.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(migrationRoots, "_defaultTerunSubscriptionSource");
            R1P179AssertNoTokenOrLiteral(migrationRoots, "_defaultTerunSubscriptionSource", StringComparison.Ordinal);

            var attrRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CorePackageRoot + "/Runtime/Components/Attributes/TerunAttribute.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(attrRoots, "TerunEndpoint");
            R1P179AssertNoTokenOrLiteral(attrRoots, "TerunEndpoint", StringComparison.Ordinal);

            var emitterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Native/Terun/Ros2InputDispatchEmitter.cs");
            foreach (var forbidden in new[] { "MakeGenericMethod", "Activator", "EnqueueRaw" })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(emitterRoots, forbidden);
                R1P179AssertNoTokenOrLiteral(emitterRoots, forbidden, StringComparison.Ordinal);
            }
            foreach (var root in emitterRoots)
            {
                Assert.DoesNotContain(root.DescendantTokens(), t =>
                    (t.IsKind(SyntaxKind.IdentifierToken) && string.Equals(t.ValueText, "dynamic", StringComparison.Ordinal))
                    || ((t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                        && Regex.IsMatch(t.ValueText, @"\bdynamic\b", RegexOptions.CultureInvariant)));
            }

            var catalogRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CorePackageRoot + "/Runtime/Components/Terun/TerunSubscriptionCatalog.cs");
            R1P179AssertNoTokenOrLiteral(catalogRoots, "cdr", StringComparison.OrdinalIgnoreCase);

            var diagRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CorePackageRoot + "/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Diagnostics.cs");
            R1P179AssertNoTokenOrLiteral(diagRoots, "PublishAndSubscribe diagnostics", StringComparison.Ordinal);
            foreach (var root in diagRoots)
            {
                Assert.DoesNotContain(root.DescendantTrivia(), tr =>
                    (tr.IsKind(SyntaxKind.SingleLineCommentTrivia) || tr.IsKind(SyntaxKind.MultiLineCommentTrivia))
                    && tr.ToFullString().IndexOf("PublishAndSubscribe diagnostics", StringComparison.Ordinal) >= 0);
            }
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(diagRoots, "IgnoredSubscribePolicy");
            R1P179AssertNoTokenOrLiteral(diagRoots, "IgnoredSubscribePolicy", StringComparison.Ordinal);
            foreach (var retiredId in new[]
            {
                "TERUN204", "TERUN207", "TERUN208", "TERUN209", "TERUN210",
                "TERUN211", "TERUN212", "TERUN402", "TERUN606", "TERUN607",
                "TERUN608", "TERUN611", "TERUN612", "TERUN613", "TERUN614", "TERUN615",
            })
            {
                R1P179AssertNoTokenOrLiteral(diagRoots, retiredId, StringComparison.Ordinal);
            }

            var r2fuUnshipped = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md");
            var r2fuUnshippedLines = R1P179AllDocLines(r2fuUnshipped);
            Assert.DoesNotContain(r2fuUnshippedLines, l => l.IndexOf("TERUN", StringComparison.Ordinal) >= 0);
            Assert.DoesNotContain(r2fuUnshipped.InlineCodeTokens, t => t.IndexOf("TERUN", StringComparison.Ordinal) >= 0);

            var hubRoots = R1P179ParseWithPartials(
                NativeRoot + "/Terun/TerunRos2SubscriptionHub.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(hubRoots, "RuntimeInitializeOnLoadMethod");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(hubRoots, "HideAndDontSave");
            R1P179AssertNoTokenOrLiteral(hubRoots, "RuntimeInitializeOnLoadMethod", StringComparison.Ordinal);
            R1P179AssertNoTokenOrLiteral(hubRoots, "HideAndDontSave", StringComparison.Ordinal);
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                hubRoots,
                "Message",
                node => node is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "exception", StringComparison.Ordinal));

            var addBindingMethods = hubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "AddBinding"))
                .ToArray();
            Assert.NotEmpty(addBindingMethods);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(addBindingMethods, "ActiveGeneration");

            var nativeAdmissionMethods = hubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "CanUseNativeRuntimeNow"))
                .ToArray();
            Assert.NotEmpty(nativeAdmissionMethods);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(nativeAdmissionMethods, "TerunRos2SubscriptionHub");

            var applySessionMethods = hubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ApplySessionPolicy"))
                .ToArray();
            Assert.NotEmpty(applySessionMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(applySessionMethods, "TryEnsureNodeOwner");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(applySessionMethods, "TryEnsureNodeOwner");

            var subscribeInspectorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CorePackageRoot + "/Editor/Manager/FoxgloveManagerEditor.SubscribeData.cs");
            R1P179AssertNoTokenOrLiteral(subscribeInspectorRoots, "R2fu", StringComparison.OrdinalIgnoreCase);

            var runtimeTopicsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CorePackageRoot + "/Editor/Manager/FoxgloveManagerEditor.TerunServices.cs");
            R1P179AssertNoTokenOrLiteral(runtimeTopicsRoots, "ROS2", StringComparison.OrdinalIgnoreCase);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(runtimeTopicsRoots, "TerunEndpointResolver");
            R1P179AssertNoTokenOrLiteral(runtimeTopicsRoots, "TerunEndpointResolver", StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies Phase179 manual ownership probe isolation, sample and player-builder boundaries,
        /// and source/imported/package README contracts.
        /// </summary>
        [Fact]
        public void Phase179OwnershipProbeSampleAndDocsContractsHold()
        {
            var probeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase179Ros2OwnershipProbe.cs");
            var attachMethods = probeRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "AttachManagerSessionPolicyObserver"))
                .ToArray();
            Assert.NotEmpty(attachMethods);
            R1P179AssertNoTokenOrLiteral(attachMethods, "Find", StringComparison.Ordinal);

            var captureMethods = probeRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "CaptureManagerSessionPolicy"))
                .ToArray();
            Assert.NotEmpty(captureMethods);
            R1P179AssertNoTokenOrLiteral(captureMethods, "Create", StringComparison.Ordinal);
            R1P179AssertNoTokenOrLiteral(captureMethods, "Selector", StringComparison.Ordinal);

            var emitBurstMethods = probeRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TryEmitBurstLatestMarker"))
                .ToArray();
            Assert.NotEmpty(emitBurstMethods);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(emitBurstMethods, "TryGetAttempt");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(emitBurstMethods, "EndAttempt");

            foreach (var forbiddenOrdinal in new[]
            {
                "Burst Baseline", "_burstBaseline", "HasPositiveBurstProgressFrom", "receivedDelta=",
                "_lastObservedValue", "_pendingNextFrameValue", "CreateSubscription", "CreateNode",
                "ROS2Node", "ISubscription", "OnRos2",
            })
            {
                R1P179AssertNoTokenOrLiteral(probeRoots, forbiddenOrdinal, StringComparison.Ordinal);
            }
            R1P179AssertNoTokenOrLiteral(probeRoots, "inferredReplaced", StringComparison.OrdinalIgnoreCase);
            R1P179AssertNoTokenOrLiteral(probeRoots, "rawCallback", StringComparison.OrdinalIgnoreCase);
            RoslynNegativeContractAssert.AssertNoInvocation(
                probeRoots,
                "Log",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "Debug", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count > 0
                       && inv.ArgumentList.Arguments[0].Expression.ToString().StartsWith("inbound", StringComparison.Ordinal));

            var sampleRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/Terun ROS2 Native Subscribe/Phase179TerunRos2NativeSubscribe.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(sampleRoots, "TerunEndpoint");
            R1P179AssertNoTokenOrLiteral(sampleRoots, "TerunEndpoint", StringComparison.Ordinal);

            var playerBuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Editor/ManualAcceptance/Phase179AcceptancePlayerBuilder.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                playerBuilderRoots,
                "ImportAsset",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "AssetDatabase", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count > 0
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "assetPath", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                playerBuilderRoots,
                "SetActiveScene",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "SceneManager", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "acceptanceScene", StringComparison.Ordinal));

            var acceptanceRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase179TerunRos2NativeSubscribeAcceptance.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(acceptanceRoots, "CreateSubscription");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(acceptanceRoots, "CreateNode");

            var sampleReadmeTokens = new[]
            {
                "phase179_humble_fastrtps_acceptance.py",
                "phase179_jazzy_fastrtps_acceptance.py",
                "phase179_lyrical_fastrtps_acceptance.py",
                "phase179_lyrical_zenoh_acceptance.py",
                "ros2-windows/ros2_<distro>",
                "PEER_PUBLISH_COMPLETE_UNITY_PROOF_PENDING",
                "ZENOH_SESSION_CONFIG_URI",
                "first `Ok()`",
            };
            var sourceSampleReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/Terun ROS2 Native Subscribe/README.md");
            var sourceSampleLines = R1P179AllDocLines(sourceSampleReadme);
            foreach (var token in sampleReadmeTokens)
                Assert.Contains(sourceSampleLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);

            foreach (var extra in new[]
            {
                "FOXR2F007",
                "Foxglove Desktop is unrelated",
                "Generated custom DTO native Publish, Subscribe, and diagnostic full duplex",
                "Subscribe-only `TerunStream<T>`",
                "4 MiB",
                "1 KiB",
                "CopyFailed",
            })
            {
                Assert.Contains(sourceSampleLines, l => l.IndexOf(extra, StringComparison.Ordinal) >= 0);
            }

            var importedSampleReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/Terun ROS2 Native Subscribe/README.md");
            var importedSampleLines = R1P179AllDocLines(importedSampleReadme);
            foreach (var token in sampleReadmeTokens)
                Assert.Contains(importedSampleLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);

            var packageReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/README.md");
            var packageLines = R1P179AllDocLines(packageReadme);
            foreach (var token in new[]
            {
                "WindowsStandalone64",
                "ROS domain IDs are discovery isolation, not authentication",
                "FOXR2F007",
                "4 MiB",
                "CopyFailed",
            })
            {
                Assert.Contains(packageLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }
        }

        /// <summary>
        /// Verifies permanent optional ROS2 adapter/native compilation gates in local run_ci.py,
        /// GitHub Actions dotnet-tests.yml, and FoxgloveSdk.Tests.csproj.
        /// </summary>
        [Fact]
        public void Phase179PermanentOptionalCiAndProjectContractsHold()
        {
            const string inboundRegression = "Scripts.smoke.ros2.regression_checks.test_phase179_terun_ros2_inbound_acceptance";
            const string playerHostRegression = "Scripts.smoke.ros2.regression_checks.test_phase179_terun_ros2_player_host";
            const string matrixProfilesRegression = "Scripts.smoke.ros2.regression_checks.test_phase179_terun_ros2_matrix_profiles";
            const string zenohTopologyRegression = "Scripts.smoke.ros2.regression_checks.test_phase179_zenoh_topology";

            var runCiModules = R1P179InspectPythonScriptOrPackage("Scripts/release/run_ci.py");
            Assert.NotEmpty(runCiModules);
            var allRunCiLiterals = runCiModules.SelectMany(m => m.AllStringLiterals).ToArray();
            var allRunCiTopNames = runCiModules
                .SelectMany(m => m.TopLevelStringConstants.Keys
                    .Concat(m.TopLevelStringLists.Keys)
                    .Concat(m.InvalidatedTopLevelNames))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("UNIT_ADAPTER_TEST_PROPS", allRunCiTopNames);
            Assert.Contains("UNIT_NATIVE_TEST_PROPS", allRunCiTopNames);
            foreach (var expected in new[]
            {
                "-p:IncludeRos2ForUnityAdapter=true",
                "-p:IncludeRos2ForUnityNative=true",
                "phase179-ros2-regression",
                inboundRegression,
                playerHostRegression,
                matrixProfilesRegression,
                zenohTopologyRegression,
            })
            {
                Assert.Contains(allRunCiLiterals, s => s.IndexOf(expected, StringComparison.Ordinal) >= 0);
            }

            var workflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/dotnet-tests.yml");
            Assert.True(workflow.Jobs.TryGetValue("optional-ros2-adapter", out var adapterJob));
            Assert.Equal("Linux: optional ROS2 adapter xUnit", adapterJob.Name);
            Assert.True(workflow.Jobs.TryGetValue("optional-ros2-native", out var nativeJob));
            Assert.Equal("Linux: optional ROS2 Native compile surface", nativeJob.Name);
            Assert.True(workflow.Jobs.TryGetValue("optional-ros2-runtime-validation", out var runtimeJob));

            var allRunScripts = workflow.Jobs.Values
                .SelectMany(j => j.Steps)
                .Select(s => s.Run)
                .Where(r => !string.IsNullOrEmpty(r))
                .ToArray();
            var runtimeJobScripts = runtimeJob.Steps.Select(s => s.Run).ToArray();
            Assert.Contains(runtimeJobScripts, r => r.IndexOf("-p:IncludeRos2ForUnityAdapter=true --filter \"FullyQualifiedName~R2fuRuntimeCapabilityNormalizationTests|FullyQualifiedName~TerunSubscriptionCatalogTests\"", StringComparison.Ordinal) >= 0);
            Assert.Contains(runtimeJobScripts, r => r.IndexOf("-p:IncludeRos2ForUnityNative=true --filter \"FullyQualifiedName~R2fuRuntimeCapabilityNormalizationTests|FullyQualifiedName~TerunSubscriptionCatalogTests\"", StringComparison.Ordinal) >= 0);
            Assert.Contains(adapterJob.Steps.Select(s => s.Run), r => r.IndexOf("-p:IncludeRos2ForUnityAdapter=true", StringComparison.Ordinal) >= 0);
            Assert.Contains(nativeJob.Steps.Select(s => s.Run), r => r.IndexOf("-p:IncludeRos2ForUnityNative=true", StringComparison.Ordinal) >= 0);
            foreach (var module in new[] { inboundRegression, playerHostRegression, matrixProfilesRegression, zenohTopologyRegression })
            {
                var expectedCmd = "python3 -m unittest " + module;
                Assert.Contains(allRunScripts, r => r.IndexOf(expectedCmd, StringComparison.Ordinal) >= 0);
            }

            var csproj = StructuredConfigContract.LoadXmlDocument(CorePackageRoot + "/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var compiles = StructuredConfigContract.ExtractMsBuildCompileItems(csproj);
            Assert.DoesNotContain(compiles, c =>
                c.Include.IndexOf("Phase179Validation.cs", StringComparison.OrdinalIgnoreCase) >= 0
                || c.Remove.IndexOf("Phase179Validation.cs", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static void R1P179AssertNoTokenOrLiteral(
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

        private static IReadOnlyList<string> R1P179AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static IReadOnlyList<PythonModuleAstSummary> R1P179InspectPythonScriptOrPackage(string facadeRelativePath)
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

        private static IReadOnlyList<CompilationUnitSyntax> R1P179ParseWithPartials(string primaryRelativePath)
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
    }
}
