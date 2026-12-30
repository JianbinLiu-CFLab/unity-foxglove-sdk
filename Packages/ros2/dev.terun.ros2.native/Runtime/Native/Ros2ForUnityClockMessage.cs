// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native
// Purpose: rosgraph_msgs/msg/Clock on top of the ROS 2 libraries in the runtime package.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Runtime.InteropServices;
using ROS2;
using ROS2.Internal;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>
    /// The <c>rosgraph_msgs/msg/Clock</c> message. It replaces the generated <c>rosgraph_msgs.msg.Clock</c>, which
    /// fails to load with the Humble and Jazzy v1.1.0 runtime packages: its native wrapper was built from a newer
    /// <c>rosgraph_msgs</c> than the one in these packages.
    /// </summary>
    public sealed class Ros2ForUnityClockMessage : Message, MessageInternals
    {
        private const string GeneratorLibrary = "rosgraph_msgs__rosidl_generator_c";
        private const string TypeSupportLibrary = "rosgraph_msgs__rosidl_typesupport_c";
        private const int NanosecondsOffset = 4;

        private readonly object _mutex = new object();
        private IntPtr _handle;
        private bool _disposed;

        /// <summary>The time in Unix nanoseconds. ROS stores the seconds as int32, so later times are clamped.</summary>
        public ulong UnixNanoseconds { get; set; }

        public bool IsDisposed
        {
            get
            {
                lock (_mutex)
                    return _disposed;
            }
        }

        IntPtr MessageInternals.Handle
        {
            get
            {
                lock (_mutex)
                    return EnsureHandle();
            }
        }

        IntPtr MessageInternals.TypeSupportHandle => GetNativeTypeSupport();

        void MessageInternals.ReadNativeMessage()
        {
            lock (_mutex)
            {
                var handle = EnsureHandle();
                Ros2ForUnityInboundTimestamp.TryCreateUnixNanoseconds(
                    Marshal.ReadInt32(handle),
                    unchecked((uint)Marshal.ReadInt32(handle, NanosecondsOffset)),
                    out var unixNanoseconds);
                UnixNanoseconds = unixNanoseconds;
            }
        }

        void MessageInternals.WriteNativeMessage()
        {
            lock (_mutex)
            {
                var handle = EnsureHandle();
                var time = Ros2ForUnityRosTime.SplitUnixNanoseconds(UnixNanoseconds);
                Marshal.WriteInt32(handle, time.Seconds);
                Marshal.WriteInt32(handle, NanosecondsOffset, unchecked((int)time.Nanoseconds));
            }
        }

        public void Dispose()
        {
            lock (_mutex)
            {
                _disposed = true;
                if (_handle == IntPtr.Zero)
                    return;

                DestroyNative(_handle);
                _handle = IntPtr.Zero;
            }
        }

        // Like the generated messages, this allocates native memory only when ros2cs first uses the message.
        private IntPtr EnsureHandle()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(Ros2ForUnityClockMessage));
            if (_handle == IntPtr.Zero)
                _handle = CreateNative();
            if (_handle == IntPtr.Zero)
                throw new InvalidOperationException("Failed to create the native rosgraph_msgs/msg/Clock message.");
            return _handle;
        }

        [DllImport(GeneratorLibrary, EntryPoint = "rosgraph_msgs__msg__Clock__create", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr CreateNative();

        [DllImport(GeneratorLibrary, EntryPoint = "rosgraph_msgs__msg__Clock__destroy", CallingConvention = CallingConvention.Cdecl)]
        private static extern void DestroyNative(IntPtr message);

        [DllImport(
            TypeSupportLibrary,
            EntryPoint = "rosidl_typesupport_c__get_message_type_support_handle__rosgraph_msgs__msg__Clock",
            CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr GetNativeTypeSupport();
    }
}
#endif
