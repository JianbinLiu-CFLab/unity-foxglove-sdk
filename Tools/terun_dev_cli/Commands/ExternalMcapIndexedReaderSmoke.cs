// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Manual CLI smoke check for inspecting an external MCAP file with McapIndexedReader.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>Manual CLI smoke helper kept for --phase68-indexed-reader-smoke until Plan 243 W5-1.</summary>
    public static class ExternalMcapIndexedReaderSmoke
    {
        private static int _passed;

        /// <summary>Validates an externally recorded MCAP file using McapIndexedReader.</summary>
        public static void Validate(
            string filePath,
            List<string> requiredTopics = null,
            int maxMessages = 5,
            int minMessages = 1)
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 68: External MCAP Indexed Reader Smoke ===");
            _passed = 0;

            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("External MCAP path is required.", nameof(filePath));

            var fullPath = Path.GetFullPath(filePath);
            Check(File.Exists(fullPath), "68S-1: external MCAP file exists");

            requiredTopics = requiredTopics != null && requiredTopics.Count > 0
                ? requiredTopics
                : new List<string> { "/tf", "/scene" };
            maxMessages = maxMessages > 0 ? maxMessages : 5;
            minMessages = minMessages > 0 ? minMessages : 1;

            using var indexed = McapIndexedReader.OpenRead(fullPath);
            Check(indexed.Summary != null, "68S-2: indexed reader opens the MCAP summary");
            Console.WriteLine($"MCAP: {fullPath}");
            Console.WriteLine($"Size: {new FileInfo(fullPath).Length} bytes");
            Console.WriteLine($"Channels: {indexed.Channels.Count}");
            Console.WriteLine($"Chunks: {indexed.Summary.ChunkIndexes.Count}");

            Check(indexed.Channels.Count > 0, "68S-3: summary exposes at least one channel");
            Check(indexed.Summary.ChunkIndexes.Count > 0, "68S-4: summary exposes chunk indexes");

            var latest = indexed.ReadMessages(new McapReadOptions { MaxMessages = maxMessages });
            Check(latest.Count >= minMessages, $"68S-5: latest query returns at least {minMessages} message(s)");
            Check(latest.Count <= maxMessages, $"68S-6: latest query honors MaxMessages={maxMessages}");
            CheckMessagesSorted(latest, "68S-7: latest query returns chronological messages");

            var inverted = indexed.ReadMessages(new McapReadOptions { StartTimeNs = ulong.MaxValue, EndTimeNs = 0 });
            Check(inverted.Count == 0, "68S-8: inverted time range returns empty");

            foreach (var topic in requiredTopics)
            {
                Check(indexed.Channels.Any(c => c.Topic == topic), $"68S-topic: summary contains {topic}");
                var topicMessages = indexed.ReadMessages(new McapReadOptions { Topics = new List<string> { topic }, MaxMessages = maxMessages });
                Check(topicMessages.Count >= minMessages, $"68S-topic: {topic} query returns at least {minMessages} message(s)");
                CheckMessagesSorted(topicMessages, $"68S-topic: {topic} query is chronological");
                Console.WriteLine($"Topic {topic}: {topicMessages.Count} sampled message(s)");
            }

            Console.WriteLine($"Phase 68 external MCAP smoke: {_passed} checks passed.");
        }

        private static void CheckMessagesSorted(List<McapMessage> messages, string name)
        {
            var sorted = messages
                .OrderBy(m => m.LogTime)
                .ThenBy(m => m.ChannelId)
                .ThenBy(m => m.Sequence)
                .ThenBy(m => m.PublishTime)
                .ToList();
            Check(messages.SequenceEqual(sorted), name);
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new Exception("[FAIL] " + name);
            _passed++;
            Console.WriteLine("[PASS] " + name);
        }
    }
}
