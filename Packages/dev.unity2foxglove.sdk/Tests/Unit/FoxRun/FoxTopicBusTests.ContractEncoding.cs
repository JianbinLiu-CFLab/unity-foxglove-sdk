// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.FoxRun
{
    public sealed partial class FoxTopicBusTests
    {
        [Theory]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("\t")]
        public void ContractNormalizesEmptyAndWhitespaceEncodingToJson(string encoding)
        {
            var contract = new FoxTopicContract(
                "/pose", "", encoding, "", "", FoxTopicVisibility.LocalOnly, FoxTopicWriterPolicy.SingleWriter);

            Assert.Equal("json", contract.Encoding);
        }
    }
}
