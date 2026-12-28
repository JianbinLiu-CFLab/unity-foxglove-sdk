// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/SdkRosBoundaryValidation
// Purpose: Enforces the Phase186 ROS-free SDK production boundary.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Phase186
{
    [Trait("Phase", "186A")]
    [Trait("Domain", "Architecture")]
    public sealed partial class RosFreeCoreProductionBoundaryTests
    {
        private static readonly string[] ProductionRoots =
        {
            "Packages/dev.unity2foxglove.sdk/Runtime",
            "Packages/dev.unity2foxglove.sdk/Editor"
        };

        private static readonly string[] CheckedInGeneratedProductionFiles =
        {
            "Packages/dev.unity2foxglove.sdk/Tests/Unit/Terun/Fixtures/Phase189A_PreExtraction_Terun.g.cs.txt"
        };

        private static readonly string[] TextExtensions =
        {
            ".asmdef",
            ".c",
            ".cc",
            ".cs",
            ".csproj",
            ".cpp",
            ".cxx",
            ".h",
            ".hpp",
            ".json",
            ".props",
            ".proto",
            ".targets",
            ".xml"
        };

        private static readonly Regex ForbiddenSymbol = new Regex(
            @"(?:"
            + @"Ros2[A-Z_]|"
            + @"\bros2\b|"
            + @"ROS\s*2|"
            + @"\bR2FU\b|"
            + @"\brclcpp\b|"
            + @"\brmw_|"
            + @"\bU2R2\b|"
            + @"Schemas[./\\]Ros2Msg|"
            + @"\bCdr[A-Z_]|"
            + @"(?<![A-Za-z0-9_])cdr(?![A-Za-z0-9_])|"
            + @"(?:sensor|foxglove)_msgs/msg/|"
            + @"PointCloud2Native"
            + @")",
            RegexOptions.CultureInvariant);

        [Fact]
        public void SdkRuntimeEditorAndGeneratorsOwnNoRosTransportConcepts()
        {
            var violations = new List<string>();
            foreach (var file in EnumerateProductionFiles())
            {
                var relative = Relative(file);
                if (ContainsForbiddenPathSegment(relative))
                {
                    violations.Add(relative + ": forbidden production path");
                    continue;
                }

                if (!TextExtensions.Contains(
                        Path.GetExtension(file),
                        StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                var source = StripSerializationMigrationAttributes(
                    File.ReadAllText(file));
                var match = ForbiddenSymbol.Match(source);
                if (match.Success)
                {
                    var line = 1 + source.Take(match.Index).Count(c => c == '\n');
                    violations.Add(
                        relative
                        + ":"
                        + line
                        + ": forbidden symbol '"
                        + match.Value
                        + "'");
                }
            }

            Assert.True(
                violations.Count == 0,
                "SDK production boundary still owns ROS transport concepts:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, violations));
        }

        [Fact]
        public void CheckedInGeneratedCoreSourceIsPartOfTheProductionScan()
        {
            const string generatedSource =
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Terun/Fixtures/Phase189A_PreExtraction_Terun.g.cs.txt";
            var scanned = EnumerateProductionFiles()
                .Select(Relative)
                .ToArray();

            Assert.Equal(
                new[] { generatedSource },
                CheckedInGeneratedProductionFiles);
            Assert.True(scanned.Any(path => string.Equals(path, generatedSource, StringComparison.Ordinal)));
            Assert.True(File.Exists(PathOf(generatedSource)));
        }

        [Fact]
        public void SdkReadmeRoutesRosTransportsToCompanionPackages()
        {
            var readme = File.ReadAllText(
                PathOf("Packages/dev.unity2foxglove.sdk/README.md"));

            Assert.Contains(
                "`dev.unity2foxglove.ros2bridge`",
                readme,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "already covers"
                + Environment.NewLine
                + "Foxglove WebSocket streaming, Terun over WebSocket, MCAP recording/replay,"
                + Environment.NewLine
                + "sensors, services, and the optional ROS2 Bridge sidecar",
                readme,
                StringComparison.Ordinal);
        }

        [Fact]
        public void MaintainedSamplesDoNotReflectRemovedRosFields()
        {
            var paths = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138MazeDemoBootstrap.cs",
                "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Editor/Phase138MazeDemoSceneBuilder.cs",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.8/Virtual LiDAR Maze Demo/Phase138MazeDemoBootstrap.cs",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.8/Virtual LiDAR Maze Demo/Editor/Phase138MazeDemoSceneBuilder.cs"
            };
            foreach (var path in paths)
            {
                var source = File.ReadAllText(PathOf(path));
                Assert.DoesNotContain(
                    "_publishStandardRos2CompressedImage",
                    source,
                    StringComparison.Ordinal);
                Assert.DoesNotContain(
                    "_publishStandardRos2RawImage",
                    source,
                    StringComparison.Ordinal);
            }
        }

        [Fact]
        public void RenamedPointCloudFieldsPreserveSerializedUserData()
        {
            var source = File.ReadAllText(
                PathOf(
                    "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs"));
            var migrations = new Dictionary<string, string>
            {
                ["_publishPackedPointCloudTfAnchor"] =
                    "_publishPointCloud2NativeTfAnchor",
                ["_packedPointCloudTfParentFrame"] =
                    "_pointCloud2NativeTfParentFrame",
                ["_packedPointCloudTfChildFrame"] =
                    "_pointCloud2NativeTfChildFrame",
                ["_packedPointCloudTfTranslation"] =
                    "_pointCloud2NativeTfTranslation",
                ["_packedPointCloudTfRotationEuler"] =
                    "_pointCloud2NativeTfRotationEuler",
                ["_deskewedPackedPointCloudTopic"] =
                    "_deskewedPointCloud2NativeTopic",
                ["_deskewedPackedPointCloudMaxPublishRateHz"] =
                    "_deskewedPointCloud2NativeMaxPublishRateHz"
            };

            foreach (var migration in migrations)
            {
                Assert.Matches(
                    @"\[FormerlySerializedAs\("""
                    + Regex.Escape(migration.Value)
                    + @"""\)\]\s*\r?\n\s*\[[^\]]*SerializeField[^\]]*\]"
                    + @"[^\r\n]*\b"
                    + Regex.Escape(migration.Key)
                    + @"\b",
                    source);
            }
        }

        [Fact]
        public void ManagerLifecycleCannotBypassFailedTransportCapture()
        {
            var server = File.ReadAllText(
                PathOf(
                    "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs"));
            var subscriptions = File.ReadAllText(
                PathOf(
                    "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.TerunSubscriptionSession.cs"));
            var providers = File.ReadAllText(
                PathOf(
                    "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs"));

            Assert.Matches(
                @"public void StartServer\(\)\s*\{\s*"
                + @"(?:if \(!IsRunning && HasRetainedRuntimeForwarders\(\)\)\s*"
                + @"throw new InvalidOperationException\([\s\S]*?\);\s*)?"
                + @"if \(!BeginTerunTransportSessionIfNeeded\(\)\)\s*"
                + @"\{\s*_startServerAfterTransportCapture = true;\s*"
                + @"return;\s*\}",
                server);
            Assert.Matches(
                @"private void SyncTerunSubscriptionSession\(\)\s*\{\s*"
                + @"if \(_activeTerunTransportSession == null\s*"
                + @"&& !BeginTerunTransportSessionIfNeeded\(\)\)\s*"
                + @"\{\s*EndTerunSubscriptionSession\(\);\s*return;\s*\}",
                subscriptions);
            Assert.Contains(
                "if (!components[i].isActiveAndEnabled)",
                providers,
                StringComparison.Ordinal);
        }

        [Fact]
        public void ManagerSelectionUsesLoadedSceneDeclarationsNotGlobalManifest()
        {
            var providers = File.ReadAllText(
                PathOf(
                    "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs"));
            var schemaRegistry = File.ReadAllText(
                PathOf(
                    "Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/TerunSchemaInfoRegistry.cs"));
            var loadedSceneProbe = File.ReadAllText(
                PathOf(
                    "Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/TerunLoadedSceneContractProbe.cs"));

            Assert.DoesNotContain(
                "GetExplicitPublishTransportIds",
                providers,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "GetExplicitPublishTransportIds",
                schemaRegistry,
                StringComparison.Ordinal);
            Assert.Contains(
                "TerunLoadedSceneContractProbe.CaptureLoadedScenes()",
                providers,
                StringComparison.Ordinal);
            Assert.Contains(
                "loaded.ExplicitPublishTransportIds",
                providers,
                StringComparison.Ordinal);
            Assert.Contains(
                "internal IEnumerable<string> ExplicitPublishTransportIds",
                loadedSceneProbe,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "TerunSchemaInfoRegistry",
                providers);
        }

        [Fact]
        public void R2fuProviderDoesNotRegisterWhileDisabled()
        {
            var source = File.ReadAllText(
                PathOf(
                    "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Terun/TerunRos2TransportProvider.cs"));
            var activeGuard = source.IndexOf(
                "if (!isActiveAndEnabled)",
                StringComparison.Ordinal);
            var registration = source.IndexOf(
                "Interlocked.Exchange(ref _registered, 1)",
                StringComparison.Ordinal);

            Assert.True(activeGuard >= 0);
            Assert.True(registration > activeGuard);
        }

        [Fact]
        public void Phase162SetupUsesR2fuProviderInsteadOfRemovedManagerField()
        {
            var source = File.ReadAllText(
                PathOf("Unity2Foxglove/Assets/Editor/Phase162LocalZenohPlaySetup.cs"));

            Assert.Contains(
                "AddComponent<TerunRos2TransportProvider>()",
                source,
                StringComparison.Ordinal);
            Assert.Contains(
                "TerunRos2TransportProvider.IdValue",
                source,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "\"_ros2NativeEnabled\"",
                source,
                StringComparison.Ordinal);
        }

        [Fact]
        public void Phase162SetupRestoresProcessEnvironmentWhenConfigurationFails()
        {
            var source = File.ReadAllText(
                PathOf("Unity2Foxglove/Assets/Editor/Phase162LocalZenohPlaySetup.cs"));
            var root = CSharpSyntaxTree.ParseText(
                source,
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                    "UNITY_EDITOR_WIN")).GetRoot();
            var configure = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "TryConfigureAndPlay" && m.ParameterList.Parameters.Count == 0);
            var catchClause = configure.DescendantNodes().OfType<CatchClauseSyntax>()
                .FirstOrDefault(c =>
                    c.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("RestoreEnvironmentAfterOverride()")))
                    && c.Block.DescendantNodes().OfType<ThrowStatementSyntax>()
                        .Any(t => t.Expression == null));

            Assert.NotNull(catchClause);
        }

        [Fact]
        public void BridgeSampleUsesProviderSerialization()
        {
            var scene = File.ReadAllText(
                PathOf(
                    "Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/Scenes/Ros2BridgeSample.unity"));

            Assert.Contains(
                "guid: 6e1c973bf0174cf5ae0ec73f69d8a242",
                scene,
                StringComparison.Ordinal);
            Assert.Matches(
                @"(?m)^  _terunPublishTransportIds:\r?\n"
                + @"  - unity2foxglove\.ros2bridge$",
                scene);

            const string controllerType =
                "m_EditorClassIdentifier: Assembly-CSharp::Ros2BridgeSampleController";
            var controllerStart = scene.IndexOf(controllerType, StringComparison.Ordinal);
            Assert.True(controllerStart >= 0, "Bridge sample controller was not serialized.");
            var controllerEnd = scene.IndexOf("--- !u!", controllerStart, StringComparison.Ordinal);
            Assert.True(controllerEnd > controllerStart, "Bridge sample controller block was not terminated.");
            var controllerBlock = scene.Substring(controllerStart, controllerEnd - controllerStart);
            Assert.Contains("_provider: {fileID:", controllerBlock, StringComparison.Ordinal);
            Assert.DoesNotContain("_manager: {fileID:", controllerBlock, StringComparison.Ordinal);
        }

    }
}
