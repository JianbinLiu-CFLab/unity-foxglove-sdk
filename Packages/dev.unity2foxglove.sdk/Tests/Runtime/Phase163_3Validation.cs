// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase163-3 review regression checks for session protocol and client routing.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase163_3Validation
    {
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-3: Session Protocol and Client Routing Review ===");

            var root = Phase16Validation.FindRepoRoot();
            var connection = Read(root, "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.Connection.cs");
            var clientPublish = Read(root, "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionClientPublishHandler.cs");
            var services = Read(root, "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.Services.cs");
            var registry = Read(root, "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(!connection.Contains("_graph.BroadcastUpdate();\r\n            }\r\n            catch", StringComparison.Ordinal),
                "163-3B: the connection handler excludes the old unconditional update before its catch");
            Check(!clientPublish.Contains("TryDecodeClientMessageData(data", StringComparison.Ordinal),
                "163-3G: client publish handler does not decode binary frames a second time");
            Check(!services.Contains("ParseJsonPayloadBytes", StringComparison.Ordinal),
                "163-3I: the service drain excludes a second byte-level JSON parse");
            Check(registry.Contains("Ci(\"--phase163-3\", \"Phase 163-3: phase163-3 review regression checks for session protocol and client routing\", Phase163_3Validation.Validate", StringComparison.Ordinal),
                "163-3L: PhaseValidationRegistry wires --phase163-3");

            Console.WriteLine("Phase 163-3: 4 checks passed.");
            Console.WriteLine();
        }

        private static string Read(string root, string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException("[FAIL] " + message);
            }

            Console.WriteLine("[PASS] " + message);
        }
    }
}
