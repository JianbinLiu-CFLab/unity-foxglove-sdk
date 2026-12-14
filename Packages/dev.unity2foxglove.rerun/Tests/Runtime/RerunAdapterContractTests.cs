// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.Core;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun.Tests
{
    public sealed class RerunAdapterContractTests
    {
        [Test]
        public void MapTopicNormalizesSlashBoundaries()
        {
            Assert.That(
                RerunEntityPathMapper.MapTopic("/cmd/velocity/"),
                Is.EqualTo("telemetry/cmd/velocity"));
        }

        [Test]
        public void MapTopicRejectsRootOnlyTopic()
        {
            Assert.Throws<ArgumentException>(
                () => RerunEntityPathMapper.MapTopic("///"));
        }

        [Test]
        public void TimelineBuilderRejectsUnsignedOverflow()
        {
            Assert.That(
                RerunTimelineBuilder.TryBuild(
                    ulong.MaxValue,
                    0,
                    out _,
                    out _),
                Is.False);
        }

        [Test]
        public void StatusReportsOneObservedPublishContractWhenReady()
        {
            var session = CreateSession(1, "status-ready");
            try
            {
                var status = session.CaptureStatus(
                    FoxRunTransportCapabilities.Publish);
                Assert.That(status.Publish.Selected, Is.True);
                Assert.That(status.Publish.State, Is.EqualTo(
                    FoxRunTransportObservedState.Ready));
                Assert.That(status.Publish.ObservedContractCount, Is.EqualTo(1));
                Assert.That(status.Publish.ReadyContractCount, Is.EqualTo(1));
                Assert.That(status.Publish.FailedContractCount, Is.EqualTo(0));
            }
            finally
            {
                var path = session.RecordingPath;
                session.Dispose();
                DeleteRecording(path);
            }
        }

        [Test]
        public void StatusReportsFailedContractWhenOutputInitializationFails()
        {
            var session = new RerunTransportSession(
                1,
                string.Empty,
                Path.Combine(
                    Path.GetTempPath(),
                    "unity2foxglove-rerun-status-failed.rrd"),
                16,
                1,
                5000);
            try
            {
                var status = session.CaptureStatus(
                    FoxRunTransportCapabilities.Publish);
                Assert.That(status.Publish.State, Is.EqualTo(
                    FoxRunTransportObservedState.Failed));
                Assert.That(status.Publish.ObservedContractCount, Is.EqualTo(1));
                Assert.That(status.Publish.ReadyContractCount, Is.EqualTo(0));
                Assert.That(status.Publish.FailedContractCount, Is.EqualTo(1));
            }
            finally
            {
                var path = session.RecordingPath;
                session.Dispose();
                DeleteRecording(path);
            }
        }

        [Test]
        public void StatusReportsStoppedAndUnselectedDirectionsAfterDispose()
        {
            var session = CreateSession(1, "status-stopped");
            var path = session.RecordingPath;
            session.Dispose();
            try
            {
                var stopped = session.CaptureStatus(
                    FoxRunTransportCapabilities.Publish);
                Assert.That(stopped.Publish.State, Is.EqualTo(
                    FoxRunTransportObservedState.Stopped));
                Assert.That(stopped.Publish.ObservedContractCount, Is.EqualTo(1));
                Assert.That(stopped.Publish.ReadyContractCount, Is.EqualTo(0));
                Assert.That(stopped.Publish.FailedContractCount, Is.EqualTo(0));

                var unselected = session.CaptureStatus((FoxRunTransportCapabilities)0);
                Assert.That(unselected.Publish.Selected, Is.False);
                Assert.That(unselected.Subscribe.Selected, Is.False);
            }
            finally
            {
                DeleteRecording(path);
            }
        }

        [Test]
        public void ProviderRejectsSessionWhenOutputInitializationFails()
        {
            var gameObject = new GameObject("RerunTransportProviderTest");
            try
            {
                var provider = gameObject.AddComponent<RerunTransportProvider>();
                typeof(RerunTransportProvider)
                    .GetField("_applicationId", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(provider, string.Empty);
                Assert.That(
                    provider.TryCaptureSession(1, out var session, out var reason),
                    Is.False);
                Assert.That(session, Is.Null);
                Assert.That(reason, Is.Not.Empty);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void RestartUsesAUniqueRecordingPathAndPreservesThePreviousFile()
        {
            var configuredPath = Path.Combine(
                Path.GetTempPath(),
                "unity2foxglove-rerun-restart.rrd");
            var first = new RerunTransportSession(
                1,
                "restart",
                configuredPath,
                16,
                1,
                5000);
            var firstPath = first.RecordingPath;
            first.Dispose();
            var second = new RerunTransportSession(
                2,
                "restart",
                configuredPath,
                16,
                1,
                5000);
            var secondPath = second.RecordingPath;
            try
            {
                Assert.That(secondPath, Is.Not.EqualTo(firstPath));
                Assert.That(File.Exists(firstPath), Is.True);
                Assert.That(File.Exists(secondPath), Is.True);
            }
            finally
            {
                second.Dispose();
                DeleteRecording(firstPath);
                DeleteRecording(secondPath);
            }
        }

        private static RerunTransportSession CreateSession(
            ulong generation,
            string applicationId)
        {
            return new RerunTransportSession(
                generation,
                applicationId,
                Path.Combine(
                    Path.GetTempPath(),
                    "unity2foxglove-rerun-status.rrd"),
                16,
                1,
                5000);
        }

        private static void DeleteRecording(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                File.Delete(path);
        }
    }
}
