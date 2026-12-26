// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class Phase173107ReviewTests
    {
        [Fact]
        public void FoxServiceAttributeRejectsNullName()
            => Assert.Throws<ArgumentNullException>(() => new FoxServiceAttribute(null));

        [Fact]
        public void R2fuProviderKeepsManagerOwnershipInstanceLocal()
            => new UnitPhase173102To109AndWorkflowContractsTests().Phase173103To107ReviewContractsHold();

        [Fact]
        public void RemoteGatewayManifestDoesNotCommitLocalCargoTargetPath()
            => new UnitPhase173102To109AndWorkflowContractsTests().Phase173103To107ReviewContractsHold();

        [Fact]
        public void CameraImageAndSampleContractsStayAllocationHonest()
            => new UnitPhase173102To109AndWorkflowContractsTests().Phase173103To107ReviewContractsHold();

        [Fact]
        public void ReplayTickBudgetTreatsNegativeValuesAsUnlimited()
        {
            var engine = new McapReplayEngine { MaxMessagesPerTick = -1 };

            Assert.Equal(0, engine.MaxMessagesPerTick);
        }
    }
}
