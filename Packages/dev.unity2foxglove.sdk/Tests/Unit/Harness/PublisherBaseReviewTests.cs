// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "173-030")]
    [Trait("Domain", "Publishing")]
    public sealed class PublisherBaseReviewTests
    {
        [Fact]
        public void PublisherBaseUsesUnitySafeManagerAccessAndReResolution()
            => new UnitPublisherTimelineEvidenceAndClosureContractsTests().PublisherBaseAndSpecializedPublisherContractsHold();

        [Fact]
        public void SpecializedPublishersUseBaseManagerReResolutionGuard()
            => new UnitPublisherTimelineEvidenceAndClosureContractsTests().PublisherBaseAndSpecializedPublisherContractsHold();

        [Fact]
        public void PublisherBaseUsesEffectiveReplaySuppressionForEveryOutputPath()
            => new UnitPublisherTimelineEvidenceAndClosureContractsTests().PublisherBaseAndSpecializedPublisherContractsHold();

        private static string SourceMethod(string source, string signature)
            => Unity.FoxgloveSDK.Tests.PhaseValidationSourceHelpers.SourceMethod(source, signature);

        private static string SourceProperty(string source, string signature)
            => Unity.FoxgloveSDK.Tests.PhaseValidationSourceHelpers.SourceProperty(source, signature);
    }
}
