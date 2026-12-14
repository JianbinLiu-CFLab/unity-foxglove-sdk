// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/FoxRun
// Purpose: Provides the probe session shared by the FoxRun transport tests.

using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Tests
{
    public sealed partial class FoxRunTransportProviderTests
    {
        internal sealed class ProbeTransportSession : IFoxRunTransportSession, IFoxRunTransportStatusSource
        {
            public ProbeTransportSession(FoxRunTransportId id, FoxRunTransportCapabilities capabilities, ulong generation)
            {
                Id = id;
                Capabilities = capabilities;
                Generation = generation;
            }

            public FoxRunTransportId Id { get; }
            public FoxRunTransportCapabilities Capabilities { get; }
            public ulong Generation { get; }
            public bool Disposed { get; private set; }
            public string StatusIdOverride { get; set; }

            public FoxRunTransportPublishResult Publish(in FoxRunTransportPublishRoute route)
                => FoxRunTransportPublishResult.Accepted();

            public FoxRunTransportSubscribeResult Subscribe(in FoxRunTransportSubscribeRoute route)
                => FoxRunTransportSubscribeResult.Rejected("not used");

            public void Dispose() => Disposed = true;

            public FoxRunTransportStatusSnapshot CaptureStatus(FoxRunTransportCapabilities selected)
            {
                var publish = (selected & FoxRunTransportCapabilities.Publish) != 0;
                var subscribe = (selected & FoxRunTransportCapabilities.Subscribe) != 0;
                return new FoxRunTransportStatusSnapshot(
                    StatusIdOverride == null ? Id : new FoxRunTransportId(StatusIdOverride),
                    Generation,
                    new FoxRunTransportDirectionStatus(
                        FoxRunTransportDirection.Publish,
                        publish,
                        publish ? FoxRunTransportObservedState.Ready : FoxRunTransportObservedState.Stopped,
                        0,
                        0,
                        0),
                    new FoxRunTransportDirectionStatus(
                        FoxRunTransportDirection.Subscribe,
                        subscribe,
                        subscribe ? FoxRunTransportObservedState.Ready : FoxRunTransportObservedState.Stopped,
                        0,
                        0,
                        0));
            }
        }
    }
}
