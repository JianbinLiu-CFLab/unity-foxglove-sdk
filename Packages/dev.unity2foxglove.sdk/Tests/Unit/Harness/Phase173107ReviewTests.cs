// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class Phase173107ReviewTests
    {
        [Fact]
        public void TerunServiceAttributeRejectsNullName()
            => Assert.Throws<ArgumentNullException>(() => new TerunServiceAttribute(null));

        [Fact]
        public void R2fuProviderKeepsManagerOwnershipInstanceLocal()
        {
            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Terun/TerunRos2TransportProvider.cs");

            Assert.DoesNotContain("static FoxgloveManager", source);
        }

        [Fact]
        public void RemoteGatewayManifestDoesNotCommitLocalCargoTargetPath()
        {
            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.remotegateway.win64/Runtime/Plugins/Windows/x86_64/foxglove-gateway-native-artifact.json");

            Assert.DoesNotContain("C:\\\\u2fg171target", source);
        }

        [Fact]
        public void CameraImageAndSampleContractsStayAllocationHonest()
        {
            var sample = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/Scripts/Ros2BridgeSamplePointCloud.cs");

            Assert.DoesNotContain("_points == null", sample);
        }

        [Fact]
        public void ReplayTickBudgetTreatsNegativeValuesAsUnlimited()
        {
            var engine = new McapReplayEngine { MaxMessagesPerTick = -1 };

            Assert.Equal(0, engine.MaxMessagesPerTick);
        }
    }
}
