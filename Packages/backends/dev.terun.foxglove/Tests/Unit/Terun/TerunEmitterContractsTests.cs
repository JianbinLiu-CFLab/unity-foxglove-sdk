// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Consolidated Terun contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunEmitterContractsTests
    {
        /// <summary>
        /// Verifies Phase 113, Phase 114, and Phase 118 negative Roslyn AST isolation boundaries.
        /// </summary>
        [Fact]
        public void NegativeBoundaryContractsHold()
        {
            var schemaWriterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunSchemaInfoWriter.cs");
            var writerForbidden = new[]
            {
                "TerunManifestHasher", "WriteCanonical", "SHA256",
                "generatedAtUtc", "MCAP", "replay", "typed-publisher",
            };
            B1aCiAssertNoIdentifierOrStringMatches(schemaWriterRoots, writerForbidden, "TerunSchemaInfoWriter");

            var playModeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestPlayModeHook.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                playModeRoots,
                "GenerateSourceFiles",
                inv => inv.ArgumentList.Arguments.Count == 0);
            var playModeHandlers = playModeRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "OnPlayModeStateChanged"))
                .ToArray();
            Assert.NotEmpty(playModeHandlers);
            RoslynNegativeContractAssert.AssertNoInvocation(
                playModeHandlers,
                "Refresh",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "AssetDatabase", StringComparison.Ordinal));

            var metadataRoots = new[]
                {
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunSchemaMcapMetadata.cs",
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunReplaySchemaGuardResult.cs",
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunSchemaMcapMetadataRecord.cs",
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunSdkWireSchemaMcapMetadata.cs",
                }
                .SelectMany(p => RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(p))
                .ToArray();
            var metadataForbidden = new[]
            {
                "McapRecorder", "McapReplayEngine", "ReplayController", "RecordingController", "generatedAtUtc",
            };
            B1aCiAssertNoIdentifierOrStringMatches(metadataRoots, metadataForbidden, "TerunSchemaMcapMetadata");

            var validatorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ReplayFileValidator.cs");
            var validateMethods = validatorRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "ValidateReplayFileForLoad"))
                .ToArray();
            Assert.NotEmpty(validateMethods);
            B1aCiAssertNoIdentifierOrStringMatches(
                validateMethods,
                new[] { "Terun", "foxglove.terun.schema" },
                "ReplayFileValidator.ValidateReplayFileForLoad");

            var perfRunnerRoots = PythonAstProbeHelpers.B1aCiParseDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Tests/Performance/PerformanceRunner.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(perfRunnerRoots, "_activeThresholds");
        }

        /// <summary>
        /// Verifies combined Terun/TerunService reflection scanning, zero-list payload expression
        /// emission, and hash-based source generator DLL freshness checks.
        /// </summary>
        [Fact]
        public void CombinedReflectionScanAndGeneratorFreshnessContractsHold()
        {
            var codeGen = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            var generate = codeGen.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "GenerateSourceFiles"
                    && m.ParameterList.Parameters.Count == 2);
            Assert.Contains(generate.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "editorScan"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "ScanTerunMembersAndServices(ignoreReflectionTypeLoadExceptions: false)");
            Assert.Contains(generate.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "scan"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "editorScan.Terun");
            Assert.Contains(generate.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "serviceScan"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "editorScan.Services");
            Assert.Contains(generate.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "terunTypes" && a.Right.ToString() == "editorScan.TerunTypes");

            var scanner = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunAssemblyScanner.cs");
            var combined = FindMethod(scanner, "ScanTerunMembersAndServices");
            Assert.Contains(combined.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "VisitLoadedTerunComponentTypes"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].ToString() == "ignoreReflectionTypeLoadExceptions");
            Assert.Contains(combined.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "members"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "ScanType(type)");
            Assert.Contains(combined.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "methods"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "ScanServiceType(type)");
            Assert.True(HasCall(combined, "BuildTerunServiceScanResult", "serviceEntries"));
            var sharedVisit = FindMethod(scanner, "VisitLoadedTerunComponentTypes");
            Assert.Single(sharedVisit.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression is MemberAccessExpressionSyntax access
                    && access.Name.Identifier.ValueText == "GetAssemblies");
            Assert.Contains(sharedVisit.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "ReflectionTypeLoadException");

            var emitter = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs");
            var payloadExpr = FindMethod(emitter, "PayloadExpr");
            Assert.Contains(payloadExpr.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "fields[j].JsonFieldName");

            var validatorLines = File.ReadAllLines(ResolveFile("Scripts/package/validate_source_generator_dll/cli.py"));
            Assert.Contains(validatorLines, l => l.Trim() == "built_hash = sha256(built_artifacts[name])");
            Assert.Contains(validatorLines, l => l.Trim() == "checked_hash = sha256(checked_in)");
            Assert.Contains(validatorLines, l => l.Trim() == "if built_hash != checked_hash:");
        }

        private static void B1aCiAssertNoIdentifierOrStringMatches(
            IEnumerable<SyntaxNode> scopes,
            IReadOnlyList<string> forbiddenTokens,
            string contextName)
        {
            foreach (var scope in scopes)
            {
                foreach (var idToken in scope.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)))
                {
                    foreach (var token in forbiddenTokens)
                    {
                        Assert.False(
                            idToken.ValueText.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0,
                            contextName + " must not declare or reference forbidden identifier token '" + token + "': " + idToken.ValueText);
                    }
                }
                foreach (var lit in scope.DescendantNodesAndSelf().OfType<LiteralExpressionSyntax>())
                {
                    if (!lit.IsKind(SyntaxKind.StringLiteralExpression))
                        continue;
                    foreach (var token in forbiddenTokens)
                    {
                        Assert.False(
                            lit.Token.ValueText.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0,
                            contextName + " must not embed forbidden string token '" + token + "'.");
                    }
                }
                foreach (var text in scope.DescendantNodesAndSelf().OfType<InterpolatedStringTextSyntax>())
                {
                    foreach (var token in forbiddenTokens)
                    {
                        Assert.False(
                            text.TextToken.ValueText.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0,
                            contextName + " must not embed forbidden interpolated string token '" + token + "'.");
                    }
                }
            }
        }

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && (expectedArgs.Length == 0
                        || (i.ArgumentList.Arguments.Count == expectedArgs.Length
                            && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok))));
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
        }
    }
}
