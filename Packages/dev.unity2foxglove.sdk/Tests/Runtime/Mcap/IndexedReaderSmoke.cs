// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Mcap
// Purpose: Manual indexed-reader smoke validation of an external MCAP file.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class IndexedReaderSmoke
    {
        internal static void RunWithRecordedMcapFile(
            string filePath,
            List<string> requiredTopics,
            int maxMessages,
            int minMessages)
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 68: External MCAP Indexed Reader Smoke ===");
            var passed = 0;

            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("External MCAP path is required.", nameof(filePath));

            var fullPath = Path.GetFullPath(filePath);
            CheckIndexedSmokeCondition(File.Exists(fullPath), "68S-1: external MCAP file exists");

            requiredTopics = requiredTopics != null && requiredTopics.Count > 0
                ? requiredTopics
                : new List<string> { "/tf", "/scene" };
            maxMessages = maxMessages > 0 ? maxMessages : 5;
            minMessages = minMessages > 0 ? minMessages : 1;

            using var indexed = McapIndexedReader.OpenRead(fullPath);
            CheckIndexedSmokeCondition(indexed.Summary != null, "68S-2: indexed reader opens the MCAP summary");
            Console.WriteLine($"MCAP: {fullPath}");
            Console.WriteLine($"Size: {new FileInfo(fullPath).Length} bytes");
            Console.WriteLine($"Channels: {indexed.Channels.Count}");
            Console.WriteLine($"Chunks: {indexed.Summary.ChunkIndexes.Count}");

            CheckIndexedSmokeCondition(indexed.Channels.Count > 0, "68S-3: summary exposes at least one channel");
            CheckIndexedSmokeCondition(indexed.Summary.ChunkIndexes.Count > 0, "68S-4: summary exposes chunk indexes");

            var latest = indexed.ReadMessages(new McapReadOptions { MaxMessages = maxMessages });
            CheckIndexedSmokeCondition(latest.Count >= minMessages,
                $"68S-5: latest query returns at least {minMessages} message(s)");
            CheckIndexedSmokeCondition(latest.Count <= maxMessages,
                $"68S-6: latest query honors MaxMessages={maxMessages}");
            CheckIndexedSmokeCondition(IndexedSmokeMessagesAreSorted(latest), "68S-7: latest query returns chronological messages");

            var inverted = indexed.ReadMessages(new McapReadOptions
            {
                StartTimeNs = ulong.MaxValue,
                EndTimeNs = 0
            });
            CheckIndexedSmokeCondition(inverted.Count == 0, "68S-8: inverted time range returns empty");

            foreach (var topic in requiredTopics)
            {
                var hasTopic = indexed.Channels.Any(channel => channel.Topic == topic);
                CheckIndexedSmokeCondition(hasTopic, $"68S-topic: summary contains {topic}");

                var topicMessages = indexed.ReadMessages(new McapReadOptions
                {
                    Topics = new List<string> { topic },
                    MaxMessages = maxMessages
                });
                CheckIndexedSmokeCondition(topicMessages.Count >= minMessages,
                    $"68S-topic: {topic} query returns at least {minMessages} message(s)");
                CheckIndexedSmokeCondition(IndexedSmokeMessagesAreSorted(topicMessages), $"68S-topic: {topic} query is chronological");
                Console.WriteLine($"Topic {topic}: {topicMessages.Count} sampled message(s)");
            }

            Console.WriteLine($"Phase 68 external MCAP smoke: {passed} checks passed.");

            void CheckIndexedSmokeCondition(bool condition, string name)
            {
                if (!condition)
                    throw new Exception("[FAIL] " + name);

                passed++;
                Console.WriteLine("[PASS] " + name);
            }
        }

        private static bool IndexedSmokeMessagesAreSorted(List<McapMessage> messages)
            => messages.SequenceEqual(messages
                .OrderBy(message => message.LogTime)
                .ThenBy(message => message.ChannelId)
                .ThenBy(message => message.Sequence)
                .ThenBy(message => message.PublishTime));
    }
}
