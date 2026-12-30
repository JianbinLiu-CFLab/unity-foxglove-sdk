// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-U2 structured contracts for FoxgloveManager state/structure decomposition, shared Terun emitter optimizations, build preprocess parity, and MCAP reader decomposition.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Enforces structured multi-profile Roslyn AST negative contracts replacing source-text checks in
    /// FoxgloveManagerStateDecompositionTests, FoxgloveManagerStructureTests,
    /// GenerationEditorOptimizationTests, LegacyPhaseOptimizationTests, and McapReaderDecompositionTests (Wave 233-U2).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class UnitManagerDecompositionAndEmitterNegativeContractsTests
    {
        /// <summary>
        /// Verifies FoxgloveManager partial ownership boundaries, non-serialized runtime state types,
        /// and readonly ClientEvent fields.
        /// </summary>
        [Fact]
        public void ManagerStateAndStructureDecompositionContractsHold()
        {
            var serverRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            U2MdeAssertNoMethodNames(serverRoots,
                "StartRemoteMcapFileServerIfNeeded",
                "StartReplayCursorEndpointIfNeeded",
                "ResolveSharedToken");

            foreach (var partialPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.RemoteMcap.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.ReplayCursor.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.Secrets.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(partialPath);
                RoslynNegativeContractAssert.AssertNoTypeReference(roots, "StartServer");
                RoslynNegativeContractAssert.AssertNoTypeReference(roots, "StopServer");
                U2MdeAssertNoMethodNames(roots, "StartServer", "StopServer");
            }

            var setupRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            U2MdeAssertNoFieldNames(setupRoots, "_pendingRecordingSidecar");

            foreach (var statePath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/RecordingRuntimeState.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/ReplayRuntimeState.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/StatisticsRuntimeState.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(statePath);
                foreach (var root in roots)
                {
                    Assert.DoesNotContain(root.DescendantNodes().OfType<AttributeSyntax>(), attr =>
                        string.Equals(attr.Name.ToString(), "SerializeField", StringComparison.Ordinal)
                        || string.Equals(attr.Name.ToString(), "SerializeFieldAttribute", StringComparison.Ordinal)
                        || string.Equals(attr.Name.ToString(), "UnityEngine.SerializeField", StringComparison.Ordinal));
                }
            }

            var managerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            U2MdeAssertNoFieldNames(managerRoots,
                "_cachedReplayFilePathInput",
                "_cachedResolvedReplayFilePath",
                "_livePublishersDisabled");
            U2MdeAssertNoMethodNames(managerRoots,
                "RegisterParameter",
                "UnregisterParameter",
                "RegisterService",
                "UnregisterService",
                "EnqueueConnect",
                "EnqueueDisconnect",
                "EnqueueClientLifecycleEvent",
                "EnqueueClientMessageEvent",
                "DrainClientEventQueue");
            foreach (var root in managerRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<StructDeclarationSyntax>(), s =>
                    string.Equals(s.Identifier.ValueText, "ClientEvent", StringComparison.Ordinal));
            }

            var diagnosticsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs");
            U2MdeAssertNoFieldNames(diagnosticsRoots,
                "_publishCadenceDiagnostics",
                "_nextPublishCadenceDiagnosticsSummaryTime",
                "_lastFrameStallDiagnosticsTime",
                "_frameStallStageRuntimeTickMs");

            var clientEventsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs");
            foreach (var root in clientEventsRoots)
            {
                var evtStruct = root.DescendantNodes().OfType<StructDeclarationSyntax>()
                    .Single(s => string.Equals(s.Identifier.ValueText, "ClientEvent", StringComparison.Ordinal));
                RoslynNegativeContractAssert.AssertFieldContract(
                    evtStruct,
                    "ClientId",
                    "uint",
                    requiredModifiers: new[] { SyntaxKind.PublicKeyword, SyntaxKind.ReadOnlyKeyword });
                RoslynNegativeContractAssert.AssertFieldContract(
                    evtStruct,
                    "IsMessage",
                    "bool",
                    requiredModifiers: new[] { SyntaxKind.PublicKeyword, SyntaxKind.ReadOnlyKeyword });
            }
        }

        /// <summary>
        /// Verifies shared Terun descriptor emitter optimization guards, atomic write parity in
        /// TerunCodeGenerator/TerunBuildPreprocess, and McapReader chunk-helper decomposition.
        /// </summary>
        [Fact]
        public void SharedEmitterLegacyParityAndMcapReaderNegativeContractsHold()
        {
            var validatorRoots = U2MdeParseDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModelValidator.cs");
            var isNativeContainer = validatorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "IsUnityNativeContainerTypeName"))
                .ToArray();
            Assert.NotEmpty(isNativeContainer);
            foreach (var method in isNativeContainer)
                Assert.Empty(method.DescendantNodes().OfType<ImplicitArrayCreationExpressionSyntax>());

            var modelRoots = U2MdeParseDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModel.cs");
            var selectCanonical = modelRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "SelectCanonicalSourceType"))
                .ToArray();
            Assert.NotEmpty(selectCanonical);
            RoslynNegativeContractAssert.AssertNoInvocation(
                selectCanonical,
                "NormalizeCSharpTypeName",
                inv => inv.ArgumentList.Arguments.Count == 1
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "ElementTypeName", StringComparison.Ordinal));

            var comparerRoots = U2MdeParseDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationDescriptorComparer.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(comparerRoots, "Except");
            RoslynNegativeContractAssert.AssertNoInvocation(comparerRoots, "Intersect");

            var reconcilerRoots = U2MdeParseDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGeneratedSourceReconciler.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                reconcilerRoots,
                "ReadAllText",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "File", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count == 1
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "path", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoUsingDirective(reconcilerRoots, "System.Linq");

            var codegenRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                codegenRoots,
                "WriteAllBytes",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "File", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count == 2
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "absolutePath", StringComparison.Ordinal)
                    && string.Equals(inv.ArgumentList.Arguments[1].Expression.ToString(), "sourceBytes", StringComparison.Ordinal));
            foreach (var root in codegenRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword))
                    && string.Equals(f.Declaration.Type.ToString(), "string", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "OutputDir", StringComparison.Ordinal)));
            }

            var buildPreprocessRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunBuildPreprocess.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                buildPreprocessRoots,
                "WriteAllText",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "File", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count == 2
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "linkPath", StringComparison.Ordinal)
                    && string.Equals(inv.ArgumentList.Arguments[1].Expression.ToString(), "linkXml", StringComparison.Ordinal));

            var mcapReaderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapReader.cs");
            U2MdeAssertNoMethodNames(mcapReaderRoots, "EnumerateChunkPrivateRecords");
        }

        private static IReadOnlyList<CompilationUnitSyntax> U2MdeParseDecomposedAcrossProfiles(string facadeRelativePath)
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
            var result = new List<CompilationUnitSyntax>();
            foreach (var path in files)
                result.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(path));
            return result;
        }

        private static void U2MdeAssertNoMethodNames(IEnumerable<CompilationUnitSyntax> roots, params string[] forbiddenNames)
        {
            var forbidden = new HashSet<string>(forbiddenNames, StringComparer.Ordinal);
            foreach (var root in roots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => forbidden.Contains(m.Identifier.ValueText));
            }
        }

        private static void U2MdeAssertNoFieldNames(IEnumerable<CompilationUnitSyntax> roots, params string[] forbiddenNames)
        {
            var forbidden = new HashSet<string>(forbiddenNames, StringComparer.Ordinal);
            foreach (var root in roots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                    f => f.Declaration.Variables.Any(v => forbidden.Contains(v.Identifier.ValueText)));
            }
        }
    }
}
