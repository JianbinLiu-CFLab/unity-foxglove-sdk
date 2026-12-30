using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    public sealed class ReplayPoseOwnershipBehaviorTests
    {
        [Fact]
        public void EqualFirstLogTimeSelectsLowerChannel()
        {
            var arbiter = new ReplayPoseOwnershipArbiter();
            arbiter.OfferPose(1, 19, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(19, 0, 0));
            arbiter.OfferPose(1, 7, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(7, 0, 0));

            var resolved = Assert.Single(arbiter.EndInitDeferral());
            Assert.Equal(ReplayPoseOwnershipDecisionKind.Apply, resolved.Kind);
            Assert.Equal((ushort)7, resolved.OwnerChannelId);
            Assert.Equal(7f, resolved.Pose.PositionX);
        }

        [Fact]
        public void EarlierFirstLogTimeWinsEvenWhenOfferedLater()
        {
            var arbiter = new ReplayPoseOwnershipArbiter();
            arbiter.OfferPose(1, 2, ReplayChannelBehavior.ScenePrimitivePose, 101, ReplayPoseSample.CreatePosition(2, 0, 0));
            arbiter.OfferPose(1, 3, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(3, 0, 0));

            var resolved = Assert.Single(arbiter.EndInitDeferral());
            Assert.Equal((ushort)3, resolved.OwnerChannelId);
            Assert.Equal(3f, resolved.Pose.PositionX);
        }

        [Fact]
        public void WinningChannelContributesItsLatestHeldPose()
        {
            var arbiter = new ReplayPoseOwnershipArbiter();
            arbiter.OfferPose(1, 7, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(1, 0, 0));
            arbiter.OfferPose(1, 2, ReplayChannelBehavior.ScenePrimitivePose, 101, ReplayPoseSample.CreatePosition(2, 0, 0));
            arbiter.OfferPose(1, 7, ReplayChannelBehavior.ScenePrimitivePose, 102, ReplayPoseSample.CreatePosition(3, 0, 0));

            var resolved = Assert.Single(arbiter.EndInitDeferral());
            Assert.Equal((ushort)7, resolved.OwnerChannelId);
            Assert.Equal(3f, resolved.Pose.PositionX);
        }

        [Fact]
        public void ContentionReportsAgainAfterReachingCapacity()
        {
            var arbiter = new ReplayPoseOwnershipArbiter();
            var pose = ReplayPoseSample.CreatePosition(1, 0, 0);
            arbiter.OfferPose(1, 1, ReplayChannelBehavior.FrameTransformPose, 100, pose);
            var first = arbiter.OfferPose(1, 2, ReplayChannelBehavior.ScenePrimitivePose, 101, pose);
            Assert.Equal(ReplayPoseOwnershipDecisionKind.Skip, first.Kind);
            Assert.True(first.ShouldReportContention, "The first contention for this pair is reported.");

            for (ushort channelId = 3; channelId <= 4096; channelId++)
                arbiter.OfferPose(1, channelId, ReplayChannelBehavior.ScenePrimitivePose, 101, pose);

            var beforeCapacity = arbiter.OfferPose(1, 2, ReplayChannelBehavior.ScenePrimitivePose, 102, pose);
            Assert.False(beforeCapacity.ShouldReportContention);
            arbiter.OfferPose(1, 4097, ReplayChannelBehavior.ScenePrimitivePose, 103, pose);
            var atCapacity = arbiter.OfferPose(1, 2, ReplayChannelBehavior.ScenePrimitivePose, 104, pose);

            Assert.Equal(ReplayPoseOwnershipDecisionKind.Skip, atCapacity.Kind);
            Assert.Equal((ushort)1, atCapacity.OwnerChannelId);
            Assert.True(atCapacity.ShouldReportContention, "A recurring pair reports again after the cap.");
        }

        [Fact]
        public void FrameTransformTakesOverAnExistingSceneOwner()
        {
            var arbiter = new ReplayPoseOwnershipArbiter();
            var scenePose = ReplayPoseSample.CreatePosition(1, 2, 3);
            var framePose = ReplayPoseSample.CreatePosition(4, 5, 6);
            arbiter.OfferPose(1, 2, ReplayChannelBehavior.ScenePrimitivePose, 100, scenePose);
            Assert.Equal((ushort)2, Assert.Single(arbiter.EndInitDeferral()).OwnerChannelId);

            var takeover = arbiter.OfferPose(1, 8, ReplayChannelBehavior.FrameTransformPose, 101, framePose);
            Assert.Equal(ReplayPoseOwnershipDecisionKind.Apply, takeover.Kind);
            Assert.Equal((ushort)8, takeover.OwnerChannelId);
            Assert.Equal(4f, takeover.Pose.PositionX);

            var displacedOwner = arbiter.OfferPose(1, 2, ReplayChannelBehavior.ScenePrimitivePose, 102, scenePose);
            Assert.Equal(ReplayPoseOwnershipDecisionKind.Skip, displacedOwner.Kind);
            Assert.Equal((ushort)8, displacedOwner.OwnerChannelId);
        }
    }
}
