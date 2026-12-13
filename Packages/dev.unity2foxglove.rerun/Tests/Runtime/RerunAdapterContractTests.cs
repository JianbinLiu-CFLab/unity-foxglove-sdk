// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using NUnit.Framework;

namespace Unity.FoxgloveSDK.Rerun.Tests
{
    public sealed class RerunAdapterContractTests
    {
        [Test]
        public void MapTopicNormalizesSlashBoundaries()
        {
            Assert.That(
                RerunEntityPathMapper.MapTopic("/cmd/velocity/"),
                Is.EqualTo("telemetry/cmd/velocity"));
        }

        [Test]
        public void MapTopicRejectsRootOnlyTopic()
        {
            Assert.Throws<ArgumentException>(
                () => RerunEntityPathMapper.MapTopic("///"));
        }

        [Test]
        public void TimelineBuilderRejectsUnsignedOverflow()
        {
            Assert.That(
                RerunTimelineBuilder.TryBuild(
                    ulong.MaxValue,
                    0,
                    out _,
                    out _),
                Is.False);
        }
    }
}
