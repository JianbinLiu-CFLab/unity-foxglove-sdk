// Copyright 2019-2021 Robotec.ai.
// Modifications Copyright (c) 2026 Jianbin Liu.
//
// Fork modifications:
// - Added disposal-safe node facade helpers and timestamp update support for sensor utilities.
// - Centralized node liveness checks through WithLiveNode() before delegating to ros2cs.
// - Preserved compatibility overloads for existing generic remove-call sites.
// - Rejected native nodes disposed during creation before the owning executor publishes them.
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using System;
using System.Threading;
using UnityEngine;

namespace ROS2
{

/// <summary>
/// A class representing a ros2 node. Multiple nodes can be used. Node can be removed by GC when not used anymore,
/// but will also be removed properly with Ros2cs Shutdown, which ROS2 for Unity performs on application quit
/// The node should be constructed through ROS2UnityComponent class, which also handles spinning
/// </summary>
public class ROS2Node : IDisposable
{
    private const string DefaultNodeName = "unity_ros2_node"; // Fallback only; callers creating multiple nodes should pass unique names.

    internal INode node;
    internal INode NativeNode { get; }
    /// <summary>
    /// ROS clock owned by this node and disposed together with it.
    /// </summary>
    public ROS2Clock clock { get; private set; }

    /// <summary>
    /// ROS node name used when the underlying ros2cs node was created.
    /// </summary>
    public string name { get; }
    private readonly object mutex = new object();
    /// <summary>Spin gate of the executor that spins this node; the executor sets it before publishing the node.</summary>
    internal object spinGate;
    /// <summary>Executor lifecycle that tracks spin-gate timeouts shared by nodes on <see cref="spinGate"/>.</summary>
    internal ROS2ExecutorLifecycle spinExecutor;
    private static readonly TimeSpan SpinGateTimeout = TimeSpan.FromMilliseconds(250);
    private readonly int ownerThreadId;
    private readonly ROS2ForUnity.ContextGeneration contextGeneration;
    private volatile bool disposed;
    private bool disposing;
    private Exception releaseFailure;

    /// <summary>
    /// Returns whether this facade has disposed its underlying ros2cs node.
    /// </summary>
    internal bool IsDisposed
    {
        get
        {
            lock (mutex)
            {
                return disposed;
            }
        }
    }

    internal bool IsReleasedSuccessfully
    {
        get
        {
            lock (mutex)
            {
                return disposed && releaseFailure == null;
            }
        }
    }

    // Use ROS2UnityComponent to create a node
    internal ROS2Node(ROS2ForUnity.ContextGeneration generation, string unityROS2NodeName = DefaultNodeName)
    {
        ownerThreadId = Environment.CurrentManagedThreadId;
        contextGeneration = generation;
        name = unityROS2NodeName;
        node = Ros2cs.CreateNode(name);
        if (node.IsDisposed)
        {
            throw new ObjectDisposedException(nameof(ROS2Node), $"ROS2 node '{name}' was disposed during creation.");
        }
        NativeNode = node;
        clock = new ROS2Clock();
    }

    /// <summary>
    /// Throws when the native node was disposed after the constructor check, for example by a
    /// Ros2cs.Shutdown on another thread while the clock was created.
    /// </summary>
    /// <remarks>
    /// The owning executor calls this as the last step before it publishes the node, while its
    /// registration lock is held. ros2cs offers no way to hold a node alive, so a Shutdown can still
    /// dispose the native node after this check. That case is a normal context shutdown of a
    /// published node: facade calls fail, and removing the node through its owner releases the
    /// facade and reports the native outcome recorded by the shutdown.
    /// </remarks>
    internal void ThrowIfNativeNodeDisposed()
    {
        lock (mutex)
        {
            if (disposed || disposing || node == null || node.IsDisposed)
            {
                throw new ObjectDisposedException(
                    nameof(ROS2Node),
                    $"ROS2 node '{name}' was disposed during creation.");
            }
        }
    }

    private void ThrowIfUninitializedLocked(string callContext)
    {
        if (disposed || disposing || node == null || !Ros2cs.Ok())
        {
            throw new InvalidOperationException("Ros2 For Unity is not initialized, can't " + callContext);
        }
    }

    /// <summary>
    /// Runs an entity or node removal outside the owning executor's SpinOnce, because rcl_wait may still use its handles.
    /// Calls during the same executor spin share one SpinGateTimeout deadline; once that deadline expires, later
    /// attempts during the same spin return false immediately without touching the entity, and the caller keeps
    /// ownership for a retry.
    /// </summary>
    private bool WithSpinGate(Func<bool> action)
    {
        if (spinGate == null)
            return action();

        if (!Monitor.TryEnter(spinGate, 0))
        {
            ROS2ExecutorLifecycle executor = spinExecutor;
            if (executor == null)
            {
                if (!Monitor.TryEnter(spinGate, SpinGateTimeout))
                    return false;
            }
            else
            {
                TimeSpan remaining = executor.GetRemainingSpinGateWait(SpinGateTimeout);
                if (remaining <= TimeSpan.Zero || !Monitor.TryEnter(spinGate, remaining))
                    return false;
            }
        }

        try
        {
            return action();
        }
        finally
        {
            Monitor.Exit(spinGate);
        }
    }

    // Hold the mutex through the native action so Dispose cannot retire the
    // captured node until the caller has finished using it.
    private TResult WithLiveNode<TResult>(string callContext, Func<INode, TResult> action)
    {
        lock (mutex)
        {
            ThrowIfUninitializedLocked(callContext);
            return action(node);
        }
    }

    /// <summary>
    /// Create a publisher with QoS suitable for sensor data
    /// </summary>
    /// <returns>The publisher</returns>
    /// <param name="topicName">topic that will be used for publishing</param>
    public Publisher<T> CreateSensorPublisher<T>(string topicName) where T : Message, new()
    {
        // ros2cs copies QoS settings during publisher creation; this temporary profile only configures that call.
        using (QualityOfServiceProfile sensorProfile = new QualityOfServiceProfile(QosPresetProfile.SENSOR_DATA))
        {
            return CreatePublisher<T>(topicName, sensorProfile);
        }
    }

    /// <summary>
    /// Create a publisher with indicated QoS.
    /// </summary>
    /// <returns>The publisher</returns>
    /// <param name="topicName">topic that will be used for publishing</param>
    /// <param name="qos">QoS for publishing. If no QoS is selected, it will default to reliable, keep 10 last</param>
    public Publisher<T> CreatePublisher<T>(string topicName, QualityOfServiceProfile qos = null) where T : Message, new()
    {
        if (qos != null)
        {
            return WithLiveNode("create publisher", liveNode => liveNode.CreatePublisher<T>(topicName, qos));
        }

        using (QualityOfServiceProfile defaultQos = new QualityOfServiceProfile(QosPresetProfile.DEFAULT))
        {
            // ros2cs CreatePublisher expects an explicit QoS profile; the default profile is copied during creation.
            return WithLiveNode("create publisher", liveNode => liveNode.CreatePublisher<T>(topicName, defaultQos));
        }
    }

    /// <summary>
    /// Create a subscription
    /// </summary>
    /// <returns>The subscription</returns>
    /// <param name="topicName">topic to subscribe to</param>
    /// <param name="qos">QoS for subscription. If no QoS is selected, it will default to reliable, keep 10 last</param>
    public Subscription<T> CreateSubscription<T>(string topicName, Action<T> callback,
        QualityOfServiceProfile qos = null) where T : Message, new()
    {
        if (qos != null)
        {
            return WithLiveNode("create subscription", liveNode => liveNode.CreateSubscription<T>(topicName, callback, qos));
        }

        using (QualityOfServiceProfile defaultQos = new QualityOfServiceProfile(QosPresetProfile.DEFAULT))
        {
            // ros2cs CreateSubscription expects an explicit QoS profile; the default profile is copied during creation.
            return WithLiveNode("create subscription", liveNode => liveNode.CreateSubscription<T>(topicName, callback, defaultQos));
        }
    }


    /// <summary>
    /// Remove existing subscription (returned earlier with CreateSubscription)
    /// </summary>
    /// <returns>The whether subscription was found (e. g. false if removed earlier elsewhere) </returns>
    /// <param name="subscription">subscrition to remove, returned from CreateSubscription</param>
    public bool RemoveSubscription(ISubscriptionBase subscription)
    {
        if (disposed)
            return false;

        return WithSpinGate(() => WithLiveNode("remove subscription", liveNode => liveNode.RemoveSubscription(subscription)));
    }

    /// <summary>
    /// Backward-compatibility overload; <typeparamref name="T"/> is unused and delegates to the non-generic overload.
    /// </summary>
    public bool RemoveSubscription<T>(ISubscriptionBase subscription)
    {
        return RemoveSubscription(subscription);
    }

    /// <summary>
    /// Remove existing publisher
    /// </summary>
    /// <returns>The whether publisher was found (e. g. false if removed earlier elsewhere) </returns>
    /// <param name="publisher">publisher to remove, returned from CreatePublisher or CreateSensorPublisher</param>
    public bool RemovePublisher(IPublisherBase publisher)
    {
        if (disposed)
            return false;

        return WithSpinGate(() => WithLiveNode("remove publisher", liveNode => liveNode.RemovePublisher(publisher)));
    }

    /// <summary>
    /// Backward-compatibility overload; <typeparamref name="T"/> is unused and delegates to the non-generic overload.
    /// </summary>
    public bool RemovePublisher<T>(IPublisherBase publisher)
    {
        return RemovePublisher(publisher);
    }

    /// <inheritdoc cref="INode.CreateService"/>
    public Service<I, O> CreateService<I, O>(string topic, Func<I, O> callback, QualityOfServiceProfile qos = null)
        where I : Message, new()
        where O : Message, new()
    {
        return WithLiveNode("create service", liveNode => liveNode.CreateService<I, O>(topic, callback, qos));
    }

    /// <inheritdoc cref="INode.RemoveService"/>
    public bool RemoveService(IServiceBase service)
    {
        if (disposed)
            return false;

        return WithSpinGate(() => WithLiveNode("remove service", liveNode => liveNode.RemoveService(service)));
    }

    /// <inheritdoc cref="INode.CreateClient"/>
    public Client<I, O> CreateClient<I, O>(string topic, QualityOfServiceProfile qos = null)
        where I : Message, new()
        where O : Message, new()
    {
        return WithLiveNode("create client", liveNode => liveNode.CreateClient<I, O>(topic, qos));
    }

    /// <inheritdoc cref="INode.RemoveClient"/>
    public bool RemoveClient(IClientBase client)
    {
        if (disposed)
            return false;

        return WithSpinGate(() => WithLiveNode("remove client", liveNode => liveNode.RemoveClient(client)));
    }

    /// <summary>
    /// Attempts to release the underlying ros2cs node and this node's owned ROS clock.
    /// </summary>
    public bool TryDispose()
    {
        NativeReleaseResult result = TryRelease();
        return result == NativeReleaseResult.Succeeded || result == NativeReleaseResult.AlreadyReleased;
    }

    internal NativeReleaseResult TryRelease()
    {
        if (Environment.CurrentManagedThreadId != ownerThreadId)
            return NativeReleaseResult.RetryableFailure;

        INode nodeToDispose;
        ROS2Clock clockToDispose;
        lock (mutex)
        {
            if (disposed)
                return releaseFailure == null ? NativeReleaseResult.AlreadyReleased : NativeReleaseResult.TerminalFailure;

            if (disposing)
                return NativeReleaseResult.RetryableFailure;

            disposing = true;
            nodeToDispose = node;
            clockToDispose = clock;
        }

        try
        {
            NativeReleaseResult result = NativeReleaseResult.Succeeded;
            Exception error = null;
            try
            {
                if (nodeToDispose != null && !WithSpinGate(() =>
                    {
                        result = Ros2cs.TryRemoveNode(nodeToDispose, out error);
                        return true;
                    }))
                {
                    return NativeReleaseResult.RetryableFailure;
                }
            }
            catch (Exception exception)
            {
                result = NativeReleaseResult.TerminalFailure;
                error = exception;
            }

            if (result == NativeReleaseResult.RetryableFailure)
            {
                return result;
            }

            try
            {
                clockToDispose?.Dispose();
            }
            catch (Exception exception)
            {
                result = NativeReleaseResult.TerminalFailure;
                error = error == null ? exception : new AggregateException(error, exception);
            }

            if (result == NativeReleaseResult.TerminalFailure)
            {
                error = error ?? new InvalidOperationException("Native release failed for ROS2 node '" + name + "'.");
                ROS2ForUnity.RecordTerminalNodeRelease(contextGeneration, error);
            }

            lock (mutex)
            {
                node = null;
                clock = null;
                releaseFailure = error;
                disposed = true;
            }
            return result;
        }
        finally
        {
            lock (mutex)
            {
                disposing = false;
            }
        }
    }

    public void Dispose()
    {
        if (Environment.CurrentManagedThreadId != ownerThreadId)
        {
            throw new InvalidOperationException(
                "ROS2Node disposal must be requested from its lifecycle owner thread; use TryDispose on that thread.");
        }

        if (disposed)
        {
            return;
        }

        NativeReleaseResult result = TryRelease();
        if (result == NativeReleaseResult.RetryableFailure)
        {
            throw new InvalidOperationException(
                "ROS2Node disposal remains pending and can be retried on its lifecycle owner thread.");
        }
        if (result == NativeReleaseResult.TerminalFailure)
        {
            throw new InvalidOperationException("ROS2Node disposal failed.", releaseFailure);
        }
    }

    /// <summary>
    /// Attempts to stamp a header message with current ROS time.
    /// Returns false without throwing if the node or clock has already been disposed.
    /// </summary>
    internal bool TryUpdateROSTimestamp(ref MessageWithHeader message)
    {
        if (disposed)
        {
            return false;
        }

        ROS2Clock clockToUse = null;
        lock (mutex)
        {
            if (disposed || clock == null)
            {
                return false;
            }

            clockToUse = clock;
        }

        try
        {
            clockToUse.UpdateROSTimestamp(ref message);
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}

}  // namespace ROS2
