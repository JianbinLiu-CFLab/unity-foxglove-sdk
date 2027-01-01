// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Extracted from TerunRos2SubscriptionHub.cs (TerunRos2RegistrationIsolation, TerunRos2BootstrapRetryState, TerunRos2ActiveSessionState, TerunRos2NativeRuntimeAdmission).

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Concurrent;
using System.Threading;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.Profiling;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal static class TerunRos2RegistrationIsolation
    {
        internal static bool TryRun(Action registration, Action<Exception> onFailure)
        {
            if (registration == null)
                throw new ArgumentNullException(nameof(registration));
            if (onFailure == null)
                throw new ArgumentNullException(nameof(onFailure));
            try
            {
                registration();
                return true;
            }
            catch (Exception exception) when (
                TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
            {
                onFailure(exception);
                return false;
            }
        }
    }

    internal sealed class TerunRos2BootstrapRetryState
    {
        internal bool HasCreatedHost { get; private set; }

        internal bool ShouldCreateHost(bool canBootstrap, bool shuttingDown)
        {
            if (HasCreatedHost || shuttingDown || !canBootstrap)
                return false;
            HasCreatedHost = true;
            return true;
        }

        internal void RecordCreateFailed() => HasCreatedHost = false;
    }

    /// <summary>
    /// Managed-only session generation captured by executor bindings. Native
    /// callbacks read this state without retaining or reacquiring the Unity host.
    /// </summary>
    internal sealed class TerunRos2ActiveSessionState
    {
        private long _generation = -1;
        private int _active;

        internal void Activate(long generation)
        {
            if (generation < 0)
                throw new ArgumentOutOfRangeException(nameof(generation));
            Interlocked.Exchange(ref _generation, generation);
            Volatile.Write(ref _active, 1);
        }

        internal void Deactivate()
        {
            Volatile.Write(ref _active, 0);
            Interlocked.Exchange(ref _generation, -1);
        }

        internal long ReadGeneration()
        {
            if (Volatile.Read(ref _active) == 0)
                return -1;
            var generation = Interlocked.Read(ref _generation);
            return Volatile.Read(ref _active) != 0 ? generation : -1;
        }
    }

    /// <summary>
    /// Main-thread registration guard that captures only a Scene value and the
    /// managed session token. It deliberately does not retain the Unity host.
    /// </summary>
    internal sealed class TerunRos2NativeRuntimeAdmission
    {
        private readonly TerunRos2ActiveSessionState _activeSession;
        private readonly UnityEngine.SceneManagement.Scene _ownerScene;

        internal TerunRos2NativeRuntimeAdmission(
            TerunRos2ActiveSessionState activeSession,
            UnityEngine.SceneManagement.Scene ownerScene)
        {
            _activeSession = activeSession ?? throw new ArgumentNullException(nameof(activeSession));
            _ownerScene = ownerScene;
        }

        internal bool CanUseNativeRuntimeNow()
            => _activeSession.ReadGeneration() >= 0
               && Ros2ForUnityNativeBridgeLifecycleGate.CanInitializeNativeRuntimeForBridge(
                   _ownerScene);
    }
}
#endif
