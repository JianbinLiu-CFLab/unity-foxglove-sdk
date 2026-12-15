using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.Tests
{
    public sealed partial class FoxRunTransportProviderTests
    {
        [Fact]
        public void OrdinaryFanoutUsesOnlyTheInheritedPublishSelection()
        {
            var calls = new List<string>();
            var alpha = new OrdinaryProvider(
                "unity2foxglove.alpha",
                calls,
                failPublish: false);
            var bravo = new OrdinaryProvider(
                "unity2foxglove.bravo",
                calls,
                failPublish: false);
            var sessions = new IFoxRunTransportSession[]
            {
                alpha.TryCaptureSession(1, out var alphaSession, out _) ? alphaSession : null,
                bravo.TryCaptureSession(1, out var bravoSession, out _) ? bravoSession : null,
            };
            var request = new FoxRunOrdinaryPayloadRequest(
                "ordinary-selection-fixture",
                "/selection",
                "Demo.Value",
                42,
                1,
                1,
                FoxRunDeliveryPolicy.ProviderDefault);

            var result = FoxRunOrdinaryTransportFanout.Publish(
                sessions,
                new[] { new FoxRunTransportId(alpha.Id.Value) },
                in request);

            Assert.Equal(new[] { alpha.Id.Value }, calls);
            Assert.Equal(1, result.Matched);
            Assert.Equal(1, result.Accepted);
            Assert.Equal(0, result.Failed);
        }
    }
}
