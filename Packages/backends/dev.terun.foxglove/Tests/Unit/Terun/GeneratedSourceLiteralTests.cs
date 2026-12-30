// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: C# literal escaping and deterministic output of the Terun and TerunService source emitters.

using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Generated-source string literals escape edge characters and emitter output is deterministic.</summary>
    [Trait("Domain", "Terun")]
    public sealed class GeneratedSourceLiteralTests
    {
        [Fact]
        public void LiteralContract()
        {
            Assert.True(StringLiteralEmitter.CSharpStringLiteral(null) == string.Empty,
                "147-1: null literal returns empty escaped fragment");
            Assert.True(StringLiteralEmitter.CSharpStringLiteral(string.Empty) == string.Empty,
                "147-2: empty literal returns empty escaped fragment");

            var escaped = StringLiteralEmitter.CSharpStringLiteral("\"\\\r\n\t\0\u0001\u2028\u2029");
            Assert.True(escaped == "\\\"\\\\\\r\\n\\t\\0\\u0001\\u2028\\u2029",
                "147-3: C# literal edge characters are escaped");
            Assert.True(!escaped.StartsWith("\"", StringComparison.Ordinal) && !escaped.EndsWith("\"", StringComparison.Ordinal),
                "147-4: literal emitter does not add surrounding quotes");

            var surrogateEscaped = StringLiteralEmitter.CSharpStringLiteral(char.ConvertFromUtf32(0x1F600));
            Assert.True(surrogateEscaped == "\\uD83D\\uDE00",
                "147-5: surrogate code units are escaped deterministically");
        }

        [Fact]
        public void GeneratedTopicOrderDeterministic()
        {
            var first = FoxgloveSourceEmitter.EmitClass("Phase147", "OrderedSource",
                new List<FoxgloveSourceEmitter.TopicMember>
                {
                    Member("_z", "/phase147/z"),
                    Member("_a", "/phase147/a"),
                    Member("_m", "/phase147/m"),
                });

            var second = FoxgloveSourceEmitter.EmitClass("Phase147", "OrderedSource",
                new List<FoxgloveSourceEmitter.TopicMember>
                {
                    Member("_m", "/phase147/m"),
                    Member("_z", "/phase147/z"),
                    Member("_a", "/phase147/a"),
                });

            Assert.True(first == second,
                "147-8: equivalent topic sets emit deterministic source independent of input order");
            Assert.True(first.IndexOf("\"/phase147/a\"", StringComparison.Ordinal) <
                  first.IndexOf("\"/phase147/m\"", StringComparison.Ordinal)
                  && first.IndexOf("\"/phase147/m\"", StringComparison.Ordinal) <
                  first.IndexOf("\"/phase147/z\"", StringComparison.Ordinal),
                "147-9: generated topic metadata is ordinal topic ordered");
        }

        [Fact]
        public void TerunServiceDescriptorSchemaLiterals()
        {
            const string description = "quote \" slash \\ line \\n sep \u2028 pair 😀";
            var requestSchema = "{\"type\":\"object\",\"description\":\"" + description.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";
            var responseSchema = "{\"type\":\"object\",\"description\":\"response \\\"ok\\\"\"}";
            var generated = TerunServiceSourceEmitter.EmitClass("Phase147", "ServiceSource",
                new[]
                {
                    new TerunServiceSourceEmitter.ServiceMethod(
                        "Reset",
                        "/phase147/service",
                        "Phase147.Reset",
                        description,
                        "Phase147.Reset.Request",
                        "Phase147.Reset.Response",
                        requestSchema,
                        responseSchema,
                        "Phase147.Request",
                        "Phase147.Response",
                        hasRequest: true,
                        hasResponse: true)
                });

            var literals = ExtractDescriptorStringLiterals(generated, "/phase147/service");
            Assert.True(literals.Length >= 7,
                "147-6: TerunService descriptor includes escaped schema payload constructor arguments");

            var decodedRequest = JObject.Parse(literals[literals.Length - 2]);
            var decodedResponse = JObject.Parse(literals[literals.Length - 1]);
            Assert.True((string)decodedRequest["description"] == description
                  && (string)decodedResponse["description"] == "response \"ok\"",
                "147-7: TerunService generated descriptor schemas parse and round-trip special characters");
        }

        [Fact]
        public void InvalidTopicMembersFailEarly()
        {
            ExpectArgumentException(
                () => FoxgloveSourceEmitter.EmitClass("Phase147", "InvalidNull", new FoxgloveSourceEmitter.TopicMember[] { null }),
                "147-10: null TopicMember fails before source generation");
            ExpectArgumentException(
                () => FoxgloveSourceEmitter.EmitClass("Phase147", "InvalidMember", new[] { Member("", "/phase147/member") }),
                "147-11: empty MemberName fails before source generation");
            ExpectArgumentException(
                () => FoxgloveSourceEmitter.EmitClass("Phase147", "InvalidType", new[]
                {
                    new FoxgloveSourceEmitter.TopicMember("_value", "", "/phase147/type", 10f, "")
                }),
                "147-12: empty TypeName fails before source generation");
            ExpectArgumentException(
                () => FoxgloveSourceEmitter.EmitClass("Phase147", "InvalidTopic", new[] { Member("_value", "") }),
                "147-13: empty Topic fails before source generation");
        }

        private static FoxgloveSourceEmitter.TopicMember Member(string name, string topic)
            => new FoxgloveSourceEmitter.TopicMember(name, "System.Single", topic, 10f, "");

        private static void ExpectArgumentException(Action action, string label)
        {
            try
            {
                action();
            }
            catch (ArgumentException)
            {
                Assert.True(true, label);
                return;
            }

            throw new InvalidOperationException("[FAIL] " + label);
        }

        private static string[] ExtractDescriptorStringLiterals(string generated, string serviceName)
        {
            var serviceIndex = generated.IndexOf(serviceName, StringComparison.Ordinal);
            if (serviceIndex < 0)
                return Array.Empty<string>();

            var lineStart = generated.LastIndexOf(
                "new global::Unity.FoxgloveSDK.Components.FoxgloveGeneratedServiceDescriptor",
                serviceIndex,
                StringComparison.Ordinal);
            var lineEnd = generated.IndexOf(")", serviceIndex, StringComparison.Ordinal);
            if (lineStart < 0 || lineEnd < 0)
                return Array.Empty<string>();

            var descriptor = generated.Substring(lineStart, lineEnd - lineStart);
            var values = new List<string>();
            var i = 0;
            while (i < descriptor.Length)
            {
                if (descriptor[i] != '"')
                {
                    i++;
                    continue;
                }

                var start = i;
                i++;
                var escaped = false;
                while (i < descriptor.Length)
                {
                    var ch = descriptor[i++];
                    if (escaped)
                    {
                        escaped = false;
                        continue;
                    }
                    if (ch == '\\')
                    {
                        escaped = true;
                        continue;
                    }
                    if (ch == '"')
                        break;
                }

                values.Add(JToken.Parse(descriptor.Substring(start, i - start)).Value<string>());
            }

            return values.ToArray();
        }
    }
}
