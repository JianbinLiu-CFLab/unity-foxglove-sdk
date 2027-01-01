// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Terun inbound JSON decoding, routing, and Roslyn AST token reader depth contracts.

using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using UnityEngine;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed partial class TerunInboundTests
    {
        [Fact]
        public void LegacyInputRemainsRoutableWhenItsManifestCannotDescribeTheCatalog()
        {
            const string topic = "/legacy-input";
            var input = new StagedRecordingInput(topic);
            var router = new TerunInputRouter();
            router.Register(input);
            try
            {
                var contract = new TerunSchemaContractInfo("Demo.Input", topic, "Demo.Input", "json",
                    "c", "b", "p", "FixedRate", 10f, 0f, Array.Empty<TerunSchemaFieldInfo>(), flow: "Subscribe");
                var manifest = new TerunSchemaManifestInfo(1, "unit", "unit", 1, "g", "h",
                    new[] { new TerunSchemaTypeInfo("Demo.Input", new[] { contract }) });
                var response = TerunSubscriptionCatalog.BuildResponse(manifest, true, TerunEncoding.JSON,
                    TerunEncoding.JSON, 60, topic, false);
                Assert.True((bool)response["subscriptionsEnabled"]);
                Assert.Empty(response["contracts"]);
                Assert.Equal(1, router.Dispatch(topic, new byte[] { 49 }, "json", 0).StagedCount);
                Assert.True(Regex.IsMatch((string)response["catalogUnavailableReason"] ?? string.Empty, "manifest", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
            }
            finally
            {
                router.Unregister(input);
            }
        }

        [Fact]
        public void JsonDecoderReadsDeclaredVectorShape()
        {
            var payload = Encoding.UTF8.GetBytes(
                "{\"incomingVelocity\":{\"x\":1.5,\"y\":-2,\"z\":3.25}}");

            var ok = TerunInboundJson.TryRead(
                payload,
                "incomingVelocity",
                out Vector3 value,
                out var error);

            Assert.True(ok, error);
            Assert.Equal(1.5f, value.x);
            Assert.Equal(-2f, value.y);
            Assert.Equal(3.25f, value.z);
        }

        [Fact]
        public void JsonDecoderRejectsUnknownRootPropertiesWithoutProducingAValue()
        {
            var payload = Encoding.UTF8.GetBytes("{\"value\":1,\"metadata\":2}");

            var ok = TerunInboundJson.TryRead(
                payload,
                "value",
                out int value,
                out var error);

            Assert.False(ok);
            Assert.Equal(0, value);
            Assert.True(Regex.IsMatch(error ?? string.Empty, "unknown field", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        }

        [Fact]
        public void JsonDecoderRejectsNonFiniteVectorComponents()
        {
            var payload = Encoding.UTF8.GetBytes(
                "{\"position\":{\"x\":1,\"y\":2,\"z\":1e400}}");

            var ok = TerunInboundJson.TryRead(
                payload,
                "position",
                out Vector3 value,
                out var error);

            Assert.False(ok);
            Assert.Equal(0f, value.z);
            Assert.True(Regex.IsMatch(error ?? string.Empty, "finite", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        }

        [Fact]
        public void VisualTimeAndDurationSerializeNormalizedCarryAtTheirUpperBoundary()
        {
            var time = new FoxgloveTime
            {
                Sec = ulong.MaxValue - 1,
                Nsec = 1_000_000_000U
            };
            var duration = new FoxgloveDuration
            {
                Sec = long.MaxValue - 1,
                Nsec = 1_000_000_000U
            };

            Assert.Equal(ulong.MaxValue, time.Sec);
            Assert.Equal(long.MaxValue, duration.Sec);
            var timeJson = Newtonsoft.Json.JsonConvert.SerializeObject(time);
            var durationJson = Newtonsoft.Json.JsonConvert.SerializeObject(duration);
            var timeObject = JObject.Parse(timeJson);
            var durationObject = JObject.Parse(durationJson);
            Assert.Equal(ulong.MaxValue, (ulong)timeObject["sec"]);
            Assert.Equal(0U, (uint)timeObject["nsec"]);
            Assert.Equal(long.MaxValue, (long)durationObject["sec"]);
            Assert.Equal(0U, (uint)durationObject["nsec"]);
        }

        [Fact]
        public void JsonDecoderRejectsPolymorphicTypeHints()
        {
            var payload = Encoding.UTF8.GetBytes(
                "{\"incomingVelocity\":{\"$type\":\"System.Version\",\"x\":1,\"y\":2,\"z\":3}}");

            var ok = TerunInboundJson.TryRead(
                payload,
                "incomingVelocity",
                out Vector3 _,
                out var error);

            Assert.False(ok);
            Assert.True(Regex.IsMatch(error ?? string.Empty, Regex.Escape("forbidden $type hint"), RegexOptions.CultureInvariant));
        }

        [Fact]
        public void JsonDecoderRejectsInvalidUtf8WithoutReplacement()
        {
            var prefix = Encoding.UTF8.GetBytes("{\"value\":\"");
            var suffix = Encoding.UTF8.GetBytes("\"}");
            var payload = new byte[prefix.Length + 1 + suffix.Length];
            Buffer.BlockCopy(prefix, 0, payload, 0, prefix.Length);
            payload[prefix.Length] = 0xff;
            Buffer.BlockCopy(
                suffix,
                0,
                payload,
                prefix.Length + 1,
                suffix.Length);

            var ok = TerunInboundJson.TryRead(
                payload,
                "value",
                out string value,
                out var error);

            Assert.False(ok);
            Assert.Null(value);
            Assert.True(Regex.IsMatch(error ?? string.Empty, "UTF-8", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        }

        [Fact]
        public void JsonDecoderRoundTripsGeneratorValidatedDtoWithoutTypeMetadata()
        {
            var expected = new GeneratedJsonProbe
            {
                Count = 184,
                Kind = GeneratedJsonProbeKind.Active,
                Label = "p184g_roundtrip",
                Nested = new GeneratedJsonNestedProbe { Enabled = true }
            };
            var json = new StringBuilder("{\"state\":");
            TerunInboundJson.AppendObject(json, expected);
            json.Append('}');

            var encoded = json.ToString();
            var ok = TerunInboundJson.TryReadObject(
                Encoding.UTF8.GetBytes(encoded),
                "state",
                out GeneratedJsonProbe actual,
                out var error);

            Assert.True(ok, error);
            Assert.False(Regex.IsMatch(encoded, Regex.Escape("$type"), RegexOptions.CultureInvariant));
            Assert.NotNull(actual);
            Assert.Equal(expected.Count, actual.Count);
            Assert.Equal(expected.Kind, actual.Kind);
            Assert.Equal(expected.Label, actual.Label);
            Assert.NotNull(actual.Nested);
            Assert.True(actual.Nested.Enabled);
        }

        [Fact]
        public void JsonDecoderRejectsTypeMetadataInsideGeneratedDto()
        {
            var payload = Encoding.UTF8.GetBytes(
                "{\"state\":{\"Count\":184,\"$type\":\"System.Version\"}}");

            var ok = TerunInboundJson.TryReadObject(
                payload,
                "state",
                out GeneratedJsonProbe _,
                out var error);

            Assert.False(ok);
            Assert.True(Regex.IsMatch(error ?? string.Empty, Regex.Escape("$type"), RegexOptions.CultureInvariant));
        }

        [Fact]
        public void JsonDecoderRejectsExcessiveNestingBeforeRecursiveScanOverflows()
        {
            var sb = new StringBuilder("{\"value\":");
            for (var i = 0; i < 40; i++)
                sb.Append('[');
            sb.Append('1');
            for (var i = 0; i < 40; i++)
                sb.Append(']');
            sb.Append('}');

            var ok = TerunInboundJson.TryRead(
                Encoding.UTF8.GetBytes(sb.ToString()),
                "value",
                out int _,
                out var error);

            Assert.False(ok);
            Assert.True(Regex.IsMatch(error ?? string.Empty, "nesting", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        }

        [Fact]
        public void JsonDecoderConfiguresInitialTokenReaderDepthExplicitly()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/"
                + "TerunInboundJson.cs");
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();

            var readerCreations = root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Where(obj => string.Equals(obj.Type.ToString(), "JsonTextReader", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(readerCreations);
            Assert.True(root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("MaxDepth"))
                && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("MaxTypeHintScanDepth")))
                || root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                    a.Left is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Name.Identifier.ValueText, "MaxDepth", StringComparison.Ordinal)
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("MaxTypeHintScanDepth"))));
            Assert.False(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("JToken.Parse(json, LoadSettings)"))));
        }

        [Fact]
        public void JsonDecoderReadsGeneratedDecimalAndCharInputs()
        {
            var amountPayload = Encoding.UTF8.GetBytes("{\"amount\":12.5}");
            var keyPayload = Encoding.UTF8.GetBytes("{\"key\":\"A\"}");

            Assert.True(TerunInboundJson.TryRead(amountPayload, "amount", out decimal amount, out var decimalError), decimalError);
            Assert.True(TerunInboundJson.TryRead(keyPayload, "key", out char key, out var charError), charError);

            Assert.Equal(12.5m, amount);
            Assert.Equal('A', key);
        }

        [Fact]
        public void JsonDecoderRejectsMultiCharacterCharInputs()
        {
            var payload = Encoding.UTF8.GetBytes("{\"key\":\"AB\"}");

            var ok = TerunInboundJson.TryRead(payload, "key", out char _, out var error);

            Assert.False(ok);
            Assert.True(Regex.IsMatch(error ?? string.Empty, Regex.Escape("single character"), RegexOptions.CultureInvariant));
        }

        [Fact]
        public void JsonDecoderReadsUInt64AboveInt64MaxAndRejectsOutOfRangeValues()
        {
            Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"v\":0}"), "v", out ulong zero, out var err), err);
            Assert.Equal(0UL, zero);
            Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"v\":9007199254740993}"), "v", out ulong aboveDouble, out err), err);
            Assert.Equal(9007199254740993UL, aboveDouble);
            Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"v\":9223372036854775807}"), "v", out ulong int64Max, out err), err);
            Assert.Equal(9223372036854775807UL, int64Max);
            Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"v\":9223372036854775808}"), "v", out ulong aboveInt64Max, out err), err);
            Assert.Equal(9223372036854775808UL, aboveInt64Max);
            Assert.True(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"v\":18446744073709551615}"), "v", out ulong maxUInt64, out err), err);
            Assert.Equal(ulong.MaxValue, maxUInt64);

            Assert.False(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"v\":18446744073709551616}"), "v", out ulong overflow, out _));
            Assert.Equal(0UL, overflow);
            Assert.False(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"v\":-1}"), "v", out ulong negative, out _));
            Assert.Equal(0UL, negative);
            Assert.False(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"v\":-9223372036854775809}"), "v", out ulong bigNegative, out _));
            Assert.Equal(0UL, bigNegative);
        }

        [Fact]
        public void RouterUsesGeneratedAllowlistAndRegistrationOrder()
        {
            var first = new RecordingInput("/phase157/cmd");
            var second = new RecordingInput("/phase157/cmd");
            var router = new TerunInputRouter();
            router.Register(first);
            router.Register(second);

            var result = router.Dispatch(
                "/phase157/cmd",
                Encoding.UTF8.GetBytes("{\"value\":4}"),
                "json",
                nowSeconds: 1);

            Assert.Equal(TerunInputDispatchStatus.Staged, result.Status);
            Assert.Equal(1, first.ApplyCount);
            Assert.Equal(1, second.ApplyCount);
        }

        [Fact]
        public void RouterStagesNewestValueUntilTheMainThreadFlush()
        {
            var input = new StagedRecordingInput("/phase183/staged");
            var router = new TerunInputRouter();
            router.Register(input);

            Assert.Equal(
                TerunInputDispatchStatus.Staged,
                router.Dispatch("/phase183/staged", new byte[] { 1 }, "json", nowSeconds: 1).Status);
            Assert.Equal(
                TerunInputDispatchStatus.Staged,
                router.Dispatch("/phase183/staged", new byte[] { 2 }, "json", nowSeconds: 1.01).Status);
            Assert.Equal(0, input.AppliedCount);

            Assert.Equal(1, router.Flush(nowSeconds: 2, inheritedSubscribeRateHz: 60));
            Assert.Equal(1, input.AppliedCount);
            Assert.Equal(2, input.LastAppliedValue);
            Assert.Equal(0, router.Flush(nowSeconds: 3, inheritedSubscribeRateHz: 60));
        }
    }
}
