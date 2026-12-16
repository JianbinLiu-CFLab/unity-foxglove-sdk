// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Unity.FoxgloveSDK.Rerun.PlayModeTests
{
    public sealed class EndpointSceneLifetimeTests
    {
        [UnityTest]
        public IEnumerator SceneUnloadRetiresAllRecordingGenerations()
        {
            var name = Guid.NewGuid().ToString("N");
            var root = Path.Combine(Application.temporaryCachePath, name);
            Directory.CreateDirectory(root);
            var scene = SceneManager.CreateScene(name);
            var host = new GameObject("Scene lifetime host");
            host.SetActive(false);
            SceneManager.MoveGameObjectToScene(host, scene);
            var provider = host.AddComponent<RerunTransportProvider>();
            var manager = host.AddComponent<FoxgloveManager>();
            typeof(FoxgloveManager).GetField("_foxgloveOutputEnabled",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(manager, false);
            provider.ConfigureFileOnly("scene", Path.Combine(root, "sensor.rrd"), shutdownTimeoutMilliseconds: 5000);
            manager.ConfigureFoxRunTransports(new[] { provider.Id.Value }, false, null);
            const int generations = 12;
            var retired = new List<IRerunProviderDiagnosticsSource>();
            ulong previous = 0;
            try
            {
                for (int index = 0; index < generations; index++)
                {
                    host.SetActive(true);
                    yield return null;
                    Assert.That(manager.IsRunning, Is.False);
                    var snapshot = manager.ActiveFoxRunTransportSession;
                    Assert.That(snapshot.TryGetPublishTransport(provider.Id, out var session), Is.True);
                    var source = (IRerunProviderDiagnosticsSource)session;
                    Assert.That(source.OutputDiagnostics.SessionGeneration, Is.GreaterThan(previous));
                    previous = source.OutputDiagnostics.SessionGeneration;
                    var request = new FoxRunOrdinaryPayloadRequest("scene", "/sample", "double", 12d,
                        100UL + (ulong)index, 1, FoxRunDeliveryPolicy.ProviderDefault);
                    Assert.That(manager.PublishOrdinaryTransports(in request).Accepted, Is.EqualTo(1));
                    retired.Add(source);
                    if (index == generations - 1)
                        yield return SceneManager.UnloadSceneAsync(scene);
                    else
                        host.SetActive(false);
                    var file = source.OutputDiagnostics.File;
                    Assert.That(file.IsRunning || file.IsFaulted || file.StopTimedOut, Is.False, file.LastError);
                    Assert.That(file.QueueDepth, Is.Zero);
                    Assert.That(file.Written, Is.EqualTo(1));
                    Assert.That(file.Dropped, Is.Zero);
                }
                Assert.That(scene.isLoaded, Is.False);
                var recordings = Directory.GetFiles(root, "*.rrd");
                Assert.That(recordings.Length, Is.EqualTo(generations));
                foreach (var path in recordings)
                {
                    using var check = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
                    Assert.That(check.Length, Is.Positive);
                }
                foreach (var prior in retired)
                    Assert.That(prior.OutputDiagnostics.File.IsRunning, Is.False);
            }
            finally
            {
                if (host != null)
                {
                    host.SetActive(false);
                    UnityEngine.Object.Destroy(host);
                }
                if (scene.IsValid() && scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
                Directory.Delete(root, true);
            }
        }
    }
}
