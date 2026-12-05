// Copyright 2019-2021 Robotec.ai.
// Modifications Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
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

namespace ROS2
{

/// <summary>
/// Historical abstract MonoBehaviour base class for ROS2-enabled sensors.
/// </summary>
/// <remarks>
/// Despite the I-prefix this is not a C# interface; derive from it instead of implementing it.
/// The name is preserved for Unity serialization and downstream script compatibility.
/// </remarks>
public abstract class ISensor : MonoBehaviour
{
    /// <summary>
    /// Default sensor frequency in Hz used by inspector-created sensors.
    /// </summary>
    private const double DefaultDesiredUpdateFrequencyHz = 25.0;

    /// <summary>
    /// The desired update frequency for the sensor. The base class refreshes desiredFrameTime when this value
    /// changes at runtime, but subclasses must still use desiredFrameTime in HasNewData() to apply the limit.
    /// </summary>
    public double desiredUpdateFreq = DefaultDesiredUpdateFrequencyHz;

    /// <summary>
    /// The frameID corresponds to the ROS frame_id element of the header and is important
    /// for transformations
    /// </summary>
    public string frameID = "sensor";

    /// <summary>
    /// A topic to which the sensor publishes. Only one per sensor. Don't add the namespace of
    /// the agent name, it is handled externally (i.e. sensor does not know to what object it belongs).
    /// </summary>
    public string topicName = "";

    /// <summary>
    /// Controls whether sensor is publishing messages. External writes only gate publishing; disabling or
    /// destroying the component is still responsible for unregistering the executor callback.
    /// </summary>
    public bool publishing = false;

    /// <summary>
    /// Creates sensor publishers and registers it in the executor so that it publishes when new data is available
    /// </summary>
    /// <param name="ros2Unity"> Central ros2 monobehavior for Unity </param>
    /// <param name="node"> ros2 node that will publish sensor data </param>
    /// <param name="agentName"> name of the agent (vehicle) to be added to the sensor publish namespace </param>
    public abstract void CreateROSParticipants(ROS2UnityComponent ros2Unity, ROS2Node node, string agentName);

    /// <summary>
    /// Returns the constructed frame name, taking in account the agent name(space)
    /// </summary>
    public abstract string frameName();
}

/// <summary>
/// A base template class for the sensor. The type is the message type of sensor data.
/// </summary>
/// <remarks>
/// The sensor owns its publisher. Disabling or destroying the component unregisters the executor callback and
/// removes the publisher from its node; removal is deferred while an executor publish call is still running or the
/// executor holds the spin gate, and ROS2UnityComponent keeps retrying it after the sensor is disabled or destroyed.
/// The sensor also owns every reading returned by AcquireValue() and disposes it after publishing, when a newer
/// reading replaces an unpublished one, and when the ROS participants are released.
/// </remarks>
public abstract class Sensor<T> : ISensor where T : class, MessageWithHeader, new()
{
    /// <summary>
    /// Acquires the value by performing sensor type characteristic computations (e.g. raycasts).
    /// Implemented in subclasses.
    /// </summary>
    /// <returns>The message which contains the sensor data.
    /// Mind that the header for message is handled in a generic way by this class.
    /// Return a new instance for every call and do not keep a reference to it: the base class disposes it.</returns>
    protected abstract T AcquireValue();

    /// <summary>
    /// Returns true when there is a new data available from sensor.
    /// Subclasses are responsible for applying desiredFrameTime if they want frequency gating.
    /// </summary>
    protected abstract bool HasNewData();

    /// <summary>
    /// Desired seconds between sensor readings. The base class calculates this value but does not gate HasNewData().
    /// </summary>
    protected double desiredFrameTime = 0.0;

    // Avoid division by zero and near-zero update intervals when users edit desiredUpdateFreq in the Inspector.
    private const double MinimumFrequencyHz = 0.001;
    private double cachedDesiredUpdateFreq = Double.NaN;
    private PublisherOwnership publisherOwnership;
    private ROS2UnityComponent ros2UnityComponent;
    private string ownerAgentName;
    private string cachedFrameName;
    private string cachedFrameID;
    private string cachedOwnerAgentName;

    // Pending reading. Null once the executor has taken it for publishing.
    private T readings;
    private readonly object readingsMutex = new object();
    private readonly List<PublisherOwnership> retiredPublisherOwnerships = new List<PublisherOwnership>();
    // Component that retries the retired publisher removals after this sensor stops getting Update().
    private ROS2UnityComponent publisherRemovalRetrier;

    private sealed class PublisherOwnership
    {
        internal PublisherOwnership(ROS2Node node, Publisher<T> publisher)
        {
            Node = node;
            Publisher = publisher;
        }

        internal ROS2Node Node { get; }
        internal Publisher<T> Publisher { get; }
        internal int ActiveCalls { get; set; }
        internal bool RemovalClaimed { get; set; }
    }

    public override string frameName()
    {
        if (!String.Equals(cachedFrameID, frameID, StringComparison.Ordinal) ||
            !String.Equals(cachedOwnerAgentName, ownerAgentName, StringComparison.Ordinal))
        {
            cachedFrameID = frameID;
            cachedOwnerAgentName = ownerAgentName;
            cachedFrameName = String.IsNullOrEmpty(ownerAgentName)
                ? frameID
                : ownerAgentName + "/" + frameID;
        }
        return cachedFrameName;
    }

    /// <summary>
    /// Visualises the effects of the sensor. It doesn't make sense for some sensor and the
    /// default implementation is empty.
    /// </summary>
    protected virtual void VisualiseEffects()
    {
    }

    /// <summary>
    /// When parameters in editor change (i.e. frequency),
    /// this function is called to calculate new frame time.
    /// </summary>
    protected virtual void OnValidate()
    {
        CalculateFrameTime();
    }

    /// <summary>
    /// An entry point for the per-frame processing done in subclass
    /// </summary>
    protected virtual void OnUpdate() {}

    /// <summary>
    /// See superclass definition
    /// </summary>
    /// <exception cref="InvalidOperationException">The node is not OK, the topic name is empty, or the
    /// participants were already created and not released by disabling or destroying the component.</exception>
    public override void CreateROSParticipants(ROS2UnityComponent ros2Unity, ROS2Node node, string agentName)
    {
        if (!ros2Unity.Ok())
        {
            throw new System.InvalidOperationException("Publisher for sensor can't be created when node is not OK");
        }

        if (String.IsNullOrEmpty(topicName))
        {
            throw new System.InvalidOperationException("Topic name not set for the sensor " + this);
        }

        lock (readingsMutex)
        {
            if (publisherOwnership != null)
            {
                throw new System.InvalidOperationException("ROS participants have already been created for sensor " + this);
            }
        }

        ownerAgentName = agentName;
        cachedFrameID = frameID;
        cachedOwnerAgentName = ownerAgentName;
        cachedFrameName = String.IsNullOrEmpty(ownerAgentName) ? frameID : ownerAgentName + "/" + frameID;
        string nsName = (agentName ?? String.Empty).Replace(" ", "_");
        Publisher<T> createdPublisher = node.CreateSensorPublisher<T>(nsName + "/" + topicName);
        lock (readingsMutex)
        {
            ros2UnityComponent = ros2Unity;
            publisherOwnership = new PublisherOwnership(node, createdPublisher);
        }

        try
        {
            ros2Unity.RegisterExecutable(ExecutorThreadSensorPublishAction);
        }
        catch
        {
            ReleaseRosParticipants();
            throw;
        }
        publishing = true;
    }

    /// <summary>
    /// Sensor sampling and timestamping run on Unity main thread in Update(); this executor-thread method only publishes a cached reading.
    /// The message header timestamp is therefore acquisition/update time, not executor publish time.
    /// </summary>
    internal void ExecutorThreadSensorPublishAction()
    {
        T readingToPublish;
        PublisherOwnership ownershipToUse;
        ROS2UnityComponent componentToUse;
        lock (readingsMutex)
        {
            if (readings == null || !publishing || publisherOwnership == null || publisherOwnership.Node.IsDisposed)
            {
                return;
            }

            readingToPublish = readings;
            readings = null;
            ownershipToUse = publisherOwnership;
            componentToUse = ros2UnityComponent;
            ownershipToUse.ActiveCalls++;
        }

        try
        {
            if (componentToUse != null && componentToUse.Ok())
            {
                ownershipToUse.Publisher.Publish(readingToPublish);
            }
        }
        finally
        {
            DisposeReading(readingToPublish);
            CompletePublishCall(ownershipToUse);
        }
    }

    /// <summary>
    /// Once each frame, visualise effects of the sensor (if any). Visualisation
    /// rate is independent of publishing/acquisition rate, which happen at the sensor
    /// frequency instead of the app frame rate.
    /// </summary>
    void Update()
    {
        RetryPendingPublisherRemovals();
        VisualiseEffects();
        OnUpdate();
        UpdateReadingOnMainThread();
    }

    private void UpdateReadingOnMainThread()
    {
        RefreshDesiredFrameTimeIfNeeded();

        PublisherOwnership ownershipToUse;
        ROS2UnityComponent componentToUse;
        lock (readingsMutex)
        {
            ownershipToUse = publisherOwnership;
            componentToUse = ros2UnityComponent;
        }

        if (!publishing || ownershipToUse == null || ownershipToUse.Node.IsDisposed ||
            componentToUse == null || !componentToUse.Ok())
        {
            return;
        }

        // HasNewData() and AcquireValue() may call Unity APIs; keep them on the Unity main thread.
        if (!HasNewData())
        {
            return;
        }

        T acquiredReading = AcquireValue();
        if (acquiredReading == null)
        {
            return;
        }

        // The sensor owns the acquired reading until it is stored in readings, also when an exception is thrown.
        T readingToDispose = acquiredReading;
        bool timestamped = false;
        try
        {
            acquiredReading.SetHeaderFrame(frameName());
            MessageWithHeader acquiredHeader = acquiredReading;
            timestamped = ownershipToUse.Node.TryUpdateROSTimestamp(ref acquiredHeader);
            if (timestamped)
            {
                lock (readingsMutex)
                {
                    if (ReferenceEquals(publisherOwnership, ownershipToUse))
                    {
                        readingToDispose = ReferenceEquals(readings, acquiredReading) ? null : readings;
                        readings = acquiredReading;
                    }
                }
            }
        }
        finally
        {
            DisposeReading(readingToDispose);
        }

        if (!timestamped)
        {
            ReleaseRosParticipants();
        }
    }

    /// <summary>
    /// Initialize header and calculate frame time
    /// </summary>
    void Awake()
    {
        // Publishing starts only after CreateROSParticipants creates a real ROS publisher.
        publishing = false;
        CalculateFrameTime();
    }

    /// <summary>
    /// Releases the ROS participants before Unity disables this component, then invokes subclass cleanup.
    /// </summary>
    void OnDisable()
    {
        ReleaseRosParticipants();
        OnSensorDisable();
    }

    /// <summary>
    /// Releases the ROS participants before Unity destroys this component, then invokes subclass cleanup.
    /// </summary>
    void OnDestroy()
    {
        ReleaseRosParticipants();
        OnSensorDestroy();
    }

    /// <summary>
    /// Optional subclass hook invoked after the executor callback has been unregistered during OnDisable().
    /// </summary>
    protected virtual void OnSensorDisable()
    {
    }

    /// <summary>
    /// Optional subclass hook invoked after the executor callback has been unregistered during OnDestroy().
    /// </summary>
    protected virtual void OnSensorDestroy()
    {
    }

    private static void DisposeReading(T reading)
    {
        if (reading == null)
        {
            return;
        }

        try
        {
            reading.Dispose();
        }
        catch (Exception ex)
        {
            Debug.LogWarning("Failed to dispose sensor reading: " + ex.Message);
        }
    }

    private void ReleaseRosParticipants()
    {
        ROS2UnityComponent componentToUnregister;
        lock (readingsMutex)
        {
            componentToUnregister = ros2UnityComponent;
            ros2UnityComponent = null;
        }
        publishing = false;

        if (componentToUnregister != null)
        {
            componentToUnregister.UnregisterExecutable(ExecutorThreadSensorPublishAction);
        }

        T readingToDispose;
        lock (readingsMutex)
        {
            readingToDispose = readings;
            readings = null;
            if (publisherOwnership != null)
            {
                retiredPublisherOwnerships.Add(publisherOwnership);
                publisherOwnership = null;
            }
        }

        DisposeReading(readingToDispose);
        RetryPendingPublisherRemovals();
        HandOffPendingPublisherRemovals(componentToUnregister);
    }

    // A disabled or destroyed sensor no longer gets Update(), so the longer-lived component keeps retrying.
    private void HandOffPendingPublisherRemovals(ROS2UnityComponent component)
    {
        if (component == null)
        {
            return;
        }

        lock (readingsMutex)
        {
            if (retiredPublisherOwnerships.Count == 0 || ReferenceEquals(publisherRemovalRetrier, component))
            {
                return;
            }
            publisherRemovalRetrier = component;
        }
        component.DeferParticipantRemoval(() => RetryHandedOffPublisherRemovals(component));
    }

    private bool RetryHandedOffPublisherRemovals(ROS2UnityComponent component)
    {
        RetryPendingPublisherRemovals();
        lock (readingsMutex)
        {
            if (retiredPublisherOwnerships.Count > 0)
            {
                return false;
            }
            if (ReferenceEquals(publisherRemovalRetrier, component))
            {
                publisherRemovalRetrier = null;
            }
            return true;
        }
    }

    private void CompletePublishCall(PublisherOwnership ownership)
    {
        bool retired;
        lock (readingsMutex)
        {
            ownership.ActiveCalls--;
            retired = !ReferenceEquals(publisherOwnership, ownership);
        }

        if (retired)
        {
            RetryPendingPublisherRemovals();
        }
    }

    private void RetryPendingPublisherRemovals()
    {
        while (true)
        {
            PublisherOwnership ownershipToRemove = null;
            lock (readingsMutex)
            {
                foreach (PublisherOwnership ownership in retiredPublisherOwnerships)
                {
                    if (ownership.ActiveCalls == 0 && !ownership.RemovalClaimed)
                    {
                        ownership.RemovalClaimed = true;
                        ownershipToRemove = ownership;
                        break;
                    }
                }
            }

            if (ownershipToRemove == null)
            {
                return;
            }

            bool removed = TryRemovePublisher(ownershipToRemove);
            lock (readingsMutex)
            {
                if (removed)
                {
                    retiredPublisherOwnerships.Remove(ownershipToRemove);
                }
                else
                {
                    // Keep it for the next retry; stop retrying in this call.
                    ownershipToRemove.RemovalClaimed = false;
                    return;
                }
            }
        }
    }

    // RemovePublisher also returns false when the spin gate times out, so only a disposed publisher or node counts
    // as removed; a publisher removed elsewhere is disposed by its node.
    private static bool TryRemovePublisher(PublisherOwnership ownership)
    {
        if (ownership.Node.IsDisposed || ownership.Publisher.IsDisposed)
        {
            return true;
        }

        try
        {
            return ownership.Node.RemovePublisher(ownership.Publisher) || ownership.Publisher.IsDisposed;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("Failed to remove ROS2 sensor publisher during cleanup: " + ex.Message);
            return ownership.Node.IsDisposed || ownership.Publisher.IsDisposed;
        }
    }

    /// <summary>
    /// Sensor frequency is used to calculate frame time, based on desired frequency and the bounds.
    /// </summary>
    void CalculateFrameTime()
    {
        var clampedUpdateFreq = desiredUpdateFreq;
        double maxFrameFreq = 1.0 / Time.fixedDeltaTime;
        if (clampedUpdateFreq > maxFrameFreq)
        {
            Debug.LogWarning("Desired frame rate of " + clampedUpdateFreq + " can't be met, "
                            + "physics frequency is " + maxFrameFreq);
            clampedUpdateFreq = maxFrameFreq;  //Can't go faster than physics
        }
        if (clampedUpdateFreq < MinimumFrequencyHz)
        {
            Debug.LogWarning("Minimum frequency of " + MinimumFrequencyHz
                             + " applied instead of " + clampedUpdateFreq);
            clampedUpdateFreq = MinimumFrequencyHz;
        }
        desiredFrameTime = 1.0 / clampedUpdateFreq;
        cachedDesiredUpdateFreq = desiredUpdateFreq;
    }

    private void RefreshDesiredFrameTimeIfNeeded()
    {
        if (!desiredUpdateFreq.Equals(cachedDesiredUpdateFreq))
        {
            CalculateFrameTime();
        }
    }
}

}  // namespace ROS2
