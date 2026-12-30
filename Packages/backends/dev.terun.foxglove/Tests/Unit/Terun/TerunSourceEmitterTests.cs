// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunSourceEmitterTests
    {
        /// <summary>Generated source names preserve namespace identity and escape numeric or keyword identifiers using captured samples.</summary>
        [Fact]
        public void SourceEmitterPreservesNamespaceNamesAndEscapesIdentifiers()
        {
            Assert.Equal("Telemetry_Terun.g.cs", FoxgloveSourceEmitter.GeneratedSourceName("", "Telemetry"));
            Assert.Equal("Robotics_Sim_Telemetry_Terun.g.cs", FoxgloveSourceEmitter.GeneratedSourceName("Robotics.Sim", "Telemetry"));

            var source = FoxgloveSourceEmitter.EmitClass(
                "Generated.Tests",
                "KeywordSource",
                new List<FoxgloveSourceEmitter.TopicMember>
                {
                    new FoxgloveSourceEmitter.TopicMember("_1", "System.Int32", "/escaped/mixed", 10f, ""),
                    new FoxgloveSourceEmitter.TopicMember("class", "System.Int32", "/escaped/mixed", 10f, ""),
                    new FoxgloveSourceEmitter.TopicMember("_velocity", "UnityEngine.Vector3", "/escaped/mixed", 10f, "", TerunGenerationDescriptorConstants.InheritEncoding, typeShape: TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector3)))
                });
            Assert.Contains("new Dictionary<string, object>", source, StringComparison.Ordinal);
            Assert.Contains("__terunCapture_0_0 = this._1;", source, StringComparison.Ordinal);
            Assert.Contains("[\"1\"] = __terunCapture_0_0", source, StringComparison.Ordinal);
            Assert.Contains("__terunCapture_0_1 = this.@class;", source, StringComparison.Ordinal);
            Assert.Contains("[\"class\"] = __terunCapture_0_1", source, StringComparison.Ordinal);
            Assert.Contains("__terunCapture_0_2 = this._velocity;", source, StringComparison.Ordinal);
            Assert.Contains("[\"velocity\"] = new Dictionary<string, object> { [\"x\"] = __terunCapture_0_2.x", source, StringComparison.Ordinal);
            Assert.DoesNotContain("new { 1 =", source, StringComparison.Ordinal);
            Assert.DoesNotContain("class = this.class", source, StringComparison.Ordinal);
        }

        /// <summary>FoxgloveSourceEmitter escapes quotes and backslashes in generated topic and schema string literals.</summary>
        [Fact]
        public void SourceEmitterEscapesQuotesAndBackslashesInTopicAndSchemaLiterals()
        {
            var emitted = FoxgloveSourceEmitter.EmitClass("", "EscapedSource", new[]
            {
                new FoxgloveSourceEmitter.TopicMember("Value", "string", "/debug/quote\"topic", 10f, "schema\"name"),
                new FoxgloveSourceEmitter.TopicMember("Other", "string", "/debug/back\\slash", 10f, "")
            });

            Assert.Contains("/debug/quote\\\"topic", emitted, StringComparison.Ordinal);
            Assert.Contains("schema\\\"name", emitted, StringComparison.Ordinal);
            Assert.Contains("/debug/back\\\\slash", emitted, StringComparison.Ordinal);
        }

        /// <summary>FoxgloveSourceEmitter preserves its public API surface and emits expected topic count and JSON dispatch.</summary>
        [Fact]
        public void SourceEmitterPreservesPublicEntryPointsAndBasicOutput()
        {
            var members = new[]
            {
                new FoxgloveSourceEmitter.TopicMember("_val", "System.Single", "/test", 10f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("Test", "NoInline", members);
            Assert.Contains("FoxgloveLog_TopicCount => 1", output, StringComparison.Ordinal);
            Assert.Contains("mgr.PublishJson", output, StringComparison.Ordinal);

            Assert.NotNull(typeof(FoxgloveSourceEmitter).GetMethod("ChangeExpr"));
            Assert.NotNull(typeof(FoxgloveSourceEmitter).GetMethod("ValueExpr"));
            Assert.NotNull(typeof(FoxgloveSourceEmitter).GetMethod("EmitClass", new[] { typeof(TerunGenerationType) }));
        }
    }
}
