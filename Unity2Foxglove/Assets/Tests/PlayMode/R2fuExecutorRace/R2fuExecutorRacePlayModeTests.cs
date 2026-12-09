// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Purpose: Remove subscriptions while the real ROS2UnityComponent executor spins and require the player loop to survive.

using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using ROS2;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity2Foxglove.Tests.PlayMode.Ros2ForUnity
{
    /// <summary>Drives the real R2FU component executor, which the native bridges use, while the main thread removes subscriptions.</summary>
    public sealed class R2fuExecutorRacePlayModeTests
    {
        private const int Iterations = 10000;

        [Test]
        [Category("R2fuPackagedTypesupport")]
        public void SelectedFoxRunAddOnCreatesEndpointsInPlayMode()
        {
            var envelopeType = System.Type.GetType(
                "unity2foxglove_foxrun_interfaces_v1.msg.Phase181State48D288ED82F1Envelope, unity2foxglove_foxrun_interfaces_v1_assembly");
            var expectedRmw = System.Environment.GetEnvironmentVariable("U2F_R2FU_TEST_RMW");
            if (envelopeType == null && string.IsNullOrEmpty(expectedRmw))
                Assert.Ignore("No generated FoxRun add-on is selected.");
            Assert.That(envelopeType, Is.Not.Null);

            using (var core = new ROS2UnityCore())
            {
                Assert.That(core.Ok(), Is.True);
                var node = core.CreateNode("u2f_foxrun_playmode");
                var open = typeof(R2fuExecutorRacePlayModeTests).GetMethod(
                    nameof(OpenSelectedFoxRunEndpoints), BindingFlags.NonPublic | BindingFlags.Static);
                open.MakeGenericMethod(envelopeType).Invoke(null, new object[] { node });
                var rmw = Ros2cs.GetRMWImplementation();
                if (!string.IsNullOrEmpty(expectedRmw))
                    Assert.That(rmw, Is.EqualTo(expectedRmw));
                TestContext.Progress.WriteLine("Opened selected FoxRun publisher and subscription in PlayMode with " + rmw);
            }
        }

        private static void OpenSelectedFoxRunEndpoints<T>(ROS2Node node) where T : Message, new()
        {
            const string topic = "/u2f_foxrun_playmode";
            var publisher = node.CreatePublisher<T>(topic);
            var subscription = node.CreateSubscription<T>(topic, _ => { });
            Assert.That(publisher.IsDisposed || subscription.IsDisposed, Is.False);
        }

        [UnityTest]
        [Category("R2fuExecutorRace")]
        public IEnumerator RemovingSubscriptionsWhileComponentExecutorSpinsKeepsTheProcessAlive()
        {
            var id = Process.GetCurrentProcess().Id;
            var host = new GameObject("u2f-r2fu-race");
            var previousTimeScale = Time.timeScale;
            try
            {
                Time.timeScale = 0;
                var component = host.AddComponent<ROS2UnityComponent>();
                int ticks = 0;
                System.Action tick = () => Interlocked.Increment(ref ticks);
                component.RegisterExecutable(tick);
                var startup = Stopwatch.StartNew();
                while (Volatile.Read(ref ticks) == 0 && startup.Elapsed.TotalSeconds < 10)
                    yield return null;
                component.UnregisterExecutable(tick);
                Assert.That(Volatile.Read(ref ticks), Is.GreaterThan(0), "Executor did not start while game time was paused.");
                Assert.That(component.Ok(), Is.True, "R2FU runtime did not initialize.");

                var node = component.CreateNode("u2f_r2fu_race_component_" + id);
                var topic = "/u2f_test/r2fu_race_component_" + id;
                var publisher = node.CreatePublisher<std_msgs.msg.String>(topic);
                var received = 0;
                for (var i = 0; i < Iterations; i++)
                {
                    var subscription = node.CreateSubscription<std_msgs.msg.String>(
                        topic,
                        _ => Interlocked.Increment(ref received));
                    using (var message = new std_msgs.msg.String { Data = "r2fu-race-" + i })
                        publisher.Publish(message);
                    Thread.Sleep(i % 3);
                    Assert.That(node.RemoveSubscription(subscription), Is.True, "Subscription removal failed at iteration " + i + ".");
                }

                node.RemovePublisher(publisher);
                component.RemoveNode(node);
                Assert.That(Volatile.Read(ref received), Is.GreaterThan(0), "No callback ran, so the executor did not spin.");
            }
            finally
            {
                Time.timeScale = previousTimeScale;
                Object.Destroy(host);
            }

            yield return null;
        }
    }
}
