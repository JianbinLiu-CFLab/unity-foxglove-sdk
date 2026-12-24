// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native
// Purpose: R2FU-owned ordinary native-output admission policy.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>
    /// Resolves ordinary R2FU output without retaining a ROS-specific setting
    /// in the core SDK. Standalone R2FU scenes remain enabled; Manager-owned
    /// scenes require the local R2FU Provider companion to be active.
    ///
    /// <para>This property must be queried from the Unity main thread because
    /// its fallback path performs Unity object discovery.</para>
    /// </summary>
    public static class Ros2NativeOutputPolicy
    {
        private static FoxgloveManager _manager;
        private static FoxRunRos2TransportProvider _provider;
        private static FoxgloveManager[] _managers;
        private static bool _cacheValid;
        private static int _standaloneCacheFrame = -1;
        private static int _negativeCacheFrame = -1;
        private static int _negativeCacheRescanFrame = -1;
        private static FoxgloveManager[] _negativeCacheManagers;
        private static bool[] _negativeCacheManagerStates;

        [RuntimeInitializeOnLoadMethod(
            RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Invalidate();
        }

        internal static void Invalidate()
        {
            _manager = null;
            _provider = null;
            _managers = null;
            _cacheValid = false;
            _standaloneCacheFrame = -1;
            _negativeCacheFrame = -1;
            _negativeCacheRescanFrame = -1;
            _negativeCacheManagers = null;
            _negativeCacheManagerStates = null;
        }

        /// <summary>
        /// Counts the Managers whose local R2FU Provider companion is active.
        /// </summary>
        /// <param name="manager">One of these Managers, or null.</param>
        internal static int CountActiveManagers(out FoxgloveManager manager)
        {
            manager = Enabled ? _manager : null;
            if (manager == null)
                return 0;

            var count = 0;
            foreach (var candidate in _managers)
            {
                if (HasActiveProvider(candidate))
                    count++;
            }
            return count;
        }

        internal static bool HasActiveProvider(FoxgloveManager manager)
            => manager != null
                && manager.isActiveAndEnabled
                && manager.TryGetComponent<FoxRunRos2TransportProvider>(out var provider)
                && provider.isActiveAndEnabled
                && provider.LifecycleState != FoxRunTransportLifecycleState.Unavailable;

        /// <summary>
        /// True for standalone R2FU scenes, or when the Manager's local R2FU
        /// Provider companion is present and active.
        /// </summary>
        public static bool Enabled
        {
            get
            {
                if (_cacheValid)
                {
                    if (_manager != null
                        && _manager.isActiveAndEnabled
                        && _provider != null
                        && _provider.isActiveAndEnabled
                        && _provider.LifecycleState
                            != FoxRunTransportLifecycleState.Unavailable)
                        return true;
                    Invalidate();
                }

                if (_standaloneCacheFrame == Time.frameCount)
                    return true;

                if (_negativeCacheFrame == Time.frameCount)
                {
                    if (_managers != null)
                    {
                        for (var index = 0; index < _managers.Length; index++)
                        {
                            var manager = _managers[index];
                            if (manager == null || !manager.isActiveAndEnabled)
                                continue;

                            var provider = manager.GetComponent<
                                FoxRunRos2TransportProvider>();
                            if (provider != null
                                && provider.isActiveAndEnabled
                                && provider.LifecycleState
                                    != FoxRunTransportLifecycleState.Unavailable)
                            {
                                _manager = manager;
                                _provider = provider;
                                _cacheValid = true;
                                return true;
                            }
                        }
                    }

                    return false;
                }

                if (_negativeCacheRescanFrame > Time.frameCount
                    && _negativeCacheManagerStates != null
                    && _negativeCacheManagers != null
                    && _managers != null
                    && _negativeCacheManagerStates.Length == _managers.Length
                    && _negativeCacheManagers.Length == _managers.Length)
                {
                    var managerStateChanged = false;
                    for (var index = 0; index < _managers.Length; index++)
                    {
                        var manager = _managers[index];
                        if (!ReferenceEquals(
                                manager,
                                _negativeCacheManagers[index])
                            || manager == null)
                        {
                            managerStateChanged = true;
                            break;
                        }

                        if (manager.isActiveAndEnabled
                            != _negativeCacheManagerStates[index])
                        {
                            managerStateChanged = true;
                            break;
                        }

                        var provider = manager.GetComponent<
                            FoxRunRos2TransportProvider>();
                        if (manager.isActiveAndEnabled
                            && provider != null
                            && provider.isActiveAndEnabled
                            && provider.LifecycleState
                                != FoxRunTransportLifecycleState.Unavailable)
                        {
                            _manager = manager;
                            _provider = provider;
                            _cacheValid = true;
                            return true;
                        }
                    }

                    if (!managerStateChanged)
                        return false;
                }

                if (_managers != null)
                {
                    for (var index = 0; index < _managers.Length; index++)
                    {
                        var manager = _managers[index];
                        if (manager == null || !manager.isActiveAndEnabled)
                            break;

                        var provider = manager.GetComponent<
                            FoxRunRos2TransportProvider>();
                        if (provider != null
                            && provider.isActiveAndEnabled
                            && provider.LifecycleState
                                != FoxRunTransportLifecycleState.Unavailable)
                        {
                            _manager = manager;
                            _provider = provider;
                            _cacheValid = true;
                            return true;
                        }
                    }
                }

                var managers = Object.FindObjectsByType<FoxgloveManager>(
                    FindObjectsInactive.Include,
                    FindObjectsSortMode.None);

                if (managers.Length == 0)
                {
                    Invalidate();
                    _standaloneCacheFrame = Time.frameCount;
                    return true;
                }

                _managers = managers;
                for (var index = 0; index < managers.Length; index++)
                {
                    if (!managers[index].isActiveAndEnabled)
                        continue;

                    var provider = managers[index].GetComponent<
                        FoxRunRos2TransportProvider>();
                    if (provider != null
                        && provider.isActiveAndEnabled
                        && provider.LifecycleState
                            != FoxRunTransportLifecycleState.Unavailable)
                    {
                        _manager = managers[index];
                        _provider = provider;
                        _cacheValid = true;
                        return true;
                    }
                }

                _negativeCacheFrame = Time.frameCount;
                _negativeCacheRescanFrame = Time.frameCount + 30;
                _negativeCacheManagers = (FoxgloveManager[])managers.Clone();
                _negativeCacheManagerStates = new bool[managers.Length];
                for (var index = 0; index < managers.Length; index++)
                    _negativeCacheManagerStates[index] =
                        managers[index].isActiveAndEnabled;
                return false;
            }
        }
    }
}
#endif
