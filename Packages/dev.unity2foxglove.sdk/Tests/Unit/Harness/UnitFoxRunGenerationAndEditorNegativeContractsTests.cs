// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-U1 structured negative contracts for FoxRun inbound/catalog, generation host, editor inspectors, Jazzy wrappers, schema manifests, and R2FU package boundaries.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Enforces structured Roslyn AST, TypeScript token, JSON, and Markdown negative contracts
    /// replacing source-text checks in FoxRun, Generation/Editor optimization, and R2FU package suites (Wave 233-U1).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class UnitFoxRunGenerationAndEditorNegativeContractsTests
    {
        /// <summary>
        /// Enforces that FoxgloveInputHub.OnClientMessage does not bypass snapshot policy via EnableFoxRunInbound.
        /// Invoked directly by Phase190 conformance vector callers as well as this contract suite.
        /// </summary>
        internal static void EnforceInputHubDispatchNoEnableFoxRunInbound()
        {
            var hubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveInputHub.cs");
            var dispatchMethods = hubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "OnClientMessage"))
                .ToArray();
            Assert.NotEmpty(dispatchMethods);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(dispatchMethods, "EnableFoxRunInbound");
            RoslynNegativeContractAssert.AssertNoMemberAccess(dispatchMethods, "EnableFoxRunInbound");
        }

        /// <summary>
        /// Enforces that the FoxRun Publish panel TypeScript extension does not reference legacy
        /// contract.flowMode or contract.rateHz property accesses, including inside template literal
        /// <c>${...}</c> interpolations and optional chaining.
        /// </summary>
        internal static void EnforcePublishPanelNoLegacyContractFields()
        {
            var probeTokens = U1FgeLexTypeScriptSource(
                "option.textContent = `${contract.topic} (${contract.flowMode} / ${`${contract.rateHz}`})`;");
            Assert.True(U1FgeHasLegacyContractFieldAccess(probeTokens, "flowMode"),
                "TypeScript lexer must inspect template literal interpolations for contract.flowMode.");
            Assert.True(U1FgeHasLegacyContractFieldAccess(probeTokens, "rateHz"),
                "TypeScript lexer must inspect nested template literal interpolations for contract.rateHz.");

            var regexBraceProbe = U1FgeLexTypeScriptSource(
                "option.textContent = `${contract.topic.replace(/\\}/g, \"\") + contract.flowMode}`;");
            Assert.True(U1FgeHasLegacyContractFieldAccess(regexBraceProbe, "flowMode"),
                "TypeScript lexer must not close template interpolations on '}' inside regex literals.");

            var regexCharClassProbe = U1FgeLexTypeScriptSource(
                "option.textContent = `${contract.topic.replace(/[}]/g, \"\") + contract.rateHz}`;");
            Assert.True(U1FgeHasLegacyContractFieldAccess(regexCharClassProbe, "rateHz"),
                "TypeScript lexer must not close template interpolations on '}' inside regex character classes.");

            var optionalSubscriptProbe = U1FgeLexTypeScriptSource(
                "const a = contract?.[\"flowMode\"]; const b = contract?.['rateHz']; const c = x / y;");
            Assert.True(U1FgeHasLegacyContractFieldAccess(optionalSubscriptProbe, "flowMode"),
                "TypeScript contract check must detect optional-chaining subscript contract?.[\"flowMode\"].");
            Assert.True(U1FgeHasLegacyContractFieldAccess(optionalSubscriptProbe, "rateHz"),
                "TypeScript contract check must detect optional-chaining subscript contract?.['rateHz'].");

            var divisionProbe = U1FgeLexTypeScriptSource(
                "const ratio = a / b; const leaked = contract.flowMode;");
            Assert.True(U1FgeHasLegacyContractFieldAccess(divisionProbe, "flowMode"),
                "TypeScript lexer must treat '/' after an expression as division rather than a regex literal.");

            var nonNullDivisionProbe = U1FgeLexTypeScriptSource(
                "const ratio = value! / contract.rateHz;\nconst chained = value! / contract.flowMode / 2;");
            Assert.True(U1FgeHasLegacyContractFieldAccess(nonNullDivisionProbe, "rateHz"),
                "TypeScript lexer must treat '/' after postfix non-null '!' as division, not regex.");
            Assert.True(U1FgeHasLegacyContractFieldAccess(nonNullDivisionProbe, "flowMode"),
                "TypeScript lexer must treat chained '/' after postfix non-null '!' as division, not regex.");

            var prefixNotRegexProbe = U1FgeLexTypeScriptSource(
                "const text = `${!/\\}/.test(s) && contract.flowMode}`;");
            Assert.True(U1FgeHasLegacyContractFieldAccess(prefixNotRegexProbe, "flowMode"),
                "TypeScript lexer must still parse regex literals after prefix logical '!'.");

            var genericAndPropertyDivisionProbe = U1FgeLexTypeScriptSource(
                "const g = value as Array<number> / contract.rateHz / 2;\nconst p = obj.return / contract.flowMode / 2;");
            Assert.True(U1FgeHasLegacyContractFieldAccess(genericAndPropertyDivisionProbe, "rateHz"),
                "TypeScript lexer must treat '/' after generic '>' as division.");
            Assert.True(U1FgeHasLegacyContractFieldAccess(genericAndPropertyDivisionProbe, "flowMode"),
                "TypeScript lexer must treat keyword property names after '.' as expressions, not regex prefixes.");

            var conditionParenRegexProbe = U1FgeLexTypeScriptSource(
                "const text = `${(() => { if (ok) /\\}/.test(s); return contract.flowMode; })()}`;");
            Assert.True(U1FgeHasLegacyContractFieldAccess(conditionParenRegexProbe, "flowMode"),
                "TypeScript lexer must recognize regex literals after if/while/for condition parentheses.");

            var tokens = U1FgeLexTypeScript("Tools/foxglove-extensions/foxrun-publish-panel/src/index.ts");
            Assert.NotEmpty(tokens);
            Assert.False(U1FgeHasLegacyContractFieldAccess(tokens, "flowMode"),
                "FoxRun publish panel must not access deprecated contract.flowMode.");
            Assert.False(U1FgeHasLegacyContractFieldAccess(tokens, "rateHz"),
                "FoxRun publish panel must not access deprecated contract.rateHz.");
        }

        /// <summary>
        /// Enforces that HandleFoxRunSubscriptionCatalogRequest uses the frozen policy snapshot
        /// without reading legacy DefaultSubscribeRateHz, DefaultSource, or _defaultFoxRunSubscriptionSource.
        /// </summary>
        internal static void EnforceManagerCatalogSnapshotNoLegacyPolicyReads()
        {
            var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunSubscriptionCatalog.cs");
            var handlers = roots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "HandleFoxRunSubscriptionCatalogRequest"))
                .ToArray();
            Assert.NotEmpty(handlers);
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                handlers,
                "DefaultSubscribeRateHz",
                node => node is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "subscriptionPolicy", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                handlers,
                "DefaultSource",
                node => node is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "subscriptionPolicy", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(handlers, "_defaultFoxRunSubscriptionSource");
        }

        /// <summary>
        /// Verifies FoxRun inbound dispatch, input router snapshot dispatch, publish panel TS fields,
        /// and Manager subscription catalog snapshot negative boundaries.
        /// </summary>
        [Fact]
        public void InputHubRouterAndSubscriptionCatalogNegativeContractsHold()
        {
            EnforceInputHubDispatchNoEnableFoxRunInbound();

            var routerRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunInputRouter.cs");
            var dispatchMethods = routerRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Dispatch"))
                .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword)))
                .ToArray();
            Assert.NotEmpty(dispatchMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(dispatchMethods, "ToArray");

            EnforcePublishPanelNoLegacyContractFields();
            EnforceManagerCatalogSnapshotNoLegacyPolicyReads();
        }

        /// <summary>
        /// Verifies Roslyn source generator hot paths, descriptor carrier emission, and editor assembly
        /// scanning avoid forbidden LINQ allocations and reflection full-domain scans.
        /// </summary>
        [Fact]
        public void FoxRunGenerationHostNegativeContractsHold()
        {
            var generatorRoots = U1FgeParseWithDecomposedDirectoryAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.cs");
            var candidateMethods = generatorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "IsFoxRunCandidate"))
                .ToArray();
            Assert.NotEmpty(candidateMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(candidateMethods, "Where");
            RoslynNegativeContractAssert.AssertNoInvocation(candidateMethods, "ToList");

            var extractMethods = generatorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ExtractMember"))
                .ToArray();
            Assert.NotEmpty(extractMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                extractMethods,
                "Where",
                inv => inv.ArgumentList.Arguments.Any(a =>
                    a.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id =>
                        string.Equals(id.Identifier.ValueText, "AttrFullName", StringComparison.Ordinal)
                        || string.Equals(id.Identifier.ValueText, "AttributeClass", StringComparison.Ordinal))));
            RoslynNegativeContractAssert.AssertNoInvocation(extractMethods, "ToList");

            var generateMethods = generatorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Generate"))
                .ToArray();
            Assert.NotEmpty(generateMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                generateMethods,
                "Where",
                inv => inv.Expression is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "items", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(generateMethods, "SelectMany");
            RoslynNegativeContractAssert.AssertNoInvocation(generateMethods, "GroupBy");

            var serviceMethods = generatorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "GenerateServices"))
                .ToArray();
            Assert.NotEmpty(serviceMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(serviceMethods, "GroupBy");

            var modelRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Models.cs");
            var toRoslynMethods = modelRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ToRoslynMembers"))
                .ToArray();
            Assert.NotEmpty(toRoslynMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                toRoslynMethods,
                "Select",
                inv => inv.Expression is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "Topics", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(toRoslynMethods, "ToList");

            var descriptorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/src/FoxRunDescriptorCarrierEmitter.cs");
            var chunkedMethods = descriptorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ChunkedDescriptorCarrierSource"))
                .ToArray();
            Assert.NotEmpty(chunkedMethods);
            var chunkedLiterals = chunkedMethods
                .SelectMany(m => m.DescendantTokens())
                .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                .Select(t => t.ValueText)
                .ToArray();
            Assert.Contains(chunkedLiterals, s => Regex.IsMatch(s, @"public static readonly string DescriptorJson = string\.Concat\(", RegexOptions.CultureInvariant));
            Assert.DoesNotContain(chunkedLiterals, s => Regex.IsMatch(s, @"public static string DescriptorJson => string\.Concat\(", RegexOptions.CultureInvariant));

            var codegenRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                codegenRoots,
                "GetTypesDerivedFrom",
                inv => inv.Expression is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "TypeCache", StringComparison.Ordinal));
            var validateMethods = codegenRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ValidateGenerationModel"))
                .ToArray();
            Assert.NotEmpty(validateMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                validateMethods,
                "Where",
                inv => inv.Expression is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "diagnostics", StringComparison.Ordinal));
            var emitArrayMethods = codegenRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "EmitSourceFile"))
                .Where(m => m.ParameterList.Parameters.Count == 1
                    && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "MemberData[]", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(emitArrayMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(emitArrayMethods, "Select");
            RoslynNegativeContractAssert.AssertNoInvocation(emitArrayMethods, "ToList");

            var scannerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunAssemblyScanner.cs");
            var scanMembers = scannerRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ScanFoxRunMembers"))
                .ToArray();
            Assert.NotEmpty(scanMembers);
            RoslynNegativeContractAssert.AssertNoInvocation(scanMembers, "GetAssemblies");
            RoslynNegativeContractAssert.AssertNoInvocation(scanMembers, "Select");
        }

        /// <summary>
        /// Verifies inspector repaint caches, Jazzy wrapper allocation guards, schema evidence/manifest
        /// caches, and OpenH264/inspector hardening negative boundaries.
        /// </summary>
        [Fact]
        public void InspectorJazzySchemaAndHardeningNegativeContractsHold()
        {
            var cameraEditorRoots = U1FgeParseAllAcrossProfiles(new[]
            {
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs",
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.Paths.cs",
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs",
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.Windows.cs",
            });
            var cameraOnInspector = cameraEditorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "OnInspectorGUI"))
                .ToArray();
            Assert.NotEmpty(cameraOnInspector);
            var forbiddenProps = new HashSet<string>(StringComparer.Ordinal)
            {
                "_manager", "_publishRateSource", "_ros2BridgeOutput",
            };
            RoslynNegativeContractAssert.AssertNoInvocation(
                cameraOnInspector,
                "FindProperty",
                inv => inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && forbiddenProps.Contains(lit.Token.ValueText));
            RoslynNegativeContractAssert.AssertNoObjectCreation(cameraOnInspector, "GUIContent");

            RoslynNegativeContractAssert.AssertNoInvocation(cameraEditorRoots, "BrowseOpenH264Path");
            RoslynNegativeContractAssert.AssertNoInvocation(cameraEditorRoots, "BrowseFfmpeg");
            foreach (var root in cameraEditorRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a =>
                    a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && string.Equals(a.Left.ToString(), "currentIndex", StringComparison.Ordinal)
                    && string.Equals(a.Right.ToString(), "0", StringComparison.Ordinal));
            }

            var baseEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxglovePublisherBaseEditor.cs");
            var baseOnInspector = baseEditorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "OnInspectorGUI"))
                .ToArray();
            Assert.NotEmpty(baseOnInspector);
            RoslynNegativeContractAssert.AssertNoInvocation(baseOnInspector, "GetIterator");
            RoslynNegativeContractAssert.AssertNoInvocation(baseOnInspector, "NextVisible");
            RoslynNegativeContractAssert.AssertNoObjectCreation(baseOnInspector, "GUIContent");

            var managerEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var drawTransport = managerEditorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "DrawTransportModeProperty"))
                .ToArray();
            Assert.NotEmpty(drawTransport);
            foreach (var method in drawTransport)
                Assert.Empty(method.DescendantNodes().OfType<ImplicitArrayCreationExpressionSyntax>());

            var managerType = managerEditorRoots
                .SelectMany(r => r.DescendantNodes().OfType<ClassDeclarationSyntax>())
                .First(c => string.Equals(c.Identifier.ValueText, "FoxgloveManagerEditor", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertFieldContract(
                managerType,
                "_connectionSecurityExpanded",
                "bool",
                requiredModifiers: new[] { SyntaxKind.PrivateKeyword },
                forbiddenModifiers: new[] { SyntaxKind.StaticKeyword });

            var mcapEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                mcapEditorRoots,
                "RecordObject",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "Undo", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count >= 2
                    && inv.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax l
                    && string.Equals(l.Token.ValueText, "Disable Replay Auto Play", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                mcapEditorRoots,
                "SetDirty",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "EditorUtility", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count == 1
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "target", StringComparison.Ordinal));

            var execCheckRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264ExecutableCheck.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                execCheckRoots,
                "WaitForExit",
                inv => inv.ArgumentList.Arguments.Count == 0);
            RoslynNegativeContractAssert.AssertNoInvocation(
                execCheckRoots,
                "WaitForStreamDrain",
                inv => inv.ArgumentList.Arguments.Count >= 3
                    && string.Equals(inv.ArgumentList.Arguments[2].Expression.ToString(), "-1", StringComparison.Ordinal));

            var transformRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Transformations.cs");
            var unity2Ros = transformRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Unity2RosMatrix4x4"))
                .ToArray();
            Assert.NotEmpty(unity2Ros);
            RoslynNegativeContractAssert.AssertNoObjectCreation(unity2Ros, "Matrix4x4");
            RoslynNegativeContractAssert.AssertNoMemberAccess(unity2Ros, "transpose");

            var jazzyRos2Roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var checkRosSupport = jazzyRos2Roots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "CheckROSSupport"))
                .ToArray();
            Assert.NotEmpty(checkRosSupport);
            RoslynNegativeContractAssert.AssertNoObjectCreation(checkRosSupport, "List<string>");

            var pathsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidencePaths.cs");
            var projectRootProps = pathsRoots
                .SelectMany(r => r.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Where(p => string.Equals(p.Identifier.ValueText, "ProjectRoot", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(projectRootProps);
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                projectRootProps,
                "dataPath",
                n => n is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "Application", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                projectRootProps,
                "GetParent",
                inv => inv.Expression is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "Directory", StringComparison.Ordinal));

            var manifestBuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestBuilder.cs");
            var buildFoxRun = manifestBuilderRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "BuildFoxRunSection"))
                .ToArray();
            Assert.NotEmpty(buildFoxRun);
            RoslynNegativeContractAssert.AssertNoInvocation(buildFoxRun, "Sum");

            var buildSdk = manifestBuilderRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "BuildSdkTypedPublishersSection"))
                .ToArray();
            Assert.NotEmpty(buildSdk);
            RoslynNegativeContractAssert.AssertNoInvocation(buildSdk, "OrderBy");

            foreach (var root in manifestBuilderRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m =>
                    string.Equals(m.Identifier.ValueText, "Sha256Hex", StringComparison.Ordinal)
                    && m.ParameterList.Parameters.Count == 1
                    && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "byte[]", StringComparison.Ordinal));
            }

            var hasherRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunManifest/FoxRunManifestHasher.cs");
            foreach (var root in hasherRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<GenericNameSyntax>(), g =>
                    string.Equals(g.Identifier.ValueText, "ThreadLocal", StringComparison.Ordinal)
                    && g.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), "SHA256", StringComparison.Ordinal)));
            }
        }

        /// <summary>
        /// Verifies ROS2 For Unity native asmdef constraints, define installer, runtime selection
        /// persistence path, and README package-scoped documentation.
        /// </summary>
        [Fact]
        public void Ros2ForUnityPackageAndReadmeContractsHold()
        {
            using (var asmdefDoc = StructuredConfigContract.LoadJsonDocument(
                       "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef"))
            {
                var constraints = asmdefDoc.RootElement.GetProperty("defineConstraints")
                    .EnumerateArray()
                    .Select(e => e.GetString() ?? string.Empty)
                    .ToArray();
                Assert.NotEmpty(constraints);
                Assert.DoesNotContain(constraints, c => Regex.IsMatch(c, "JAZZY_WIN64_PACKAGE|LYRICAL_WIN64_PACKAGE", RegexOptions.CultureInvariant));
                var allAsmdefText = asmdefDoc.RootElement.GetRawText();
                Assert.DoesNotMatch("JAZZY_WIN64_PACKAGE|LYRICAL_WIN64_PACKAGE", allAsmdefText);
            }

            var installerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeDefineInstaller.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(installerRoots, "RuntimeCompileSymbols");

            var selectionRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");
            foreach (var root in selectionRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantTokens().Where(t =>
                        t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken)),
                    t => t.ValueText.Contains("ProjectSettings/Unity2FoxgloveRos2ForUnitySettings.json", StringComparison.Ordinal));
            }

            var readme = MarkdownContractDocument.LoadRepositoryFile("Packages/dev.unity2foxglove.ros2forunity/README.md");
            Assert.DoesNotContain(readme.ProseLines, l =>
                Regex.IsMatch(l, "set the symbol manually for external imports", RegexOptions.CultureInvariant)
                || Regex.IsMatch(l, @"For an external, non-package ROS2 For Unity import, add that symbol manually\.", RegexOptions.CultureInvariant));
            Assert.True(
                readme.InlineCodeTokens.Any(t => Regex.IsMatch(t, @"manifest\.json", RegexOptions.CultureInvariant))
                || readme.Links.Any(l => Regex.IsMatch(l.Target, @"manifest\.json", RegexOptions.CultureInvariant)),
                "R2FU README must reference manifest.json.");
            Assert.Contains(readme.ProseLines, l => Regex.IsMatch(l, "candidate runtime packages", RegexOptions.CultureInvariant));
            Assert.Contains(readme.ProseLines, l => Regex.IsMatch(l, "external source-only adapter samples", RegexOptions.CultureInvariant));
        }

        private static IReadOnlyList<CompilationUnitSyntax> U1FgeParseAllAcrossProfiles(IEnumerable<string> relativePaths)
        {
            var result = new List<CompilationUnitSyntax>();
            foreach (var path in relativePaths)
                result.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(path));
            return result;
        }

        private static IReadOnlyList<CompilationUnitSyntax> U1FgeParseWithDecomposedDirectoryAcrossProfiles(string facadeRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var facadeFull = RoslynNegativeContractAssert.ResolveRepositoryFile(facadeRelativePath);
            var files = new List<string> { facadeRelativePath };
            var dir = Path.GetDirectoryName(facadeFull);
            var stem = Path.GetFileNameWithoutExtension(facadeFull);
            var decomposedDir = Path.Combine(dir, "Decomposed", stem);
            Assert.True(Directory.Exists(decomposedDir), "Expected decomposed directory: " + decomposedDir);
            foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
            }
            return U1FgeParseAllAcrossProfiles(files);
        }

        private static List<string> U1FgeLexTypeScript(string relativePath)
        {
            var text = File.ReadAllText(RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath));
            return U1FgeLexTypeScriptSource(text);
        }

        private static List<string> U1FgeLexTypeScriptSource(string text)
        {
            var tokens = new List<string>();
            var index = 0;
            U1FgeLexTypeScriptRange(text, ref index, tokens, stopAtClosingBrace: false);
            return tokens;
        }

        private static void U1FgeLexTypeScriptRange(string text, ref int i, List<string> tokens, bool stopAtClosingBrace)
        {
            var braceDepth = 0;
            var canStartRegex = true;
            var prevWasDot = false;
            var prevIsConditionKeyword = false;
            var parenIsCondition = new Stack<bool>();
            while (i < text.Length)
            {
                var ch = text[i];
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    i += 2;
                    while (i < text.Length && text[i] != '\n') i++;
                    continue;
                }
                if (ch == '/' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/')) i++;
                    i = Math.Min(text.Length, i + 2);
                    continue;
                }
                if (ch == '/' && canStartRegex)
                {
                    var scan = i + 1;
                    var inCharClass = false;
                    var closed = false;
                    while (scan < text.Length && text[scan] != '\n' && text[scan] != '\r')
                    {
                        if (text[scan] == '\\' && scan + 1 < text.Length) { scan += 2; continue; }
                        if (text[scan] == '[') { inCharClass = true; scan++; continue; }
                        if (text[scan] == ']' && inCharClass) { inCharClass = false; scan++; continue; }
                        if (text[scan] == '/' && !inCharClass) { scan++; closed = true; break; }
                        scan++;
                    }
                    if (closed)
                    {
                        while (scan < text.Length && char.IsLetter(text[scan])) scan++;
                        i = scan;
                        tokens.Add("<regex>");
                        canStartRegex = false;
                        prevWasDot = false;
                        prevIsConditionKeyword = false;
                        continue;
                    }
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    var sb = new StringBuilder();
                    sb.Append('"');
                    i++;
                    while (i < text.Length && text[i] != quote)
                    {
                        if (text[i] == '\\' && i + 1 < text.Length) { sb.Append(text[i + 1]); i += 2; continue; }
                        sb.Append(text[i++]);
                    }
                    if (i < text.Length) i++;
                    sb.Append('"');
                    tokens.Add(sb.ToString());
                    canStartRegex = false;
                    prevWasDot = false;
                    prevIsConditionKeyword = false;
                    continue;
                }
                if (ch == '`')
                {
                    var sb = new StringBuilder();
                    sb.Append('"');
                    i++;
                    while (i < text.Length && text[i] != '`')
                    {
                        if (text[i] == '\\' && i + 1 < text.Length) { sb.Append(text[i + 1]); i += 2; continue; }
                        if (text[i] == '$' && i + 1 < text.Length && text[i + 1] == '{')
                        {
                            sb.Append('"');
                            tokens.Add(sb.ToString());
                            sb.Clear();
                            sb.Append('"');
                            tokens.Add("${");
                            i += 2;
                            U1FgeLexTypeScriptRange(text, ref i, tokens, stopAtClosingBrace: true);
                            tokens.Add("}");
                            continue;
                        }
                        sb.Append(text[i++]);
                    }
                    if (i < text.Length && text[i] == '`') i++;
                    sb.Append('"');
                    tokens.Add(sb.ToString());
                    canStartRegex = false;
                    prevWasDot = false;
                    prevIsConditionKeyword = false;
                    continue;
                }
                if (ch == '{')
                {
                    if (stopAtClosingBrace)
                        braceDepth++;
                    tokens.Add("{");
                    canStartRegex = true;
                    prevWasDot = false;
                    prevIsConditionKeyword = false;
                    i++;
                    continue;
                }
                if (ch == '}')
                {
                    if (stopAtClosingBrace)
                    {
                        if (braceDepth == 0)
                        {
                            i++;
                            return;
                        }
                        braceDepth--;
                    }
                    tokens.Add("}");
                    canStartRegex = false;
                    prevWasDot = false;
                    prevIsConditionKeyword = false;
                    i++;
                    continue;
                }
                if (ch == '(')
                {
                    parenIsCondition.Push(prevIsConditionKeyword);
                    tokens.Add("(");
                    canStartRegex = true;
                    prevWasDot = false;
                    prevIsConditionKeyword = false;
                    i++;
                    continue;
                }
                if (ch == ')')
                {
                    var closesCondition = parenIsCondition.Count > 0 && parenIsCondition.Pop();
                    tokens.Add(")");
                    canStartRegex = closesCondition;
                    prevWasDot = false;
                    prevIsConditionKeyword = false;
                    i++;
                    continue;
                }
                if (char.IsDigit(ch) || (ch == '.' && i + 1 < text.Length && char.IsDigit(text[i + 1])))
                {
                    var start = i;
                    i++;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_' || text[i] == '.')) i++;
                    tokens.Add(text.Substring(start, i - start));
                    canStartRegex = false;
                    prevWasDot = false;
                    prevIsConditionKeyword = false;
                    continue;
                }
                if (char.IsLetter(ch) || ch == '_' || ch == '$')
                {
                    var start = i;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_' || text[i] == '$')) i++;
                    var ident = text.Substring(start, i - start);
                    tokens.Add(ident);
                    canStartRegex = !prevWasDot && U1FgeKeywordAllowsRegex(ident);
                    prevIsConditionKeyword = !prevWasDot
                        && (string.Equals(ident, "if", StringComparison.Ordinal)
                            || string.Equals(ident, "while", StringComparison.Ordinal)
                            || string.Equals(ident, "for", StringComparison.Ordinal)
                            || string.Equals(ident, "with", StringComparison.Ordinal));
                    prevWasDot = false;
                    continue;
                }
                if (ch == '=' && i + 1 < text.Length && text[i + 1] == '>')
                {
                    tokens.Add("=>");
                    canStartRegex = true;
                    prevWasDot = false;
                    prevIsConditionKeyword = false;
                    i += 2;
                    continue;
                }
                if ((ch == '+' || ch == '-') && i + 1 < text.Length && text[i + 1] == ch)
                {
                    tokens.Add(text.Substring(i, 2));
                    canStartRegex = false;
                    prevWasDot = false;
                    prevIsConditionKeyword = false;
                    i += 2;
                    continue;
                }
                if (ch == '!' && i + 1 < text.Length && text[i + 1] == '=')
                {
                    var len = i + 2 < text.Length && text[i + 2] == '=' ? 3 : 2;
                    tokens.Add(text.Substring(i, len));
                    canStartRegex = true;
                    prevWasDot = false;
                    prevIsConditionKeyword = false;
                    i += len;
                    continue;
                }
                if (ch == '!')
                {
                    tokens.Add("!");
                    // Prefix '!' keeps canStartRegex=true; postfix non-null '!' keeps canStartRegex=false.
                    prevWasDot = false;
                    prevIsConditionKeyword = false;
                    i++;
                    continue;
                }
                if (ch == '.')
                {
                    tokens.Add(".");
                    canStartRegex = false;
                    prevWasDot = true;
                    prevIsConditionKeyword = false;
                    i++;
                    continue;
                }
                tokens.Add(ch.ToString());
                canStartRegex = ch != ']' && ch != '>';
                prevWasDot = false;
                prevIsConditionKeyword = false;
                i++;
            }
        }

        private static bool U1FgeKeywordAllowsRegex(string ident)
        {
            switch (ident)
            {
                case "return":
                case "throw":
                case "case":
                case "delete":
                case "void":
                case "typeof":
                case "yield":
                case "await":
                case "in":
                case "instanceof":
                case "of":
                case "new":
                case "else":
                case "do":
                    return true;
                default:
                    return false;
            }
        }

        private static bool U1FgeHasLegacyContractFieldAccess(IReadOnlyList<string> tokens, string fieldName)
        {
            var quoted = "\"" + fieldName + "\"";
            return U1FgeHasTokenSequence(tokens, "contract", ".", fieldName)
                || U1FgeHasTokenSequence(tokens, "contract", "?", ".", fieldName)
                || U1FgeHasTokenSequence(tokens, "contract", "[", quoted, "]")
                || U1FgeHasTokenSequence(tokens, "contract", "?", ".", "[", quoted, "]");
        }

        private static bool U1FgeHasTokenSequence(IReadOnlyList<string> tokens, params string[] expected)
        {
            for (var i = 0; i <= tokens.Count - expected.Length; i++)
            {
                var matched = true;
                for (var j = 0; j < expected.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], expected[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                    return true;
            }
            return false;
        }
    }
}
