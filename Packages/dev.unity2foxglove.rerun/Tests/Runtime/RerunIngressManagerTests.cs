// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Reflection;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Imu;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun.Tests
{
    public sealed class RerunIngressManagerTests
    {
        [Test]
        public void WebSocketDisabledManagerOwnsIngressUntilProviderDisableOrShutdown()
        {
            var host = new GameObject("RerunIngress");
            var manager = host.AddComponent<FoxgloveManager>();
            var provider = host.AddComponent<RerunTransportProvider>();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            string path = null;
            try
            {
                typeof(FoxgloveManager).GetField("_foxgloveOutputEnabled", flags).SetValue(manager, false);
                provider.ConfigureFileOnly("ros", Path.Combine(Path.GetTempPath(), "ingress.rrd"));
                manager.ConfigureFoxRunTransports(new[] { provider.Id.Value }, false, null);
                manager.StartServer();
                Assert.That(manager.IsRunning, Is.False);
                var snapshot = manager.ActiveFoxRunTransportSession;
                Assert.That(snapshot, Is.Not.Null);
                Assert.That(snapshot.PublishTransportIds, Is.EquivalentTo(new[] { provider.Id }));
                Assert.That(snapshot.TryGetPublishTransport(provider.Id, out var transport), Is.True);
                var session = (RerunTransportSession)transport;
                path = session.RecordingPath;
                var router = new FoxRunIngressRouter(new FoxRunTransportId("ros2.native"),
                    new FoxRunTransportId("unity2foxglove.r2fu"));
                var imu = new ImuNativeFrame(55, "robot", System.Numerics.Vector3.UnitX,
                    System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity, false, true, false);
                Assert.That(router.Publish(snapshot, "/imu", imu).AllAccepted, Is.True, router.LastError);
                provider.enabled = false;
                Assert.That(router.Publish(snapshot, "/imu", imu).AnyAccepted, Is.False);
                typeof(FoxgloveManager).GetMethod("OnDisable", flags).Invoke(manager, null);
                Assert.That(manager.ActiveFoxRunTransportSession, Is.Null);
                Assert.That(router.Publish(snapshot, "/imu", imu).Matched, Is.Zero);
                Assert.That(session.Diagnostics.Written, Is.EqualTo(3));
            }
            finally
            {
                Object.DestroyImmediate(host);
                if (path != null)
                    File.Delete(path);
            }
        }
    }
}
