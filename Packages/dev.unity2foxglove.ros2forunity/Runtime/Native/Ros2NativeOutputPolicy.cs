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
                    if (_provider != null)
                    {
                        if (_manager != null
                            && _manager.isActiveAndEnabled
                            && _provider.isActiveAndEnabled)
                            return true;
                        Invalidate();
                    }
                    else if (_manager == null
                             || !_manager.isActiveAndEnabled)
                    {
                        Invalidate();
                    }
                    else
                    {
                        return false;
                    }
                }

                var managers = Object.FindObjectsByType<FoxgloveManager>(
                    FindObjectsInactive.Exclude,
                    FindObjectsSortMode.None);

                if (managers.Length == 0)
                {
                    _cacheValid = false;
                    return true;
                }

                _manager = managers[0];
                for (var index = 0; index < managers.Length; index++)
                {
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
                return false;
            }
        }
    }
}
#endif
