// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Runtime validation harness entrypoints and build synchronization.

using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Phase", "140-35")]
    [Trait("Domain", "Harness")]
    public partial class RuntimeHarnessTests
    {
        // A full local CI run intentionally overlaps MCAP conformance with this
        // xUnit lane. Keep the one-time harness build bounded, but allow three
        // times the normal two-minute budget for that legitimate contention.
        private const int HarnessBuildTimeoutMilliseconds = 360_000;
        private static readonly SemaphoreSlim HarnessBuildLock = new SemaphoreSlim(1, 1);
        private static bool _harnessBuilt;

        [Fact]
        public void RunTestsDoesNotOwnTempMcapHelperCleanup()
            => VerifyRunTestsDoesNotOwnTempMcapHelperCleanup();

        [Fact]
        public void MainCleansTempMcapHelperInFinallyForAllEntrypoints()
            => VerifyMainCleansTempMcapHelperInFinallyForAllEntrypoints();

        [Fact]
        public void RuntimeGitLsFilesDrainsPipesBeforeTimedWait()
            => VerifyRuntimeGitLsFilesDrainsPipesBeforeTimedWait();

        [Fact]
        public Task FoxgloveSessionCompositionHasValidSyntaxAndContainsAllMethods()
            => VerifyFoxgloveSessionCompositionHasValidSyntaxAndContainsAllMethodsAsync();

        private static async Task EnsureHarnessBuiltAsync(string repoRoot, string project)
        {
            await HarnessBuildLock.WaitAsync();
            try
            {
                if (_harnessBuilt)
                    return;

                var restore = await RunProcessAsync(
                    "dotnet",
                    repoRoot,
                    HarnessBuildTimeoutMilliseconds,
                    new[]
                    {
                        "restore",
                        project,
                        "--nologo",
                        "--ignore-failed-sources"
                    });
                if (restore.ExitCode != 0)
                    throw new InvalidOperationException(
                        "Failed to restore runtime harness before CLI tests." + Environment.NewLine +
                        restore.StandardOutput + Environment.NewLine + restore.StandardError);

                var result = await RunProcessAsync(
                    "dotnet",
                    repoRoot,
                    HarnessBuildTimeoutMilliseconds,
                    new[]
                    {
                        "build",
                        project,
                        "--nologo",
                        "--no-restore"
                    });
                if (result.ExitCode != 0)
                    throw new InvalidOperationException(
                        "Failed to build runtime harness before CLI tests." + Environment.NewLine +
                        result.StandardOutput + Environment.NewLine + result.StandardError);

                _harnessBuilt = true;
            }
            finally
            {
                HarnessBuildLock.Release();
            }
        }
    }
}
