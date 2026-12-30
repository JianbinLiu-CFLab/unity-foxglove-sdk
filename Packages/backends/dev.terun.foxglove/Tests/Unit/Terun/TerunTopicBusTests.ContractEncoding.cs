// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed partial class TerunTopicBusTests
    {
        [Theory]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("\t")]
        public void ContractNormalizesEmptyAndWhitespaceEncodingToJson(string encoding)
        {
            var contract = new TerunTopicContract(
                "/pose", "", encoding, "", "", TerunTopicVisibility.LocalOnly, TerunTopicWriterPolicy.SingleWriter);

            Assert.Equal("json", contract.Encoding);
        }
    }
}
