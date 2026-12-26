// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-68/69/70/71/72/73 generation and editor optimization checks.

using System;
using System.IO;
using System.Text.Json;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "140-68")]
    [Trait("Domain", "Harness")]
    public sealed class TerunSharedEmitterOptimizationTests
    {
        [Fact]
        public void SharedEmitterHotPathsAvoidRedundantWork()
        {
            var validator = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunDescriptor/TerunGenerationModelValidator.cs");
            var model = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunDescriptor/TerunGenerationModel.cs");
            var comparer = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunDescriptor/TerunGenerationDescriptorComparer.cs");
            var reconciler = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunDescriptor/TerunGeneratedSourceReconciler.cs");

            Assert.DoesNotContain("new[]", TestSources.ExtractMethod(validator, "private static bool IsUnityNativeContainerTypeName"), StringComparison.Ordinal);
            Assert.DoesNotContain("NormalizeCSharpTypeName(ElementTypeName)", TestSources.ExtractMethod(model, "private string SelectCanonicalSourceType()"), StringComparison.Ordinal);
            Assert.DoesNotContain(".Except(", comparer, StringComparison.Ordinal);
            Assert.DoesNotContain(".Intersect(", comparer, StringComparison.Ordinal);
            Assert.DoesNotContain("File.ReadAllText(path)", reconciler, StringComparison.Ordinal);
            Assert.DoesNotContain("using System.Linq", reconciler, StringComparison.Ordinal);
        }

        [Fact]
        public void SharedEmitterOutputSemanticsArePreserved()
        {
            var model = new TerunGenerationModel(new[]
            {
                new TerunGenerationType(
                    "Demo",
                    "Car",
                    new[]
                    {
                        new TerunGenerationMember(
                            "Demo",
                            "Car",
                            "speed",
                            "field",
                            "System.Single",
                            "float",
                            "float",
                            true,
                            false,
                            "",
                            "/vehicle/speed",
                            30f,
                            "unity2foxglove.Float32",
                            3,
                            0.001f,
                            "reflection",
                            7,
                            "UNITY_EDITOR"),
                        new TerunGenerationMember(
                            "Demo",
                            "Car",
                            "samples",
                            "property",
                            "System.Single[]",
                            "float[]",
                            "",
                            false,
                            true,
                            "global::System.Single",
                            "/vehicle/samples",
                            0f,
                            "unity2foxglove.Float32",
                            3,
                            0f,
                            "roslyn",
                            8,
                            "")
                    })
            });

            var json = TerunGenerationDescriptorJsonWriter.Write(model);
            var comparison = TerunGenerationDescriptorComparer.Compare(model, model);

            using (var doc = JsonDocument.Parse(json))
            {
                Assert.Equal(6, doc.RootElement.GetProperty("descriptorVersion").GetInt32());
                var emittedMember = doc.RootElement.GetProperty("types")[0].GetProperty("members")[0];
                Assert.Equal("float", emittedMember.GetProperty("elementTypeName").GetString());
                Assert.Equal("/vehicle/samples", emittedMember.GetProperty("topic").GetString());
            }
            Assert.True(comparison.IsSemanticEqual);
            Assert.True(comparison.IsProvenanceEqual);
        }

        [Fact]
        public void DescriptorWriterRejectsLoneSurrogatesAndEscapesPairs()
        {
            var lone = CreateDescriptorModel("\uD800");
            Assert.Throws<InvalidOperationException>(() => TerunGenerationDescriptorJsonWriter.Write(lone));

            var paired = CreateDescriptorModel("face\U0001F600");
            var json = TerunGenerationDescriptorJsonWriter.Write(paired);

            Assert.Contains("\\ud83d\\ude00", json, StringComparison.Ordinal);
            using var _ = JsonDocument.Parse(json);
        }

        [Fact]
        [Trait("Phase", "187")]
        public void DescriptorWriterReportsTheCurrentVersionForMissingSchedules()
        {
            var model = CreateDescriptorModel("value");
            var member = model.Types[0].Members[0];
            var schedule = typeof(TerunGenerationMember).GetField(
                nameof(TerunGenerationMember.NormalizedSchedule));
            Assert.NotNull(schedule);
            schedule.SetValue(member, null);

            var exception = Assert.Throws<InvalidOperationException>(
                () => TerunGenerationDescriptorJsonWriter.Write(model));

            Assert.StartsWith(
                "Terun descriptor v" + TerunGenerationDescriptorConstants.DescriptorVersion,
                exception.Message,
                StringComparison.Ordinal);
        }

        [Fact]
        public void GeneratedSourceOwnershipStillUsesHeaderSentinels()
        {
            var temp = Path.Combine(Path.GetTempPath(), "u2f_phase140_68_" + Guid.NewGuid().ToString("N") + ".g.cs");
            try
            {
                File.WriteAllText(
                    temp,
                    "// <auto-generated/>\n// " + TerunGeneratedSourceReconciler.GeneratedSourceSentinel + "\npublic class A {}\n");
                Assert.True(TerunGeneratedSourceReconciler.IsOwnedGeneratedSourceFile(temp));
                File.WriteAllText(temp, "public class B {}\n");
                Assert.False(TerunGeneratedSourceReconciler.IsOwnedGeneratedSourceFile(temp));
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }

        [Fact]
        public void Phase14068MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_68Validation.cs", "--phase140-68", "Phase140_68Validation.Validate");

        private static TerunGenerationModel CreateDescriptorModel(string jsonFieldName)
            => new TerunGenerationModel(new[]
            {
                new TerunGenerationType(
                    "Demo",
                    "Text",
                    new[]
                    {
                        new TerunGenerationMember(
                            "Demo",
                            "Text",
                            "value",
                            "field",
                            "System.String",
                            "string",
                            "string",
                            false,
                            false,
                            "",
                            "/demo/text",
                            0f,
                            "unity2foxglove.String",
                            1,
                            0f,
                            "reflection",
                            1,
                            "",
                            jsonFieldName: jsonFieldName)
                    })
            });

        [Fact]
        public void TestSourceSlicesNormalizeLineEndings()
        {
            var source = "alpha\r\nbeta\r\ngamma";

            var slice = TestSources.Slice(source, "alpha\n", "\ngamma");

            Assert.Equal("alpha\nbeta", slice);
        }

        [Fact]
        [Trait("Phase", "187-R4-C5")]
        public void TestSourceSlicesRejectMissingEndMarkers()
        {
            var error = Assert.ThrowsAny<Xunit.Sdk.XunitException>(
                () => TestSources.Slice("alpha\nbeta", "alpha", "missing"));

            Assert.StartsWith(
                "Could not locate source slice end: missing",
                error.Message,
                StringComparison.Ordinal);
        }
    }





}
