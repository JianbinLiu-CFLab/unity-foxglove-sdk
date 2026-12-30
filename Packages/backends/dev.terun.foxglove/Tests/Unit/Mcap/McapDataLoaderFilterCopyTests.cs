// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Reflection;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    public sealed class McapDataLoaderFilterCopyTests
    {
        [Fact]
        public void CopyFiltersNormalizeNullOrEmptyAndCloneNonEmptyLists()
        {
            var copyUShorts = typeof(McapDataLoader)
                .GetMethod("CopyUShorts", BindingFlags.NonPublic | BindingFlags.Static);
            var copyStrings = typeof(McapDataLoader)
                .GetMethod("CopyStrings", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(copyUShorts);
            Assert.NotNull(copyStrings);

            Assert.Null(copyUShorts.Invoke(null, new object[] { null }));
            Assert.Null(copyUShorts.Invoke(null, new object[] { new List<ushort>() }));
            var srcUShorts = new List<ushort> { 1, 2 };
            var clonedUShorts = Assert.IsType<List<ushort>>(copyUShorts.Invoke(null, new object[] { srcUShorts }));
            srcUShorts.Add(3);
            Assert.Equal(new ushort[] { 1, 2 }, clonedUShorts);

            Assert.Null(copyStrings.Invoke(null, new object[] { null }));
            Assert.Null(copyStrings.Invoke(null, new object[] { new List<string>() }));
            var srcStrings = new List<string> { "/a" };
            var clonedStrings = Assert.IsType<List<string>>(copyStrings.Invoke(null, new object[] { srcStrings }));
            srcStrings.Add("/b");
            Assert.Equal(new[] { "/a" }, clonedStrings);
        }
    }
}
