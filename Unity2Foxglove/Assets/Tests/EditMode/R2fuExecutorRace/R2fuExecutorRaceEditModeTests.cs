// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Purpose: Remove subscriptions while the real ROS2UnityCore executor spins and require the Editor to survive.

using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using ROS2;

namespace Unity2Foxglove.Tests.EditMode.Ros2ForUnity
{
    /// <summary>Drives the real R2FU core executor while the test thread removes subscriptions.</summary>
    public sealed class R2fuExecutorRaceEditModeTests
    {
        [TestCase(false)]
        [TestCase(true)]
        [Category("R2fuExecutorRace")]
        public void ExecutorSnapshotsRemainStableUntilRegistrationsChange(bool componentOwner)
        {
            if (componentOwner)
            {
                var host = new UnityEngine.GameObject("r2fu-snapshot-contract");
                var component = host.AddComponent<ROS2UnityComponent>();
                try
                {
                    Assert.That(component.Ok(), Is.True);
                    VerifyRegisteredSnapshots(component, component.RegisterExecutable, component.UnregisterExecutable,
                        component.CreateNode, component.RemoveNode);
                }
                finally
                {
                    try
                    {
                        typeof(ROS2UnityComponent).GetMethod("OnDestroy",
                            BindingFlags.NonPublic | BindingFlags.Instance).Invoke(component, null);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(host);
                    }
                }
            }
            else
            {
                using (var core = new ROS2UnityCore())
                    VerifyRegisteredSnapshots(core, core.RegisterExecutable, core.UnregisterExecutable,
                        core.CreateNode, core.RemoveNode);
            }
        }

        private static void VerifyRegisteredSnapshots(object owner, Action<Action> register, Action<Action> unregister,
            Func<string, ROS2Node> createNode, Action<ROS2Node> removeNode)
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var capture = owner.GetType().GetMethod("CaptureSnapshot", flags);
            var initial = capture.Invoke(owner, null);
            var actions = initial.GetType().GetField("Actions", flags);
            Action action = () => { };
            register(action);
            var registered = capture.Invoke(owner, null);
            register(action);
            Assert.That(capture.Invoke(owner, null), Is.SameAs(registered));
            Assert.That(actions.GetValue(initial), Is.Empty);
            Assert.That(actions.GetValue(registered), Is.EqualTo(new[] { action }));
            unregister(action);
            var removed = capture.Invoke(owner, null);
            Assert.That(actions.GetValue(removed), Is.Empty);
            Assert.That(actions.GetValue(registered), Is.EqualTo(new[] { action }));
            Assert.That(capture.Invoke(owner, null), Is.SameAs(removed));

            var nodes = initial.GetType().GetField("Nodes", flags);
            var node = createNode("u2f_snapshot_" + Process.GetCurrentProcess().Id);
            var nativeNode = typeof(ROS2Node).GetProperty("NativeNode", flags).GetValue(node);
            var withNode = capture.Invoke(owner, null);
            Assert.That(nodes.GetValue(removed), Is.Empty);
            Assert.That(nodes.GetValue(withNode), Is.EqualTo(new[] { nativeNode }));
            Assert.That(capture.Invoke(owner, null), Is.SameAs(withNode));
            removeNode(node);
            var withoutNode = capture.Invoke(owner, null);
            Assert.That(nodes.GetValue(withoutNode), Is.Empty);
            Assert.That(nodes.GetValue(withNode), Is.EqualTo(new[] { nativeNode }));
            Assert.That(capture.Invoke(owner, null), Is.SameAs(withoutNode));
        }

        private const int Iterations = 2000;

        [Test]
        [Category("R2fuExecutorRace")]
        public void ServiceSendsEachFreshResponseAndDisposesItAfterSending()
        {
            var id = Process.GetCurrentProcess().Id;
            var serviceName = "/u2f_response_ownership_" + id;
            using (var core = new ROS2UnityCore())
            {
                var node = core.CreateNode("u2f_service_owner_" + id);
                example_interfaces.srv.AddTwoInts_Response latest = null;
                node.CreateService<example_interfaces.srv.AddTwoInts_Request, example_interfaces.srv.AddTwoInts_Response>(
                    serviceName, request =>
                    {
                        var response = new example_interfaces.srv.AddTwoInts_Response { Sum = request.A + request.B };
                        Interlocked.Exchange(ref latest, response);
                        return response;
                    });
                var client = node.CreateClient<example_interfaces.srv.AddTwoInts_Request, example_interfaces.srv.AddTwoInts_Response>(serviceName);
                var timeout = TimeSpan.FromSeconds(10);
                Assert.That(client.TryWaitForService(timeout), Is.True);
                example_interfaces.srv.AddTwoInts_Response previous = null;
                for (var i = 1; i <= 2; i++)
                {
                    using (var request = new example_interfaces.srv.AddTwoInts_Request { A = 40, B = i })
                    {
                        var result = client.CallAsync(request);
                        Assert.That(result.Wait(timeout), Is.True);
                        using (var received = result.Result)
                            Assert.That(received.Sum, Is.EqualTo(40L + i));
                    }
                    var sent = Volatile.Read(ref latest);
                    Assert.That(sent, Is.Not.Null);
                    Assert.That(sent, Is.Not.SameAs(previous));
                    Assert.That(SpinWait.SpinUntil(() => sent.IsDisposed, timeout), Is.True);
                    previous = sent;
                }
            }
        }

        [Test]
        [Category("R2fuExecutorRace")]
        public void RemovingSubscriptionsWhileCoreExecutorSpinsKeepsTheProcessAlive()
        {
            var id = Process.GetCurrentProcess().Id;
            using (var core = new ROS2UnityCore())
            {
                Assert.That(core.Ok(), Is.True, "R2FU runtime did not initialize.");
                var node = core.CreateNode("u2f_r2fu_race_core_" + id);
                var topic = "/u2f_test/r2fu_race_core_" + id;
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
                core.RemoveNode(node);
                Assert.That(Volatile.Read(ref received), Is.GreaterThan(0), "No callback ran, so the executor did not spin.");
            }
        }

        [Test]
        [Category("R2fuExecutorRace")]
        public void RemovalWhileACallbackBlocksTheExecutorFailsBoundedAndCanBeRetried()
        {
            var id = Process.GetCurrentProcess().Id;
            using (var core = new ROS2UnityCore())
            using (var entered = new ManualResetEventSlim(false))
            using (var release = new ManualResetEventSlim(false))
            {
                Assert.That(core.Ok(), Is.True, "R2FU runtime did not initialize.");
                var node = core.CreateNode("u2f_r2fu_blocked_core_" + id);
                var blockingTopic = "/u2f_test/r2fu_blocked_core_" + id;
                var publisher = node.CreatePublisher<std_msgs.msg.String>(blockingTopic);
                var blocked = 0;
                var blocking = node.CreateSubscription<std_msgs.msg.String>(blockingTopic, _ =>
                {
                    if (Interlocked.Exchange(ref blocked, 1) != 0)
                        return;
                    entered.Set();
                    release.Wait(TimeSpan.FromSeconds(10));
                });
                var other = node.CreateSubscription<std_msgs.msg.String>(blockingTopic + "_other", _ => { });
                try
                {
                    var clock = Stopwatch.StartNew();
                    while (!entered.IsSet && clock.Elapsed < TimeSpan.FromSeconds(5))
                    {
                        using (var message = new std_msgs.msg.String { Data = "block" })
                            publisher.Publish(message);
                        entered.Wait(20);
                    }
                    Assert.That(entered.IsSet, Is.True, "The blocking callback never ran.");

                    var attempt = Task.Run(() => node.RemoveSubscription(other));
                    var finished = attempt.Wait(TimeSpan.FromSeconds(5));
                    release.Set();
                    Assert.That(finished, Is.True, "Removal waited without bound while a callback held the executor.");
                    Assert.That(attempt.Result, Is.False, "Removal reported success while the executor still held the spin gate.");
                }
                finally
                {
                    release.Set();
                }

                var removed = false;
                var retry = Stopwatch.StartNew();
                while (!removed && retry.Elapsed < TimeSpan.FromSeconds(5))
                    removed = node.RemoveSubscription(other);
                Assert.That(removed, Is.True, "The retained subscription could not be removed after the callback returned.");

                node.RemoveSubscription(blocking);
                node.RemovePublisher(publisher);
                core.RemoveNode(node);
            }
        }
    }
}
