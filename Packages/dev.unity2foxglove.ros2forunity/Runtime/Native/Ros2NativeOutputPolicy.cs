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
        }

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
                        && _provider.isActiveAndEnabled)
                        return true;

                    if (_managers != null)
                    {
                        var cachedActiveManagerFound = false;
                        for (var index = 0; index < _managers.Length; index++)
                        {
                            var manager = _managers[index];
                            if (manager == null)
                            {
                                Invalidate();
                                break;
                            }

                            if (!manager.isActiveAndEnabled)
                                continue;

                            cachedActiveManagerFound = true;
                            var provider = manager.GetComponent<
                                FoxRunRos2TransportProvider>();
                            if (provider != null && provider.isActiveAndEnabled)
                            {
                                _manager = manager;
                                _provider = provider;
                                return true;
                            }
                        }

                        if (_cacheValid)
                            return !cachedActiveManagerFound;
                    }

                    Invalidate();
                }

                var managers = Object.FindObjectsByType<FoxgloveManager>(
                    FindObjectsInactive.Include,
                    FindObjectsSortMode.None);

                if (managers.Length == 0)
                {
                    Invalidate();
                    return true;
                }

                _managers = managers;

                var activeManagerFound = false;
                for (var index = 0; index < managers.Length; index++)
                {
                    if (!managers[index].isActiveAndEnabled)
                        continue;

                    activeManagerFound = true;
                    var provider = managers[index].GetComponent<
                        FoxRunRos2TransportProvider>();
                    if (managers[index].isActiveAndEnabled
                        && provider != null
                        && provider.isActiveAndEnabled)
                    {
                        _manager = managers[index];
                        _provider = provider;
                        _cacheValid = true;
                        return true;
                    }
                }

                _cacheValid = true;
                return !activeManagerFound;
            }
        }
    }
}
#endif
