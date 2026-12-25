// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class Phase173108ReviewTests
    {
        [Fact]
        public void SourceGeneratorRoslynCommentMatchesPinnedIntent()
        {
            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/FoxgloveLogSourceGenerator.csproj");

            Assert.Contains("4.2.0 is the tested package pin", source);
            Assert.Contains("Version=\"4.2.0\"", source);
        }

        [Fact]
        public void CsharpConformanceRunnersFailOnStderr()
        {
            var streamed = TestSources.Text(
                "Scripts/mcap/conformance/csharp-runners/CsharpStreamedReaderTestRunner.ts");
            var writer = TestSources.Text(
                "Scripts/mcap/conformance/csharp-runners/CsharpWriterTestRunner.ts");

            Assert.Contains("throw new Error(`C# streamed reader runner wrote to stderr", streamed);
            Assert.Contains("throw new Error(`C# writer runner wrote to stderr", writer);
        }

        [Fact]
        public void ManagerConfigValidatorRejectsUnsupportedBindHostsBeforeStartup()
        {
            Assert.True(ManagerConfigValidator.IsSupportedBindHost("localhost"));
            Assert.True(ManagerConfigValidator.IsSupportedBindHost("0.0.0.0"));
            Assert.True(ManagerConfigValidator.IsSupportedBindHost("::"));
            Assert.False(ManagerConfigValidator.IsSupportedBindHost("mymachine.local"));
        }

        [Fact]
        public async Task SessionTimeBroadcasterAllowsAtMostOneConcurrentReservationPerInterval()
        {
            var broadcaster = new SessionTimeBroadcaster();
            var results = Enumerable.Range(0, 8)
                .Select(_ => Task.Run(() => broadcaster.TryReserveBroadcast(TimeSpan.TicksPerSecond, 10f)))
                .ToArray();

            await Task.WhenAll(results);

            Assert.Equal(1, results.Count(task => task.Result));
        }

    }
}
