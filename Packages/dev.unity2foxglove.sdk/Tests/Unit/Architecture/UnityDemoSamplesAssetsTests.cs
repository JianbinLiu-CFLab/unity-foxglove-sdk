// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-29 package-sample asset boundary checks.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using Xunit.Sdk;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Phase", "140-29")]
    [Trait("Domain", "Architecture")]
    public sealed class UnityDemoSamplesAssetsTests
    {
        private static readonly Lazy<string> RepoRoot = new Lazy<string>(FindRepoRoot);

        private static readonly string[] VolumeProfilePaths =
        {
            "Unity2Foxglove/Assets/Settings/DefaultVolumeProfile.asset",
            "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Settings/DefaultVolumeProfile.asset"
        };

        private static readonly string[] PcRenderPipelineAssetPaths =
        {
            "Unity2Foxglove/Assets/Settings/PC_RPAsset.asset",
            "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Settings/PC_RPAsset.asset"
        };

        private static readonly string[] UrpGlobalSettingsPaths =
        {
            "Unity2Foxglove/Assets/Settings/UniversalRenderPipelineGlobalSettings.asset",
            "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Settings/UniversalRenderPipelineGlobalSettings.asset"
        };

        private static readonly string[] MazeDemoRoots =
        {
            "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.7/Virtual LiDAR Maze Demo",
            "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo"
        };

        [Fact]
        public void FoxRunLinkXmlEmitterGroupsTypesBeforeWritingAssemblies()
        {
            var source = Text("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs");

            Assert.DoesNotContain("foreach (var (asm, ns, cn) in types)", source, StringComparison.Ordinal);
        }

        [Fact]
        public void FullDemoPackageSampleDoesNotShipDefaultInputActionsAsset()
        {
            Assert.False(File.Exists(Path("Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/InputSystem_Actions.inputactions")));
            Assert.False(File.Exists(Path("Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/InputSystem_Actions.inputactions.meta")));

            var sync = Text("Scripts/samples/sync_full_demo.py");
            Assert.DoesNotContain("InputSystem_Actions.inputactions", sync, StringComparison.Ordinal);

            var validatorLines = Text("Scripts/package/validate_unity_package/asset_contracts.py")
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            var requiredFullStart = Array.FindIndex(validatorLines, l => l.TrimStart().StartsWith("required_full = [", StringComparison.Ordinal));
            var requiredFullEnd = requiredFullStart >= 0
                ? Array.FindIndex(validatorLines, requiredFullStart + 1, l => l.TrimStart().StartsWith("missing = [rel(p) for p in required_full", StringComparison.Ordinal))
                : -1;
            Assert.True(requiredFullStart >= 0 && requiredFullEnd > requiredFullStart);
            var requiredFull = string.Join("\n", validatorLines.Skip(requiredFullStart).Take(requiredFullEnd - requiredFullStart));
            Assert.DoesNotContain("InputSystem_Actions.inputactions", requiredFull, StringComparison.Ordinal);
            // Positive FullDemo validator label check migrated to HarnessToolingEditorAndLongUptimeContractsTests.

            var readme = Text("Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/README.md");
            Assert.DoesNotContain("InputSystem_Actions.inputactions", readme, StringComparison.Ordinal);
        }

        [Fact]
        public void FullDemoDefaultVolumeProfilesContainOnlyPortableUrpComponents()
        {
            var forbiddenTypes = new[]
            {
                "TestAnimationCurveVolumeComponent",
                "TestVolume",
                "OutlineVolumeComponent",
                "OasisFogVolumeComponent"
            };
            var forbiddenGuids = new[]
            {
                "0fd9ee276a1023e439cf7a9c393195fa",
                "74955a4b0b4243bc87231e8b59ed9140",
                "60f3b30c03e6ba64d9a27dc9dba8f28d",
                "5a00a63fdd6bd2a45ab1f2d869305ffd"
            };
            foreach (var relativePath in VolumeProfilePaths)
            {
                var lines = SplitYamlLines(Text(relativePath));
                foreach (var line in lines)
                {
                    var trimmed = line.Trim();
                    var tokens = trimmed.Split(new[] { ' ', ':', ',', '{', '}', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    Assert.False(tokens.Any(tok => forbiddenTypes.Any(f => string.Equals(tok, f, StringComparison.Ordinal))),
                        $"Forbidden volume component found in {relativePath}: {trimmed}");
                    Assert.False(tokens.Any(tok => forbiddenGuids.Any(g => string.Equals(tok, g, StringComparison.OrdinalIgnoreCase))),
                        $"Forbidden volume GUID found in {relativePath}: {trimmed}");
                }
            }
        }

        [Fact]
        public void PcRenderPipelineAssetsDisableAdaptivePerformance()
        {
            foreach (var relativePath in PcRenderPipelineAssetPaths)
            {
                var lines = SplitYamlLines(Text(relativePath));
                Assert.True(lines.Any(line => string.Equals(line.Trim(), "m_UseAdaptivePerformance: 0", StringComparison.Ordinal)),
                    $"Expected m_UseAdaptivePerformance: 0 in {relativePath}");
            }
        }

        [Fact]
        public void UrpGlobalSettingsEnableNamedRenderingLayers()
        {
            foreach (var relativePath in UrpGlobalSettingsPaths)
            {
                var lines = SplitYamlLines(Text(relativePath));
                Assert.False(lines.Any(line => string.Equals(line.Trim(), "m_ValidRenderingLayers: 0", StringComparison.Ordinal)),
                    $"Unexpected m_ValidRenderingLayers: 0 in {relativePath}");
            }
        }

        [Fact]
        public void MazeDemoStoresEachInternalWallOnce()
        {
            foreach (var root in MazeDemoRoots)
            {
                var syntax = ParseUnityDemoCSharp(Text($"{root}/Phase138MazeBuilder.cs"));
                var invocations = syntax.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
                var binaryExprs = syntax.DescendantNodes().OfType<BinaryExpressionSyntax>().ToArray();

                Assert.True(syntax.DescendantTrivia().Any(t =>
                    t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    && t.ToString().TrimEnd().EndsWith("Store each internal wall once:", StringComparison.Ordinal)));
                Assert.True(HasEquivalentInvocation(invocations, "walls.Add((x, z, 0))"));
                Assert.True(HasEquivalentInvocation(invocations, "walls.Add((x, z, 2))"));
                Assert.False(HasEquivalentInvocation(invocations, "walls.Add((x, z, 1))"));
                Assert.False(HasEquivalentInvocation(invocations, "walls.Add((x, z, 3))"));
                Assert.True(HasEquivalentInvocation(invocations, "walls.Remove((nx2, nz2, 0))"));
                Assert.True(HasEquivalentInvocation(invocations, "walls.Remove((nx2, nz2, 2))"));
                Assert.False(binaryExprs.Any(b => SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("cellWorldX - cellSize * 0.5f"))));
                Assert.False(binaryExprs.Any(b => SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("cellWorldZ - cellSize * 0.5f"))));
            }
        }

        [Fact]
        public void MazeDemoPrimitiveColoringDoesNotCloneMaterials()
        {
            foreach (var root in MazeDemoRoots)
            {
                foreach (var fileName in new[] { "Phase138MazeBuilder.cs", "Phase138LidarVehicleController.cs" })
                {
                    var syntax = ParseUnityDemoCSharp(Text($"{root}/{fileName}"));
                    var creations = syntax.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().ToArray();
                    var assignments = syntax.DescendantNodes().OfType<AssignmentExpressionSyntax>().ToArray();

                    Assert.True(creations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("new MaterialPropertyBlock()"))));
                    Assert.False(creations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("new Material(renderer.sharedMaterial)"))));
                    Assert.False(assignments.Any(a => SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("renderer.sharedMaterial"))));
                }
            }
        }

        [Fact]
        public void MazeDemoVehicleAutoWanderDoesNotRaycastAgainstItself()
        {
            foreach (var root in MazeDemoRoots)
            {
                var syntax = ParseUnityDemoCSharp(Text($"{root}/Phase138LidarVehicleController.cs"));

                Assert.True(syntax.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Any(m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("Physics.DefaultRaycastLayers"))));
                Assert.False(syntax.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(call => call.ArgumentList.Arguments.Any(a => SyntaxFactory.AreEquivalent(a.Expression, SyntaxFactory.ParseExpression("~0")))
                        && call.ArgumentList.Arguments.Any(a => SyntaxFactory.AreEquivalent(a.Expression, SyntaxFactory.ParseExpression("QueryTriggerInteraction.Ignore")))));
                Assert.True(syntax.DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Any(id => id.Identifier.ValueText == "_suppressJitterUntil"));
                Assert.True(syntax.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(call => call.Expression is SimpleNameSyntax name
                        && name.Identifier.ValueText == "SetWanderDirection"
                        && call.ArgumentList.Arguments.Any(arg => arg.DescendantNodes().OfType<InvocationExpressionSyntax>()
                            .Any(inner => SyntaxFactory.AreEquivalent(inner.Expression, SyntaxFactory.ParseExpression("Quaternion.Euler"))))));
            }
        }

        [Fact]
        public void MazeDemoOverviewCameraPublisherHasExplicitManager()
        {
            foreach (var root in MazeDemoRoots)
            {
                var bootstrap = ParseUnityDemoCSharp(Text($"{root}/Phase138MazeDemoBootstrap.cs"));
                Assert.True(HasFieldSetterInvocation(bootstrap, "SetPrivateField", "demoCameraPublisher", "_manager", "manager"));

                var sceneBuilder = ParseUnityDemoCSharp(Text($"{root}/Editor/Phase138MazeDemoSceneBuilder.cs"));
                Assert.True(HasFieldSetterInvocation(sceneBuilder, "SetField", "demoCameraPublisher", "_manager", "manager"));
            }
        }

        [Fact]
        public void MazeDemoBootstrapAndSceneBuilderUseTheSameSensorFieldOverrides()
        {
            var lidarFields = new[]
            {
                "_manager",
                "_sensorUnitProfile",
                "_frameId",
                "_pointCloudPublisher",
                "_columnStep",
                "_maxRaysPerScan",
                "_layerMask",
                "_maxRaycastCommandsPerFixedUpdate",
                "_publishEmptyFrames",
                "_drawDebugRays"
            };
            var imuFields = new[]
            {
                "_manager",
                "_rigidbody",
                "_frameId",
                "_topic",
                "_publishOnStart",
                "_includeOrientation",
                "_globalPhysicsRateHzOverride",
                "_enableNoise",
                "_accelNoiseStdDev",
                "_gyroNoiseStdDev"
            };

            foreach (var root in MazeDemoRoots)
            {
                var bootstrap = ParseUnityDemoCSharp(Text($"{root}/Phase138MazeDemoBootstrap.cs"));
                var sceneBuilder = ParseUnityDemoCSharp(Text($"{root}/Editor/Phase138MazeDemoSceneBuilder.cs"));

                foreach (var field in lidarFields)
                {
                    Assert.True(HasFieldSetterInvocation(bootstrap, "SetPrivateField", "lidar", field),
                        $"Missing SetPrivateField(lidar, \"{field}\") in {root}");
                    Assert.True(HasFieldSetterInvocation(sceneBuilder, "SetField", "lidar", field),
                        $"Missing SetField(lidar, \"{field}\") in {root}");
                }

                foreach (var field in imuFields)
                {
                    Assert.True(HasFieldSetterInvocation(bootstrap, "SetPrivateField", "imu", field),
                        $"Missing SetPrivateField(imu, \"{field}\") in {root}");
                    Assert.True(HasFieldSetterInvocation(sceneBuilder, "SetField", "imu", field),
                        $"Missing SetField(imu, \"{field}\") in {root}");
                }
            }
        }

        [Fact]
        public void MazeDemoReflectionHelpersFailClosedOnMissingFields()
        {
            foreach (var root in MazeDemoRoots)
            {
                foreach (var fileName in new[] { "Phase138MazeDemoBootstrap.cs", "Editor/Phase138MazeDemoSceneBuilder.cs" })
                {
                    var syntax = ParseUnityDemoCSharp(Text($"{root}/{fileName}"));

                    Assert.True(syntax.DescendantNodes().OfType<ThrowStatementSyntax>()
                        .Any(t => t.Expression is ObjectCreationExpressionSyntax creation
                            && (creation.Type.ToString() == "System.MissingFieldException"
                                || creation.Type.ToString() == "MissingFieldException")));
                    Assert.False(syntax.DescendantNodes().OfType<LiteralExpressionSyntax>()
                        .Any(lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                            && lit.Token.ValueText.StartsWith("Failed to set private field", StringComparison.Ordinal)));
                }
            }
        }

        private static string[] SplitYamlLines(string text)
            => text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

        private static SyntaxNode ParseUnityDemoCSharp(string source)
            => CSharpSyntaxTree.ParseText(
                source,
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR")).GetRoot();

        private static bool HasEquivalentInvocation(InvocationExpressionSyntax[] invocations, string expectedExpression)
        {
            var expected = SyntaxFactory.ParseExpression(expectedExpression);
            return invocations.Any(call => SyntaxFactory.AreEquivalent(call, expected));
        }

        private static bool HasFieldSetterInvocation(
            SyntaxNode root,
            string helperName,
            string targetIdentifier,
            string fieldName,
            string expectedValueIdentifier = null)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => call.Expression is SimpleNameSyntax name
                    && name.Identifier.ValueText == helperName
                    && call.ArgumentList.Arguments.Count >= 3
                    && call.ArgumentList.Arguments[0].Expression is IdentifierNameSyntax target
                    && target.Identifier.ValueText == targetIdentifier
                    && call.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax fieldLit
                    && fieldLit.IsKind(SyntaxKind.StringLiteralExpression)
                    && fieldLit.Token.ValueText == fieldName
                    && (expectedValueIdentifier == null
                        || (call.ArgumentList.Arguments[2].Expression is IdentifierNameSyntax val
                            && val.Identifier.ValueText == expectedValueIdentifier)));
        }

        private static string Text(string relativePath)
        {
            var path = Path(relativePath);
            if (!File.Exists(path))
                throw new XunitException("Required Unity demo sample asset is missing: " + relativePath + " (" + path + ")");

            return Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(relativePath);
        }

        private static string Path(string relativePath)
        {
            return System.IO.Path.Combine(RepoRoot.Value, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));
        }

        private static string FindRepoRoot()
        {
            var overrideRoot = Environment.GetEnvironmentVariable("FOXGLOVE_REPO_ROOT");
            if (!string.IsNullOrWhiteSpace(overrideRoot) && IsRepoRoot(overrideRoot))
                return System.IO.Path.GetFullPath(overrideRoot);

            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (IsRepoRoot(dir.FullName))
                    return dir.FullName;

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException(
                "Could not locate repository root from " + AppContext.BaseDirectory +
                ". Set FOXGLOVE_REPO_ROOT to the repository root when running from an external build directory.");
        }

        private static bool IsRepoRoot(string candidate)
        {
            return File.Exists(System.IO.Path.Combine(candidate, "README.md"))
                   && Directory.Exists(System.IO.Path.Combine(candidate, "Unity2Foxglove"))
                   && Directory.Exists(System.IO.Path.Combine(candidate, "Packages"));
        }
    }
}
