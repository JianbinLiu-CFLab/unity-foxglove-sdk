using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunTransportProviderSelectionTests
    {
        [Fact]
        public void OrdinaryFanoutUsesOnlyTheInheritedPublishSelection()
        {
            var calls = new List<string>();
            var alpha = new SelectionMapperSession("unity2foxglove.alpha", calls);
            var bravo = new SelectionMapperSession("unity2foxglove.bravo", calls);
            var sessions = new ITerunTransportSession[] { alpha, bravo };
            var request = new TerunOrdinaryPayloadRequest(
                "ordinary-selection-fixture",
                "/selection",
                "Demo.Value",
                42,
                1,
                1,
                TerunDeliveryPolicy.ProviderDefault);

            var result = TerunOrdinaryTransportFanout.Publish(
                sessions,
                new[] { alpha.Id },
                in request);

            Assert.Equal(new[] { alpha.Id.Value }, calls);
            Assert.Equal(1, result.Matched);
            Assert.Equal(1, result.Accepted);
            Assert.Equal(0, result.Failed);
        }

        private sealed class SelectionMapperSession :
            ITerunTransportSession,
            ITerunOrdinaryPayloadMapper
        {
            private readonly List<string> _calls;

            internal SelectionMapperSession(string id, List<string> calls)
            {
                Id = new TerunTransportId(id);
                _calls = calls;
            }

            public TerunTransportId Id { get; }
            public TerunTransportCapabilities Capabilities => TerunTransportCapabilities.Publish;
            public ulong Generation => 1;
            public string StableMapperId => Id.Value + ".ordinary";

            public bool TryMap(
                in TerunOrdinaryPayloadRequest request,
                out TerunOrdinaryPayloadContribution contribution,
                out string reason)
            {
                contribution = new TerunOrdinaryPayloadContribution(
                    request.LogicalSchemaName,
                    new byte[] { 1 },
                    "fixture",
                    "fixture");
                reason = string.Empty;
                return true;
            }

            public TerunTransportPublishResult Publish(in TerunTransportPublishRoute route)
            {
                _calls.Add(Id.Value);
                return TerunTransportPublishResult.Accepted();
            }

            public TerunTransportSubscribeResult Subscribe(in TerunTransportSubscribeRoute route)
                => TerunTransportSubscribeResult.Rejected("not used");

            public void Dispose()
            {
            }
        }
    }
}
