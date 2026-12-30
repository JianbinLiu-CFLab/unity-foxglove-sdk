// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Replay cursor wire timestamp parsing and controller/endpoint default contract tests.

using System.Net.Http;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayCursorWireTests
    {
        [Theory]
                [InlineData("{\"sec\":1.9,\"nsec\":7}")]
                [InlineData("{\"sec\":true,\"nsec\":7}")]
                [InlineData("{\"sec\":\"123\",\"nsec\":7}")]
                [InlineData("{\"sec\":1e3,\"nsec\":7}")]
                [InlineData("{\"sec\":-0.4,\"nsec\":7}")]
                [InlineData("{\"sec\":1,\"nsec\":7.0}")]
                [InlineData("{\"sec\":1,\"nsec\":false}")]
                [InlineData("{\"sec\":1,\"nsec\":\"7\"}")]
                [InlineData("{\"nsec\":7}")]
                [InlineData("{\"sec\":0}")]
                [InlineData("{\"sec\":-1,\"nsec\":0}")]
                [InlineData("{\"sec\":0,\"nsec\":1000000000}")]
                [InlineData("{\"sec\":18446744073,\"nsec\":709551616}")]
                public void SplitCursorTimeRequiresInRangeIntegerTokens(string time)
                {
                    Assert.False(ReplayCursorRequest.TryParseJson(
                        "{\"time\":" + time + "}", out _, out var error));
                    Assert.NotEmpty(error);
                }

        [Theory]
                [InlineData(0L, 0, 0UL)]
                [InlineData(18446744073L, 709551615, ulong.MaxValue)]
                public void SplitCursorTimePreservesExactNanoseconds(long sec, int nsec, ulong expected)
                {
                    var json = FormattableString.Invariant(
                        $"{{\"time\":{{\"sec\":{sec},\"nsec\":{nsec}}},\"sequence\":\"42\",\"didSeek\":false}}");
                    Assert.True(ReplayCursorRequest.TryParseJson(json, out var request, out var error), error);
                    Assert.Equal(expected, request.TimeNs);
                    Assert.Equal(42, request.Sequence);
                    Assert.False(request.DidSeek);
                }

        [Fact]
                public void CursorParserDoesNotClassifyInternalNullReferenceAsInvalidInput()
                {
                    var failure = new NullReferenceException("Document reader failed.");
                    Assert.Same(failure, Assert.Throws<NullReferenceException>(() =>
                        ReplayCursorRequest.TryParseJson("{}", _ => throw failure, out _, out _)));
                    Assert.False(ReplayCursorRequest.TryParseJson("{\"time\":[]}", out _, out _));
                }

        /// <summary>Replay cursor request parsing, controller gating/clamping/coalescing, and endpoint defaults enforce contract invariants.</summary>
                [Fact]
                public void CursorRequestControllerAndEndpointDefaultContractsHold()
                {
                    Assert.True(ReplayCursorRequest.TryParseJson(
                        "{\"source\":\"foxglove-unity-cursor-bridge\",\"sequence\":7,\"mode\":\"seek\",\"didSeek\":true,\"time\":{\"sec\":12,\"nsec\":345}}",
                        out var seekReq, out _));
                    Assert.Equal(12_000_000_345UL, seekReq.TimeNs);
                    Assert.Equal(7, seekReq.Sequence);
                    Assert.True(seekReq.DidSeek);

                    Assert.True(ReplayCursorRequest.TryParseJson(
                        "{\"source\":\"foxglove-unity-cursor-bridge\",\"sequence\":8,\"mode\":\"advance\",\"didSeek\":false,\"time\":{\"sec\":13,\"nsec\":0}}",
                        out var advReq, out _));
                    Assert.False(advReq.DidSeek);
                    Assert.Equal("advance", advReq.Mode);

                    Assert.False(ReplayCursorRequest.TryParseJson("{\"timeNs\":123}", out _, out _));

                    var controller = new ExternalReplayCursorController();
                    var request = ReplayCursorRequest.CreateForTests(20_000_000_000UL, "test", 1, didSeek: false);
                    Assert.Equal(ExternalReplayCursorEnqueueResult.Disabled,
                        controller.TryEnqueue(request, replayEnabled: false, startNs: 0, endNs: 30_000_000_000UL, out _));
                    controller.Enabled = true;
                    Assert.Equal(ExternalReplayCursorEnqueueResult.ReplayUnavailable,
                        controller.TryEnqueue(request, replayEnabled: false, startNs: 0, endNs: 30_000_000_000UL, out _));
                    Assert.Equal(ExternalReplayCursorEnqueueResult.Accepted,
                        controller.TryEnqueue(ReplayCursorRequest.CreateForTests(40_000_000_000UL, "test", 2), true, 10_000_000_000UL, 30_000_000_000UL, out _));
                    Assert.True(controller.TryDrainLatest(out var clamped));
                    Assert.Equal(30_000_000_000UL, clamped.TimeNs);
                    controller.TryEnqueue(ReplayCursorRequest.CreateForTests(21_000_000_000UL, "test", 3), true, 10_000_000_000UL, 30_000_000_000UL, out _);
                    controller.TryEnqueue(ReplayCursorRequest.CreateForTests(22_000_000_000UL, "test", 4), true, 10_000_000_000UL, 30_000_000_000UL, out _);
                    Assert.True(controller.TryDrainLatest(out var latest));
                    Assert.Equal(22_000_000_000UL, latest.TimeNs);
                    Assert.False(controller.TryDrainLatest(out _));

                    Assert.False(UnityReplayCursorEndpointOptions.Default.Enabled);
                    Assert.Equal("127.0.0.1", UnityReplayCursorEndpointOptions.Default.Host);
                    Assert.Equal(8892, UnityReplayCursorEndpointOptions.Default.Port);
                    Assert.True(UnityReplayCursorEndpointOptions.Default.MaxBodyBytes <= 2048);
                    Assert.False(UnityReplayCursorEndpointOptions.Default.IsLoopbackAllowedHost("0.0.0.0"));
                }
    }
}
