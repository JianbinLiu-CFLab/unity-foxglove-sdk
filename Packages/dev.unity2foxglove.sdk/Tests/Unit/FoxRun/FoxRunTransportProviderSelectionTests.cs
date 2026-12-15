using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.Tests
{
    public sealed class FoxRunTransportProviderSelectionTests
    {
        [Fact]
        public void OrdinaryFanoutUsesOnlyTheInheritedPublishSelection()
        {
            var calls = new List<string>();
            var alpha = new SelectionMapperSession("unity2foxglove.alpha", calls);
            var bravo = new SelectionMapperSession("unity2foxglove.bravo", calls);
            var sessions = new IFoxRunTransportSession[] { alpha, bravo };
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
                new[] { alpha.Id },
                in request);

            Assert.Equal(new[] { alpha.Id.Value }, calls);
            Assert.Equal(1, result.Matched);
            Assert.Equal(1, result.Accepted);
            Assert.Equal(0, result.Failed);
        }

        private sealed class SelectionMapperSession :
            IFoxRunTransportSession,
            IFoxRunOrdinaryPayloadMapper
        {
            private readonly List<string> _calls;

            internal SelectionMapperSession(string id, List<string> calls)
            {
                Id = new FoxRunTransportId(id);
                _calls = calls;
            }

            public FoxRunTransportId Id { get; }
            public FoxRunTransportCapabilities Capabilities => FoxRunTransportCapabilities.Publish;
            public ulong Generation => 1;
            public string StableMapperId => Id.Value + ".ordinary";

            public bool TryMap(
                in FoxRunOrdinaryPayloadRequest request,
                out FoxRunOrdinaryPayloadContribution contribution,
                out string reason)
            {
                contribution = new FoxRunOrdinaryPayloadContribution(
                    request.LogicalSchemaName,
                    new byte[] { 1 },
                    "fixture",
                    "fixture");
                reason = string.Empty;
                return true;
            }

            public FoxRunTransportPublishResult Publish(in FoxRunTransportPublishRoute route)
            {
                _calls.Add(Id.Value);
                return FoxRunTransportPublishResult.Accepted();
            }

            public FoxRunTransportSubscribeResult Subscribe(in FoxRunTransportSubscribeRoute route)
                => FoxRunTransportSubscribeResult.Rejected("not used");

            public void Dispose()
            {
            }
        }
    }
}
