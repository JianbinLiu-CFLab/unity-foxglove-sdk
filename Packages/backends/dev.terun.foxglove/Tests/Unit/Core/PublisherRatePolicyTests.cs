// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: Publisher rate policy modes and StatusMessage ID serialization tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class PublisherRatePolicyTests
    {
        [Fact]
                public void PublisherRatePolicyCoversAllModesAndNonPositivePassthrough()
                {
                    Assert.Equal(5f, PublisherRatePolicy.Resolve(PublisherRateSource.OverrideLocal, 30f, 5f, hasManager: true));
                    Assert.Equal(30f, PublisherRatePolicy.Resolve(PublisherRateSource.UseManagerDefault, 30f, 5f, hasManager: true));
                    Assert.Equal(5f, PublisherRatePolicy.Resolve(PublisherRateSource.UseManagerDefault, 30f, 5f, hasManager: false));
                    Assert.Equal(0f, PublisherRatePolicy.Resolve(PublisherRateSource.OverrideLocal, 30f, 0f, hasManager: true));
                    Assert.Equal(0f, PublisherRatePolicy.Resolve(PublisherRateSource.UseManagerDefault, 0f, 5f, hasManager: true));

                    var terunAttr = new TerunAttribute("/sensor");
                    Assert.Equal(-1f, terunAttr.Hz);
                }

        [Fact]
                public void StatusMessageShouldSerializeIdOnlyWhenNonEmpty()
                {
                    var nullId = new StatusMessage { Level = FoxgloveStatusLevel.Info, Message = "ready", Id = null };
                    Assert.False(nullId.ShouldSerializeId());
                    Assert.Null(JObject.Parse(JsonConvert.SerializeObject(nullId))["id"]);

                    var emptyId = new StatusMessage { Level = FoxgloveStatusLevel.Warning, Message = "warn", Id = string.Empty };
                    Assert.False(emptyId.ShouldSerializeId());
                    Assert.Null(JObject.Parse(JsonConvert.SerializeObject(emptyId))["id"]);

                    var namedId = new StatusMessage { Level = FoxgloveStatusLevel.Error, Message = "boom", Id = "status-1" };
                    Assert.True(namedId.ShouldSerializeId());
                    Assert.Equal("status-1", JObject.Parse(JsonConvert.SerializeObject(namedId)).Value<string>("id"));
                }
    }
}
