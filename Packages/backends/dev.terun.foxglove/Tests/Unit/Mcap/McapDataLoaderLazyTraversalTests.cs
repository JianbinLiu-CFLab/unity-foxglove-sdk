// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Verifies the DataLoader's file-order iterator and ownership rules.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapDataLoaderLazyTraversalTests
    {
        [Fact]
        public void FilteredIteratorPreservesFileOrderAndChannelMetadata()
        {
            Assert.NotNull(typeof(McapDataLoader).GetMethod(
                nameof(McapDataLoader.CreateLazyIterator), new[] { typeof(McapDataLoaderQuery) }));
            using var loader = OpenLoaderForLazyTraversal();

            var messages = loader.CreateLazyIterator(new McapDataLoaderQuery
            {
                Topics = new List<string> { "/lazy/b" },
                MaxMessages = 0
            }).ToList();

            Assert.Equal(new ulong[] { 10, 20 }, messages.Select(message => message.LogTime));
            Assert.All(messages, message =>
            {
                Assert.Equal("/lazy/b", message.Topic);
                Assert.Equal("json", message.MessageEncoding);
            });
        }

        [Theory]
        [InlineData("/lazy/a", true)]
        [InlineData("/lazy/missing", false)]
        public void EmptyAndNonemptyIteratorsCanOnlyBeClaimedOnce(string topic, bool matches)
        {
            using var loader = OpenLoaderForLazyTraversal();
            var messages = loader.CreateLazyIterator(new McapDataLoaderQuery
            {
                Topics = new List<string> { topic },
                MaxMessages = 0
            });

            using var enumerator = messages.GetEnumerator();

            Assert.Throws<InvalidOperationException>(() => messages.GetEnumerator());
            Assert.Equal(matches, enumerator.MoveNext());
        }

        [Fact]
        public void FirstMoveAfterLoaderDisposalThrows()
        {
            using var loader = OpenLoaderForLazyTraversal();
            var messages = loader.CreateLazyIterator(new McapDataLoaderQuery { MaxMessages = 0 });
            using var enumerator = messages.GetEnumerator();

            loader.Dispose();

            Assert.Throws<ObjectDisposedException>(() => enumerator.MoveNext());
        }

        private static McapDataLoader OpenLoaderForLazyTraversal()
            => new McapDataLoader(
                new MemoryStream(McapIndexedReaderLazyTraversalTests.BuildLazyTraversalIndexedFixture()),
                leaveOpen: false,
                McapSequentialReadLimits.UnlimitedForTests);
    }
}
