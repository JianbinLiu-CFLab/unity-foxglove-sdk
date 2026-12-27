// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-U2 structured contracts for Phase173-085 through Phase173-095 review regression guards.

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// Enforces structured Roslyn AST, Python AST, and Unity YAML negative contracts replacing
    /// source-text checks in Phase173085ReviewTests through Phase173095ReviewTests (Wave 233-U2).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class UnitReview085To095NegativeContractsTests
    {
        /// <summary>
        /// Verifies Phase173-085 through Phase173-089 review negative boundaries.
        /// </summary>
        [Fact]
        public void Phase173085To089ReviewNegativeContractsHold()
        {
            var imuEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Sensors/VirtualImuEditor.cs");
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
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxgloveSystemInfoPublisher.cs");
            var updateMethods = sysInfoRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Update"))
                .ToArray();
            Assert.NotEmpty(updateMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(updateMethods, "ResolveManager", inv => inv.ArgumentList.Arguments.Count == 0);

            var calPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraCalibrationPublisher.cs");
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
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/LidarScanDiagnostics.cs");
            foreach (var root in lidarDiagRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    string.Equals(f.Declaration.Type.ToString(), "int", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_ticks", StringComparison.Ordinal)));
            }

            var protoCatalogRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Registry/FoxgloveProtoSchemaCatalog.cs");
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
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeU2R2HealthProbe.cs");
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
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PackedPointCloudFrame.cs");
            foreach (var root in packedFrameRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    string.Equals(f.Declaration.Type.ToString(), "bool", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_dataRecycled", StringComparison.Ordinal)));
            }

            var evidencePathsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidencePaths.cs");
            foreach (var root in evidencePathsRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && string.Equals(f.Declaration.Type.ToString(), "string", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "CachedProjectRoot", StringComparison.Ordinal)));
            }

            var mouseDragRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scripts/MouseDragCube.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(mouseDragRoots, "_minScale");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(mouseDragRoots, "_maxScale");

            var buildAst = StructuredConfigContract.InspectPythonModule("Scripts/remotegateway/build_foxglove_c_win64.py");
            Assert.True(buildAst.TopLevelStringLists.TryGetValue("APPROVED_ARTIFACTS", out var approvedArtifacts));
            Assert.DoesNotContain("foxglove.pdb", approvedArtifacts);

            foreach (var valPath in new[]
                     {
                         "Packages/dev.unity2foxglove.sdk/Tests/Runtime/SystemInfoPublisherValidation.cs",
                         "Packages/dev.unity2foxglove.sdk/Tests/Runtime/ValidationRegistryDescriptiveNamesValidation.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(valPath);
                foreach (var root in roots)
                {
                    Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                        f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                        && string.Equals(f.Declaration.Type.ToString(), "int", StringComparison.Ordinal)
                        && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_passed", StringComparison.Ordinal)));
                }
            }

            foreach (var busTestPath in new[]
                     {
                         "Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxRun/FoxTopicBusTests.cs",
                         "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase153Validation.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(busTestPath);
                foreach (var root in roots)
                {
                    Assert.DoesNotContain(root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.StringLiteralToken)),
                        t => Regex.IsMatch(t.ValueText, @"\bobject\s+Payload\b", RegexOptions.CultureInvariant));
                }
            }

            var skeletonRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/SkeletonValidation.cs");
            foreach (var root in skeletonRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && string.Equals(f.Declaration.Type.ToString(), "int", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_passCount", StringComparison.Ordinal)));
            }

            var triggerSmokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/FoxRun/FoxRunTriggerTelemetrySmoke.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                triggerSmokeRoots,
                "Log",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "Debug", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a => a.Expression is InterpolatedStringExpressionSyntax));
        }

        /// <summary>
        /// Verifies Phase173-090 through Phase173-095 review negative boundaries.
        /// </summary>
        [Fact]
        public void Phase173090To095ReviewNegativeContractsHold()
        {
            var manifestSerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Remote/RemoteMcapOfficialManifestSerializer.cs");
            foreach (var root in manifestSerRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<BinaryExpressionSyntax>(), b =>
                    b.IsKind(SyntaxKind.GreaterThanExpression)
                    && SyntaxFactory.AreEquivalent(b.Left, SyntaxFactory.ParseExpression("seconds"))
                    && SyntaxFactory.AreEquivalent(b.Right, SyntaxFactory.ParseExpression("long.MaxValue")));
            }

            var camHealthValRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/CameraHealthCaptureAdmissionValidation.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                camHealthValRoots,
                "FindRepoRoot",
                inv => inv.Expression is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "Phase16Validation", StringComparison.Ordinal));

            var jazzyClockRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2ScalableTimeSource.cs");
            foreach (var root in jazzyClockRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    string.Equals(f.Declaration.Type.ToString(), "Thread", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "mainThread", StringComparison.Ordinal)));
            }

            var pcDiagRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Diagnostics.cs");
            var logTiming = pcDiagRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "LogPackedPointCloudWorkerTiming"))
                .ToArray();
            Assert.NotEmpty(logTiming);
            foreach (var method in logTiming)
            {
                Assert.DoesNotContain(method.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(), arr =>
                    string.Equals(arr.Type.ElementType.ToString(), "object", StringComparison.Ordinal));
            }

            var triggerEmitterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/TriggerEmitter.cs");
            var emitApply = triggerEmitterRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "EmitApplyMethods"))
                .ToArray();
            Assert.NotEmpty(emitApply);
            foreach (var method in emitApply)
            {
                Assert.DoesNotContain(method.ParameterList.Parameters, p =>
                    p.Type != null && p.Type.DescendantNodesAndSelf().OfType<GenericNameSyntax>()
                        .Any(g => string.Equals(g.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)));
            }

            var pcSmokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/PointCloud/PointCloudSmokeSource.cs");
            var buildFrame = pcSmokeRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "BuildFrame"))
                .ToArray();
            Assert.NotEmpty(buildFrame);
            RoslynNegativeContractAssert.AssertNoObjectCreation(buildFrame, "PointCloudFrame");
            U2RevAssertNoGenericObjectCreation(buildFrame, "List", "PointCloudPoint");

            var mgrDiagRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");
            var drawTransport = mgrDiagRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "DrawTransportHealth"))
                .ToArray();
            Assert.NotEmpty(drawTransport);
            foreach (var method in drawTransport)
            {
                Assert.DoesNotContain(method.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>(), interp =>
                    interp.Contents.OfType<InterpolatedStringTextSyntax>().Any(t => string.Equals(t.TextToken.ValueText, "#", StringComparison.Ordinal))
                    && interp.Contents.OfType<InterpolationSyntax>().Any(i => string.Equals(i.Expression.ToString(), "c.ClientId", StringComparison.Ordinal)));
            }

            var replayBehRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayChannelBehavior.cs");
            foreach (var root in replayBehRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<CatchClauseSyntax>(), c => c.Declaration == null);
            }

            var descReaderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxRunGenerationDescriptorJsonReader.cs");
            foreach (var root in descReaderRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<CastExpressionSyntax>(), cast =>
                    string.Equals(cast.Type.ToString(), "JObject", StringComparison.Ordinal)
                    && string.Equals(cast.Expression.ToString(), "typeToken", StringComparison.Ordinal));
            }

            var namingValRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/ValidationNamingGuardsValidation.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                namingValRoots,
                "ReadAllText",
                inv => inv.Expression is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "File", StringComparison.Ordinal));

            var policyEmitterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/PolicyEmitter.cs");
            foreach (var root in policyEmitterRoots)
            {
                Assert.DoesNotContain(root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken)),
                    t => Regex.IsMatch(t.ValueText, @"default:\s*return\s+true;", RegexOptions.CultureInvariant));
            }

            var scanLayoutRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanLayout.cs");
            var buildLayout = scanLayoutRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Build"))
                .ToArray();
            Assert.NotEmpty(buildLayout);
            foreach (var method in buildLayout)
            {
                Assert.DoesNotContain(method.DescendantNodes().OfType<ReturnStatementSyntax>(), ret =>
                    ret.Expression != null && SyntaxFactory.AreEquivalent(ret.Expression, SyntaxFactory.ParseExpression("default")));
            }
            foreach (var root in scanLayoutRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<BinaryExpressionSyntax>(), b =>
                    SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("column < 0 || column >= rawColumns")));
            }

            U2RevAssertLyricalValidatorTestsNoAssertSpecLoader();

            var gwControllerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.remotegateway.win64/Runtime/FoxgloveRemoteGatewayController.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(gwControllerRoots, "_deviceToken");

            var procRunnerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/Process/FoxgloveEditorProcessRunner.cs");
            foreach (var root in procRunnerRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<CatchClauseSyntax>(),
                    c => c.Declaration == null && c.Block.Statements.Count == 0);
            }

            var metaPath = RoslynNegativeContractAssert.ResolveRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/Common/TransportStats.cs.meta");
            var metaMap = StructuredYamlContract.ParseYamlMappingLines(File.ReadAllLines(metaPath));
            Assert.Null(metaMap.GetMapping("DefaultImporter"));
            Assert.NotNull(metaMap.GetMapping("MonoImporter"));
            Assert.NotEqual("a2b3c4d5e6f7a8b9c0d1e2f3a4b5c6d7", metaMap.GetScalar("guid"));

            var mgrPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            foreach (var root in mgrPubRoots)
            {
                Assert.DoesNotContain(root.DescendantTokens().Where(t =>
                    t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken)),
                    t => Regex.IsMatch(t.ValueText, "Ros2Bridge", RegexOptions.CultureInvariant));
            }

            var guardHelperRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/R2fuGuardHelperOptimizationTests.cs");
            foreach (var root in guardHelperRoots)
            {
                var lits = root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                    .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                    .Select(l => l.Token.ValueText)
                    .ToArray();
                Assert.DoesNotContain("Unity2Foxglove.sln", lits);
                Assert.DoesNotContain(".git", lits);
            }
        }

        /// <summary>
        /// Self-verifies that generic collection allocation and field-declaration guards reject regressions.
        /// </summary>
        [Fact]
        public void GenericObjectCreationAndIdentifierDeclarationGuardsDetectViolations()
        {
            var simpleGeneric = CSharpSyntaxTree.ParseText(
                "class S { void BuildFrame(int n) { var pts = new List<PointCloudPoint>(n); } }")
                .GetCompilationUnitRoot();
            Assert.ThrowsAny<Exception>(() =>
                U2RevAssertNoGenericObjectCreation(new SyntaxNode[] { simpleGeneric }, "List", "PointCloudPoint"));

            var qualifiedGeneric = CSharpSyntaxTree.ParseText(
                "class S { void BuildFrame() { var pts = new System.Collections.Generic.List<global::Unity.FoxgloveSDK.PointCloudPoint>(); } }")
                .GetCompilationUnitRoot();
            Assert.ThrowsAny<Exception>(() =>
                U2RevAssertNoGenericObjectCreation(new SyntaxNode[] { qualifiedGeneric }, "List", "PointCloudPoint"));

            var targetTypedGeneric = CSharpSyntaxTree.ParseText(
                "class S { void BuildFrame() { List<PointCloudPoint> pts = new(); } }")
                .GetCompilationUnitRoot();
            Assert.ThrowsAny<Exception>(() =>
                U2RevAssertNoGenericObjectCreation(new SyntaxNode[] { targetTypedGeneric }, "List", "PointCloudPoint"));

            var safeGeneric = CSharpSyntaxTree.ParseText(
                "class S { void BuildFrame() { var other = new List<int>(); } }")
                .GetCompilationUnitRoot();
            U2RevAssertNoGenericObjectCreation(new SyntaxNode[] { safeGeneric }, "List", "PointCloudPoint");

            var fieldDecl = CSharpSyntaxTree.ParseText(
                "class M { [SerializeField] private float _minScale = 0.2f; }")
                .GetCompilationUnitRoot();
            Assert.ThrowsAny<Exception>(() =>
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(new[] { fieldDecl }, "_minScale"));
        }

        private static void U2RevAssertNoGenericObjectCreation(
            IEnumerable<SyntaxNode> nodes,
            string genericTypeName,
            params string[] expectedTypeArgs)
        {
            foreach (var node in nodes)
            {
                foreach (var creation in node.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
                {
                    if (U2RevMatchesGenericTypeSyntax(creation.Type, genericTypeName, expectedTypeArgs))
                    {
                        throw new InvalidOperationException(
                            "Forbidden generic object creation '" + creation.Type + "': " + creation);
                    }
                }

                foreach (var implicitNew in node.DescendantNodes().OfType<ImplicitObjectCreationExpressionSyntax>())
                {
                    if (implicitNew.Parent is EqualsValueClauseSyntax eq
                        && eq.Parent is VariableDeclaratorSyntax decl
                        && decl.Parent is VariableDeclarationSyntax varDecl
                        && U2RevMatchesGenericTypeSyntax(varDecl.Type, genericTypeName, expectedTypeArgs))
                    {
                        throw new InvalidOperationException(
                            "Forbidden target-typed generic object creation '" + varDecl.Type + "': " + varDecl);
                    }
                }
            }
        }

        private static bool U2RevMatchesGenericTypeSyntax(
            TypeSyntax typeSyntax,
            string genericTypeName,
            string[] expectedTypeArgs)
        {
            var generic = U2RevExtractRightmostGenericName(typeSyntax);
            if (generic == null
                || !string.Equals(generic.Identifier.ValueText, genericTypeName, StringComparison.Ordinal)
                || generic.TypeArgumentList.Arguments.Count != expectedTypeArgs.Length)
            {
                return false;
            }

            for (var i = 0; i < expectedTypeArgs.Length; i++)
            {
                var actualArg = U2RevExtractRightmostTypeName(generic.TypeArgumentList.Arguments[i]);
                if (!string.Equals(actualArg, expectedTypeArgs[i], StringComparison.Ordinal))
                    return false;
            }

            return true;
        }

        private static GenericNameSyntax U2RevExtractRightmostGenericName(TypeSyntax typeSyntax)
        {
            if (typeSyntax is GenericNameSyntax g)
                return g;
            if (typeSyntax is QualifiedNameSyntax q)
                return q.Right as GenericNameSyntax;
            if (typeSyntax is AliasQualifiedNameSyntax a)
                return a.Name as GenericNameSyntax;
            return null;
        }

        private static string U2RevExtractRightmostTypeName(TypeSyntax typeSyntax)
        {
            if (typeSyntax is SimpleNameSyntax s)
                return s.Identifier.ValueText;
            if (typeSyntax is QualifiedNameSyntax q)
                return q.Right.Identifier.ValueText;
            if (typeSyntax is AliasQualifiedNameSyntax a)
                return a.Name.Identifier.ValueText;
            return typeSyntax?.ToString() ?? string.Empty;
        }

        private static void U2RevAssertLyricalValidatorTestsNoAssertSpecLoader()
        {
            var pyPaths = new[]
            {
                "Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package.py",
                "Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package/foundation.py",
                "Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package/layout_metadata_tests.py",
                "Scripts/ros2forunity/windows/lyrical/regression_checks/test_validate_r2fu_runtime_package/public_boundary_tests.py",
            }.Select(p => RoslynNegativeContractAssert.ResolveRepositoryFile(p)).ToArray();

            const string script =
                "import ast, pathlib, sys\n"
                + "for p in sys.argv[1:]:\n"
                + "    tree = ast.parse(pathlib.Path(p).read_text(encoding='utf-8'), filename=p)\n"
                + "    for node in ast.walk(tree):\n"
                + "        if isinstance(node, ast.Assert):\n"
                + "            if isinstance(node.test, ast.Compare) and len(node.test.ops) == 1 and isinstance(node.test.ops[0], ast.IsNot):\n"
                + "                if isinstance(node.test.left, ast.Attribute) and node.test.left.attr == 'loader':\n"
                + "                    raise AssertionError(f'Forbidden assert spec.loader is not None in {p}:{node.lineno}')\n"
                + "print('OK')\n";

            var python = U2RevLocatePythonExecutable();
            var psi = new ProcessStartInfo(python)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            foreach (var p in pyPaths)
                psi.ArgumentList.Add(p);
            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python AST validation timed out after 30s.");
                }

                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0 && string.Equals(stdout.Trim(), "OK", StringComparison.Ordinal), stderr);
            }
        }

        private static string U2RevLocatePythonExecutable()
        {
            foreach (var candidate in new[] { "python3", "python" })
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("--version");
                    using (var proc = Process.Start(psi))
                    {
                        if (proc == null)
                            continue;
                        var outTask = proc.StandardOutput.ReadToEndAsync();
                        var errTask = proc.StandardError.ReadToEndAsync();
                        if (proc.WaitForExit(5000) && proc.ExitCode == 0)
                        {
                            outTask.GetAwaiter().GetResult();
                            errTask.GetAwaiter().GetResult();
                            return candidate;
                        }
                        try { proc.Kill(entireProcessTree: true); } catch { }
                    }
                }
                catch
                {
                }
            }

            throw new InvalidOperationException("Neither python3 nor python was found on PATH.");
        }
    }
}
