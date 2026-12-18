// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.FoxRun
{
    /// <summary>
    /// Structurally validates JSON Schema documents emitted by <see cref="FoxRunJsonSchemaBuilder"/>
    /// using parsed JSON DOM assertions and full UnityEngine type names.
    /// </summary>
    public sealed class FoxRunJsonSchemaContractBehaviorTests
    {
        [Fact]
        public void JsonSchemaBuilderProducesValidStructuredSchemaForFullUnityTypesAndScalars()
        {
            var contract = CreateContract(
                new FoxRunSchemaFieldInfo("speed", "Speed", "Property", "System.Single", nullable: false, array: false),
                new FoxRunSchemaFieldInfo("count", "Count", "Field", "System.Int32", nullable: false, array: false),
                new FoxRunSchemaFieldInfo("active", "Active", "Field", "System.Boolean", nullable: false, array: false),
                new FoxRunSchemaFieldInfo("label", "Label", "Property", "System.String", nullable: true, array: false),
                new FoxRunSchemaFieldInfo("position", "Position", "Field", "UnityEngine.Vector3", nullable: false, array: false),
                new FoxRunSchemaFieldInfo("rotation", "Rotation", "Field", "UnityEngine.Quaternion", nullable: false, array: false),
                new FoxRunSchemaFieldInfo("tint", "Tint", "Field", "UnityEngine.Color", nullable: false, array: false),
                new FoxRunSchemaFieldInfo("uv", "Uv", "Field", "UnityEngine.Vector2", nullable: false, array: false));

            var schemaText = FoxRunJsonSchemaBuilder.Build(contract);
            var root = JObject.Parse(schemaText);

            AssertStringProperty(root, "type", "object");
            AssertBooleanProperty(root, "additionalProperties", false);
            Assert.Equal(
                new[] { "speed", "count", "active", "label", "position", "rotation", "tint", "uv" },
                ReadStringArray(root["required"]));

            var properties = Assert.IsType<JObject>(root["properties"]);
            Assert.Equal(8, properties.Properties().Count());

            AssertNullableNumberSchema(properties["speed"]);
            AssertSimpleScalarType(properties["count"], "integer");
            AssertSimpleScalarType(properties["active"], "boolean");
            AssertNullableUnionSchema(properties["label"], "string");
            AssertNumberVectorObjectSchema(properties["position"], "x", "y", "z");
            AssertNumberVectorObjectSchema(properties["rotation"], "x", "y", "z", "w");
            AssertNumberVectorObjectSchema(properties["tint"], "r", "g", "b", "a");
            AssertNumberVectorObjectSchema(properties["uv"], "x", "y");
        }

        [Fact]
        public void JsonSchemaBuilderRejectsUnsupportedTypesArrayFieldsAndNullContract()
        {
            Assert.Throws<ArgumentNullException>(() => FoxRunJsonSchemaBuilder.Build(null));

            var unsupportedTypeContract = CreateContract(
                new FoxRunSchemaFieldInfo("matrix", "Matrix", "Field", "UnityEngine.Matrix4x4", nullable: false, array: false));
            var unsupportedEx = Assert.Throws<InvalidOperationException>(
                () => FoxRunJsonSchemaBuilder.Build(unsupportedTypeContract));
            Assert.Contains("UnityEngine.Matrix4x4", unsupportedEx.Message, StringComparison.Ordinal);

            var arrayFieldContract = CreateContract(
                new FoxRunSchemaFieldInfo("samples", "Samples", "Field", "System.Single", nullable: false, array: true));
            var arrayEx = Assert.Throws<InvalidOperationException>(
                () => FoxRunJsonSchemaBuilder.Build(arrayFieldContract));
            Assert.Contains("samples", arrayEx.Message, StringComparison.Ordinal);
        }

        private static FoxRunSchemaContractInfo CreateContract(params FoxRunSchemaFieldInfo[] fields)
            => new FoxRunSchemaContractInfo(
                "Demo.FoxRunTelemetry",
                "/foxrun/telemetry",
                "Demo.FoxRunTelemetry.v1",
                "json",
                "contract-hash",
                "binding-hash",
                "policy-hash",
                "Periodic",
                10f,
                0.01f,
                fields);

        private static string[] ReadStringArray(JToken token)
        {
            var array = Assert.IsType<JArray>(token);
            return array.Select(item => item.Value<string>()).ToArray();
        }

        private static void AssertBooleanProperty(JObject obj, string propertyName, bool expected)
        {
            Assert.True(obj.TryGetValue(propertyName, out var raw), $"Missing property '{propertyName}'.");
            var value = Assert.IsType<JValue>(raw);
            Assert.Equal(JTokenType.Boolean, value.Type);
            Assert.Equal(expected, value.Value<bool>());
        }

        private static void AssertStringProperty(JObject obj, string propertyName, string expected)
        {
            Assert.True(obj.TryGetValue(propertyName, out var raw), $"Missing property '{propertyName}'.");
            var value = Assert.IsType<JValue>(raw);
            Assert.Equal(JTokenType.String, value.Type);
            Assert.Equal(expected, value.Value<string>());
        }

        private static void AssertSimpleScalarType(JToken token, string expectedType)
        {
            var obj = Assert.IsType<JObject>(token);
            Assert.Single(obj.Properties());
            AssertStringProperty(obj, "type", expectedType);
        }

        private static void AssertNullableNumberSchema(JToken token)
            => AssertNullableUnionSchema(token, "number");

        private static void AssertNullableUnionSchema(JToken token, string expectedNonNullType)
        {
            var obj = Assert.IsType<JObject>(token);
            Assert.Single(obj.Properties());
            var anyOf = Assert.IsType<JArray>(obj["anyOf"]);
            Assert.Equal(2, anyOf.Count);
            AssertSimpleScalarType(anyOf[0], expectedNonNullType);
            AssertSimpleScalarType(anyOf[1], "null");
        }

        private static void AssertNumberVectorObjectSchema(JToken token, params string[] expectedComponents)
        {
            var obj = Assert.IsType<JObject>(token);
            AssertStringProperty(obj, "type", "object");
            AssertBooleanProperty(obj, "additionalProperties", false);
            Assert.Equal(expectedComponents, ReadStringArray(obj["required"]));

            var props = Assert.IsType<JObject>(obj["properties"]);
            Assert.Equal(expectedComponents.Length, props.Properties().Count());
            foreach (var component in expectedComponents)
                AssertNullableNumberSchema(props[component]);
        }
    }
}
