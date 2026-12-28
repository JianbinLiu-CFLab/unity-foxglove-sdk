// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Purpose: Remove and dispose nodes while the real ROS2UnityCore executor spins and require the Editor to survive.

using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using ROS2;

namespace Unity2Foxglove.Tests.EditMode.Ros2ForUnity
{
    /// <summary>Drives the real R2FU core executor while the test thread destroys nodes that it is spinning.</summary>
    public sealed class R2fuNodeDisposalRaceEditModeTests
    {
        private const int Iterations = 200;
        private const double WidenedSpinTimeoutSeconds = 0.05;

        [Test]
        [Category("R2fuExecutorRace")]
        public void ExecutorCannotDisposeItsOwnerOrNodes()
        {
            using (var core = new ROS2UnityCore())
            using (var attempted = new ManualResetEventSlim(false))
            {
                var node = core.CreateNode("u2f_executor_ownership_" + Process.GetCurrentProcess().Id);
                Exception failure = null;
                Action callback = () =>
                {
                    if (attempted.IsSet)
                        return;
                    try
                    {
                        Assert.Throws<InvalidOperationException>(() => core.Dispose());
                        Assert.Throws<InvalidOperationException>(() => core.TryRemoveNode(node));
                        Assert.Throws<InvalidOperationException>(() => node.Dispose());
                        Assert.That(node.TryDispose(), Is.False);
                    }
                    catch (Exception error)
                    {
                        failure = error;
                    }
                    finally
                    {
                        attempted.Set();
                    }
                };
                core.RegisterExecutable(callback);
                try
                {
                    Assert.That(attempted.Wait(TimeSpan.FromSeconds(10)), Is.True);
                }
                finally
                {
                    core.UnregisterExecutable(callback);
                }
                Assert.That(failure, Is.Null);
                Assert.That(core.Ok(), Is.True);
                var publisher = node.CreatePublisher<std_msgs.msg.String>("/u2f_executor_ownership_probe");
                Assert.That(node.RemovePublisher(publisher), Is.True);
                Assert.That(core.TryRemoveNode(node), Is.True);
            }
        }

        [Test]
        [Category("R2fuExecutorRace")]
        public void RemovingNodesWhileCoreExecutorSpinsKeepsTheProcessAlive()
        {
            RunNodeChurn(
                (core, node, i) => Assert.That(SpinWait.SpinUntil(() => core.TryRemoveNode(node), TimeSpan.FromSeconds(3)),
                    Is.True, "Node removal did not complete at iteration " + i + "."));
        }

        [Test]
        [Category("R2fuExecutorRace")]
        public void DisposingNodesWhileCoreExecutorSpinsKeepsTheProcessAlive()
        {
            var ownerThread = Environment.CurrentManagedThreadId;
            RunNodeChurn((core, node, i) =>
            {
                DisposeWhenTheExecutorIsFree(node, ownerThread);
                Assert.That(core.TryRemoveNode(node), Is.True, "Disposed node was not released at iteration " + i + ".");
            });
        }

        [Test]
        [Category("R2fuExecutorRace")]
        public void NodeRemovalWhileACallbackBlocksTheExecutorFailsBoundedAndCanBeRetried()
        {
            var id = Process.GetCurrentProcess().Id;
            using (var core = new ROS2UnityCore())
            using (var release = new ManualResetEventSlim(false))
            {
                Assert.That(core.Ok(), Is.True, "R2FU runtime did not initialize.");
                var blockingNode = core.CreateNode("u2f_r2fu_node_block_" + id);
                var topic = "/u2f_test/r2fu_node_block_" + id;
                var target = core.CreateNode("u2f_r2fu_node_target_" + id);
                target.CreateSubscription<std_msgs.msg.String>(topic + "_target", _ => { });
                IPublisher<std_msgs.msg.String> publisher = null;
                try
                {
                    publisher = BlockExecutor(blockingNode, topic, release);
                    var attempt = Stopwatch.StartNew();
                    var removed = core.TryRemoveNode(target);
                    var elapsed = attempt.Elapsed;
                    release.Set();
                    Assert.That(elapsed, Is.LessThan(TimeSpan.FromSeconds(5)), "Node removal waited without bound while a callback held the executor.");
                    Assert.That(removed, Is.False, "Node removal reported success while the executor still held the spin gate.");
                }
                finally
                {
                    release.Set();
                }

                var probe = target.CreatePublisher<std_msgs.msg.String>(topic + "_probe");
                Assert.That(
                    SpinWait.SpinUntil(() => target.RemovePublisher(probe), TimeSpan.FromSeconds(5)),
                    Is.True,
                    "The node lost native ownership after a failed removal.");

                var retried = false;
                var retry = Stopwatch.StartNew();
                while (!retried && retry.Elapsed < TimeSpan.FromSeconds(5))
                    retried = core.TryRemoveNode(target);
                Assert.That(retried, Is.True, "The retained node could not be removed after the callback returned.");
                Assert.That(core.TryRemoveNode(target), Is.True, "Repeated removal of a disposed node did not stay idempotent.");

                blockingNode.RemovePublisher(publisher);
                core.RemoveNode(blockingNode);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        [Category("R2fuExecutorRace")]
        public void RepeatedRemovalsDuringOneBlockedSpinWaitOnlyOnce(bool componentOwner)
        {
            if (!componentOwner)
            {
                using (var core = new ROS2UnityCore())
                    VerifyRemovalsShareOneWait(core.CreateNode, core.RemoveNode);
                return;
            }

            var host = new UnityEngine.GameObject("r2fu-blocked-removal");
            var component = host.AddComponent<ROS2UnityComponent>();
            void Send(string message) => typeof(ROS2UnityComponent)
                .GetMethod(message, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(component, null);
            try
            {
                Assert.That(component.Ok(), Is.True, "R2FU runtime did not initialize.");
                Send("Update"); // Unity does not send it here in Edit Mode, and the component starts its executor in it.
                VerifyRemovalsShareOneWait(component.CreateNode, component.RemoveNode);
            }
            finally
            {
                try
                {
                    Send("OnDestroy");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(host);
                }
            }
        }

        /// <summary>
        /// An owner that retries a removal every frame must lose the bounded wait once per blocked spin, not once per frame.
        /// </summary>
        private static void VerifyRemovalsShareOneWait(Func<string, ROS2Node> createNode, Action<ROS2Node> removeNode)
        {
            const int attempts = 8;
            var id = Process.GetCurrentProcess().Id;
            using (var release = new ManualResetEventSlim(false))
            {
                var blockingNode = createNode("u2f_r2fu_shared_wait_block_" + id);
                var target = createNode("u2f_r2fu_shared_wait_target_" + id);
                var topic = "/u2f_test/r2fu_shared_wait_" + id;
                var publisher = target.CreatePublisher<std_msgs.msg.String>(topic + "_target");
                try
                {
                    BlockExecutor(blockingNode, topic, release);
                    var clock = Stopwatch.StartNew();
                    for (var i = 0; i < attempts; i++)
                        Assert.That(target.RemovePublisher(publisher), Is.False, "Removal " + i + " succeeded while the executor held the spin gate.");
                    Assert.That(clock.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)),
                        attempts + " removals during one blocked spin did not share one wait.");
                }
                finally
                {
                    release.Set();
                }

                Assert.That(SpinWait.SpinUntil(() => target.RemovePublisher(publisher), TimeSpan.FromSeconds(5)), Is.True,
                    "The retained publisher could not be removed after the callback returned.");
                removeNode(target);
                removeNode(blockingNode);
            }
        }

        /// <summary>Holds the executor of the node inside a subscription callback until release is set, at most ten seconds.</summary>
        private static IPublisher<std_msgs.msg.String> BlockExecutor(ROS2Node node, string topic, ManualResetEventSlim release)
        {
            var entered = 0;
            var publisher = node.CreatePublisher<std_msgs.msg.String>(topic);
            node.CreateSubscription<std_msgs.msg.String>(topic, _ =>
            {
                if (Interlocked.Exchange(ref entered, 1) == 0)
                    release.Wait(TimeSpan.FromSeconds(10));
            });
            var clock = Stopwatch.StartNew();
            while (Volatile.Read(ref entered) == 0 && clock.Elapsed < TimeSpan.FromSeconds(5))
            {
                using (var message = new std_msgs.msg.String { Data = "block" })
                    publisher.Publish(message);
                Thread.Sleep(20);
            }
            Assert.That(Volatile.Read(ref entered), Is.EqualTo(1), "The blocking callback never ran.");
            return publisher;
        }

        /// <summary>
        /// Dispose waits only a short time for the executor and can then be repeated, here for three seconds. Every other
        /// failure is passed on at once: a failed native release, which has an inner exception and which the next Dispose
        /// would hide, and a call from another thread than the owner's.
        /// </summary>
        private static void DisposeWhenTheExecutorIsFree(ROS2Node node, int ownerThread)
        {
            var clock = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    node.Dispose();
                    return;
                }
                catch (InvalidOperationException pending) when (pending.InnerException == null
                    && Environment.CurrentManagedThreadId == ownerThread && clock.Elapsed < TimeSpan.FromSeconds(3))
                {
                }
            }
        }

        private static void RunNodeChurn(Action<ROS2UnityCore, ROS2Node, int> destroy)
        {
            var id = Process.GetCurrentProcess().Id;
            using (var core = new ROS2UnityCore())
            {
                Assert.That(core.Ok(), Is.True, "R2FU runtime did not initialize.");
                const BindingFlags privateField = BindingFlags.Instance | BindingFlags.NonPublic;
                var executor = typeof(ROS2UnityCore).GetField("executor", privateField)?.GetValue(core);
                Assert.That(executor, Is.Not.Null, "The core has no active executor.");
                var spinTimeout = executor.GetType().GetField("spinTimeout", privateField);
                Assert.That(spinTimeout, Is.Not.Null, "The executor's spin timeout was not found.");
                spinTimeout.SetValue(executor, WidenedSpinTimeoutSeconds);
                var host = core.CreateNode("u2f_r2fu_node_churn_host_" + id);
                var topic = "/u2f_test/r2fu_node_churn_" + id;
                var publisher = host.CreatePublisher<std_msgs.msg.String>(topic);
                var received = 0;
                host.CreateSubscription<std_msgs.msg.String>(topic, _ => Interlocked.Increment(ref received));
                var clock = Stopwatch.StartNew();
                while (Volatile.Read(ref received) == 0 && clock.Elapsed < TimeSpan.FromSeconds(5))
                {
                    using (var message = new std_msgs.msg.String { Data = "r2fu-node-race-live" })
                        publisher.Publish(message);
                    Thread.Sleep(20);
                }
                Assert.That(Volatile.Read(ref received), Is.GreaterThan(0), "No callback ran, so the executor did not spin.");

                for (var i = 0; i < Iterations; i++)
                {
                    var node = core.CreateNode("u2f_r2fu_node_churn_" + id + "_" + i);
                    node.CreateSubscription<std_msgs.msg.String>(topic + "_silent", _ => { });
                    Thread.Sleep(5);
                    destroy(core, node, i);
                }

                host.RemovePublisher(publisher);
                core.RemoveNode(host);
            }
        }
    }
}
