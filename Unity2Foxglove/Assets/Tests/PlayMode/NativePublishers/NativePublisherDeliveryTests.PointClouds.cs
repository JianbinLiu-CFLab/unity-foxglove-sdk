#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Concurrent;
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
        /// and keeps the node and the publishers that a change does not affect. After each change a subscriber gets
        /// new frames on exactly these topics, and the ROS graph has no publisher for the others.
        /// </summary>
        private static IEnumerator PointCloudPublishersFollowTheSettings(
            IEnumerable<GameObject> bridges,
            FoxglovePointCloudPublisher source,
            string deskewedTopic,
            ROS2Node subscriber,
            Action<string, int> publish)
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

            var allTopics = new[] { rawTopic, deskewedTopic, renamedTopic };
            var received = new ConcurrentDictionary<string, int>();
            using (var sensorQos = new QualityOfServiceProfile(QosPresetProfile.SENSOR_DATA))
            {
                foreach (var topic in allTopics)
                {
                    subscriber.CreateSubscription<sensor_msgs.msg.PointCloud2>(
                        topic, message => received[topic] = message.Header.Stamp.Sec, sensorQos);
                }
            }
            var graph = (INode)typeof(ROS2Node).GetField("node", flags).GetValue(subscriber);
            var second = 1_800_000_000;
            IEnumerator NewFramesArriveOnlyOn(string[] topics)
            {
                second++;
                string[] Arrived() => allTopics.Where(topic => received.TryGetValue(topic, out var last) && last == second).ToArray();
                string[] Published() => allTopics.Where(topic => graph.CountPublishers(topic) > 0).ToArray();
                var deadline = Time.realtimeSinceStartupAsDouble + 10;
                for (var frame = 0;
                     frame < 60 || ((!Arrived().SequenceEqual(topics) || !Published().SequenceEqual(topics))
                         && Time.realtimeSinceStartupAsDouble < deadline);
                     frame++)
                {
                    foreach (var topic in topics)
                        publish(topic, second);
                    yield return null;
                }
                Assert.That(Arrived(), Is.EqualTo(topics), "Topics that delivered a new frame after the change.");
                Assert.That(Published(), Is.EqualTo(topics), "Topics that have a publisher in the ROS graph after the change.");
            }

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

                var frames = NewFramesArriveOnlyOn(topics);
                while (frames.MoveNext())
                    yield return frames.Current;
                Assert.That(Publishers(), Is.EquivalentTo(publishers), "Publishing replaced a publisher that was in use.");
                Assert.That(publishers[rawTopic], Is.SameAs(raw));
                Assert.That(Read("_node"), Is.SameAs(node));
            }

            // The executor holds this gate while a callback runs. A change of the settings must not wait for it.
            var gate = typeof(ROS2Node).GetField("spinGate", flags).GetValue(node);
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
                var scanSeconds = new List<double>();
                for (var change = 0; change < 3; change++)
                {
                    Set("_enableMotionCompensation", true);
                    PrepareNativeBridge(bridge.gameObject);
                    var unused = Publishers()[renamedTopic];
                    Set("_enableMotionCompensation", false);
                    var start = Time.realtimeSinceStartupAsDouble;
                    PrepareNativeBridge(bridge.gameObject);
                    scanSeconds.Add(Time.realtimeSinceStartupAsDouble - start);
                    Assert.That(Publishers(), Is.EquivalentTo(new Dictionary<string, object> { [rawTopic] = raw }));
                    Assert.That(((IExtendedDisposable)unused).IsDisposed, Is.True);
                }
                // The shortest one, because the computer can delay a single scan. Waiting for the gate takes 0.25 s each time.
                Assert.That(scanSeconds.Min(), Is.LessThan(0.2));
            }
            finally
            {
                release.Set();
                holder.Wait(TimeSpan.FromSeconds(5));
            }

            // The node of ros2cs keeps a reference to a disposed publisher until it is removed there.
            var ros2csNode = typeof(ROS2Node).GetField("node", flags).GetValue(node);
            int PublishersOfTheNode()
                => ((ICollection<IPublisherBase>)ros2csNode.GetType().GetField("publishers", flags).GetValue(ros2csNode)).Count;
            for (var change = 0; change < 200; change++)
            {
                Set("_enableMotionCompensation", change % 2 == 0);
                PrepareNativeBridge(bridge.gameObject);
            }
            var forgetDeadline = Time.realtimeSinceStartupAsDouble + 5;
            while (PublishersOfTheNode() > 2 && Time.realtimeSinceStartupAsDouble < forgetDeadline)
                yield return null;
            Assert.That(PublishersOfTheNode(), Is.EqualTo(2), "The node should have only the raw topic and /tf.");

            // While a node is being released, it throws instead of removing a publisher. A release can fail, so the next scan tries again.
            bool RemovalEnds() => ((Task)Read("_forgetPublishers")).Wait(TimeSpan.FromSeconds(5));
            var releasing = typeof(ROS2Node).GetField("disposing", flags);
            Set("_enableMotionCompensation", true);
            PrepareNativeBridge(bridge.gameObject);
            Assert.That(RemovalEnds(), Is.True);
            releasing.SetValue(node, true);
            try
            {
                Set("_enableMotionCompensation", false);
                PrepareNativeBridge(bridge.gameObject);
                Assert.That(RemovalEnds(), Is.True);
                Assert.That(PublishersOfTheNode(), Is.EqualTo(3), "The node removed a publisher while it was being released.");
            }
            finally
            {
                releasing.SetValue(node, false);
            }
            PrepareNativeBridge(bridge.gameObject);
            Assert.That(RemovalEnds(), Is.True);
            Assert.That(PublishersOfTheNode(), Is.EqualTo(2));

            foreach (var topics in new[] { rawOnly, new[] { rawTopic, renamedTopic } })
            {
                Set("_enableMotionCompensation", topics.Length > 1);
                PrepareNativeBridge(bridge.gameObject);
                var frames = NewFramesArriveOnlyOn(topics);
                while (frames.MoveNext())
                    yield return frames.Current;
            }
            Assert.That(Publishers()[rawTopic], Is.SameAs(raw));
            Assert.That(Read("_node"), Is.SameAs(node));
        }
    }
}
#endif
