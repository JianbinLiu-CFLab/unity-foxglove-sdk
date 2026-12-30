// Copyright 2019-2021 Robotec.ai.
// Modifications Copyright (c) 2026 Jianbin Liu.
// Local patch: keep executor shutdown bounded and preserve nodes when the executor cannot stop cleanly.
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

using UnityEngine;
using System;
using System.Collections.Generic;
using System.Threading;
using ROS2;

namespace ROS2
{

/// <summary>
/// The principal MonoBehaviour class for handling ros2 nodes and executables.
/// Use this to create ros2 node, check ros2 status.
/// Spins and executes actions (e. g. clock, sensor publish triggers) in a dedicated thread
/// TODO: this is meant to be used as a one-of (a singleton). Enforce. However, things should work
/// anyway with more than one since the underlying library can handle multiple init and shutdown calls,
/// and does node name uniqueness check independently.
/// </summary>
[DefaultExecutionOrder(-100)]
[DisallowMultipleComponent]
public class ROS2UnityComponent : MonoBehaviour
{
    private static readonly HashSet<ROS2UnityComponent> instances = new HashSet<ROS2UnityComponent>();
    private static readonly object instancesMutex = new object();

    private ROS2ForUnity ros2forUnity;
    private List<ROS2Node> nodes;
    private List<INode> ros2csNodes; // For performance in spinning
    private List<Action> executableActions;
    private HashSet<Action> executableActionSet;
    private readonly List<ROS2Node> pendingNodeDisposals = new List<ROS2Node>();
    private readonly List<Func<bool>> pendingParticipantRemovals = new List<Func<bool>>();
    private int collectionVersion = 0;
    private int snapshotVersion = -1;
    private ROS2ExecutorSnapshot cachedSnapshot;
    private ROS2ExecutorSnapshot executingSnapshot;
    private bool nodeSnapshotInFlight = false;
    private bool initialized = false;
    private volatile bool cachedOk = false;
    private volatile bool runtimeShutdownRequested = false;
    private volatile bool shutdownRequested = false;
    private int shutdownInProgress = 0;
    private bool disposed = false;
    private ROS2ExecutorLifecycle executor;
    private int lifecycleOwnerThreadId;
    private SynchronizationContext lifecycleSynchronizationContext;
    private int shutdownDispatchScheduled;
    private object mutex = new object();

    public bool Ok()
    {
        bool needsConstruct;
        lock (mutex)
        {
            if (shutdownRequested || disposed)
                return false;

            if (initialized && cachedOk && nodes != null && ros2forUnity != null)
                return true;

            needsConstruct = ros2forUnity == null;
        }

        if (needsConstruct)
        {
            try
            {
                EnsureNotExecutorThread();
                LazyConstruct();
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }

        lock (mutex)
        {
            if (shutdownRequested || disposed || nodes == null || ros2forUnity == null)
            {
                cachedOk = false;
                return false;
            }

            if (initialized && cachedOk)
                return true;

            cachedOk = ros2forUnity.Ok();
            return cachedOk;
        }
    }

    private void LazyConstruct()
    {
        lock (mutex)
        {
            ThrowIfDisposed();
            if (runtimeShutdownRequested)
            {
                throw new ObjectDisposedException(nameof(ROS2UnityComponent));
            }

            if (ros2forUnity != null)
                return;

            int currentThreadId = Environment.CurrentManagedThreadId;
            int observedOwnerThreadId = Interlocked.CompareExchange(
                ref lifecycleOwnerThreadId,
                currentThreadId,
                0);
            int ownerThreadId = observedOwnerThreadId == 0
                ? currentThreadId
                : observedOwnerThreadId;
            if (ownerThreadId != currentThreadId)
            {
                throw new InvalidOperationException(
                    "ROS2UnityComponent lifecycle construction must run on the lifecycle owner thread.");
            }
            if (lifecycleSynchronizationContext == null)
            {
                lifecycleSynchronizationContext = SynchronizationContext.Current;
            }

            runtimeShutdownRequested = false;
            nodes = new List<ROS2Node>();
            ros2csNodes = new List<INode>();
            executableActions = new List<Action>();
            executableActionSet = new HashSet<Action>();
            executor = new ROS2ExecutorLifecycle(
                CaptureSnapshot,
                SnapshotFinished,
                OnExecutorStopped,
                ReportExecutorException,
                2,
                0.0001);

            ros2forUnity = ROS2ForUnity.AcquireContextOwner(context =>
            {
                ros2forUnity = context;
                lock (instancesMutex)
                {
                    instances.Add(this);
                }
            });
        }
    }

    public static bool StopAllExecutorsForRosShutdown()
    {
        bool allStopped = ROS2UnityCore.StopAllExecutorsForRosShutdown();
        List<ROS2UnityComponent> snapshot;
        lock (instancesMutex)
        {
            snapshot = new List<ROS2UnityComponent>(instances);
        }

        foreach (ROS2UnityComponent component in snapshot)
        {
            if (ReferenceEquals(component, null))
                continue;

            if (!component.StopForRosShutdown())
                allStopped = false;
        }

        return allStopped;
    }

    void Awake()
    {
        int currentThreadId = Environment.CurrentManagedThreadId;
        int observedOwnerThreadId = Interlocked.CompareExchange(
            ref lifecycleOwnerThreadId,
            currentThreadId,
            0);
        if (observedOwnerThreadId != 0 && observedOwnerThreadId != currentThreadId)
        {
            throw new InvalidOperationException(
                "ROS2UnityComponent lifecycle owner was established on another thread.");
        }
        lifecycleSynchronizationContext = SynchronizationContext.Current;
        ROS2ForUnity.PrewarmUnityMainThreadPaths();
    }

    void Start()
    {
        LazyConstruct();
    }

    /// <summary>
    /// Creates a node and registers it with this component's executor.
    /// </summary>
    /// <exception cref="ObjectDisposedException">A ros2cs shutdown disposed the native node before
    /// registration. The name stays available. A shutdown after registration is handled like any
    /// context shutdown of a registered node.</exception>
    public ROS2Node CreateNode(string name)
    {
        EnsureNotExecutorThread();
        LazyConstruct();

        lock (mutex)
        {
            ThrowIfDisposed();
            foreach (ROS2Node n in nodes)
            {  // Assumed to be a rare operation on rather small (<1k) list
                if (n.name == name)
                {
                    throw new InvalidOperationException("Cannot create node " + name + ". A node with this name already exists!");
                }
            }
            ROS2Node node = new ROS2Node(ros2forUnity.Generation, name);
            try
            {
                node.ThrowIfNativeNodeDisposed();
            }
            catch
            {
                // The executor has not seen the node, so release it without its spin gate.
                node.TryDispose();
                throw;
            }
            node.spinGate = executor.SpinGate;
            node.spinExecutor = executor;
            nodes.Add(node);
            ros2csNodes.Add(node.NativeNode);
            collectionVersion++;
            return node;
        }
    }

    public void RemoveNode(ROS2Node node)
    {
        TryRemoveNode(node, true);
    }

    public void DetachNode(ROS2Node node)
    {
        TryRemoveNode(node, false);
    }

    /// <returns>True if removed from execution or accepted for deferred release, false if removal failed.</returns>
    public bool TryRemoveNode(ROS2Node node, bool dispose = true)
    {
        if (dispose)
            EnsureNotExecutorThread();

        if (node == null)
        {
            return false;
        }

        int nodeIndex = -1;
        int nativeIndex = -1;
        lock (mutex)
        {
            if (nodes == null || ros2csNodes == null)
            {
                return node.IsReleasedSuccessfully;
            }

            nodeIndex = nodes.IndexOf(node);
            nativeIndex = ros2csNodes.IndexOf(node.NativeNode);
            if (dispose && !node.IsDisposed && nodeSnapshotInFlight
                && executingSnapshot != null
                && executingSnapshot.Nodes.Contains(node.NativeNode))
            {
                nodes.Remove(node);
                ros2csNodes.Remove(node.NativeNode);
                collectionVersion++;
                if (!pendingNodeDisposals.Contains(node))
                    pendingNodeDisposals.Add(node);
                return true;
            }

            if (nodeIndex < 0 && nativeIndex < 0)
            {
                return node.IsReleasedSuccessfully;
            }

            nodes.Remove(node);
            ros2csNodes.Remove(node.NativeNode);
            collectionVersion++;
        }

        if (!dispose)
        {
            return true;
        }

        NativeReleaseResult result = node.TryRelease();
        if (result != NativeReleaseResult.RetryableFailure)
        {
            return result != NativeReleaseResult.TerminalFailure;
        }

        lock (mutex)
        {
            if (nodes != null && !nodes.Contains(node))
            {
                int insertAt = Math.Min(nodeIndex < 0 ? nodes.Count : nodeIndex, nodes.Count);
                nodes.Insert(insertAt, node);
            }

            if (ros2csNodes != null && !ros2csNodes.Contains(node.NativeNode))
            {
                int insertAt = Math.Min(nativeIndex < 0 ? ros2csNodes.Count : nativeIndex, ros2csNodes.Count);
                ros2csNodes.Insert(insertAt, node.NativeNode);
            }

            collectionVersion++;
        }
        return false;
    }

    public void RemoveNode(ROS2Node node, bool dispose)
    {
        TryRemoveNode(node, dispose);
    }

    /// <summary>
    /// Works as a simple executor registration analogue. These functions will be called with each Tick()
    /// Actions need to take care of correct call resolution by checking in their body (TODO)
    /// Make sure actions are lightweight (TODO - separate out threads for spinning and executables?)
    /// Executor ticks run from a versioned snapshot outside the registration lock; after
    /// UnregisterExecutable returns, an action that was already captured may run once more.
    /// </summary>
    public void RegisterExecutable(Action executable)
    {
        LazyConstruct();

        lock (mutex)
        {
            ThrowIfDisposed();
            if (executableActionSet.Add(executable))
            {
                executableActions.Add(executable);
                collectionVersion++;
            }
        }
    }

    public void UnregisterExecutable(Action executable)
    {
        lock (mutex)
        {
            if (executableActions != null)
            {
                if (executableActionSet != null)
                {
                    executableActionSet.Remove(executable);
                }
                if (executableActions.Remove(executable))
                {
                    collectionVersion++;
                }
            }
        }
    }

    private ROS2ExecutorSnapshot CaptureSnapshot()
    {
        lock (mutex)
        {
            PruneDisposedNodesLocked();
            bool canRun = !disposed
                && ros2forUnity != null
                && nodes != null
                && executableActions != null
                && ros2csNodes != null
                && ros2forUnity.Ok();

            cachedOk = canRun;
            if (!canRun)
            {
                nodeSnapshotInFlight = false;
                executingSnapshot = null;
                return null;
            }

            if (cachedSnapshot == null || snapshotVersion != collectionVersion)
            {
                cachedSnapshot = new ROS2ExecutorSnapshot(
                    executableActions.ToArray(),
                    new List<INode>(ros2csNodes));
                snapshotVersion = collectionVersion;
            }

            executingSnapshot = cachedSnapshot;
            nodeSnapshotInFlight = cachedSnapshot.Nodes.Count > 0;
            return cachedSnapshot;
        }
    }

    private void SnapshotFinished()
    {
        lock (mutex)
        {
            nodeSnapshotInFlight = false;
            executingSnapshot = null;
            Monitor.PulseAll(mutex);
        }

        // The executor keeps running while this component is disabled and gets no Update(), so it also drives the
        // pending removals here, after SpinOnce has released the spin gate.
        RetryPendingParticipantRemovals();
    }

    private void OnExecutorStopped()
    {
        if (runtimeShutdownRequested)
        {
            ScheduleShutdownRetry();
        }
        ROS2ForUnity.RetryPendingShutdown();
    }

    private static void ReportExecutorException(Exception exception)
    {
        Debug.LogException(exception);
    }

    private void RetryPendingNodeDisposals()
    {
        List<ROS2Node> pending;
        lock (mutex)
        {
            if (pendingNodeDisposals.Count == 0)
                return;
            pending = new List<ROS2Node>(pendingNodeDisposals);
            pendingNodeDisposals.Clear();
        }

        foreach (ROS2Node node in pending)
        {
            NativeReleaseResult result;
            try
            {
                result = node.TryRelease();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                result = NativeReleaseResult.RetryableFailure;
            }

            if (result == NativeReleaseResult.RetryableFailure)
            {
                lock (mutex)
                {
                    if (!pendingNodeDisposals.Contains(node))
                        pendingNodeDisposals.Add(node);
                }
            }
        }
    }

    /// <summary>
    /// Keeps retrying a participant removal from Update() and from the executor thread until it returns true, for
    /// owners such as a disabled or destroyed Sensor that no longer get Update() themselves. Disposing the nodes also
    /// ends the removal.
    /// </summary>
    internal void DeferParticipantRemoval(Func<bool> removal)
    {
        lock (mutex)
        {
            pendingParticipantRemovals.Add(removal);
        }
    }

    private void RetryPendingParticipantRemovals()
    {
        List<Func<bool>> pending;
        lock (mutex)
        {
            if (pendingParticipantRemovals.Count == 0)
                return;
            pending = new List<Func<bool>>(pendingParticipantRemovals);
            pendingParticipantRemovals.Clear();
        }

        foreach (Func<bool> removal in pending)
        {
            bool removed;
            try
            {
                removed = removal();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                removed = false;
            }

            if (!removed)
            {
                lock (mutex)
                {
                    pendingParticipantRemovals.Add(removal);
                }
            }
        }
    }

    void Update()
    {
        if (IsLifecycleOwnerThread())
        {
            RetryPendingNodeDisposals();
            RetryPendingParticipantRemovals();
        }

        ROS2UnityCore.RetryPendingShutdownsOnCurrentThread();
        if (runtimeShutdownRequested && IsLifecycleOwnerThread())
        {
            StopForRosShutdown();
            ROS2ForUnity.RetryPendingShutdown();
            return;
        }

        if (executor == null || executor.IsRunning)
        {
            return;
        }

        StartExecutor();
    }

    private void StartExecutor()
    {
        lock (mutex)
        {
            if (initialized || executor == null || executor.IsRunning || shutdownRequested || disposed || runtimeShutdownRequested || ros2forUnity == null || nodes == null)
            {
                return;
            }

            initialized = true;
        }

        try
        {
            executor.Start();
        }
        catch
        {
            lock (mutex)
            {
                initialized = false;
                cachedOk = false;
            }
            throw;
        }
    }

    private bool StopForRosShutdown()
    {
        if (!IsLifecycleOwnerThread())
        {
            MarkRuntimeShutdownPendingExecutor();
            return false;
        }

        lock (mutex)
        {
            if (disposed)
                return true;
        }

        bool executorStopped = StopExecutor();
        if (!executorStopped)
        {
            MarkRuntimeShutdownPendingExecutor();
            Debug.LogError(
                "ROS2UnityComponent executor is still active during ROS shutdown; " +
                "native ownership remains active.");
            return false;
        }

        if (!DisposeNodes())
        {
            MarkRuntimeShutdownPendingExecutor();
            Debug.LogError(
                "ROS2UnityComponent could not dispose every node during ROS shutdown; " +
                "native ownership remains active for retry.");
            return false;
        }

        ROS2ForUnity instance;
        if (!TryDetachRuntimeState(true, out instance))
            return false;

        if (instance != null)
            instance.DestroyROS2ForUnity();
        return true;
    }

    private void MarkRuntimeShutdown()
    {
        lock (mutex)
        {
            ros2forUnity = null;
            cachedOk = false;
            runtimeShutdownRequested = true;
        }
    }

    private void MarkRuntimeShutdownPendingExecutor()
    {
        shutdownRequested = true;
        runtimeShutdownRequested = true;
        cachedOk = false;
        ScheduleShutdownRetry();
    }

    private void ScheduleShutdownRetry()
    {
        SynchronizationContext context = Volatile.Read(ref lifecycleSynchronizationContext);
        if (context == null || Interlocked.Exchange(ref shutdownDispatchScheduled, 1) != 0)
        {
            return;
        }

        try
        {
            context.Post(_ =>
            {
                Volatile.Write(ref shutdownDispatchScheduled, 0);
                if (IsLifecycleOwnerThread())
                {
                    if (runtimeShutdownRequested)
                        StopForRosShutdown();
                    ROS2ForUnity.RetryPendingShutdown();
                }
            }, null);
        }
        catch
        {
            Volatile.Write(ref shutdownDispatchScheduled, 0);
        }
    }

    private bool StopExecutor()
    {
        if (executor == null)
        {
            lock (mutex)
            {
                initialized = false;
                cachedOk = false;
            }
            return true;
        }

        if (executor.IsExecutorThread)
        {
            Debug.LogError(
                "ROS2UnityComponent cannot stop or dispose from its executor thread.");
            return false;
        }

        if (!executor.Stop())
        {
            Debug.LogWarning("ROS2UnityComponent executor thread did not stop within 2 seconds");
            return false;
        }

        lock (mutex)
        {
            initialized = false;
            cachedOk = false;
        }
        return true;
    }

    private bool DisposeNodes()
    {
        var nodesToDispose = new List<ROS2Node>();
        lock (mutex)
        {
            if (nodes != null)
                nodesToDispose.AddRange(nodes);
            foreach (ROS2Node pending in pendingNodeDisposals)
            {
                if (!nodesToDispose.Contains(pending))
                    nodesToDispose.Add(pending);
            }
        }

        bool allDisposed = true;
        foreach (ROS2Node node in nodesToDispose)
        {
            var nativeNode = node.NativeNode;
            NativeReleaseResult result;
            try
            {
                result = node.TryRelease();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                result = NativeReleaseResult.RetryableFailure;
            }

            if (result == NativeReleaseResult.RetryableFailure)
            {
                allDisposed = false;
                continue;
            }

            lock (mutex)
            {
                if (nodes != null)
                    nodes.Remove(node);
                if (ros2csNodes != null)
                    ros2csNodes.Remove(nativeNode);
                pendingNodeDisposals.Remove(node);
                collectionVersion++;
            }
        }

        lock (mutex)
            return allDisposed && pendingNodeDisposals.Count == 0;
    }

    private void Shutdown()
    {
        EnsureNotExecutorThread();
        if (Interlocked.CompareExchange(ref shutdownInProgress, 1, 0) != 0)
        {
            return;
        }

        try
        {
            lock (mutex)
            {
                if (disposed)
                {
                    return;
                }

                shutdownRequested = true;
                cachedOk = false;
            }

            bool executorStopped = StopExecutor();
            if (!executorStopped)
            {
                MarkRuntimeShutdownPendingExecutor();
                Debug.LogError(
                    "ROS2UnityComponent executor thread timed out during shutdown; " +
                    "native ownership remains active until the executor stops.");
                QuarantineNodesAfterExecutorTimeout();
                return;
            }

            if (!DisposeNodes())
            {
                MarkRuntimeShutdownPendingExecutor();
                Debug.LogError(
                    "ROS2UnityComponent could not dispose every node; native ownership remains active for retry.");
                return;
            }

            ROS2ForUnity instance = null;
            if (!TryDetachRuntimeState(executorStopped, out instance))
            {
                return;
            }

            if (instance != null)
            {
                instance.DestroyROS2ForUnity();
            }
        }
        finally
        {
            Volatile.Write(ref shutdownInProgress, 0);
        }
    }

    private bool TryDetachRuntimeState(bool executorStopped, out ROS2ForUnity instance)
    {
        instance = null;
        if (!executorStopped)
        {
            Debug.LogError("ROS2UnityComponent executor is still active; native ownership remains active.");
            return false;
        }

        lock (mutex)
        {
            if (disposed)
            {
                return false;
            }

            disposed = true;
            shutdownRequested = true;
            initialized = false;
            cachedOk = false;
            instance = ros2forUnity;
            ros2forUnity = null;
            executableActions = null;
            executableActionSet = null;
            nodes = null;
            ros2csNodes = null;
            cachedSnapshot = null;
            executingSnapshot = null;
            ROS2ExecutorLifecycle lifecycle = executor;
            executor = null;
            nodeSnapshotInFlight = false;
            collectionVersion++;
            snapshotVersion = -1;
            if (lifecycle != null)
            {
                lifecycle.DisposeLifecycle();
            }

        }

        lock (instancesMutex)
        {
            instances.Remove(this);
        }

        return true;
    }

    private void ThrowIfDisposed()
    {
        if (shutdownRequested || disposed)
        {
            throw new ObjectDisposedException(nameof(ROS2UnityComponent));
        }
    }

    private bool IsLifecycleOwnerThread()
    {
        int ownerThread = Volatile.Read(ref lifecycleOwnerThreadId);
        return ownerThread != 0
            && Environment.CurrentManagedThreadId == ownerThread
            && (executor == null || executor.IsLifecycleOwnerThread);
    }

    private void EnsureNotExecutorThread()
    {
        int currentThreadId = Environment.CurrentManagedThreadId;
        int observedOwnerThreadId = Interlocked.CompareExchange(
            ref lifecycleOwnerThreadId,
            currentThreadId,
            0);
        int ownerThread = observedOwnerThreadId == 0
            ? currentThreadId
            : observedOwnerThreadId;
        if (ownerThread != currentThreadId
            || (executor != null && executor.IsExecutorThread))
        {
            throw new InvalidOperationException(
                "ROS2UnityComponent lifecycle operations must be requested from the lifecycle owner thread.");
        }
    }

    private void QuarantineNodesAfterExecutorTimeout()
    {
        if (!Monitor.TryEnter(mutex, TimeSpan.FromMilliseconds(250)))
        {
            Debug.LogError("ROS2UnityComponent could not acquire node lock after executor timeout; nodes remain quarantined by the stuck executor.");
            return;
        }

        try
        {
            cachedOk = false;
        }
        finally
        {
            Monitor.Exit(mutex);
        }
    }

    private void PruneDisposedNodesLocked()
    {
        if (nodes == null || ros2csNodes == null)
        {
            return;
        }

        for (int index = nodes.Count - 1; index >= 0; index--)
        {
            ROS2Node candidate = nodes[index];
            if (!candidate.IsDisposed)
            {
                continue;
            }

            nodes.RemoveAt(index);
            if (index < ros2csNodes.Count && ReferenceEquals(ros2csNodes[index], candidate.NativeNode))
            {
                ros2csNodes.RemoveAt(index);
            }
            else
            {
                ros2csNodes.Remove(candidate.NativeNode);
            }
            collectionVersion++;
        }
    }

    void OnApplicationQuit()
    {
        Shutdown();
    }

    void OnDestroy()
    {
        if (disposed)
        {
            return;
        }

        Shutdown();
    }
}

}  // namespace ROS2
