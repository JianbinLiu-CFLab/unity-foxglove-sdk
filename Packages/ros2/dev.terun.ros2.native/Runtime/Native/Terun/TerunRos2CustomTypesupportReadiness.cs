// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Internal Player-safe custom typesupport readiness result.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal enum TerunRos2CustomTypesupportReadinessCode
    {
        Ready = 0,
        MissingCatalog = 1,
        DuplicateCatalog = 2,
        InvalidCatalog = 3,
        RuntimeMismatch = 4,
        DigestMismatch = 5,
        UnsupportedRmw = 6,
        NativeSessionStopped = 7,
        NativePluginRegistrationFailed = 8
    }

    internal readonly struct TerunRos2CustomTypesupportReadiness
    {
        public TerunRos2CustomTypesupportReadiness(TerunRos2CustomTypesupportReadinessCode code)
        {
            Code = code;
        }

        public TerunRos2CustomTypesupportReadinessCode Code { get; }
        public bool IsReady => Code == TerunRos2CustomTypesupportReadinessCode.Ready;

        public static TerunRos2CustomTypesupportReadiness From(
            TerunRos2CustomTypesupportReadinessCode code)
        {
            return new TerunRos2CustomTypesupportReadiness(code);
        }
    }
}
#endif
