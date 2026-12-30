// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: Tests that Unity tells an old sidecar from a connection that broke.

using System;
using Unity2Foxglove.Ros2Bridge.Protocol;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Runtime
{
    public sealed partial class Ros2BridgeClockConnectionTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ATransientHandshakeDropAfterTheMainConnectionReconnectedDoesNotDisableTheOwnConnection(
            bool hasAnswerInBetween)
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));
            ReconnectMain();
            if (hasAnswerInBetween)
                PublishMoreClock(3);

            _sidecar.DropNextClockHellos = 2;
            _sidecar.CloseClockConnection();
            PublishClockUntil(() => _sidecar.DroppedClockHellos == 2);
            PublishMoreClock(3);

            Assert.Equal(Ros2BridgeClockConnectionState.Ready, _clock.State);
            AssertClockConnections(Own);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void AnOlderSidecarIsNoticedAfterTheMainConnectionReconnectedAlone()
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));
            ReconnectMain();
            PublishMoreClock(3);

            ReplaceSidecar(knowsClock: false);
            PublishClockUntil(() => HasClockOn(Main));

            Assert.Equal(Ros2BridgeClockConnectionState.Unsupported, _clock.State);
            AssertClockConnections(Own, Main);
            Assert.Contains("Build the sidecar again", Assert.Single(_warnings), StringComparison.Ordinal);
        }

        [Fact]
        public void AnOlderSidecarIsNoticedEvenIfTheOwnConnectionEndsAfterTheMainOneReconnected()
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));
            ReconnectMain();

            _sidecar.KnowsClock = false;
            _sidecar.CloseClockConnection();
            PublishClockUntil(() => HasClockOn(Main));
            PublishMoreClock(3);

            Assert.Equal(Ros2BridgeClockConnectionState.Unsupported, _clock.State);
            Assert.Equal(3, _sidecar.RefusedHellos);
            AssertClockConnections(Own, Main);
            Assert.Contains("Build the sidecar again", Assert.Single(_warnings), StringComparison.Ordinal);
        }

        [Fact]
        public void TwoHandshakesWithoutAnAnswerDoNotMeanAnOldSidecar()
        {
            _sidecar.DropNextClockHellos = 2;
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));
            Assert.Equal(2, _sidecar.DroppedClockHellos);

            _sidecar.DropNextClockHellos = 2;
            _sidecar.CloseClockConnection();
            PublishClockUntil(() => _sidecar.DroppedClockHellos == 4);
            PublishMoreClock(3);

            _sidecar.DropNextClockHellos = 2;
            ReconnectMain(_sidecar.CloseConnections);
            PublishClockUntil(() => _sidecar.DroppedClockHellos == 6);
            PublishMoreClock(3);

            Assert.Equal(Ros2BridgeClockConnectionState.Ready, _clock.State);
            AssertClockConnections(Own);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void EarlierHandshakesDoNotCountAfterTheMainConnectionReconnected()
        {
            using (var transport = new Ros2BridgeClockTransport())
            {
                transport.SetMainSession(1);
                _sidecar.BusyClockHellos = 1;
                SendHello(transport);
                Assert.True(transport.IsBusy);
                _sidecar.DropNextClockHellos = 3;
                for (var index = 0; index < 3; index++)
                    Assert.NotNull(Record.Exception(() => SendHello(transport)));
                Assert.True(transport.IsRefused);

                transport.SetMainSession(1);
                Assert.True(transport.IsRefused);
                transport.SetMainSession(2);

                Assert.False(transport.IsRefused);
                Assert.False(transport.IsUnanswered);
                Assert.False(transport.IsBusy);
            }
        }

        [Fact]
        public void TheWarningNamesAnOldSidecarWhileUnityStillTries()
        {
            _sidecar.KnowsClock = false;
            StartMain();
            PublishClockUntil(() => _sidecar.RefusedHellos == 2);
            _clock.MaximumWaitMs = 0;
            PublishClockUntil(() => HasClockOn(Main));
            PublishClockUntil(() => _clock.State == Ros2BridgeClockConnectionState.Unsupported);

            Assert.Equal(3, _sidecar.RefusedHellos);
            AssertClockConnections(Main);
            Assert.Contains("Build the sidecar again", Assert.Single(_warnings), StringComparison.Ordinal);
        }

        [Fact]
        public void AnOlderSidecarIsNoticedAfterABusyClockSession()
        {
            _sidecar.BusyClockHellos = 1000;
            StartMain();
            PublishClockUntil(() => _clock.State == Ros2BridgeClockConnectionState.Busy);

            _sidecar.KnowsClock = false;
            PublishClockUntil(() => HasClockOn(Main));

            Assert.Equal(Ros2BridgeClockConnectionState.Unsupported, _clock.State);
            AssertClockConnections(Main);
            Assert.Contains("Build the sidecar again", Assert.Single(_warnings), StringComparison.Ordinal);
        }

        [Fact]
        public void ABusyClockSessionIsForgottenIfAnOlderSidecarReplacesTheSidecar()
        {
            _sidecar.BusyClockHellos = 1000;
            StartMain();
            PublishClockUntil(() => _clock.State == Ros2BridgeClockConnectionState.Busy);

            ReplaceSidecar(knowsClock: false);
            PublishClockUntil(() => HasClockOn(Main));

            Assert.Equal(Ros2BridgeClockConnectionState.Unsupported, _clock.State);
            AssertClockConnections(Main);
            Assert.Contains("Build the sidecar again", Assert.Single(_warnings), StringComparison.Ordinal);
        }

        [Fact]
        public void ClockUsesTheMainConnectionIfItsOwnBreaksAfterABusyStart()
        {
            _sidecar.BusyClockHellos = 2;
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));

            _clock.MaximumWaitMs = 100;
            _sidecar.HelloAnswer.Reset();
            _sidecar.CloseClockConnection();
            PublishClockUntil(() => HasClockOn(Main));

            Assert.Equal(Ros2BridgeClockConnectionState.Retrying, _clock.State);
            AssertClockConnections(Own, Main);
        }

        private void SendHello(Ros2BridgeClockTransport transport)
        {
            var limits = U2R2ProtocolLimits.Default;
            var hello = Ros2BridgeV2SessionCodec.CreateHello(1, requiresSubscription: false, limits, isClockSession: true);
            var session = (IRos2BridgeSessionTransport)transport;
            transport.Connect("127.0.0.1", _sidecar.Port, 5000);
            session.BeginV2(limits, 5000);
            session.WriteV2(hello.WireBytes, ReadOnlyMemory<byte>.Empty, limits, 5000);
            session.ReadV2(limits, 5000);
        }
    }
}
