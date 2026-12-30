using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    public sealed class ReplayChannelFallbackBehaviorTests
    {
        [Fact]
        public void SchemaLessProtobufTopicsResolvePoseKindsAndOtherEncodingsStayNonPose()
        {
            Assert.Equal(
                ReplayChannelBehavior.FrameTransformPose,
                ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "", "", "/tf"));
            Assert.Equal(
                ReplayChannelBehavior.FrameTransformPose,
                ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "", "", "/tf_static"));
            Assert.Equal(
                ReplayChannelBehavior.ScenePrimitivePose,
                ReplayChannelBehaviorClassifier.ClassifyChannel("protobuf", "", "", "/scene"));
            Assert.Equal(
                ReplayChannelBehavior.NonPose,
                ReplayChannelBehaviorClassifier.ClassifyChannel("cdr", "", "", "/tf"));
            Assert.Equal(
                ReplayChannelBehavior.Unclassified,
                ReplayChannelBehaviorClassifier.ClassifyChannel("json", "", "", "/scene"));
        }
    }
}
