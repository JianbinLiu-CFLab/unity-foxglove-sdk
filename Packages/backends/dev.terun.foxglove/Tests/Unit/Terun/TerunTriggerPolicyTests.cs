// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunTriggerPolicyTests
    {
        /// <summary>Trigger policy enum stays stable and skips scheduled ticks while emitting per-member trigger routing without reflection.</summary>
        [Fact]
        public void TriggerPolicyAndEmitterRouteExplicitTriggerTopicsOnly()
        {
            Assert.Equal(4, (int)TerunPolicy.Trigger);
            Assert.False(TerunUpdatePolicy.ShouldPublish(TerunPolicy.Trigger, 10, false, true, 0, 0));
            Assert.True(TerunUpdatePolicy.ShouldPublish(TerunPolicy.FixedRate, 10, true, false, 8, 0));
            Assert.False(TerunUpdatePolicy.ShouldPublish(TerunPolicy.Change, 10, true, false, 8, 0));
            Assert.True(TerunUpdatePolicy.ShouldPublish(TerunPolicy.Change, 15, true, false, 10, 5));

            var single = FoxgloveSourceEmitter.EmitClass("", "TriggerSource", new[]
            {
                new FoxgloveSourceEmitter.TopicMember("_state", "System.String", "/events/state", 10f, "", (int)TerunPolicy.Trigger, 0f)
            });
            Assert.Contains("public bool Terun_Publish_state()", single, StringComparison.Ordinal);
            Assert.Contains("public bool Terun_PublishAll()", single, StringComparison.Ordinal);
            Assert.Contains("FoxgloveLogHub.Trigger(this, 0)", single, StringComparison.Ordinal);
            Assert.DoesNotContain("System.Reflection", single, StringComparison.Ordinal);
            Assert.DoesNotContain("GetCustomAttributes", single, StringComparison.Ordinal);

            var timerOnly = FoxgloveSourceEmitter.EmitClass("", "TimerOnlySource", new[]
            {
                new FoxgloveSourceEmitter.TopicMember("_value", "System.Int32", "/debug/value", 10f, "", (int)TerunPolicy.Change, 0f)
            });
            Assert.DoesNotContain("Terun_Publish_value", timerOnly, StringComparison.Ordinal);
            Assert.DoesNotContain("Terun_PublishAll", timerOnly, StringComparison.Ordinal);
            Assert.DoesNotContain("FoxgloveLogHub.Trigger", timerOnly, StringComparison.Ordinal);

            var multi = FoxgloveSourceEmitter.EmitClass("", "MultiTriggerSource", new[]
            {
                new FoxgloveSourceEmitter.TopicMember("_event", "System.Int32", "/events/a", 10f, "", (int)TerunPolicy.Trigger, 0f),
                new FoxgloveSourceEmitter.TopicMember("_event", "System.Int32", "/events/b", 10f, "", (int)TerunPolicy.Trigger, 0f),
                new FoxgloveSourceEmitter.TopicMember("_event", "System.Int32", "/debug/timer", 10f, "", (int)TerunPolicy.FixedRate, 0f)
            });
            var start = multi.IndexOf("Terun_Publish_event", StringComparison.Ordinal);
            Assert.True(start >= 0);
            var end = multi.IndexOf("Terun_PublishAll", start, StringComparison.Ordinal);
            var body = end > start ? multi.Substring(start, end - start) : multi.Substring(start);
            Assert.Contains("FoxgloveLogHub.Trigger(this, 1)", body, StringComparison.Ordinal);
            Assert.Contains("FoxgloveLogHub.Trigger(this, 2)", body, StringComparison.Ordinal);
            Assert.DoesNotContain("FoxgloveLogHub.Trigger(this, 0)", body, StringComparison.Ordinal);

            var mixed = FoxgloveSourceEmitter.EmitClass("", "MixedTriggerSource", new[]
            {
                new FoxgloveSourceEmitter.TopicMember("_event", "System.String", "/events/mixed", 10f, "", (int)TerunPolicy.Trigger, 0f),
                new FoxgloveSourceEmitter.TopicMember("_counter", "System.Int32", "/events/mixed", 10f, "", (int)TerunPolicy.Change, 0f)
            });
            Assert.Contains("TerunPolicy.Trigger", mixed, StringComparison.Ordinal);
            Assert.Contains("case 0: return false;", mixed, StringComparison.Ordinal);
            Assert.Contains("public bool Terun_Publish_event()", mixed, StringComparison.Ordinal);
            Assert.DoesNotContain("Terun_Publish_counter()", mixed, StringComparison.Ordinal);
        }
    }
}
