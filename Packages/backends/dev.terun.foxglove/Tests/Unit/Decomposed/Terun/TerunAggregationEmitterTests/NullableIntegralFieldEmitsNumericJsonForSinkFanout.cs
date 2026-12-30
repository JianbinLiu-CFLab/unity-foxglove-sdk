// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Unity.FoxgloveSDK.Editor;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{


public sealed partial class TerunAggregationEmitterTests
    {
        [Fact]
        public void NullableIntegralFieldEmitsNumericJsonForSinkFanout()
        {
            var type = new TerunGenerationType(
                "Demo",
                "NullableTelemetry",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo", "NullableTelemetry", "_optionalCount", "field", "System.Nullable<System.Int32>",
                        false, false, "", "/phase163/nullable", 10f, "",
                        0, 0f, "UnitTest", 0, "",
                        isAggregateMember: false, jsonFieldName: "optionalCount")
                });

            var source = FoxgloveSourceEmitter.EmitClass(type);

            Assert.Contains("__terunCapture_0_0 == null", source, StringComparison.Ordinal);
            Assert.Contains("__terunCapture_0_0.Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture)", source, StringComparison.Ordinal);
            Assert.DoesNotContain("__AppendTerunJsonString(__json, __terunCapture_0_0 == null ? null : __terunCapture_0_0", source, StringComparison.Ordinal);
        }

        [Fact]
        public void NullableUnityVectorFieldEmitsStructuredJsonForSinkFanout()
        {
            var type = new TerunGenerationType(
                "Demo",
                "NullableTelemetry",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo", "NullableTelemetry", "_optionalPosition", "field", "System.Nullable<UnityEngine.Vector3>",
                        false, false, "", "/phase163/nullable-vector", 10f, "",
                        0, 0f, "UnitTest", 0, "",
                        isAggregateMember: false, jsonFieldName: "optionalPosition")
                });

            var source = FoxgloveSourceEmitter.EmitClass(type);

            Assert.Contains("__terunCapture_0_0 == null", source, StringComparison.Ordinal);
            Assert.Contains("__terunCapture_0_0.Value.x", source, StringComparison.Ordinal);
            Assert.Contains("__terunCapture_0_0.Value.y", source, StringComparison.Ordinal);
            Assert.Contains("__terunCapture_0_0.Value.z", source, StringComparison.Ordinal);
            Assert.DoesNotContain("__AppendTerunJsonString(__json, __terunCapture_0_0 == null ? null : __terunCapture_0_0.Value.ToString())", source, StringComparison.Ordinal);
        }

        [Fact]
        public void GeneratedTerunSchemaInfoContinuesAfterInvalidAggregateContract()
        {
            TerunSchemaInfoRegistry.ClearForTests();
            var warnings = 0;
            void OnWarning(string message, Exception exception)
            {
                warnings++;
                Assert.Contains("/phase154/bad", message, StringComparison.Ordinal);
                Assert.IsType<InvalidOperationException>(exception);
            }

            TerunSchemaInfoRegistry.GeneratedSchemaRegistrationFailed += OnWarning;
            try
            {
                var manifest = new TerunSchemaManifestInfo(
                    1,
                    "Unity2Foxglove",
                    "Terun",
                    1,
                    "global",
                    "terun",
                    new[]
                    {
                        new TerunSchemaTypeInfo(
                            "Demo.VehicleTelemetry",
                            new[]
                            {
                                new TerunSchemaContractInfo(
                                    "Demo.BadTelemetry",
                                    "/phase154/bad",
                                    "Demo.BadTelemetry",
                                    "json",
                                    "contract",
                                    "binding",
                                    "policy",
                                    "FixedRate",
                                    10f,
                                    0f,
                                    new[]
                                    {
                                        new TerunSchemaFieldInfo("payload", "_payload", "field", "object", false, false, aggregate: true)
                                    }),
                                new TerunSchemaContractInfo(
                                    "Demo.GoodTelemetry",
                                    "/phase154/good",
                                    "Demo.GoodTelemetry",
                                    "json",
                                    "contract",
                                    "binding",
                                    "policy",
                                    "FixedRate",
                                    10f,
                                    0f,
                                    new[]
                                    {
                                        new TerunSchemaFieldInfo("speed", "_speed", "field", "float", false, false, aggregate: true)
                                    })
                            })
                    });
                var registry = new DefaultSchemaRegistry();

                TerunSchemaInfoRegistry.RegisterGenerated(manifest);
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(registry);

                Assert.Equal(1, warnings);
                Assert.False(registry.TryGetSchema("Demo.BadTelemetry", "jsonschema", out _));
                Assert.True(registry.TryGetSchema("Demo.GoodTelemetry", "jsonschema", out var entry));
                Assert.Contains("\"speed\"", entry.Content, StringComparison.Ordinal);
            }
            finally
            {
                TerunSchemaInfoRegistry.GeneratedSchemaRegistrationFailed -= OnWarning;
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        [Fact]
        public void RoslynGeneratorLowersTerunMessageFieldsToAggregateJsonPublish()
        {
            var source = @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    [TerunMessage(""/phase154/vehicle"", SchemaName = ""Demo.VehicleTelemetry"")]
    public partial class VehicleTelemetry
    {
        [TerunField(""speed"")]
        private float _speed;

        [TerunField]
        private bool _enabled;
    }
}";
            var result = RunGenerator(source);
            var generated = result.GeneratedTrees
                .Select(tree => tree.GetText().ToString())
                .SingleOrDefault(text => text.Contains("partial class VehicleTelemetry", StringComparison.Ordinal));

            Assert.True(
                generated != null,
                "Expected VehicleTelemetry generated source. Diagnostics: " +
                string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.ToString())) +
                " Generated: " + string.Join(" | ", result.GeneratedTrees.Select(tree => tree.FilePath)));

            Assert.Contains("PublishTerunJsonBytes", generated, StringComparison.Ordinal);
            Assert.Contains("mgr.PublishTerunJsonBytes(\"/phase154/vehicle\", \"Demo.VehicleTelemetry\"", generated, StringComparison.Ordinal);
            Assert.Contains("__WriteTerunJson_0", generated, StringComparison.Ordinal);
            Assert.Contains("\\\"speed\\\"", generated, StringComparison.Ordinal);
            Assert.Contains("\\\"enabled\\\"", generated, StringComparison.Ordinal);
            Assert.DoesNotContain("mgr.PublishJson(\"/phase154/vehicle\"", generated, StringComparison.Ordinal);
            Assert.DoesNotContain("new Dictionary<string, object>", generated, StringComparison.Ordinal);
        }

        [Fact]
        public void AggregateSchedulingUsesTheSameShortVocabulary()
        {
            var output = CreateCompilation(@"
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunPolicy;

namespace Demo
{
    [TerunMessage(""/phase184/aggregate"", Policy = Change, Hz = 10f,
        Tolerance = 0.01f, OnlyIf = nameof(Enabled))]
    public partial class VehicleTelemetry
    {
        private bool Enabled => true;

        [TerunField(""speed"")]
        private float _speed;
    }
}");

            Assert.DoesNotContain(
                output.GetDiagnostics(),
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        }

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
        [Fact]
        public void GeneratedAggregatePublisherObserverSideChannelCompilesWithoutCaptureSequenceState()
        {
            var output = RunGeneratorAndUpdateCompilation(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}

namespace Demo
{
    [TerunMessage(""/phase184/aggregate-observer"")]
    public partial class AggregatePublisher
    {
        [TerunField(""value"")]
        private float _value;
    }
}");

            Assert.DoesNotContain(
                output.GetDiagnostics(),
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        }
#endif

        [Fact]
        public void RoslynGeneratorRejectsTerunFieldOutsideMessage()
        {
            var source = @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class VehicleTelemetry
    {
        [TerunField(""speed"")]
        private float _speed;
    }
}";

            AssertGeneratorDiagnostic(source, "TERUN018");
        }

        [Fact]
        public void RoslynGeneratorRejectsAggregateArrayFields()
        {
            var source = @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    [TerunMessage(""/phase154/vehicle"")]
    public partial class VehicleTelemetry
    {
        [TerunField(""samples"")]
        private float[] _samples;
    }
}";

            AssertGeneratorDiagnostic(source, "TERUN020");
        }

        [Fact]
        public void RoslynGeneratorRejectsUnsupportedAggregateFieldTypes()
        {
            var source = @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    [TerunMessage(""/phase154/vehicle"")]
    public partial class VehicleTelemetry
    {
        [TerunField(""payload"")]
        private object _payload;
    }
}";

            AssertGeneratorDiagnostic(source, "TERUN006");
        }

        [Fact]
        public void RoslynGeneratorRejectsMixedAggregateAndFieldLevelTopics()
        {
            var source = @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    [TerunMessage(""/phase154/vehicle"")]
    public partial class VehicleTelemetry
    {
        [TerunField(""speed"")]
        private float _speed;

        [Terun(""/phase154/vehicle"")]
        private float _legacySpeed;
    }
}";

            AssertGeneratorDiagnostic(source, "TERUN019");
        }

        [Fact]
        public void RoslynGeneratorRejectsDuplicateAggregateJsonFieldNames()
        {
            var source = @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    [TerunMessage(""/phase154/vehicle"")]
    public partial class VehicleTelemetry
    {
        [TerunField(""speed"")]
        private float _speed;

        [TerunField(""speed"")]
        private float _velocity;
    }
}";

            AssertGeneratorDiagnostic(source, "TERUN022");
        }

        [Fact]
        public void GeneratedTerunSchemaInfoRegistersAggregateJsonSchema()
        {
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                var manifest = new TerunSchemaManifestInfo(
                    1,
                    "Unity2Foxglove",
                    "Terun",
                    1,
                    "global",
                    "terun",
                    new[]
                    {
                        new TerunSchemaTypeInfo(
                            "Demo.VehicleTelemetry",
                            new[]
                            {
                                new TerunSchemaContractInfo(
                                    "Demo.VehicleTelemetry",
                                    "/phase154/vehicle",
                                    "Demo.VehicleTelemetry",
                                    "json",
                                    "contract",
                                    "binding",
                                    "policy",
                                    "FixedRate",
                                    10f,
                                    0f,
                                    new[]
                                    {
                                        new TerunSchemaFieldInfo("speed", "_speed", "field", "float", false, false, aggregate: true),
                                        new TerunSchemaFieldInfo("enabled", "_enabled", "field", "bool", false, false, aggregate: true),
                                        new TerunSchemaFieldInfo("position", "_position", "field", "unity.vector3.float32", false, false, aggregate: true)
                                    })
                            })
                    });
                var registry = new DefaultSchemaRegistry();

                TerunSchemaInfoRegistry.RegisterGenerated(manifest);
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(registry);

                Assert.True(registry.TryGetSchema("Demo.VehicleTelemetry", "jsonschema", out var entry));
                Assert.Equal("jsonschema", entry.Encoding);
                Assert.Contains("\"speed\":{\"anyOf\":[{\"type\":\"number\"},{\"type\":\"null\"}]}", entry.Content, StringComparison.Ordinal);
                Assert.Contains("\"enabled\":{\"type\":\"boolean\"}", entry.Content, StringComparison.Ordinal);
                Assert.Contains("\"position\":{\"type\":\"object\"", entry.Content, StringComparison.Ordinal);
                Assert.Contains("\"x\":{\"anyOf\":[{\"type\":\"number\"},{\"type\":\"null\"}]}", entry.Content, StringComparison.Ordinal);
                Assert.Contains("\"required\":[\"speed\",\"enabled\",\"position\"]", entry.Content, StringComparison.Ordinal);

                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(registry);
                Assert.True(registry.TryGetSchema("Demo.VehicleTelemetry", "jsonschema", out var cachedEntry));
                Assert.Equal(entry.Content, cachedEntry.Content);
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        [Fact]
        public void GeneratedTerunSchemaInfoSkipsLegacySingleFieldSchemaNames()
        {
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                var manifest = new TerunSchemaManifestInfo(
                    1,
                    "Unity2Foxglove",
                    "Terun",
                    1,
                    "global",
                    "terun",
                    new[]
                    {
                        new TerunSchemaTypeInfo(
                            "Demo.LegacyTelemetry",
                            new[]
                            {
                                new TerunSchemaContractInfo(
                                    "Demo.LegacyTelemetry",
                                    "/phase154/legacy",
                                    "foxglove.Log",
                                    "json",
                                    "contract",
                                    "binding",
                                    "policy",
                                    "FixedRate",
                                    10f,
                                    0f,
                                    new[]
                                    {
                                        new TerunSchemaFieldInfo("message", "_message", "field", "string", false, false)
                                    })
                            })
                    });
                var registry = new DefaultSchemaRegistry();

                TerunSchemaInfoRegistry.RegisterGenerated(manifest);
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(registry);

                Assert.False(registry.TryGetSchema("foxglove.Log", "jsonschema", out _));
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        private static readonly MetadataReference[] BasicReferences =
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Append(typeof(UnityEngine.Vector3).Assembly.Location)
            .Append(typeof(TerunMessageAttribute).Assembly.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => MetadataReference.CreateFromFile(path))
            .ToArray();

        private static GeneratorDriverRunResult RunGenerator(string source)
        {
            var compilation = CSharpCompilation.Create(
                "Phase154GeneratorProbe",
                new[] { CSharpSyntaxTree.ParseText(source) },
                BasicReferences,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            GeneratorDriver driver = CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            driver = driver.RunGenerators(compilation);
            return driver.GetRunResult();
        }

        private static CSharpCompilation CreateCompilation(string source)
            => CSharpCompilation.Create(
                "Phase184AggregateGeneratorProbe",
                new[] { CSharpSyntaxTree.ParseText(source) },
                BasicReferences,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        private static Compilation RunGeneratorAndUpdateCompilation(string source)
        {
            var compilation = CreateCompilation(source);
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            driver = driver.RunGeneratorsAndUpdateCompilation(
                compilation,
                out var outputCompilation,
                out _);
            return outputCompilation;
        }

        private static void AssertGeneratorDiagnostic(string source, string diagnosticId)
        {
            var result = RunGenerator(source);
            var errors = result.Diagnostics
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToArray();

            Assert.Contains(errors, diagnostic => diagnostic.Id == diagnosticId);
            Assert.All(errors, diagnostic => Assert.Equal(diagnosticId, diagnostic.Id));
        }
    }
}
