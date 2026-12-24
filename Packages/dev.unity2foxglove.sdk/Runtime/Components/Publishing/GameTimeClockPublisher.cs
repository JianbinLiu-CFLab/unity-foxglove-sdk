// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Decide when Unity game time is sent on /clock, independent of the transport that sends it.

using System;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// Publishes the time of a FoxgloveManager on <c>/clock</c> while it follows Unity game time.
    /// Each transport has its own subclass. Only one instance of all subclasses publishes at a time,
    /// because transports have different delays and nodes would see the time jump back.
    /// </summary>
    public abstract class GameTimeClockPublisher : MonoBehaviour
    {
        protected const string ClockTopic = "/clock";

        private const double RepeatIntervalSeconds = 1d;
        private const double RetryIntervalSeconds = 1d;
        private const int WarningInterval = 10;

        /// <summary>
        /// The instance whose last publish succeeded. The others wait until it stops or fails.
        /// It can be disabled or destroyed while its last message is on its way.
        /// </summary>
        private static GameTimeClockPublisher _active;

        [Tooltip("The FoxgloveManager whose game time is published. Only needed if several Managers use the same transport.")]
        [SerializeField] private FoxgloveManager _manager;

        private ulong _lastNs;
        private double _nextRepeatAt;
        private double _retryAt;
        private int _failureCount;
        private string _inactiveReason;
        private bool _isStopping;

        /// <summary>Name of the transport in log messages.</summary>
        protected abstract string TransportName { get; }

        /// <summary>Counts the Managers that use this transport.</summary>
        /// <param name="manager">One of these Managers, or null.</param>
        protected abstract int CountManagers(out FoxgloveManager manager);

        /// <summary>True while the transport of <paramref name="manager"/> can send a message.</summary>
        protected abstract bool CanPublish(FoxgloveManager manager);

        /// <summary>
        /// Sends one message. Throws if the transport refuses it. Another instance can then take over.
        /// </summary>
        /// <returns>False if the transport cannot take the message yet.</returns>
        protected abstract bool TryPublish(FoxgloveManager manager, ulong unixNanoseconds);

        /// <summary>
        /// Releases what <see cref="TryPublish"/> created and discards messages that are not sent yet.
        /// Called repeatedly while nothing is published, also after this component is destroyed.
        /// </summary>
        /// <returns>False while a message is on its way. No other instance publishes until this returns true.</returns>
        protected virtual bool TryReleasePublisher() => true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _active = null;

        private void OnEnable()
        {
            _inactiveReason = null;
            Application.quitting += StopPublishing;
        }

        private void OnDisable()
        {
            Application.quitting -= StopPublishing;
            StopPublishing();
        }

        private void FixedUpdate() => PublishIfDue();

        private void Update() => PublishIfDue();

        private void PublishIfDue()
        {
            if (!TryGetClockTime(out var manager, out var nowNs))
            {
                StopPublishing();
                return;
            }

            // Nodes that start while game time is stopped also need one message to get a valid time.
            var now = Time.realtimeSinceStartupAsDouble;
            var repeats = _lastNs != 0UL && now >= _nextRepeatAt;
            if ((nowNs <= _lastNs && !repeats) || now < _retryAt)
                return;

            try
            {
                if (!TryPublish(manager, nowNs))
                    return;

                _active = this;
                _isStopping = false;
                _lastNs = nowNs;
                _nextRepeatAt = now + RepeatIntervalSeconds;
                _failureCount = 0;
            }
            catch (Exception exception)
            {
                // Another instance can take over until this one tries again.
                StopPublishing();
                _retryAt = now + RetryIntervalSeconds;
                if (_failureCount++ % WarningInterval == 0)
                    LogWarning("Publishing /clock failed: " + exception.Message);
            }
        }

        private bool TryGetClockTime(out FoxgloveManager manager, out ulong nowNs)
        {
            nowNs = 0UL;
            manager = _manager;
            if (manager == null && CountManagers(out manager) > 1)
            {
                WarnInactive(
                    "/clock is not published because several FoxgloveManagers use " + TransportName + ". "
                    + "Assign the one to follow to Manager on this Clock Publisher.");
                return false;
            }
            if (manager == null || !CanPublish(manager))
                return false;
            if (!manager.FollowsGameTime)
            {
                WarnInactive(
                    "/clock is not published because FoxgloveManager does not follow Unity game time. "
                    + "Set Time Source to Simulation, and do not use MCAP replay or playback control.");
                return false;
            }

            // A disabled instance gets no updates, so it cannot finish its stop by itself.
            if (_active is { _isStopping: true })
                _active.StopPublishing();
            if (_active is { _isStopping: true })
                return false;
            if (!(_active is null) && !ReferenceEquals(_active, this))
            {
                WarnInactive("Another Clock Publisher already publishes /clock. This one waits until the other one stops.");
                return false;
            }

            _inactiveReason = null;
            nowNs = manager.NowNs;
            return true;
        }

        /// <summary>Releases the publisher. Another instance can publish after the last message has arrived.</summary>
        protected void StopPublishing()
        {
            _isStopping = !TryReleasePublisher();
            if (!_isStopping && ReferenceEquals(_active, this))
                _active = null;
        }

        private void WarnInactive(string reason)
        {
            if (_inactiveReason == reason)
                return;

            _inactiveReason = reason;
            LogWarning(reason);
        }

        private void LogWarning(string message)
            => Debug.LogWarning("[Foxglove][" + TransportName + "] " + message, this);
    }
}
