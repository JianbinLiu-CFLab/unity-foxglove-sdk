// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Terun;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.TerunService
{
    [Trait("Domain", "TerunService")]
    public sealed class TerunServiceAttributeTests
    {
        [Fact]
        public void TerunServiceAttributeRejectsNullName()
            => Assert.Throws<ArgumentNullException>(() => new TerunServiceAttribute(null));
    }
}
