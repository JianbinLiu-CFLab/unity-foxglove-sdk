#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using ROS2;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode.Ros2ForUnity
{
    public sealed partial class NativePublisherDeliveryTests
    {
        /// <summary>
        /// Changes the motion compensation settings in Play Mode. The bridge has one publisher per topic in use,
        /// and keeps the node and the publishers that a change does not affect.
        /// </summary>
        private static IEnumerator PointCloudPublishersFollowTheSettings(
            IEnumerable<GameObject> bridges,
            FoxglovePointCloudPublisher source,
            string deskewedTopic,
            Action<string> publish)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var bridge = bridges.Select(owner => owner.GetComponent<MonoBehaviour>())
                .Single(component => component.GetType().Name == "Ros2ForUnityPackedPointCloudBridge");
            var binding = ((IDictionary)bridge.GetType().GetField("_bindings", flags).GetValue(bridge))[source.GetInstanceID()];
            object Read(string field) => binding.GetType().GetField(field, flags).GetValue(binding);
            Dictionary<string, object> Publishers()
            {
                var publishers = (IDictionary)Read("_publishers");
                return publishers.Keys.Cast<string>().ToDictionary(topic => topic, topic => publishers[topic]);
            }
            void Set(string field, object value)
                => SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), source, field, value);

            var rawTopic = source.PackedPointCloudTopic;
            var renamedTopic = deskewedTopic + "_renamed";
            var raw = Publishers()[rawTopic];
            var node = Read("_node");
            var rawOnly = new[] { rawTopic };
            var both = new[] { rawTopic, deskewedTopic };
            foreach (var (change, topics) in new (Action, string[])[]
                     {
                         (() => { }, both),
                         (() => Set("_enableMotionCompensation", false), rawOnly),
                         (() => Set("_enableMotionCompensation", true), both),
                         (() => Set("_motionCompensationOutputPolicy", PointCloudMotionCompensationOutputPolicy.RawOnly), rawOnly),
                         (() => Set("_motionCompensationOutputPolicy", PointCloudMotionCompensationOutputPolicy.RawAndDeskewedTopic), both),
                         (() => Set("_motionCompensationOutputPolicy", PointCloudMotionCompensationOutputPolicy.ReplaceOutput), rawOnly),
                         (() => Set("_motionCompensationOutputPolicy", PointCloudMotionCompensationOutputPolicy.RawAndDeskewedTopic), both),
                         (() => Set("_deskewedPackedPointCloudTopic", renamedTopic), new[] { rawTopic, renamedTopic }),
                         (() => Set("_deskewedPackedPointCloudTopic", renamedTopic + " not valid"), rawOnly),
                         (() => Set("_deskewedPackedPointCloudTopic", renamedTopic), new[] { rawTopic, renamedTopic })
                     })
            {
                var before = Publishers();
                change();
                var deadline = Time.realtimeSinceStartupAsDouble + 5;
                while (!Publishers().Keys.ToHashSet().SetEquals(topics) && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                var publishers = Publishers();
                Assert.That(publishers.Keys, Is.EquivalentTo(topics));
                Assert.That(before.Where(old => !publishers.ContainsKey(old.Key)).Select(old => old.Value),
                    Is.All.Property(nameof(IExtendedDisposable.IsDisposed)).True);

                for (var frame = 0; frame < 60; frame++)
                {
                    foreach (var topic in topics)
                        publish(topic);
                    yield return null;
                }
                Assert.That(Publishers(), Is.EquivalentTo(publishers), "Publishing replaced a publisher that was in use.");
                Assert.That(publishers[rawTopic], Is.SameAs(raw));
                Assert.That(Read("_node"), Is.SameAs(node));
            }

            // The executor holds this gate while a callback runs, and a publisher cannot be removed in that time.
            var gate = typeof(ROS2Node).GetField("spinGate", flags).GetValue(node);
            var renamed = Publishers()[renamedTopic];
            var held = new ManualResetEventSlim();
            var release = new ManualResetEventSlim();
            var holder = Task.Run(() =>
            {
                lock (gate)
                {
                    held.Set();
                    release.Wait(TimeSpan.FromSeconds(20));
                }
            });
            try
            {
                Assert.That(held.Wait(TimeSpan.FromSeconds(5)), Is.True);
                Set("_enableMotionCompensation", false);
                yield return new WaitForSecondsRealtime(1.2f);
                Assert.That(Publishers().Keys, Is.EquivalentTo(new[] { rawTopic, renamedTopic }));
                publish(rawTopic);
            }
            finally
            {
                release.Set();
                holder.Wait(TimeSpan.FromSeconds(5));
            }

            var removalDeadline = Time.realtimeSinceStartupAsDouble + 5;
            while (Publishers().Count > 1 && Time.realtimeSinceStartupAsDouble < removalDeadline)
                yield return null;
            Assert.That(Publishers(), Is.EquivalentTo(new Dictionary<string, object> { [rawTopic] = raw }));
            Assert.That(((IExtendedDisposable)renamed).IsDisposed, Is.True);
            Assert.That(Read("_node"), Is.SameAs(node));
        }
    }
}
#endif
