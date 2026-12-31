// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.TerunService
{
    [Trait("Domain", "TerunService")]
    public sealed class TerunServiceDtoSideTests
    {
        [Fact]
        public void TerunServiceDtoSideRejectsUnknownFutureValues()
        {
            Assert.Equal(TerunServiceDtoRules.RequestSide, TerunServiceDtoSide.Request.ToRuleSide());
            Assert.Equal(TerunServiceDtoRules.ResponseSide, TerunServiceDtoSide.Response.ToRuleSide());
            Assert.Throws<ArgumentOutOfRangeException>(() => ((TerunServiceDtoSide)99).ToRuleSide());
        }
    }
}
