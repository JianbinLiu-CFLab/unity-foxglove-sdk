// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tools/terun_dev_cli
// Purpose: Standalone CLI hosting manual MCAP, ROS 2 bridge, and remote data loader utilities.

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Tests;

namespace Terun.DevCli
{
    /// <summary>Entry point for manual development and smoke CLI commands.</summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length == 0 || args[0] == "--help" || args[0] == "-h")
            {
                PrintUsage();
                return args.Length == 0 ? 1 : 0;
            }

            var command = args[0];
            var rest = new List<string>(Math.Max(0, args.Length - 1));
            for (var i = 1; i < args.Length; i++)
                rest.Add(args[i]);

            switch (command)
            {
                case "all-schemas-mcap":
                    return RunAllSchemasMcap(rest);
                case "indexed-reader-smoke":
                    return RunIndexedReaderSmoke(rest);
                case "ros2-full-mcap":
                    return RunRos2FullMcap(rest);
                case "inspect-ros2-mcap":
                    return RunInspectRos2Mcap(rest);
                case "bridge-send":
                    return RunBridgeSend(rest);
                case "remote-data-loader-server":
                    return RemoteDataLoaderServerTool.Run(rest);
                default:
                    Console.Error.WriteLine("Unknown command: " + command);
                    PrintUsage();
                    return 1;
            }
        }

        private static void PrintUsage()
        {
            Console.Error.WriteLine("Usage: TerunDevCli <command> [options]");
            Console.Error.WriteLine("Commands:");
            Console.Error.WriteLine("  all-schemas-mcap <outputPath>");
            Console.Error.WriteLine("  indexed-reader-smoke <mcapPath> [--topic <topic>]... [--max-messages <n>] [--min-messages <n>]");
            Console.Error.WriteLine("  ros2-full-mcap <outputPath>");
            Console.Error.WriteLine("  inspect-ros2-mcap <inputPath>");
            Console.Error.WriteLine("  bridge-send <host> <port>");
            Console.Error.WriteLine("  remote-data-loader-server --mcap <path> [--host <host>] [--port <port>] [--source-id <id>] [--name <name>] [--token <token>] [--max-data-bytes <n>]");
        }

        private static int RunAllSchemasMcap(IReadOnlyList<string> args)
        {
            if (args.Count != 1)
            {
                Console.Error.WriteLine("all-schemas-mcap requires exactly one output path.");
                return 1;
            }

            try
            {
                AllSchemasMcapGenerator.Generate(args[0]);
                Console.WriteLine($"All-schema protobuf smoke MCAP written: {args[0]}");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Failed to generate all-schema smoke MCAP: {ex.Message}");
                return 1;
            }
        }

        private static int RunIndexedReaderSmoke(IReadOnlyList<string> args)
        {
            if (args.Count < 1)
            {
                Console.Error.WriteLine("indexed-reader-smoke requires an MCAP path.");
                return 1;
            }

            try
            {
                var topics = CollectOptionValues(args, "--topic");
                var maxMessages = ReadIntOption(args, "--max-messages", 5);
                var minMessages = ReadIntOption(args, "--min-messages", 1);
                ExternalMcapIndexedReaderSmoke.Validate(args[0], topics, maxMessages, minMessages);
                Console.WriteLine("\nIndexed reader smoke passed.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"\n[FAIL] {ex.Message}");
                return 1;
            }
        }

        private static int RunRos2FullMcap(IReadOnlyList<string> args)
        {
            if (args.Count != 1)
            {
                Console.Error.WriteLine("ros2-full-mcap requires exactly one output path.");
                return 1;
            }

            try
            {
                Ros2FullSchemaMcapTool.Generate(args[0]);
                Console.WriteLine($"ROS2 full-schema MCAP written: {args[0]}");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"\n[FAIL] {ex.Message}");
                return 1;
            }
        }

        private static int RunInspectRos2Mcap(IReadOnlyList<string> args)
        {
            if (args.Count != 1)
            {
                Console.Error.WriteLine("inspect-ros2-mcap requires exactly one input path.");
                return 1;
            }

            try
            {
                Ros2FullSchemaMcapTool.Inspect(args[0]);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"\n[FAIL] {ex.Message}");
                return 1;
            }
        }

        private static int RunBridgeSend(IReadOnlyList<string> args)
        {
            if (args.Count != 2 || !int.TryParse(args[1], out var port))
            {
                Console.Error.WriteLine("bridge-send requires <host> <integer-port>.");
                return 1;
            }

            try
            {
                Ros2BridgeSendSmokeTool.Run(args[0], port);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"\n[FAIL] {ex.Message}");
                return 1;
            }
        }

        private static List<string> CollectOptionValues(IReadOnlyList<string> args, string option)
        {
            var values = new List<string>();
            for (var i = 0; i < args.Count; i++)
            {
                if (!string.Equals(args[i], option, StringComparison.Ordinal))
                    continue;
                if (i + 1 >= args.Count)
                    throw new ArgumentException($"{option} requires a value.");
                values.Add(args[i + 1]);
                i++;
            }

            return values;
        }

        private static int ReadIntOption(IReadOnlyList<string> args, string option, int defaultValue)
        {
            for (var i = 0; i < args.Count; i++)
            {
                if (!string.Equals(args[i], option, StringComparison.Ordinal))
                    continue;
                if (i + 1 >= args.Count || !int.TryParse(args[i + 1], out var value))
                    throw new ArgumentException($"{option} requires an integer value.");
                return value;
            }

            return defaultValue;
        }
    }
}
