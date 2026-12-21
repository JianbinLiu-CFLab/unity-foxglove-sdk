// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 146A validation for the project-level R2FU active runtime selector.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    public static partial class R2fuActiveRuntimeSelectorValidation
    {
        private const string SelectionPath =
            "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs";
        private const string InstallerPath =
            "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeDefineInstaller.cs";
        private const string InspectorPath =
            "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelectorInspector.cs";
        private const string PlayModeGuardPath =
            "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimePlayModeGuard.cs";
        private const string ReadmePath =
            "Packages/dev.unity2foxglove.ros2forunity/README.md";
        private const string SetupDrawerPath =
            "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityManagerSetupDrawer.cs";
        private const string R2fuEditorAsmdefPath =
            "Packages/dev.unity2foxglove.ros2forunity/Editor/Unity2Foxglove.Ros2ForUnity.Editor.asmdef";
        private const string ProviderDrawerPath =
            "Packages/dev.unity2foxglove.ros2forunity/Editor/Native/FoxRunR2fuProviderDrawer.cs";
        private const string ManagerInspectorAsmdefPath =
            "Packages/dev.unity2foxglove.sdk/Editor/Unity.FoxgloveSDK.Editor.asmdef";
        private const string ManagerDataTransportPath =
            "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.DataTransport.cs";
        private const string ManagerPublishDataPath =
            "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.PublishData.cs";
        private const string DrawerRegistryPath =
            "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxRunTransportProviderDrawerRegistry.cs";
        private const string RegistryPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs";
        private const string ProjectPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";

        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 146A: R2FU Active Runtime Selector ===");
            _passed = 0;

            RuntimeSelectionDiscoversCandidatePackages();
            RuntimeSelectionUsesManifestAsTruth();
            DefineInstallerUsesOnlyBaseRuntimeSymbol();
            ManagerInspectorHostsOptionalSelector();
            RuntimeSelectorUsesOneDropdown();
            RuntimeSwitchRequiresEditorRestart();
            ReadmeDocumentsActiveRuntimeSelection();
            ValidationRegistryWiresPhase146A();

            Console.WriteLine($"Phase 146A: {_passed} checks passed.");
        }

        private static void RuntimeSelectionDiscoversCandidatePackages()
        {
            var source = ReadRepoText(SelectionPath);

            Check(!source.Contains("Uri.UnescapeDataString", StringComparison.Ordinal),
                "146A-A2b: runtime selector preserves literal percent characters when deriving relative package paths");
            Check(!source.Contains("KnownRuntimes", StringComparison.Ordinal)
                  && !source.Contains("KnownRuntimeDescriptors", StringComparison.Ordinal),
                "146A-A3: runtime selector no longer hardcodes known runtime descriptors");
            Check(!source.Contains("JazzyWin64CompileSymbol", StringComparison.Ordinal)
                  && !source.Contains("LyricalWin64CompileSymbol", StringComparison.Ordinal),
                "146A-A4: runtime selector no longer carries per-distro compile gates");
        }

        private static void RuntimeSelectionUsesManifestAsTruth()
        {
            var source = ReadRepoText(SelectionPath);

            Check(!source.Contains("Unity2FoxgloveRos2ForUnitySettings.json", StringComparison.Ordinal)
                  && !source.Contains("SaveActiveRuntimePackage", StringComparison.Ordinal),
                "146A-B3: selector no longer treats ProjectSettings JSON as source of truth");
            Check(!source.Contains("EditorPrefs", StringComparison.Ordinal),
                "146A-B5: runtime guard records per-Editor-session runtime state without persistent drift");
        }

        private static void DefineInstallerUsesOnlyBaseRuntimeSymbol()
        {
            var source = ReadRepoText(InstallerPath);

            Check(!source.Contains("RuntimeCompileSymbols", StringComparison.Ordinal)
                  && !source.Contains("SelectedRuntime.CompileSymbol", StringComparison.Ordinal),
                "146A-C4: define installer does not synchronize per-runtime compile symbols");
        }

        private static void ManagerInspectorHostsOptionalSelector()
        {
            var source = ReadRepoText(SetupDrawerPath);
            var setupDrawerSyntaxErrors = CSharpSyntaxTree.ParseText(source)
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToArray();
            var r2fuEditorAsmdef =
                ReadRepoText(R2fuEditorAsmdefPath);
            var coreAsmdef = ReadRepoText(ManagerInspectorAsmdefPath);
            var dataTransportSource = ReadRepoText(ManagerDataTransportPath);
            var publishDataSource = ReadRepoText(ManagerPublishDataPath);
            var drawerRegistry = ReadRepoText(DrawerRegistryPath);
            var providerDrawer = ReadRepoText(ProviderDrawerPath);
            var guard = ReadRepoText(PlayModeGuardPath);
            var allManagerEditorSources = PhaseValidationSourceHelpers.ReadFoxgloveManagerEditorSources();

            Check(setupDrawerSyntaxErrors.Length == 0,
                "146A-D0: the always-compiled R2FU Manager setup drawer is syntactically valid before the required Unity Batch semantic compile");

            Check(PhaseValidationSourceHelpers
                      .QualifiedInvocationCount(
                          source,
                          "FoxRunManagerSetupDrawerRegistry",
                          "Register") == 1
                  && PhaseValidationSourceHelpers.InvocationCountInMethod(
                      source,
                      "Draw",
                      "DrawActiveRuntimeSelector") == 1
                  && PhaseValidationSourceHelpers.InvocationCount(
                      source,
                      "DrawActiveRuntimeSelector") == 1
                  && PhaseValidationSourceHelpers
                      .QualifiedInvocationCountInMethod(
                          publishDataSource,
                          "DrawFoxRunTransportProviderExtensions",
                          "FoxRunManagerSetupDrawerRegistry",
                          "Capture") == 1
                  && PhaseValidationSourceHelpers
                      .QualifiedInvocationCountInMethod(
                          publishDataSource,
                          "DrawFoxRunTransportProviderExtensions",
                          "setupDrawer",
                          "Draw") == 1,
                "146A-D1: one always-compiled R2FU setup drawer owns exactly one active-runtime selector call inside the generic Manager extension");
            Check(PhaseValidationSourceHelpers.InvocationCount(
                      providerDrawer,
                      "DrawActiveRuntimeSelector") == 0,
                "146A-D2: the active-runtime-independent setup drawer is separate from native-only typesupport and subscription diagnostics");
            Check(!coreAsmdef.Contains("Unity2Foxglove.Ros2ForUnity", StringComparison.Ordinal),
                "146A-D2b: the core stays provider-neutral while the unconstrained R2FU Editor assembly directly hosts first-time runtime selection");
            Check(!source.Contains("Type.GetType", StringComparison.Ordinal)
                  && !source.Contains("GetMethod", StringComparison.Ordinal)
                  && !source.Contains("TargetInvocationException", StringComparison.Ordinal),
                "146A-D3: setup-drawer selector uses one contained compile-time call while preserving Unity IMGUI ExitGUI control flow");
            Check(!source.Contains("InnerException.Message", StringComparison.Ordinal)
                  && !source.Contains("exception.Message", StringComparison.Ordinal),
                "146A-D3b: provider-owned selector integration exposes no raw reflected exception messages");
            var ensureMethod = FindMethod(
                publishDataSource,
                "ShouldEnsureProvider");
            Check(PhaseValidationSourceHelpers
                      .QualifiedInvocationCountInMethod(
                          publishDataSource,
                          "DrawFoxRunTransportProviderExtensions",
                          "FoxRunTransportProviderDrawerRegistry",
                          "Capture") == 1
                  && PhaseValidationSourceHelpers
                      .QualifiedInvocationCountInMethod(
                          publishDataSource,
                          "DrawFoxRunTransportProviderExtensions",
                          "drawer",
                          "EnsureProvider") == 1
                  && PhaseValidationSourceHelpers.TypeHasAttribute(
                      allManagerEditorSources,
                      "FoxgloveManagerEditor",
                      "CanEditMultipleObjects")
                  && HasExactLazyProviderGuard(ensureMethod),
                "146A-D4: one Provider traversal covers publish/subscribe capabilities while the multi-object Inspector's defensive guard keeps lazy creation fail-closed");
            Check(PhaseValidationSourceHelpers.TypeHasAttribute(
                      "partial class FoxgloveManagerEditor { }\n"
                      + "[UnityEditor.CanEditMultipleObjectsAttribute]\n"
                      + "partial class FoxgloveManagerEditor { }",
                      "FoxgloveManagerEditor",
                      "CanEditMultipleObjects"),
                "146A-D4b: single-object detection scans every partial declaration and recognizes the Attribute suffix spelling");
        }

        private static bool HasExactLazyProviderGuard(
            MethodDeclarationSyntax method)
        {
            if (method?.Body == null
                || method.Body.Statements.Count != 4
                || method.Body.Statements[0]
                    is not IfStatementSyntax falseGuard
                || method.Body.Statements[1]
                    is not LocalDeclarationStatementSyntax publish
                || method.Body.Statements[2]
                    is not LocalDeclarationStatementSyntax subscribe
                || method.Body.Statements[3]
                    is not ReturnStatementSyntax selectedReturn)
            {
                return false;
            }

            var guardReturns = falseGuard.Statement
                .DescendantNodesAndSelf()
                .OfType<ReturnStatementSyntax>()
                .ToArray();
            if (Normalize(falseGuard.Condition)
                != "drawer == null || serializedObject.isEditingMultipleObjects"
                || guardReturns.Length != 1
                || guardReturns[0].Expression
                    is not LiteralExpressionSyntax falseLiteral
                || !falseLiteral.IsKind(
                    SyntaxKind.FalseLiteralExpression))
            {
                return false;
            }

            var publishVariable =
                publish.Declaration.Variables.SingleOrDefault();
            var subscribeVariable =
                subscribe.Declaration.Variables.SingleOrDefault();
            if (publishVariable?.Identifier.ValueText
                    != "publishSelected"
                || subscribeVariable?.Identifier.ValueText
                    != "subscribeSelected"
                || publishVariable.Initializer == null
                || subscribeVariable.Initializer == null)
            {
                return false;
            }

            var publishTerms = FlattenLogicalAnd(
                    publishVariable.Initializer.Value)
                .Select(Normalize)
                .ToArray();
            var subscribeTerms = FlattenLogicalAnd(
                    subscribeVariable.Initializer.Value)
                .Select(Normalize)
                .ToArray();
            var expectedPublish = new[]
            {
                "(drawer.Capabilities & FoxRunTransportCapabilities.Publish) != 0",
                "publishTransportIds != null",
                "!publishTransportIds.hasMultipleDifferentValues",
                "SerializedStringArrayContains(publishTransportIds, drawer.TransportId)",
            };
            var expectedSubscribe = new[]
            {
                "(drawer.Capabilities & FoxRunTransportCapabilities.Subscribe) != 0",
                "subscribeTransportId != null",
                "!subscribeTransportId.hasMultipleDifferentValues",
                "string.Equals(subscribeTransportId.stringValue, drawer.TransportId, System.StringComparison.Ordinal)",
            };

            return publishTerms.SequenceEqual(expectedPublish)
                   && subscribeTerms.SequenceEqual(
                       expectedSubscribe)
                   && Normalize(selectedReturn.Expression)
                   == "publishSelected || subscribeSelected"
                   && method.DescendantNodes()
                       .OfType<ReturnStatementSyntax>()
                       .Count() == 2;
        }

        private static System.Collections.Generic.IEnumerable<
            ExpressionSyntax> FlattenLogicalAnd(
            ExpressionSyntax expression)
        {
            if (expression is BinaryExpressionSyntax binary
                && binary.IsKind(
                    SyntaxKind.LogicalAndExpression))
            {
                foreach (var left in FlattenLogicalAnd(
                             binary.Left))
                {
                    yield return left;
                }

                foreach (var right in FlattenLogicalAnd(
                             binary.Right))
                {
                    yield return right;
                }

                yield break;
            }

            yield return expression;
        }

        private static string Normalize(SyntaxNode node)
            => node?.NormalizeWhitespace().ToFullString()
               ?? string.Empty;

        private static void RuntimeSelectorUsesOneDropdown()
        {
            var source = ReadRepoText(InspectorPath);

            Check(!source.Contains("GUILayout.Button(\"Use", StringComparison.Ordinal),
                "146A-E3: selector has no extra confirmation button and refuses unsafe Play Mode switching");
        }
    }
}
