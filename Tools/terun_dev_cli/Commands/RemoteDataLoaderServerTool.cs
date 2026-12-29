// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tools/terun_dev_cli
// Purpose: Hosts a loopback Remote Data Loader HTTP server for manual acceptance probes.

using System;
using System.Collections.Generic;
using System.Threading;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.IO;

namespace Terun.DevCli
{
    /// <summary>Runs the manual loopback HTTP backend serving an MCAP file.</summary>
    internal static class RemoteDataLoaderServerTool
    {
        /// <summary>Starts the remote data loader server and blocks until Ctrl+C.</summary>
        public static int Run(IReadOnlyList<string> args)
        {
            var mcapPath = ValueAfter(args, "--mcap");
            if (string.IsNullOrEmpty(mcapPath))
            {
                Console.Error.WriteLine("remote-data-loader-server requires --mcap PATH.");
                return 1;
            }

            var port = 8876;
            var portValue = ValueAfter(args, "--port");
            if (!string.IsNullOrEmpty(portValue) && !int.TryParse(portValue, out port))
            {
                Console.Error.WriteLine("--port must be an integer.");
                return 1;
            }

            var maxDataBytes = RemoteMcapDataSourcePrototype.DefaultMaxInMemoryDataBytes;
            var maxDataBytesValue = ValueAfter(args, "--max-data-bytes");
            if (!string.IsNullOrEmpty(maxDataBytesValue) && !long.TryParse(maxDataBytesValue, out maxDataBytes))
            {
                Console.Error.WriteLine("--max-data-bytes must be an integer.");
                return 1;
            }

            var options = new RemoteMcapHttpOptions
            {
                Host = ValueAfter(args, "--host") ?? "127.0.0.1",
                Port = port,
                McapPath = mcapPath,
                SourceId = ValueAfter(args, "--source-id") ?? "local-mcap",
                ManifestName = ValueAfter(args, "--name") ?? "Unity2Foxglove MCAP",
                RequiredBearerToken = ValueAfter(args, "--token") ?? string.Empty,
                MaxInMemoryDataBytes = maxDataBytes
            };

            using (var server = RemoteMcapHttpServer.Start(options))
            {
                var ready = JsonConvert.SerializeObject(new
                {
                    baseUrl = server.BaseUrl,
                    manifestUrl = server.BaseUrl + "/v1/manifest",
                    dataUrl = server.BaseUrl + options.DataRoute,
                    remoteFileUrl = server.BaseUrl + options.DirectFileRoute
                });
                Console.WriteLine("PHASE139B_SERVER_READY=" + ready);
                Console.Out.Flush();

                using var done = new ManualResetEventSlim(false);
                ConsoleCancelEventHandler handler = (_, e) =>
                {
                    e.Cancel = true;
                    done.Set();
                };
                Console.CancelKeyPress += handler;
                try
                {
                    done.Wait();
                }
                finally
                {
                    Console.CancelKeyPress -= handler;
                }
            }

            return 0;
        }

        private static string ValueAfter(IReadOnlyList<string> args, string flag)
        {
            for (var i = 0; i < args.Count; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.Ordinal))
                    return i + 1 < args.Count ? args[i + 1] : null;
            }

            return null;
        }
    }
}
