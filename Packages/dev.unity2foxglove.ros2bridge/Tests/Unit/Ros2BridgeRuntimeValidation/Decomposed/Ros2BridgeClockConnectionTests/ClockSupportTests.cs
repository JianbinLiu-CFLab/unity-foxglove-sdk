// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: Tests that Unity tells an old sidecar from a connection that broke.

using System;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.Tests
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
    }
}
