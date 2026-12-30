// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Locks observable Terun transport status contracts.

using System;
using System.Linq;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class Plan230TerunTransportStatusContractBehaviorTests
    {
        /// <summary>Diagnostic values are trimmed, defaulted, and bounded at the runtime contract edge.</summary>
        [Fact]
        public void DiagnosticContractTrimsDefaultsAndBoundsMessages()
        {
            var fallback = new TerunTransportDiagnostic("  CODE  ", "  ");
            Assert.Equal("CODE", fallback.Code);
            Assert.Equal("Unspecified transport diagnostic.", fallback.Message);

            var bounded = new TerunTransportDiagnostic("BOUND", new string('x', 700));
            Assert.Equal(TerunTransportDiagnostic.MaximumMessageChars, bounded.Message.Length);
            Assert.Equal(new string('x', TerunTransportDiagnostic.MaximumMessageChars), bounded.Message);
        }

        /// <summary>Selected direction readiness and unselected invariants remain observable through the status value.</summary>
        [Fact]
        public void DirectionStatusExposesReadinessAndRejectsInvalidUnselectedState()
        {
            var ready = new TerunTransportDirectionStatus(
                TerunTransportDirection.Publish,
                selected: true,
                TerunTransportObservedState.Ready,
                observedContractCount: 2,
                readyContractCount: 2,
                failedContractCount: 0);
            Assert.True(ready.IsReady);
            Assert.Equal(2, ready.ObservedContractCount);

            var stopped = TerunTransportDirectionStatus.Unselected(
                TerunTransportDirection.Subscribe);
            Assert.False(stopped.Selected);
            Assert.False(stopped.IsReady);
            Assert.Equal(TerunTransportObservedState.Stopped, stopped.State);

            Assert.Throws<ArgumentException>(() => new TerunTransportDirectionStatus(
                TerunTransportDirection.Subscribe,
                selected: false,
                TerunTransportObservedState.Failed,
                observedContractCount: 0,
                readyContractCount: 0,
                failedContractCount: 0));
        }

        /// <summary>Combined status prioritizes mixed readiness and keeps direction diagnostics unique and bounded.</summary>
        [Fact]
        public void SnapshotCombinesDirectionsAndBoundsUniqueDiagnostics()
        {
            var publishDiagnostic = new TerunTransportDiagnostic("REPEAT", "publish");
            var subscribeDiagnostic = new TerunTransportDiagnostic("REPEAT", "subscribe");
            var publish = new TerunTransportDirectionStatus(
                TerunTransportDirection.Publish,
                selected: true,
                TerunTransportObservedState.Ready,
                observedContractCount: 1,
                readyContractCount: 1,
                failedContractCount: 0,
                publishDiagnostic);
            var subscribe = new TerunTransportDirectionStatus(
                TerunTransportDirection.Subscribe,
                selected: true,
                TerunTransportObservedState.Degraded,
                observedContractCount: 2,
                readyContractCount: 1,
                failedContractCount: 0,
                subscribeDiagnostic);
            var extras = Enumerable.Range(0, 12)
                .Select(index => new TerunTransportDiagnostic("EXTRA" + index, "detail"))
                .ToArray();

            var snapshot = new TerunTransportStatusSnapshot(
                new TerunTransportId("unity2foxglove.status"),
                generation: 18,
                publish,
                subscribe,
                extras);

            Assert.Equal(TerunTransportObservedState.Degraded, snapshot.State);
            Assert.True(snapshot.Publish.IsReady);
            Assert.False(snapshot.Subscribe.IsReady);
            Assert.Equal(TerunTransportStatusSnapshot.MaximumDiagnostics, snapshot.Diagnostics.Count);
            Assert.Equal(snapshot.Diagnostics.Count, snapshot.Diagnostics.Select(item => item.Code).Distinct().Count());
            Assert.Equal("REPEAT", snapshot.Diagnostics[0].Code);
        }
    }
}
