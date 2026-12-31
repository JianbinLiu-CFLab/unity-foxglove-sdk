// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class ParameterReadOnlyListTests
    {
        [Fact]
        public void ReadOnlyListIsResponseOnlyNotMutableRequestCollection()
        {
            Assert.False(TerunServiceDtoTypeNames.IsListContract("System.Collections.Generic.IReadOnlyList<T>"));
            Assert.False(TerunServiceDtoTypeNames.IsMutableCollectionContract("System.Collections.Generic.IReadOnlyList<T>"));
            Assert.True(TerunServiceDtoTypeNames.IsListContract(
                "System.Collections.Generic.IReadOnlyList<T>",
                TerunServiceDtoRules.ResponseSide));
        }
    }
}
