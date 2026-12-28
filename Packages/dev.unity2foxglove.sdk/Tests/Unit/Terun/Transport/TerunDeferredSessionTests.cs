// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun/Transport
// Purpose: Verifies when deferred outputs start and who releases them after a failed capture.

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunDeferredSessionTests
    {
        [Fact]
        public void OutputsStartOnlyAfterEveryProviderWasFrozen()
        {
            var events = new List<string>();
            var first = new DeferredProvider("test.first", events);
            var second = new DeferredProvider("test.second", events);

            Assert.True(Capture(out var snapshot, out _, first, second));
            using (snapshot)
            {
                Assert.Equal(
                    new[] { "freeze test.first", "freeze test.second", "start test.first", "start test.second" },
                    events);
                Assert.Same(first.Session, snapshot.PublishTransports[0]);
                Assert.Same(second.Session, snapshot.PublishTransports[1]);
            }

            Assert.True(first.Session.Disposed);
            Assert.True(second.Session.Disposed);
        }

        [Fact]
        public void RejectedProviderReleasesEarlierOutputsWithoutStartingThem()
        {
            var events = new List<string>();
            var first = new DeferredProvider("test.first", events);
            var second = new DeferredProvider("test.second", events) { RejectReason = "No output path." };

            Assert.False(Capture(out var snapshot, out var failure, first, second));

            Assert.Null(snapshot);
            Assert.Equal(TerunTransportSessionCaptureFailure.ProviderRejected, failure.Code);
            Assert.Equal(second.Id, failure.TransportId);
            Assert.Equal("No output path.", failure.Reason);
            Assert.Equal(new[] { "freeze test.first", "freeze test.second" }, events);
            Assert.True(first.Session.Disposed);
        }

        [Fact]
        public void FailedStartReleasesEveryOutput()
        {
            var events = new List<string>();
            var first = new DeferredProvider("test.first", events);
            var second = new DeferredProvider("test.second", events) { StartError = "Port is in use." };
            var third = new DeferredProvider("test.third", events);

            Assert.False(Capture(out var snapshot, out var failure, first, second, third));

            Assert.Null(snapshot);
            Assert.Equal(TerunTransportSessionCaptureFailure.ProviderFailed, failure.Code);
            Assert.Equal(second.Id, failure.TransportId);
            Assert.Equal("Port is in use.", failure.Reason);
            Assert.DoesNotContain("start test.third", events);
            Assert.True(first.Session.Disposed);
            Assert.True(second.Session.Disposed);
            Assert.True(third.Session.Disposed);
        }

        [Fact]
        public void OutputThatReportsItsFailureThroughStatusStaysInTheSession()
        {
            var events = new List<string>();
            var healthy = new DeferredProvider("test.healthy", events);
            var faulted = new DeferredProvider("test.faulted", events) { ReportFailure = true };

            Assert.True(Capture(out var snapshot, out _, faulted, healthy));

            using (snapshot)
            {
                Assert.Contains("start test.healthy", events);
                var statuses = snapshot.CaptureStatuses();
                Assert.Equal(TerunTransportObservedState.Failed, statuses[0].Publish.State);
                Assert.Equal(TerunTransportObservedState.Ready, statuses[1].Publish.State);
                Assert.False(faulted.Session.Disposed);
            }
        }

        private static bool Capture(out TerunTransportSessionSnapshot snapshot,
            out TerunTransportSessionCaptureError failure, params DeferredProvider[] providers)
        {
            var registry = new TerunTransportProviderRegistry();
            foreach (var provider in providers)
                Assert.Equal(TerunTransportRegistrationResult.Added, registry.Register(provider));
            var ids = Array.ConvertAll(providers, provider => provider.Id.Value);
            return registry.TryCaptureSession(
                new TerunTransportSelection(ids, false, null), 5, out snapshot, out failure);
        }

        private sealed class DeferredProvider : ITerunDeferredSessionProvider
        {
            private readonly List<string> _events;

            internal DeferredProvider(string id, List<string> events)
            {
                Id = new TerunTransportId(id);
                _events = events;
            }

            internal string RejectReason { get; set; }
            internal string StartError { get; set; }
            internal bool ReportFailure { get; set; }
            internal DeferredSession Session { get; private set; }
            public TerunTransportId Id { get; }
            public TerunTransportCapabilities Capabilities => TerunTransportCapabilities.Publish;
            public TerunTransportLifecycleState LifecycleState => TerunTransportLifecycleState.Available;

            public bool TryFreezeSession(ulong generation, out ITerunTransportSession session, out string reason)
            {
                _events.Add("freeze " + Id.Value);
                reason = RejectReason;
                session = null;
                if (RejectReason != null)
                    return false;
                session = Session = new DeferredSession(this, generation);
                return true;
            }

            public bool TryCaptureSession(ulong generation, out ITerunTransportSession session, out string reason)
                => throw new NotSupportedException("A deferred provider must be frozen first.");

            internal void Start()
            {
                _events.Add("start " + Id.Value);
                if (StartError != null)
                    throw new InvalidOperationException(StartError);
            }
        }

        private sealed class DeferredSession : ITerunDeferredTransportSession, ITerunTransportStatusSource
        {
            private readonly DeferredProvider _provider;

            internal DeferredSession(DeferredProvider provider, ulong generation)
            {
                _provider = provider;
                Generation = generation;
            }

            internal bool Disposed { get; private set; }
            public TerunTransportId Id => _provider.Id;
            public ulong Generation { get; }
            public TerunTransportCapabilities Capabilities => TerunTransportCapabilities.Publish;

            public void StartOutput() => _provider.Start();

            public TerunTransportStatusSnapshot CaptureStatus(TerunTransportCapabilities selectedDirections)
                => new TerunTransportStatusSnapshot(Id, Generation,
                    new TerunTransportDirectionStatus(TerunTransportDirection.Publish, true,
                        _provider.ReportFailure ? TerunTransportObservedState.Failed : TerunTransportObservedState.Ready,
                        0, 0, 0),
                    new TerunTransportDirectionStatus(TerunTransportDirection.Subscribe, false,
                        TerunTransportObservedState.Stopped, 0, 0, 0));

            public TerunTransportPublishResult Publish(in TerunTransportPublishRoute route)
                => throw new NotSupportedException();

            public TerunTransportSubscribeResult Subscribe(in TerunTransportSubscribeRoute route)
                => throw new NotSupportedException();

            public void Dispose() => Disposed = true;
        }
    }
}
