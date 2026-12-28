// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Migrated Phase184 behavior evidence on the ROS-free Provider model.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Keeps the five historical Phase184 selections executable after the
    /// Phase186 breaking boundary. ROS-specific continuity is certified by
    /// the optional Provider packages; this core validation now exercises the
    /// equivalent open Provider contracts.
    /// </summary>
    public static partial class TerunProfileModelValidation
    {
        private static void VerifyPortableDeliveryAxes()
        {
            var systemDefault =
                new TerunDeliveryPolicy(
                    TerunDeliveryReliability.SystemDefault,
                    TerunDeliveryDurability.SystemDefault,
                    TerunDeliveryHistory.SystemDefault,
                    0);
            var keepAll =
                new TerunDeliveryPolicy(
                    TerunDeliveryReliability.BestEffort,
                    TerunDeliveryDurability.TransientLocal,
                    TerunDeliveryHistory.KeepAll,
                    0);
            Check(
                systemDefault.History
                    == TerunDeliveryHistory.SystemDefault
                && keepAll.History
                    == TerunDeliveryHistory.KeepAll
                && keepAll.Durability
                    == TerunDeliveryDurability.TransientLocal,
                "Behavioral 184C-3: SystemDefault and KeepAll remain real transport-neutral values");
            Check(
                TerunDeliveryPolicy.ProviderDefault.Reliability
                    == TerunDeliveryReliability.ProviderDefault
                && TerunDeliveryPolicy.ProviderDefault.Durability
                    == TerunDeliveryDurability.ProviderDefault
                && TerunDeliveryPolicy.ProviderDefault.History
                    == TerunDeliveryHistory.ProviderDefault
                && TerunDeliveryPolicy.ProviderDefault.Depth == 0,
                "Behavioral 184C-4: omission remains a distinct ProviderDefault policy");
        }

        private static void VerifyProviderOriginScoping()
        {
            var bus = new TerunTopicBus();
            var contract = Contract(
                "/phase184/provider-origin",
                TerunTopicWriterPolicy.SingleWriter);
            var providerA = 0;
            var providerB = 0;
            bus.SubscribeResult<int>(
                contract.Topic,
                "provider.a",
                _ =>
                {
                    providerA++;
                    return true;
                });
            bus.SubscribeResult<int>(
                contract.Topic,
                "provider.b",
                _ =>
                {
                    providerB++;
                    return true;
                });
            var payload = 42;
            var first = bus.PublishToResultSubscribers(
                contract,
                184UL,
                in payload,
                "provider.a",
                sequence: 7);
            var second = bus.PublishToResultSubscribers(
                contract,
                185UL,
                in payload,
                "provider.b",
                sequence: 8);

            Check(
                first.AllSucceeded
                && second.AllSucceeded
                && providerA == 1
                && providerB == 1,
                "Behavioral 184D-1: result-bearing Provider routes receive only their exact origin");
        }

        private static void VerifyObserverIsolation()
        {
            var bus = new TerunTopicBus();
            var contract = Contract(
                "/phase184/observer",
                TerunTopicWriterPolicy.SingleWriter);
            var observerCalls = 0;
            var targetCalls = 0;
            bus.Subscribe<int>(
                contract.Topic,
                _ =>
                {
                    observerCalls++;
                    throw new InvalidOperationException(
                        "observer failure");
                });
            bus.SubscribeResult<int>(
                contract.Topic,
                "provider.target",
                _ =>
                {
                    targetCalls++;
                    return true;
                });
            var payload = 1;
            bus.PublishToObservers(
                contract,
                1UL,
                in payload,
                "local");
            var result = bus.PublishToResultSubscribers(
                contract,
                1UL,
                in payload,
                "provider.target");

            Check(
                observerCalls == 1
                && targetCalls == 1
                && result.AllSucceeded,
                "Behavioral 184D-2: observer faults cannot change a selected Provider verdict");
        }

        private static void VerifyWriterOwnership()
        {
            var bus = new TerunTopicBus();
            var single = Contract(
                "/phase184/single-writer",
                TerunTopicWriterPolicy.SingleWriter);
            var multi = Contract(
                "/phase184/multi-writer",
                TerunTopicWriterPolicy.MultiWriter);
            var first = bus.Register(single, "writer.a");
            var rejected = bus.Register(single, "writer.b");
            var multiA = bus.Register(multi, "writer.a");
            var multiB = bus.Register(multi, "writer.b");
            Check(
                first.Accepted
                && !rejected.Accepted
                && multiA.Accepted
                && multiB.Accepted
                && bus.IsRegistered(multi, "writer.a")
                && bus.IsRegistered(multi, "writer.b"),
                "Behavioral 184D-3: single-writer ownership rejects collisions while identical multi-writer contracts coexist");
        }

        private static void VerifyBoundedStreamBehavior()
        {
            var defaults = new TerunStreamOptions();
            Check(
                defaults.Capacity == 1024
                && defaults.MaxInputHz == 1000d
                && defaults.MaxBatch == 128
                && defaults.Overflow
                    == TerunStreamOverflowPolicy.DropOldest
                && typeof(TerunStream<int>)
                    .GetProperty("Latest") == null,
                "Structural 184E-1: stream defaults are finite and expose no racy raw Latest reference");

            long ticks = 0;
            var disposed = new List<int>();
            using var stream =
                new TerunStream<int>(
                    new TerunStreamOptions(
                        2,
                        10d,
                        2,
                        TerunStreamOverflowPolicy.DropOldest),
                    () => ticks,
                    timestampFrequency: 100);

            Check(
                stream.TryAdmitInput(),
                "Behavioral 184E-2: the first stream input is admitted");
            Check(
                !stream.TryAdmitInput(),
                "Behavioral 184E-3: an immediate duplicate arrival is rate-limited");
            ticks = 10;
            Check(
                stream.TryAdmitInput(),
                "Behavioral 184E-4: the next admission boundary is accepted");
            stream.TryEnqueueOwnedAfterAdmission(1, disposed.Add);
            stream.TryEnqueueOwnedAfterAdmission(2, disposed.Add);
            ticks = 20;
            var boundaryAdmitted = stream.TryAdmitInput();
            stream.TryEnqueueOwnedAfterAdmission(3, disposed.Add);

            Check(
                boundaryAdmitted
                && disposed.SequenceEqual(new[] { 1 })
                && stream.Count == 2
                && stream.Stats.DroppedOldest == 1
                && stream.Stats.RateDropped == 1
                && stream.Stats.HighWater == 2,
                "Behavioral 184E-5: DropOldest stays bounded with monotonic diagnostics");
            Check(
                stream.TryTakeLatest(out var latest)
                && latest.Value == 3,
                "Behavioral 184E-6: TryTakeLatest transfers ownership of the newest sample");
            latest.Dispose();
            latest.Dispose();
            Check(
                disposed.SequenceEqual(new[] { 1, 2, 3 })
                && stream.Count == 0
                && stream.Stats.Cleared == 1
                && stream.Stats.Taken == 1,
                "Behavioral 184E-7: displaced, cleared, and leased values dispose exactly once");
        }

        private static void
            VerifyNoPackageTestOrSampleArtifactDirectories()
        {
            var repoRoot =
                TestRepoRootLocator.FindRepoRoot()
                ?? throw new DirectoryNotFoundException(
                    "Could not locate repository root.");
            var violations = new List<string>();
            foreach (var package in Directory.EnumerateDirectories(
                         Path.Combine(repoRoot, "Packages"),
                         "dev.*",
                         SearchOption.TopDirectoryOnly))
            {
                foreach (var relative in new[]
                         {
                             "Tests",
                             "Samples~"
                         })
                {
                    var root = Path.Combine(package, relative);
                    if (!Directory.Exists(root))
                        continue;
                    foreach (var directory in
                             Directory.EnumerateDirectories(
                                 root,
                                 "*",
                                 SearchOption.AllDirectories))
                    {
                        if (ForbiddenArtifactDirectories.Contains(
                                Path.GetFileName(directory)))
                        {
                            violations.Add(
                                Path.GetRelativePath(
                                        repoRoot,
                                        directory)
                                    .Replace(
                                        Path.DirectorySeparatorChar,
                                        '/'));
                        }
                    }
                }
            }

            Check(
                violations.Count == 0,
                "Structural 184E-8: maintained package tests and samples contain no build/cache directories"
                + (violations.Count == 0
                    ? string.Empty
                    : ": "
                      + string.Join(
                          "; ",
                          violations.Take(12))));
        }

        private static HashSet<string> PublicPropertyNames(
            Type type)
            => type.GetProperties(
                    BindingFlags.Instance
                    | BindingFlags.Public)
                .Where(
                    property =>
                        property.DeclaringType == type)
                .Select(property => property.Name)
                .ToHashSet(StringComparer.Ordinal);

        private static TerunTopicContract Contract(
            string topic,
            TerunTopicWriterPolicy writerPolicy)
            => new(
                topic,
                "Demo.Value",
                "json",
                "int32",
                "demo-value-v1",
                TerunTopicVisibility.Exported,
                writerPolicy);

        private static bool Throws<TException>(
            Action action)
            where TException : Exception
        {
            try
            {
                action();
                return false;
            }
            catch (TException)
            {
                return true;
            }
        }

        private static void Begin(string name)
        {
            Console.WriteLine("\n--- " + name + " ---");
            _passed = 0;
        }

        private static void End(string name)
            => Console.WriteLine(
                name
                + ": "
                + _passed
                + " checks passed.\n");

        private static void Check(
            bool condition,
            string label)
        {
            if (!condition)
                throw new InvalidOperationException(
                    "[FAIL] " + label);
            Console.WriteLine("[PASS] " + label);
            _passed++;
        }
    }
}
