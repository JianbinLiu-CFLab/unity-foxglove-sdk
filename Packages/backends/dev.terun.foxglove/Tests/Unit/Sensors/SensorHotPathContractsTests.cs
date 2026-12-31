// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Consolidated Sensors contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class SensorHotPathContractsTests
    {
        /// <summary>
        /// Verifies core SDK assemblies, MCAP decode registry, and core editors keep zero ROS2 references.
        /// </summary>
        [Fact]
        public void GeneratedProtoAndCoreRosIsolationContractsHold()
        {
            var assemblyInfoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/AssemblyInfo.cs");
            var internalsAttrs = assemblyInfoRoots
                .SelectMany(r => r.AttributeLists.SelectMany(l => l.Attributes))
                .ToArray();
            Assert.NotEmpty(internalsAttrs);
            U1AgcAssertNoAstPatternMatch(assemblyInfoRoots, "ros2", RegexOptions.IgnoreCase);

            var runtimeRefs = U1AgcLoadAsmdefReferences("Packages/backends/dev.terun.foxglove/Runtime/Unity.FoxgloveSDK.asmdef");
            Assert.DoesNotContain("Unity.FoxgloveSDK.Proto", runtimeRefs);
            Assert.DoesNotContain("Unity.FoxgloveSDK.Proto.Messages", runtimeRefs);

            var protoRefs = U1AgcLoadAsmdefReferences("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Unity.FoxgloveSDK.Proto.asmdef");
            Assert.DoesNotContain("Unity2Foxglove.Ros2Bridge.Generated", protoRefs);

            var registryRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs");
            Assert.NotEmpty(registryRoots);
            U1AgcAssertNoAstPatternMatch(registryRoots, "ros2", RegexOptions.IgnoreCase);

            var managerMainRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            Assert.NotEmpty(managerMainRoots);
            U1AgcAssertNoAstPatternMatch(managerMainRoots, "Ros2Bridge", RegexOptions.None);

            var cameraEditorFiles = new[]
            {
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Paths.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Windows.cs",
            };
            var cameraEditorRoots = U1AgcParseAllAcrossProfiles(cameraEditorFiles);
            Assert.NotEmpty(cameraEditorRoots);
            U1AgcAssertNoAstPatternMatch(cameraEditorRoots, "ros2", RegexOptions.IgnoreCase);
        }

        /// <summary>
        /// Verifies Phase173-085 through Phase173-089 review negative boundaries.
        /// </summary>
        [Fact]
        public void SensorNegativeContractsHold()
        {
            var imuEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Sensors/VirtualImuEditor.cs");
            foreach (var root in imuEditorRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && string.Equals(f.Declaration.Type.ToString(), "bool", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_showAdvancedImuModel", StringComparison.Ordinal)));
                Assert.DoesNotContain(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m =>
                    string.Equals(m.Identifier.ValueText, "DrawProperty", StringComparison.Ordinal)
                    && m.ParameterList.Parameters.Count >= 1
                    && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "string", StringComparison.Ordinal)
                    && string.Equals(m.ParameterList.Parameters[0].Identifier.ValueText, "propertyName", StringComparison.Ordinal));
            }

            var sysInfoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxgloveSystemInfoPublisher.cs");
            var updateMethods = sysInfoRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Update"))
                .ToArray();
            Assert.NotEmpty(updateMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(updateMethods, "ResolveManager", inv => inv.ArgumentList.Arguments.Count == 0);

            var calPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraCalibrationPublisher.cs");
            var buildCalMethods = calPubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "BuildCalibration"))
                .ToArray();
            Assert.NotEmpty(buildCalMethods);
            foreach (var method in buildCalMethods)
            {
                Assert.DoesNotContain(method.DescendantNodes().OfType<ImplicitArrayCreationExpressionSyntax>(), arr =>
                    arr.Initializer.Expressions.Count > 0
                    && string.Equals(arr.Initializer.Expressions[0].ToString(), "fx", StringComparison.Ordinal));
            }

            var lidarDiagRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/LidarScanDiagnostics.cs");
            foreach (var root in lidarDiagRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    string.Equals(f.Declaration.Type.ToString(), "int", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_ticks", StringComparison.Ordinal)));
            }

            var protoCatalogRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Registry/FoxgloveProtoSchemaCatalog.cs");
            var buildByClr = protoCatalogRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "BuildEntriesByClrType"))
                .ToArray();
            Assert.NotEmpty(buildByClr);
            RoslynNegativeContractAssert.AssertNoInvocation(
                buildByClr,
                "Add",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "result", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count >= 1
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "entry.ClrType", StringComparison.Ordinal));

            var probeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeU2R2HealthProbe.cs");
            var waitMethods = probeRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "WaitOrCancel"))
                .ToArray();
            Assert.NotEmpty(waitMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                waitMethods,
                "StartNew",
                inv => inv.Expression is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "Stopwatch", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                waitMethods,
                "Min",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "Math", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count >= 1
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "50", StringComparison.Ordinal));
            foreach (var root in probeRoots)
            {
                Assert.DoesNotContain(root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken)),
                    t => Regex.IsMatch(t.ValueText, "phase97-", RegexOptions.CultureInvariant));
            }

            var packedFrameRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PackedPointCloudFrame.cs");
            foreach (var root in packedFrameRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    string.Equals(f.Declaration.Type.ToString(), "bool", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_dataRecycled", StringComparison.Ordinal)));
            }

            var evidencePathsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidencePaths.cs");
            foreach (var root in evidencePathsRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && string.Equals(f.Declaration.Type.ToString(), "string", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "CachedProjectRoot", StringComparison.Ordinal)));
            }

            var mouseDragRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/Scripts/MouseDragCube.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(mouseDragRoots, "_minScale");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(mouseDragRoots, "_maxScale");

            var buildAst = StructuredConfigContract.InspectPythonModule("Scripts/remotegateway/build_foxglove_c_win64.py");
            Assert.True(buildAst.TopLevelStringLists.TryGetValue("APPROVED_ARTIFACTS", out var approvedArtifacts));
            Assert.DoesNotContain("foxglove.pdb", approvedArtifacts);

            foreach (var busTestPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Tests/Unit/Terun/TerunTopicBusTests.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(busTestPath);
                foreach (var root in roots)
                {
                    Assert.DoesNotContain(root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.StringLiteralToken)),
                        t => Regex.IsMatch(t.ValueText, @"\bobject\s+Payload\b", RegexOptions.CultureInvariant));
                }
            }

            var triggerSmokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/Terun/TerunTriggerTelemetrySmoke.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                triggerSmokeRoots,
                "Log",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "Debug", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a => a.Expression is InterpolatedStringExpressionSyntax));
        }

        private static IReadOnlyList<CompilationUnitSyntax> U1AgcParseAllAcrossProfiles(IEnumerable<string> relativePaths)
        {
            var result = new List<CompilationUnitSyntax>();
            foreach (var path in relativePaths)
                result.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(path));
            return result;
        }

        private static string[] U1AgcLoadAsmdefReferences(string relativePath)
        {
            using (var doc = StructuredConfigContract.LoadJsonDocument(relativePath))
            {
                Assert.True(doc.RootElement.TryGetProperty("references", out var refsProp));
                return refsProp.EnumerateArray()
                    .Select(e => e.GetString() ?? string.Empty)
                    .ToArray();
            }
        }

        private static void U1AgcAssertNoAstPatternMatch(
            IEnumerable<CompilationUnitSyntax> roots,
            string pattern,
            RegexOptions options)
        {
            var regex = new Regex(pattern, options | RegexOptions.CultureInvariant);
            foreach (var root in roots)
            {
                foreach (var directive in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
                {
                    var name = directive.Name?.ToString() ?? string.Empty;
                    Assert.False(regex.IsMatch(name), "Forbidden using directive matching '" + pattern + "': " + name);
                }
                foreach (var token in root.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            regex.IsMatch(token.ValueText),
                            "Forbidden AST token matching '" + pattern + "': " + token.ValueText);
                    }
                }
            }
        }
    }
}
