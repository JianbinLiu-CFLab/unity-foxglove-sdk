// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-U2 structured contracts for point-cloud/camera/LiDAR hot paths, FoxRun legacy API removal, compile surface, and codegen decomposition.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Enforces structured Roslyn AST, Roslyn compilation, and MSBuild XML negative contracts
    /// replacing source-text checks in Sensors, FoxRun, Conformance, and Codegen suites (Wave 233-U2).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class UnitSensorsAndFoxRunNegativeContractsTests
    {
        /// <summary>
        /// Enforces that DracoPointCloudNativeEncoder uses pooled XYZ buffers without allocating
        /// <c>new float[checked(pointCount * 3)]</c> or sizing output via <c>xyz.Length * sizeof(float)</c>.
        /// </summary>
        internal static void EnforceDracoEncoderPooledXyzContract()
        {
            var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/PointCloud/DracoPointCloudNativeEncoder.cs");
            Assert.NotEmpty(roots);
            foreach (var root in roots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(), arr =>
                    string.Equals(arr.Type.ElementType.ToString(), "float", StringComparison.Ordinal)
                    && arr.Type.RankSpecifiers.Any(rs => rs.Sizes.Any(sz =>
                        SyntaxFactory.AreEquivalent(sz, SyntaxFactory.ParseExpression("checked(pointCount * 3)")))));
                Assert.DoesNotContain(root.DescendantNodes().OfType<BinaryExpressionSyntax>(), bin =>
                    bin.IsKind(SyntaxKind.MultiplyExpression)
                    && SyntaxFactory.AreEquivalent(bin.Left, SyntaxFactory.ParseExpression("xyz.Length"))
                    && SyntaxFactory.AreEquivalent(bin.Right, SyntaxFactory.ParseExpression("sizeof(float)")));
            }
        }

        /// <summary>
        /// Verifies point-cloud, Draco, buffer pool, LiDAR snapshot, and background encode pipeline
        /// allocation and diagnostic contracts.
        /// </summary>
        [Fact]
        public void PointCloudAndLidarHotPathNegativeContractsHold()
        {
            EnforceDracoEncoderPooledXyzContract();

            var dracoPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs");
            foreach (var root in dracoPubRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<BinaryExpressionSyntax>(), bin =>
                    bin.IsKind(SyntaxKind.LogicalAndExpression)
                    && bin.Right.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(inv =>
                        inv.Expression is IdentifierNameSyntax id
                        && string.Equals(id.Identifier.ValueText, "TryPublishComponentMessagePackDraco", StringComparison.Ordinal)));
            }

            var packedPoolRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");
            var evictMethods = packedPoolRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "EvictNonPreferredBuffersFor"))
                .ToArray();
            Assert.NotEmpty(evictMethods);
            foreach (var evict in evictMethods)
            {
                var emptyChecks = evict.DescendantNodes().OfType<IfStatementSyntax>()
                    .Where(ifs => SyntaxFactory.AreEquivalent(ifs.Condition, SyntaxFactory.ParseExpression("pair.Value.Count == 0")))
                    .ToArray();
                Assert.NotEmpty(emptyChecks);
                var earlyEmptyBranch = emptyChecks.First(ifs => ifs.Statement.DescendantNodes().OfType<BreakStatementSyntax>().Any());
                RoslynNegativeContractAssert.AssertNoAssignmentToIdentifier(earlyEmptyBranch.Statement, "evicted");
            }

            var packedBuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PackedPointCloudDataBuilder.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                packedBuilderRoots,
                "Resize",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "Array", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count == 2
                    && string.Equals(inv.ArgumentList.Arguments[0].ToString(), "ref data", StringComparison.Ordinal)
                    && string.Equals(inv.ArgumentList.Arguments[1].ToString(), "offset", StringComparison.Ordinal));

            var schedulerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            foreach (var root in schedulerRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(), arr =>
                    string.Equals(arr.Type.ElementType.ToString(), "VirtualLidarPointData", StringComparison.Ordinal)
                    && arr.Type.RankSpecifiers.Any(rs => rs.Sizes.Any(sz =>
                        SyntaxFactory.AreEquivalent(sz, SyntaxFactory.ParseExpression("scanBuffers.EffectiveRayCount")))));
            }

            var lidarRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");
            foreach (var root in lidarRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(), arr =>
                    string.Equals(arr.Type.ElementType.ToString(), "VirtualLidarPointData", StringComparison.Ordinal)
                    && arr.Type.RankSpecifiers.Any(rs => rs.Sizes.Any(sz =>
                        SyntaxFactory.AreEquivalent(sz, SyntaxFactory.ParseExpression("_scanBuffers.EffectiveRayCount")))));

                var consumeCalls = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Where(inv => inv.Expression is MemberAccessExpressionSyntax m
                        && string.Equals(m.Name.Identifier.ValueText, "ConsumePendingScan", StringComparison.Ordinal))
                    .ToArray();
                Assert.NotEmpty(consumeCalls);
                foreach (var call in consumeCalls)
                {
                    RoslynNegativeContractAssert.AssertNoInvocation(new[] { call }, "UseNativePointCloudSnapshotPath");
                }
            }

            var bgPipelineRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Utilities/BackgroundEncodePipeline.cs");
            var runWorkerMethods = bgPipelineRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "RunWorker"))
                .ToArray();
            Assert.NotEmpty(runWorkerMethods);
            foreach (var worker in runWorkerMethods)
            {
                var nullRequestBranches = worker.DescendantNodes().OfType<IfStatementSyntax>()
                    .Where(ifs => SyntaxFactory.AreEquivalent(ifs.Condition, SyntaxFactory.ParseExpression("request == null")))
                    .ToArray();
                Assert.NotEmpty(nullRequestBranches);
                foreach (var branch in nullRequestBranches)
                {
                    RoslynNegativeContractAssert.AssertNoInvocation(new[] { branch.Statement }, "MarkStoppedIfCurrentLocked");
                    Assert.Empty(branch.Statement.DescendantNodes().OfType<ReturnStatementSyntax>());
                }
            }

            var pcPipelineRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudEncodePipeline.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                pcPipelineRoots,
                "_logWarning",
                inv => inv.ArgumentList.Arguments.Count == 1
                    && (SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("_replacedPendingWarning"))
                        || inv.ArgumentList.Arguments[0].Expression.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                            .Any(inner => inner.Expression is IdentifierNameSyntax id
                                && string.Equals(id.Identifier.ValueText, "_droppedCompletedWarning", StringComparison.Ordinal))));

            var pcPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            foreach (var root in pcPubRoots)
            {
                var packedCreations = root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(c => c.ArgumentList != null
                        && c.ArgumentList.Arguments.Any(a =>
                            a.Expression is LiteralExpressionSyntax lit
                            && lit.IsKind(SyntaxKind.StringLiteralExpression)
                            && lit.Token.ValueText.StartsWith("[Foxglove] PackedPointCloud native request replaced", StringComparison.Ordinal)))
                    .ToArray();
                Assert.NotEmpty(packedCreations);
                foreach (var creation in packedCreations)
                {
                    Assert.DoesNotContain(creation.ArgumentList.Arguments, a =>
                        SyntaxFactory.AreEquivalent(a.Expression, SyntaxFactory.ParseExpression("Debug.Log")));
                }
            }
        }

        /// <summary>
        /// Verifies camera source Unity-null semantics, re-resolution, orthographic camera rejection,
        /// and LiDAR enable-cycle configuration snapshot contracts.
        /// </summary>
        [Fact]
        public void CameraAndLidarRuntimeReviewNegativeContractsHold()
        {
            var camPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            foreach (var root in camPubRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<BinaryExpressionSyntax>(), bin =>
                    bin.IsKind(SyntaxKind.CoalesceExpression)
                    && SyntaxFactory.AreEquivalent(bin.Left, SyntaxFactory.ParseExpression("_captureResources.SourceCamera"))
                    && SyntaxFactory.AreEquivalent(bin.Right, SyntaxFactory.ParseExpression("GetComponent<Camera>()")));
            }

            var capResRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraCaptureResources.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(capResRoots, "_sourceCameraResolved");

            var camInfoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraInfoPublisher.cs");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                camInfoRoots,
                "orthographicSize",
                n => n is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "cam", StringComparison.Ordinal));
            foreach (var root in camInfoRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<VariableDeclaratorSyntax>(), v =>
                    string.Equals(v.Identifier.ValueText, "sourceCamera", StringComparison.Ordinal)
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("ResolveSourceCamera()")));
            }

            var lidarRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(lidarRoots, "_activeConfiguration");
            foreach (var root in lidarRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(), inv =>
                {
                    var args = inv.ArgumentList.Arguments;
                    for (var i = 0; i + 1 < args.Count; i++)
                    {
                        if (string.Equals(args[i].Expression.ToString(), "_maxRangeMeters", StringComparison.Ordinal)
                            && string.Equals(args[i + 1].Expression.ToString(), "_syntheticIntensity", StringComparison.Ordinal))
                            return true;
                    }
                    return false;
                });
            }
        }

        /// <summary>
        /// Verifies FoxRun legacy API removal, obsolete-free policy migration compilation, MessagePack
        /// MSBuild compile surface, Phase140-96 registry retirement, manifest v3 gate, codegen
        /// decomposition, and encoding inspector enum-value mapping.
        /// </summary>
        [Fact]
        public void FoxRunLegacyRemovalCompileSurfaceAndCodegenContractsHold()
        {
            var inboundRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            foreach (var root in inboundRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<PropertyDeclarationSyntax>(), p =>
                    p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && string.Equals(p.Type.ToString(), "FoxRunEncoding", StringComparison.Ordinal)
                    && (string.Equals(p.Identifier.ValueText, "DefaultFoxRunEncoding", StringComparison.Ordinal)
                        || string.Equals(p.Identifier.ValueText, "ActiveFoxRunDefaultWireEncoding", StringComparison.Ordinal)));
                Assert.DoesNotContain(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m =>
                    m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && string.Equals(m.Identifier.ValueText, "ResolveFoxRunEncoding", StringComparison.Ordinal)
                    && m.ParameterList.Parameters.Count == 1
                    && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "FoxRunEncoding", StringComparison.Ordinal));
            }

            U2SfrVerifyPolicyMigrationCompilesCleanly(inboundRoots[0]);

            foreach (var projPath in new[]
                     {
                         "Packages/dev.unity2foxglove.sdk/Tests/FoxgloveSdk.TestSurface.props",
                         "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj",
                     })
            {
                var items = StructuredConfigContract.ExtractMsBuildCompileItems(
                    StructuredConfigContract.LoadXmlDocument(projPath));
                Assert.NotEmpty(items);
                Assert.DoesNotContain(
                    items.SelectMany(item => U2SfrExpandMsBuildIncludePaths(item)),
                    path => U2SfrMatchesFileName(path, "FoxRunProtobufReflectionTypeShapeBuilder.cs"));
            }

            var runtimeItems = StructuredConfigContract.ExtractMsBuildCompileItems(
                StructuredConfigContract.LoadXmlDocument("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.DoesNotContain(
                runtimeItems.SelectMany(item => U2SfrExpandMsBuildIncludePaths(item)),
                path => U2SfrMatchesFileName(path, "Phase140_96Validation.cs"));
            var regEntries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            Assert.NotEmpty(regEntries);
            Assert.DoesNotContain(regEntries, e => string.Equals(e.Flag, "--phase140-96", StringComparison.Ordinal));
            Assert.DoesNotContain(regEntries, e => string.Equals(e.TargetMethodExpression, "Phase140_96Validation.Validate", StringComparison.Ordinal));

            var manifestBuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunManifest/FoxRunManifestBuilder.cs");
            foreach (var root in manifestBuilderRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<VariableDeclaratorSyntax>(), v =>
                    string.Equals(v.Identifier.ValueText, "subscriptionBindings", StringComparison.Ordinal)
                    && v.Initializer != null
                    && v.Initializer.Value.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>().Any(b =>
                        SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("manifestVersion >= 2"))));
            }

            EnforceFoxrunCodeGeneratorDecompositionContract();
            EnforceFoxrunAssemblyScannerTraversalContract();
            EnforceFoxRunEncodingEditorLabelsContract();
        }

        /// <summary>
        /// Enforces that FoxrunCodeGenerator delegates scanning, validation, and MemberData cleanly.
        /// </summary>
        internal static void EnforceFoxrunCodeGeneratorDecompositionContract()
        {
            var codegenRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs");
            foreach (var root in codegenRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<ClassDeclarationSyntax>(), c =>
                    string.Equals(c.Identifier.ValueText, "MemberData", StringComparison.Ordinal));
                Assert.DoesNotContain(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m =>
                    string.Equals(m.Identifier.ValueText, "ScanFoxRunMembersAndServices", StringComparison.Ordinal)
                    || string.Equals(m.Identifier.ValueText, "ScanServiceType", StringComparison.Ordinal)
                    || string.Equals(m.Identifier.ValueText, "ValidateServiceMethod", StringComparison.Ordinal));
            }
        }

        /// <summary>
        /// Enforces that FoxrunAssemblyScanner shares loaded component traversal across scan variants.
        /// </summary>
        internal static void EnforceFoxrunAssemblyScannerTraversalContract()
        {
            var scannerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunAssemblyScanner.cs");
            var scanTargets = scannerRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ScanFoxRunMembersAndServices")
                    .Concat(RoslynNegativeContractAssert.FindMethodsByName(r, "ScanFoxRunMembers")))
                .ToArray();
            Assert.NotEmpty(scanTargets);
            RoslynNegativeContractAssert.AssertNoInvocation(scanTargets, "GetAssemblies");
        }

        /// <summary>
        /// Enforces that DrawFoxRunEncoding maps serialized enum values without using enumValueIndex.
        /// </summary>
        internal static void EnforceFoxRunEncodingEditorLabelsContract()
        {
            var encodingLabelsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunEncodingEditorLabels.cs");
            var drawMethods = encodingLabelsRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "DrawFoxRunEncoding"))
                .ToArray();
            Assert.NotEmpty(drawMethods);
            RoslynNegativeContractAssert.AssertNoMemberAccess(drawMethods, "enumValueIndex");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(drawMethods, "enumValueIndex");
        }

        /// <summary>
        /// Self-verifies semicolon-separated and MSBuild-property-prefixed Compile Include path matching.
        /// </summary>
        [Fact]
        public void MsBuildMultiFileIncludeExpansionDetectsForbiddenEntries()
        {
            var multiItem = new MsBuildCompileItem(
                @"FoxRunProtobufReflectionTypeShapeBuilder.cs;Other\ValidFile.cs",
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty);
            var expanded = U2SfrExpandMsBuildIncludePaths(multiItem).ToArray();
            Assert.Equal(2, expanded.Length);
            Assert.Contains(expanded, path => U2SfrMatchesFileName(path, "FoxRunProtobufReflectionTypeShapeBuilder.cs"));
            Assert.DoesNotContain(expanded, path => U2SfrMatchesFileName(path, "Phase140_96Validation.cs"));

            var propPrefixedItem = new MsBuildCompileItem(
                @"$(MSBuildThisFileDirectory)FoxRunProtobufReflectionTypeShapeBuilder.cs;$(RepoRoot)$(SubDir)Phase140_96Validation.cs",
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty);
            var propExpanded = U2SfrExpandMsBuildIncludePaths(propPrefixedItem).ToArray();
            Assert.Contains(propExpanded, path => U2SfrMatchesFileName(path, "FoxRunProtobufReflectionTypeShapeBuilder.cs"));
            Assert.Contains(propExpanded, path => U2SfrMatchesFileName(path, "Phase140_96Validation.cs"));
            Assert.False(U2SfrMatchesFileName(
                "$(MSBuildThisFileDirectory)PrefixFoxRunProtobufReflectionTypeShapeBuilder.cs",
                "FoxRunProtobufReflectionTypeShapeBuilder.cs"));
        }

        private static IEnumerable<string> U2SfrExpandMsBuildIncludePaths(MsBuildCompileItem item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Include))
                yield break;

            foreach (var raw in item.Include.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var normalized = raw.Trim().Replace('\\', '/');
                if (normalized.Length > 0)
                    yield return normalized;
            }
        }

        private static string U2SfrNormalizeMsBuildPathForFileNameMatch(string normalizedPath)
        {
            if (string.IsNullOrEmpty(normalizedPath))
                return string.Empty;

            var sb = new System.Text.StringBuilder(normalizedPath.Length);
            var i = 0;
            while (i < normalizedPath.Length)
            {
                if (normalizedPath[i] == '$' && i + 1 < normalizedPath.Length && normalizedPath[i + 1] == '(')
                {
                    var close = normalizedPath.IndexOf(')', i + 2);
                    if (close > i + 1)
                    {
                        sb.Append('/');
                        i = close + 1;
                        continue;
                    }
                }
                sb.Append(normalizedPath[i]);
                i++;
            }
            return sb.ToString();
        }

        private static bool U2SfrMatchesFileName(string normalizedPath, string fileName)
        {
            var resolved = U2SfrNormalizeMsBuildPathForFileNameMatch(normalizedPath);
            return string.Equals(resolved, fileName, StringComparison.OrdinalIgnoreCase)
                   || resolved.EndsWith("/" + fileName, StringComparison.OrdinalIgnoreCase);
        }

        private static void U2SfrVerifyPolicyMigrationCompilesCleanly(CompilationUnitSyntax inboundRoot)
        {
            var legacyField = inboundRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_defaultFoxRunEncoding", StringComparison.Ordinal)))
                .NormalizeWhitespace()
                .ToFullString();
            var migrationPath = RoslynNegativeContractAssert.ResolveRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunPolicyMigration.cs");
            var migrationTree = CSharpSyntaxTree.ParseText(File.ReadAllText(migrationPath), CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            var supportTree = CSharpSyntaxTree.ParseText(@"
using System;
using UnityEngine;
using UnityEngine.Serialization;
namespace UnityEngine
{
    [AttributeUsage(AttributeTargets.Field)] public sealed class SerializeField : Attribute { }
    [AttributeUsage(AttributeTargets.Field)] public sealed class HideInInspector : Attribute { }
    public interface ISerializationCallbackReceiver { void OnBeforeSerialize(); void OnAfterDeserialize(); }
}
namespace UnityEngine.Serialization
{
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = true)]
    public sealed class FormerlySerializedAsAttribute : Attribute { public FormerlySerializedAsAttribute(string oldName) { } }
}
namespace Unity.FoxgloveSDK.Components
{
    public enum FoxRunEncoding { Protobuf = 1 }
    internal static class FoxRunEncodingPolicyMigration
    {
        internal const int CurrentSerializationVersion = 1;
        internal static void Migrate(ref int version, FoxRunEncoding legacy, ref FoxRunEncoding publish, ref FoxRunEncoding subscribe) { }
    }
    internal static class CoordinateTransportPolicy
    {
        internal const int CurrentSerializationVersion = 1;
        internal static void Migrate(ref int version, int legacy, ref int output, ref int input) { }
    }
    public partial class FoxgloveManager
    {
" + legacyField + @"
        private FoxRunEncoding _defaultFoxRunPublishEncoding;
        private FoxRunEncoding _defaultFoxRunSubscriptionEncoding;
        private int _coordinateMode;
        private int _outputCoordinateMode;
        private int _inputCoordinateMode;
    }
}", CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));

            var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                ?.Split(Path.PathSeparator) ?? Array.Empty<string>();
            var refs = trusted
                .Append(typeof(FoxRunAttribute).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(p => MetadataReference.CreateFromFile(p));
            var compilation = CSharpCompilation.Create(
                "U2SfrPolicyMigrationContract_" + Guid.NewGuid().ToString("N"),
                new[] { migrationTree, supportTree },
                refs,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var diagnostics = compilation.GetDiagnostics();
            Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
            Assert.Empty(diagnostics.Where(d => string.Equals(d.Id, "CS0618", StringComparison.Ordinal)));
        }
    }
}
