// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Provides the probe session shared by the Terun transport tests.

using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed partial class TerunTransportProviderTests
    {
        internal sealed class ProbeTransportSession : ITerunTransportSession, ITerunTransportStatusSource
        {
            public ProbeTransportSession(TerunTransportId id, TerunTransportCapabilities capabilities, ulong generation)
            {
                Id = id;
                Capabilities = capabilities;
                Generation = generation;
            }

            public TerunTransportId Id { get; }
            public TerunTransportCapabilities Capabilities { get; }
            public ulong Generation { get; }
            public bool Disposed { get; private set; }
            public string StatusIdOverride { get; set; }

            public TerunTransportPublishResult Publish(in TerunTransportPublishRoute route)
                => TerunTransportPublishResult.Accepted();

            public TerunTransportSubscribeResult Subscribe(in TerunTransportSubscribeRoute route)
                => TerunTransportSubscribeResult.Rejected("not used");

            public void Dispose() => Disposed = true;

            public TerunTransportStatusSnapshot CaptureStatus(TerunTransportCapabilities selected)
            {
                var publish = (selected & TerunTransportCapabilities.Publish) != 0;
                var subscribe = (selected & TerunTransportCapabilities.Subscribe) != 0;
                return new TerunTransportStatusSnapshot(
                    StatusIdOverride == null ? Id : new TerunTransportId(StatusIdOverride),
                    Generation,
                    new TerunTransportDirectionStatus(
                        TerunTransportDirection.Publish,
                        publish,
                        publish ? TerunTransportObservedState.Ready : TerunTransportObservedState.Stopped,
                        0,
                        0,
                        0),
                    new TerunTransportDirectionStatus(
                        TerunTransportDirection.Subscribe,
                        subscribe,
                        subscribe ? TerunTransportObservedState.Ready : TerunTransportObservedState.Stopped,
                        0,
                        0,
                        0));
            }
        }
    }
}
