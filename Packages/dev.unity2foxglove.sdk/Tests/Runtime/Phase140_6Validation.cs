// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validates Phase 140-6 transport, clock, and backpressure review fixes.

using System;
using System.IO;
using System.Reflection;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Review-driven validation for transport, clock, and backpressure defects found in Phase 140-6.
    /// </summary>
    public static class Phase140_6Validation
    {
        private const string WsSendQueuePath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsSendQueue.cs";

        private const string WsFrameCodecPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsFrameCodec.cs";

        private const string CertificateDistributorPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Transport/Security/FoxgloveCertificateDistributor.cs";

        private const string TlsOptionsPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Transport/Security/FoxgloveTlsOptions.cs";

        private static int _passed;

        /// <summary>Runs all Phase 140-6 transport and playback-clock review checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 140-6: Transport, clocks, and backpressure review fixes ===");
            _passed = 0;

            SendQueueWaitUsesMonotonicElapsedTime();
            PlaybackClockHandlesInvalidRangesAndUnknownCommands();
            CertificateDistributorHonorsCancellationAndAvoidsSizeCheckRace();
            CertificateDistributorStopDrainsAcceptLoopAndCountsReadLineBytes();
            TlsOptionsDoesNotMarkLoadedPrivateKeysExportable();
            FrameDecodeUsesStackBuffers();

            Console.WriteLine($"Phase 140-6: {_passed} checks passed.");
        }

        private static void SendQueueWaitUsesMonotonicElapsedTime()
        {
            var source = ReadRepoText(WsSendQueuePath);
            var wait = PhaseValidationSourceHelpers.SourceMethod(source, "public bool WaitUntilEmpty");

            // Positive Stopwatch/Diagnostics checks migrated to SessionReplayAndTransportSecurityContractsTests.
            Check(!wait.Contains("DateTime.UtcNow", StringComparison.Ordinal),
                "140-6C-1: WsSendQueue.WaitUntilEmpty measures timeout with a monotonic clock");
        }

        private static void PlaybackClockHandlesInvalidRangesAndUnknownCommands()
        {
            var reversed = new Unity.FoxgloveSDK.Transport.PlaybackClock();
            reversed.EnableRange(100UL, 50UL);
            reversed.Apply(command: 0, speed: 1f, hasSeek: true, seekTimeNs: 75UL);
            var reversedState = reversed.ToState(didSeek: true, requestId: "phase140-6-range");
            Check(reversed.EndNs == 100UL && reversedState.CurrentTimeNs == 100UL,
                "140-6D-1: PlaybackClock normalizes reversed playback ranges before clamping seeks");

            var unknownCommand = new Unity.FoxgloveSDK.Transport.PlaybackClock();
            unknownCommand.EnableRange(0UL, 100UL);
            unknownCommand.Apply(command: 0, speed: 2f, hasSeek: false, seekTimeNs: 0UL);
            unknownCommand.Apply(command: 2, speed: float.NaN, hasSeek: false, seekTimeNs: 0UL);
            var unknownState = unknownCommand.ToState(didSeek: false, requestId: "phase140-6-unknown");
            Check(Math.Abs(unknownState.Speed - 2f) < 0.0001f,
                "140-6D-2: PlaybackClock ignores invalid speed on unknown playback commands");
        }

        private static void CertificateDistributorHonorsCancellationAndAvoidsSizeCheckRace()
        {
            var source = ReadRepoText(CertificateDistributorPath);
            var writeFile = PhaseValidationSourceHelpers.TrySourceMethod(source, "private static void WriteFile") ?? string.Empty;

            // Positive cancellation and ReadFileWithinLimit checks migrated to SessionReplayAndTransportSecurityContractsTests.
            Check(!writeFile.Contains("new FileInfo(path)", StringComparison.Ordinal),
                "140-6E-2: certificate distributor enforces response size while reading the file");
        }

        private static void CertificateDistributorStopDrainsAcceptLoopAndCountsReadLineBytes()
        {
            // 173-065A and 173-065B positive checks migrated to SessionReplayAndTransportSecurityContractsTests.
            var method = typeof(Unity.FoxgloveSDK.Transport.FoxgloveCertificateDistributor).GetMethod(
                "ReadLine",
                BindingFlags.NonPublic | BindingFlags.Static);
            Check(method != null, "173-065C-setup: certificate distributor exposes private ReadLine for boundary validation");
            using var stream = new MemoryStream(new byte[] { (byte)'a', (byte)'\r', (byte)'X' });
            CheckThrows<InvalidDataException>(
                () => method.Invoke(null, new object[] { stream, 2 }),
                "173-065D: certificate distributor ReadLine rejects CR lookahead bytes beyond the limit");
        }

        private static void TlsOptionsDoesNotMarkLoadedPrivateKeysExportable()
        {
            var source = ReadRepoText(TlsOptionsPath);

            // Positive DefaultKeySet check migrated to SessionReplayAndTransportSecurityContractsTests.
            Check(!source.Contains("X509KeyStorageFlags.Exportable", StringComparison.Ordinal),
                "140-6F-1: TLS PFX loading avoids marking private keys exportable");
        }

        private static void FrameDecodeUsesStackBuffers()
        {
            var source = ReadRepoText(WsFrameCodecPath);
            var readFrame = PhaseValidationSourceHelpers.SourceMethod(source, "internal static bool TryReadFrame");

            // Positive stackalloc checks migrated to SessionReplayAndTransportSecurityContractsTests.
            Check(!readFrame.Contains("new byte[2]", StringComparison.Ordinal)
                  && !readFrame.Contains("new byte[4]", StringComparison.Ordinal)
                  && !readFrame.Contains("new byte[8]", StringComparison.Ordinal),
                "140-6G-1: inbound frame fixed-size headers use stack buffers");
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException("Could not find repository root.");

            return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new Exception("[FAIL] " + message);

            _passed++;
            Console.WriteLine("[PASS] " + message);
        }

        private static void CheckThrows<TException>(Action action, string message)
            where TException : Exception
        {
            try
            {
                action();
            }
            catch (TargetInvocationException ex) when (ex.InnerException is TException)
            {
                _passed++;
                Console.WriteLine("[PASS] " + message);
                return;
            }
            catch (TException)
            {
                _passed++;
                Console.WriteLine("[PASS] " + message);
                return;
            }

            throw new Exception("[FAIL] " + message);
        }
    }
}
