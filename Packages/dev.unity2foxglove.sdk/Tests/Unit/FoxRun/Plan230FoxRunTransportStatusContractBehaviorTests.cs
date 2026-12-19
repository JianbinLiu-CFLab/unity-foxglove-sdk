// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/FoxRun
// Purpose: Locks observable FoxRun transport status contracts.

using System;
using System.Linq;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.FoxRun
{
    public sealed class Plan230FoxRunTransportStatusContractBehaviorTests
    {
        /// <summary>Diagnostic values are trimmed, defaulted, and bounded at the runtime contract edge.</summary>
        [Fact]
        public void DiagnosticContractTrimsDefaultsAndBoundsMessages()
        {
            var fallback = new FoxRunTransportDiagnostic("  CODE  ", "  ");
            Assert.Equal("CODE", fallback.Code);
            Assert.Equal("Unspecified transport diagnostic.", fallback.Message);

            var bounded = new FoxRunTransportDiagnostic("BOUND", new string('x', 700));
            Assert.Equal(FoxRunTransportDiagnostic.MaximumMessageChars, bounded.Message.Length);
            Assert.Equal(new string('x', FoxRunTransportDiagnostic.MaximumMessageChars), bounded.Message);
        }

        /// <summary>Selected direction readiness and unselected invariants remain observable through the status value.</summary>
        [Fact]
        public void DirectionStatusExposesReadinessAndRejectsInvalidUnselectedState()
        {
            var ready = new FoxRunTransportDirectionStatus(
                FoxRunTransportDirection.Publish,
                selected: true,
                FoxRunTransportObservedState.Ready,
                observedContractCount: 2,
                readyContractCount: 2,
                failedContractCount: 0);
            Assert.True(ready.IsReady);
            Assert.Equal(2, ready.ObservedContractCount);

            var stopped = FoxRunTransportDirectionStatus.Unselected(
                FoxRunTransportDirection.Subscribe);
            Assert.False(stopped.Selected);
            Assert.False(stopped.IsReady);
            Assert.Equal(FoxRunTransportObservedState.Stopped, stopped.State);

            Assert.Throws<ArgumentException>(() => new FoxRunTransportDirectionStatus(
                FoxRunTransportDirection.Subscribe,
                selected: false,
                FoxRunTransportObservedState.Failed,
                observedContractCount: 0,
                readyContractCount: 0,
                failedContractCount: 0));
        }

        /// <summary>Combined status prioritizes mixed readiness and keeps direction diagnostics unique and bounded.</summary>
        [Fact]
        public void SnapshotCombinesDirectionsAndBoundsUniqueDiagnostics()
        {
            var publishDiagnostic = new FoxRunTransportDiagnostic("REPEAT", "publish");
            var subscribeDiagnostic = new FoxRunTransportDiagnostic("REPEAT", "subscribe");
            var publish = new FoxRunTransportDirectionStatus(
                FoxRunTransportDirection.Publish,
                selected: true,
                FoxRunTransportObservedState.Ready,
                observedContractCount: 1,
                readyContractCount: 1,
                failedContractCount: 0,
                publishDiagnostic);
            var subscribe = new FoxRunTransportDirectionStatus(
                FoxRunTransportDirection.Subscribe,
                selected: true,
                FoxRunTransportObservedState.Degraded,
                observedContractCount: 2,
                readyContractCount: 1,
                failedContractCount: 0,
                subscribeDiagnostic);
            var extras = Enumerable.Range(0, 12)
                .Select(index => new FoxRunTransportDiagnostic("EXTRA" + index, "detail"))
                .ToArray();

            var snapshot = new FoxRunTransportStatusSnapshot(
                new FoxRunTransportId("unity2foxglove.status"),
                generation: 18,
                publish,
                subscribe,
                extras);

            Assert.Equal(FoxRunTransportObservedState.Degraded, snapshot.State);
            Assert.True(snapshot.Publish.IsReady);
            Assert.False(snapshot.Subscribe.IsReady);
            Assert.Equal(FoxRunTransportStatusSnapshot.MaximumDiagnostics, snapshot.Diagnostics.Count);
            Assert.Equal(snapshot.Diagnostics.Count, snapshot.Diagnostics.Select(item => item.Code).Distinct().Count());
            Assert.Equal("REPEAT", snapshot.Diagnostics[0].Code);
        }
    }
}
