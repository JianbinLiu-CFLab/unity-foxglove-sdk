// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Console entry point handling Ctrl+C/SIGTERM graceful shutdown and per-backend diagnostics.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Terun.Recorder
{
    /// <summary>Headless dual-backend recorder executable entry point.</summary>
    internal static class Program
    {
        private static readonly TimeSpan MaxWaitChunk = TimeSpan.FromDays(1);

        private static int Main(string[] args)
        {
            if (!RecorderCli.TryParse(args, out var options, out var showHelp, out var parseError))
            {
                Console.Error.WriteLine($"[Terun.Recorder][Error] {parseError}");
                Console.Error.WriteLine(RecorderCli.UsageText);
                return 2;
            }

            if (showHelp)
            {
                Console.WriteLine(RecorderCli.UsageText);
                return 0;
            }

            RecorderHost host;
            try
            {
                host = new RecorderHost(options);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Terun.Recorder][Error] {ex.Message}");
                return 2;
            }

            using var shutdownCts = new CancellationTokenSource();
            PosixSignalRegistration sigTermReg = null;
            PosixSignalRegistration sigIntReg = null;

            ConsoleCancelEventHandler cancelHandler = (_, e) =>
            {
                e.Cancel = true;
                try { shutdownCts.Cancel(); } catch { }
            };
            Console.CancelKeyPress += cancelHandler;

            try
            {
                sigTermReg = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx =>
                {
                    ctx.Cancel = true;
                    try { shutdownCts.Cancel(); } catch { }
                });
            }
            catch (PlatformNotSupportedException) { }

            try
            {
                sigIntReg = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx =>
                {
                    ctx.Cancel = true;
                    try { shutdownCts.Cancel(); } catch { }
                });
            }
            catch (PlatformNotSupportedException) { }

            try
            {
                using (host)
                {
                    host.Start();
                    if (options.EnableFoxgloveWs)
                        Console.WriteLine($"READY foxglove_port={host.FoxgloveBoundPort}");
                    else
                        Console.WriteLine("READY");
                    Console.Out.Flush();

                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(shutdownCts.Token, host.FatalFaultToken);
                    if (options.RunDuration > TimeSpan.Zero)
                        WaitForDurationOrSignal(linked.Token, options.RunDuration);
                    else
                        linked.Token.WaitHandle.WaitOne();

                    host.Stop();

                    foreach (var stat in host.GetStatsSnapshot())
                        Console.WriteLine(stat.ToString());
                    Console.Out.Flush();

                    if (host.HasFatalFault)
                    {
                        var (sinkName, ex) = host.FatalFault;
                        Console.Error.WriteLine($"[Terun.Recorder][Fatal] Backend '{sinkName}' failed: {ex?.Message}");
                        return 1;
                    }
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Terun.Recorder][Error] {ex.Message}");
                return 1;
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
                sigTermReg?.Dispose();
                sigIntReg?.Dispose();
            }
        }

        internal static bool WaitForDurationOrSignal(CancellationToken token, TimeSpan duration)
        {
            var sw = Stopwatch.StartNew();
            while (true)
            {
                var remaining = duration - sw.Elapsed;
                if (remaining <= TimeSpan.Zero)
                    return false;

                var chunk = remaining > MaxWaitChunk ? MaxWaitChunk : remaining;
                if (token.WaitHandle.WaitOne(chunk))
                    return true;
            }
        }
    }
}
