// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native
// Purpose: Extracted from Ros2ForUnityImuInboundBridge.cs (Ros2ForUnityImuInboundRecovery, Ros2ForUnityImuInboundSemantics, Ros2ForUnityGuardedImuMessage, Ros2ForUnityImuNativeMessageGuard).

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Runtime.InteropServices;
using ROS2;
using ROS2.Internal;
using Unity.FoxgloveSDK.Schemas.Imu;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal static class Ros2ForUnityImuInboundRecovery
    {
        internal static void ResetForRuntimeLoss(
            ImuInboundLifecycleState lifecycle,
            ref ImuNativeFrameSlot slot)
        {
            lifecycle.BeginGeneration();
            slot?.Dispose();
            slot = new ImuNativeFrameSlot();
        }
    }

    internal static class Ros2ForUnityImuInboundSemantics
    {
        /// <summary>
        /// Returns whether the paired IMU field carries a measurement. Per sensor_msgs/Imu, element 0 set to -1
        /// marks a missing measurement, while an all-zero covariance only means the covariance is unknown.
        /// </summary>
        internal static bool IsMeasurementAvailable(double[] covariance)
            => covariance == null || covariance.Length == 0 || covariance[0] >= 0d;

        internal static bool TryCreateUnixNanoseconds(
            int seconds,
            uint nanoseconds,
            out ulong unixNanoseconds)
            => Ros2ForUnityInboundTimestamp.TryCreateUnixNanoseconds(
                seconds, nanoseconds, out unixNanoseconds);
    }

    public sealed class Ros2ForUnityGuardedImuMessage : sensor_msgs.msg.Imu, MessageInternals
    {
        public const int MaxFrameIdBytes = ImuInboundMapper.MaxFrameIdUtf8Bytes;

        public bool FrameIdRejected { get; private set; }

        public ulong NativeFrameIdBytes { get; private set; }

        public Ros2ForUnityGuardedImuMessage()
            : base()
        {
        }

        void MessageInternals.ReadNativeMessage()
        {
            FrameIdRejected = false;
            NativeFrameIdBytes = 0;

            if (Ros2ForUnityImuNativeMessageGuard.IsSupportedLayout)
            {
                if (!Ros2ForUnityImuNativeMessageGuard.TryAdmit(
                        Handle,
                        MaxFrameIdBytes,
                        out var frameIdBytes))
                {
                    NativeFrameIdBytes = frameIdBytes;
                    FrameIdRejected = true;
                    return;
                }

                NativeFrameIdBytes = frameIdBytes;
            }

            base.ReadNativeMessage(Handle);
        }

        void MessageInternals.WriteNativeMessage()
            => base.WriteNativeMessage(Handle);
    }

    internal static class Ros2ForUnityImuNativeMessageGuard
    {
        private const int FrameIdDataOffset = 8;
        private const int FrameIdSizeOffset = 16;
        private const int FrameIdCapacityOffset = 24;

        internal static bool IsSupportedLayout
            => IntPtr.Size == 8;

        internal static bool TryAdmit(IntPtr imuHandle, int maxFrameIdBytes)
            => TryAdmit(imuHandle, maxFrameIdBytes, out _);

        internal static bool TryAdmit(
            IntPtr imuHandle,
            int maxFrameIdBytes,
            out ulong frameIdBytes)
        {
            frameIdBytes = 0;
            if (!IsSupportedLayout)
                return true;
            return maxFrameIdBytes >= 0
                   && TryReadFrameIdBytes(imuHandle, out frameIdBytes)
                   && frameIdBytes <= (ulong)maxFrameIdBytes;
        }

        internal static bool TryReadFrameIdBytes(IntPtr imuHandle, out ulong frameIdBytes)
        {
            frameIdBytes = 0;
            if (!IsSupportedLayout || imuHandle == IntPtr.Zero)
                return false;

            try
            {
                var data = Marshal.ReadIntPtr(imuHandle, FrameIdDataOffset);
                var size = Marshal.ReadInt64(imuHandle, FrameIdSizeOffset);
                var capacity = Marshal.ReadInt64(imuHandle, FrameIdCapacityOffset);
                if (size < 0 || capacity < 0 || size > capacity)
                    return false;
                if (size > 0 && data == IntPtr.Zero)
                    return false;

                frameIdBytes = (ulong)size;
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
#endif
