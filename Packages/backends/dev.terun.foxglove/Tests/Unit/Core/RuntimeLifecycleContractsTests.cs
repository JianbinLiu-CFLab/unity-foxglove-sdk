// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: Consolidated Core contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class RuntimeLifecycleContractsTests
    {
        /// <summary>
        /// Verifies Phase134-1, Phase134-2, Phase134-18, Phase134-20, and Phase134-21 code boundaries,
        /// release ledgers, provenance hashes, and documentation contracts.
        /// </summary>
        [Fact]
        public void HardeningBoundariesLedgerAndDocsContractsHold()
        {
            var shippedRows = B3R1LoadAnalyzerReleaseRows(
                "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/AnalyzerReleases.Shipped.md");
            Assert.Contains(shippedRows, row =>
                string.Equals(row.RuleId, "TERUN008", StringComparison.Ordinal)
                && string.Equals(row.Category, "Terun", StringComparison.Ordinal)
                && string.Equals(row.Severity, "Error", StringComparison.Ordinal));

            var schemaInfoWriterRoots = B3R1ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunSchemaInfoWriter.cs");
            foreach (var root in schemaInfoWriterRoots)
            {
                var zeroLiteralReturns = root.DescendantNodes()
                    .OfType<ReturnStatementSyntax>()
                    .Where(r => r.Expression is LiteralExpressionSyntax lit
                                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                                && string.Equals(lit.Token.ValueText, "0f", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(zeroLiteralReturns);
            }

            var managerRoots = B3R1ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs",
                B3R1FoxgloveManagerSiblings);
            foreach (var root in managerRoots)
            {
                var unboundedQueues = root.DescendantNodes()
                    .OfType<GenericNameSyntax>()
                    .Where(g => string.Equals(g.Identifier.ValueText, "ConcurrentQueue", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Count == 1
                                && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "ClientEvent", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(unboundedQueues);
            }

            var warningStateRoots = B3R1ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/WarningDebounceState.cs");
            B3R1AssertNoSymbolOrLiteralContaining(warningStateRoots, "Ros2Bridge", StringComparison.Ordinal);
            B3R1AssertNoSymbolOrLiteralContaining(warningStateRoots, "ROS2", StringComparison.Ordinal);

            var runtimeRoots = B3R1ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.cs",
                B3R1FoxgloveRuntimeSiblings);
            RoslynNegativeContractAssert.AssertNoUsingDirective(runtimeRoots, "System.Linq");

            var changelog = MarkdownContractDocument.LoadRepositoryFile("CHANGELOG.md");
            var changelogLines = B3R1AllDocLines(changelog);
            B3R1AssertContainsLine(changelogLines, "yyyyMMdd_HHmmss_fffffffZ", StringComparison.Ordinal);
            B3R1AssertContainsLine(changelogLines, "yyyyMMdd_HHmmss.mcap", StringComparison.Ordinal);
            B3R1AssertContainsLine(changelogLines, "[Foxglove][Warning]", StringComparison.Ordinal);

            var certGenRoots = B3R1ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs",
                new[]
                {
                    "FoxgloveLocalDevCertificateOptions.cs",
                    "BuiltInLocalDevCertificateBackend.cs",
                    "MonoSecurityLocalDevCertificateBackend.cs",
                    "OpenSslLocalDevCertificateBackend.cs",
                    "OpenSslResolver.cs",
                });
            B3R1AssertNoSyncProcessStreamReadToEnd(certGenRoots);

            var openH264Readme = MarkdownContractDocument.LoadRepositoryFile("Scripts/native/openh264_probe/README.md");
            var openH264ReadmeLines = B3R1AllDocLines(openH264Readme);
            B3R1AssertContainsLine(openH264ReadmeLines,
                @"Packages\backends\dev.terun.foxglove\Editor\Native\OpenH264\v2.6.0\include\wels",
                StringComparison.Ordinal);
            B3R1AssertContainsLine(openH264ReadmeLines, "non-Windows", StringComparison.Ordinal);
            B3R1AssertContainsLine(openH264ReadmeLines, "OpenH264 2.6.0", StringComparison.Ordinal);

            var provenanceDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Editor/Native/OpenH264/v2.6.0/HEADER_PROVENANCE.md");
            var provenanceLines = B3R1AllDocLines(provenanceDoc);
            B3R1AssertContainsLine(provenanceLines,
                "21f29b20c24f7c7946f2e243d0bc2532fb3542f6c28af338209477e70d9036c9",
                StringComparison.Ordinal);
            B3R1AssertContainsLine(provenanceLines,
                "9a241e20b7c9221a5786cccd9eae3afed91afba3525b5b9b16c2101976516f94",
                StringComparison.Ordinal);

            var schemaSettingsRoots = B3R1ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidenceSettings.cs");
            B3R1AssertNoApplyModifiedPropertiesWithoutUndo(schemaSettingsRoots);

            var r2fuReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/ros2/dev.terun.ros2.native/README.md");
            var r2fuReadmeLines = B3R1AllDocLines(r2fuReadme);
            B3R1AssertContainsLine(r2fuReadmeLines, "manifest.json", StringComparison.Ordinal);
            B3R1AssertContainsLine(r2fuReadmeLines, "Standalone build target", StringComparison.Ordinal);
            B3R1AssertContainsLine(r2fuReadmeLines, "external source-only adapter samples", StringComparison.Ordinal);
            B3R1AssertContainsLine(r2fuReadmeLines, "Per-distro runtime symbols are not compile gates", StringComparison.Ordinal);

            var assetRegistryRoots = B3R1ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Assets/FoxgloveAssetRegistry.cs");
            RoslynNegativeContractAssert.AssertNoMemberAccess(assetRegistryRoots, "ReadAllBytes",
                node => node is MemberAccessExpressionSyntax ma
                        && string.Equals(B3R1ExtractTerminalIdentifier(ma.Expression), "File", StringComparison.Ordinal));

            var serviceRegistryRoots = B3R1ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Services/FoxgloveServiceRegistry.cs");
            foreach (var root in serviceRegistryRoots)
            {
                var splitRegisterCalls = root.DescendantNodes()
                    .OfType<VariableDeclaratorSyntax>()
                    .Where(v => string.Equals(v.Identifier.ValueText, "id", StringComparison.Ordinal)
                                && v.Initializer != null
                                && v.Initializer.Value is InvocationExpressionSyntax inv
                                && string.Equals(inv.Expression.ToString(), "Register", StringComparison.Ordinal)
                                && inv.ArgumentList.Arguments.Count == 1
                                && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "descriptor", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(splitRegisterCalls);
            }

            var architectureDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/en/10_Architecture.md");
            var architectureLines = B3R1AllDocLines(architectureDoc);
            B3R1AssertContainsLine(architectureLines, "all-or-nothing", StringComparison.OrdinalIgnoreCase);
            B3R1AssertContainsLine(architectureLines, "subscribe", StringComparison.OrdinalIgnoreCase);
            B3R1AssertContainsLine(architectureLines, "client advertise", StringComparison.OrdinalIgnoreCase);
            B3R1AssertContainsLine(architectureLines, "budget", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Verifies Phase173-087 review guards (cached URL regex, samples doc headings, replay test
        /// reflection removal, MCAP reader disposal, editor symbol wrapper), runtime stop cleanup state
        /// assignment, sensor serializer path hygiene, and clean editor restart delegation.
        /// </summary>
        [Fact]
        public void RuntimeStopNegativeContractsHold()
        {
            var wsOptionsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/ManagedWebSocketOptions.cs");
            var redactMethods = wsOptionsRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "RedactUrl"))
                .ToArray();
            Assert.NotEmpty(redactMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                redactMethods,
                "Replace",
                inv => inv.Expression is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "Regex", StringComparison.Ordinal));

            var samplesDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/en/03_Samples_and_Demo_Project.md");
            Assert.False(samplesDoc.HasHeading("5. ROS2 Bridge Sample", 2));
            Assert.True(samplesDoc.HasHeading("5. Repository Demo Project", 2));
            Assert.True(samplesDoc.HasHeading("6. Sample Promotion Rule", 2));

            var replayHelperRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Replay/McapReplayHelperExtractionTests.cs");
            RoslynNegativeContractAssert.AssertNoTypeReference(replayHelperRoots, "BindingFlags");
            RoslynNegativeContractAssert.AssertNoInvocation(replayHelperRoots, "GetField");

            var mcapDirectRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Mcap/McapDirectMessageRecordsTests.cs");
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
                "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeDefineInstaller.cs");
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
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.Lifecycle.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.Publishing.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.Recording.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.Replay.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.Teardown.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/GuardedSchemaRegistry.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.ReplaySuppression.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.SchemaRegistration.cs",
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

            var selectionRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs");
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

        private static readonly string[] B3R1FoxgloveManagerSiblings =
        {
            "FoxgloveManager.Certificate.cs",
            "FoxgloveManager.Channels.cs",
            "FoxgloveManager.ClientEvents.cs",
            "FoxgloveManager.ComponentPublishContracts.cs",
            "FoxgloveManager.ComponentSessionWiring.cs",
            "FoxgloveManager.Diagnostics.cs",
            "FoxgloveManager.TerunPolicyMigration.cs",
            "FoxgloveManager.TerunPublishing.cs",
            "FoxgloveManager.TerunSubscriptionCatalog.cs",
            "FoxgloveManager.TerunSubscriptionSession.cs",
            "FoxgloveManager.TerunTransportProviders.cs",
            "FoxgloveManager.Inbound.cs",
            "FoxgloveManager.Publishing.MessagePack.cs",
            "FoxgloveManager.Publishing.cs",
            "FoxgloveManager.ReplayForwarders.cs",
            "FoxgloveManager.RuntimeForwarders.cs",
            "FoxgloveManager.Server.RemoteMcap.cs",
            "FoxgloveManager.Server.ReplayCursor.cs",
            "FoxgloveManager.Server.Secrets.cs",
            "FoxgloveManager.Server.cs",
            "FoxgloveManager.Services.cs",
            "FoxgloveManager.Setup.cs",
            "FoxgloveManager.Status.cs",
        };

        private static readonly string[] B3R1FoxgloveRuntimeSiblings =
        {
            "FoxgloveRuntime.Lifecycle.cs",
            "FoxgloveRuntime.Publishing.cs",
            "FoxgloveRuntime.Recording.cs",
            "FoxgloveRuntime.Replay.cs",
            "FoxgloveRuntime.ReplaySuppression.cs",
            "FoxgloveRuntime.Teardown.cs",
            "GuardedSchemaRegistry.cs",
            "FoxgloveRuntime.SchemaRegistration.cs",
        };

        private static void B3R1AssertNoSyncProcessStreamReadToEnd(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, "ReadToEnd",
                node =>
                {
                    if (node is MemberAccessExpressionSyntax ma)
                    {
                        var recv = B3R1ExtractTerminalIdentifier(ma.Expression);
                        return string.Equals(recv, "StandardOutput", StringComparison.Ordinal)
                               || string.Equals(recv, "StandardError", StringComparison.Ordinal);
                    }

                    if (node is MemberBindingExpressionSyntax
                        && node.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault() is ConditionalAccessExpressionSyntax ca)
                    {
                        var recv = B3R1ExtractTerminalIdentifier(ca.Expression);
                        return string.Equals(recv, "StandardOutput", StringComparison.Ordinal)
                               || string.Equals(recv, "StandardError", StringComparison.Ordinal);
                    }

                    return false;
                });
        }

        private static void B3R1AssertNoApplyModifiedPropertiesWithoutUndo(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(roots, "ApplyModifiedPropertiesWithoutUndo");
            B3R1AssertNoSymbolOrLiteralContaining(roots, "ApplyModifiedPropertiesWithoutUndo", StringComparison.Ordinal);
        }

        private static string B3R1ExtractTerminalIdentifier(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            if (expr is IdentifierNameSyntax id)
                return id.Identifier.ValueText;
            if (expr is GenericNameSyntax gen)
                return gen.Identifier.ValueText;
            if (expr is MemberAccessExpressionSyntax ma)
                return ma.Name.Identifier.ValueText;
            if (expr is AliasQualifiedNameSyntax aq)
                return aq.Name.Identifier.ValueText;
            if (expr is QualifiedNameSyntax qn)
                return qn.Right.Identifier.ValueText;
            return null;
        }

        private static IReadOnlyList<CompilationUnitSyntax> B3R1ParseRequiredSourceSet(
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames = null)
        {
            return B3R1ParseRequiredSourceSetFromRoot(
                RoslynNegativeContractAssert.LocateRepositoryRoot(),
                primaryRelativePath,
                expectedSiblingFileNames);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B3R1ParseRequiredSourceSetFromRoot(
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
                .Select(t => B3R1GetQualifiedTypeKey(t))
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
                                             && primaryPartialTypes.Contains(B3R1GetQualifiedTypeKey(t)));
                    if (unexpectedPartial != null)
                    {
                        throw new InvalidDataException(
                            "Unexpected partial declaration of '" + B3R1GetQualifiedTypeKey(unexpectedPartial)
                            + "' found in unlisted file '" + fileName + "' alongside " + primaryRelativePath + ".");
                    }
                }
            }

            return roots;
        }

        private static string B3R1GetQualifiedTypeKey(TypeDeclarationSyntax typeDecl)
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

        private static void B3R1AssertNoSymbolOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var identHit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(identHit == default,
                    "Forbidden identifier containing '" + fragment + "' found: " + identHit.ValueText);

                var directiveTokenHit = root.DescendantNodes(descendIntoTrivia: true)
                    .OfType<DirectiveTriviaSyntax>()
                    .SelectMany(d => d.DescendantTokens())
                    .FirstOrDefault(t => (t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken))
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(directiveTokenHit == default,
                    "Forbidden preprocessor directive token containing '" + fragment + "' found: " + directiveTokenHit.ValueText);

                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(literalHit);

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(interpHit);
            }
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

        private static IReadOnlyList<(string RuleId, string Category, string Severity, string Notes)> B3R1LoadAnalyzerReleaseRows(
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

        private static IReadOnlyList<CompilationUnitSyntax> U1DrrParseAllAcrossProfiles(IEnumerable<string> relativePaths)
        {
            var result = new List<CompilationUnitSyntax>();
            foreach (var path in relativePaths)
                result.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(path));
            return result;
        }
    }
}
