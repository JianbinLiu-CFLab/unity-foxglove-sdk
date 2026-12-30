using Unity.FoxgloveSDK.Core;
using Xunit;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;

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

        [Fact]
        public void PoseArbiterReturnsSnapshotsAndBoundsContentionTracking()
        {
            var arbiter = new ReplayPoseOwnershipArbiter();
            arbiter.OfferPose(10, 1, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(1, 2, 3));
            var resolved = arbiter.EndInitDeferral();
            Assert.Single(resolved);
            Assert.Equal(ReplayPoseOwnershipDecisionKind.Apply, resolved[0].Kind);
            arbiter.Reset();
            Assert.Single(resolved);

            arbiter.OfferPose(20, 1, ReplayChannelBehavior.FrameTransformPose, 100, ReplayPoseSample.CreatePosition(0, 0, 0));
            Assert.True(arbiter.OfferPose(20, 2, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(2, 0, 0)).ShouldReportContention);
            Assert.False(arbiter.OfferPose(20, 2, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(2, 0, 0)).ShouldReportContention);
            for (ushort ch = 3; ch <= 4099; ch++)
                arbiter.OfferPose(20, ch, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(ch, 0, 0));
            Assert.True(arbiter.OfferPose(20, 2, ReplayChannelBehavior.ScenePrimitivePose, 100, ReplayPoseSample.CreatePosition(2, 0, 0)).ShouldReportContention);
        }

        [Fact]
                public void ReplayClassificationAndPoseOwnershipArbitrationFollowPriorityRules()
                {
                    var context = new ReplayMessageContext(42, "/renamed", "protobuf", "foxglove.FrameTransform", "protobuf", 123, 100, new byte[] { 1, 2, 3 });
                    Assert.Equal((42U, "/renamed", 3), (context.ChannelId, context.Topic, context.Payload.Length));

                    Assert.Equal(ReplayChannelBehavior.FrameTransformPose, ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "foxglove.FrameTransform", "protobuf"));
                    Assert.Equal(ReplayChannelBehavior.FrameTransformPose, ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "foxglove.FrameTransforms", "protobuf"));
                    Assert.Equal(ReplayChannelBehavior.ScenePrimitivePose, ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "foxglove.SceneUpdate", "protobuf"));
                    Assert.Equal(ReplayChannelBehavior.Unclassified, ReplayChannelBehaviorClassifier.ClassifyChannel("json", "", ""));
                    Assert.Equal(ReplayChannelBehavior.FrameTransformPose, ReplayChannelBehaviorClassifier.ClassifyJsonPayload("{\"child_frame_id\":\"Cube\",\"translation\":{\"x\":1},\"rotation\":{\"w\":1}}"));
                    Assert.Equal(ReplayChannelBehavior.ScenePrimitivePose, ReplayChannelBehaviorClassifier.ClassifyJsonPayload("{\"entities\":[{\"id\":\"Cube\",\"cubes\":[{\"pose\":{}}]}]}"));
                    Assert.Equal(ReplayChannelBehavior.FrameTransformPose, ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "", "", "/tf"));
                    Assert.Equal(ReplayChannelBehavior.FrameTransformPose, ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "", "", "/tf_static"));
                    Assert.Equal(ReplayChannelBehavior.ScenePrimitivePose, ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "", "", "/scene"));
                    Assert.Equal(ReplayChannelBehavior.NonPose, ReplayChannelBehaviorClassifier.ClassifyChannel("cdr", "", "", "/tf"));
                    Assert.Equal(ReplayChannelBehavior.Unclassified, ReplayChannelBehaviorClassifier.ClassifyChannel("json", "", "", "/scene"));

                    var scenePose = ReplayPoseSample.CreatePosition(1, 2, 3);
                    var framePose = ReplayPoseSample.CreatePosition(4, 5, 6);
                    var arbiter = new ReplayPoseOwnershipArbiter();

                    Assert.Equal(ReplayPoseOwnershipDecisionKind.Hold, arbiter.OfferPose(101, 20, ReplayChannelBehavior.ScenePrimitivePose, 100, scenePose).Kind);
                    var locked = arbiter.OfferPose(101, 10, ReplayChannelBehavior.FrameTransformPose, 100, framePose);
                    Assert.Equal((ReplayPoseOwnershipDecisionKind.Apply, 10U), (locked.Kind, locked.OwnerChannelId));
                    Assert.Empty(arbiter.EndInitDeferral());

                    var skippedFirst = arbiter.OfferPose(101, 20, ReplayChannelBehavior.ScenePrimitivePose, 101, scenePose);
                    Assert.True(skippedFirst.Kind == ReplayPoseOwnershipDecisionKind.Skip && skippedFirst.ShouldReportContention);
                    var skippedSecond = arbiter.OfferPose(101, 20, ReplayChannelBehavior.ScenePrimitivePose, 102, scenePose);
                    Assert.True(skippedSecond.Kind == ReplayPoseOwnershipDecisionKind.Skip && !skippedSecond.ShouldReportContention);

                    var sceneOnly = new ReplayPoseOwnershipArbiter();
                    sceneOnly.OfferPose(202, 30, ReplayChannelBehavior.ScenePrimitivePose, 100, scenePose);
                    Assert.Equal(30U, Assert.Single(sceneOnly.EndInitDeferral()).OwnerChannelId);
                    Assert.Equal(ReplayPoseOwnershipDecisionKind.Apply, sceneOnly.OfferPose(202, 30, ReplayChannelBehavior.ScenePrimitivePose, 101, framePose).Kind);

                    var competing = new ReplayPoseOwnershipArbiter();
                    Assert.Equal(ReplayPoseOwnershipDecisionKind.Apply, competing.OfferPose(303, 50, ReplayChannelBehavior.FrameTransformPose, 100, scenePose).Kind);
                    Assert.Equal(50U, competing.OfferPose(303, 51, ReplayChannelBehavior.FrameTransformPose, 100, framePose).OwnerChannelId);
                    competing.Reset();
                    Assert.Equal(51U, competing.OfferPose(303, 51, ReplayChannelBehavior.FrameTransformPose, 100, framePose).OwnerChannelId);
                }
}
}
