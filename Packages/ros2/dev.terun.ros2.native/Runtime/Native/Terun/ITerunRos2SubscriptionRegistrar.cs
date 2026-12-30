// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Public closed-generic registration seam consumed by generated user code.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>
    /// Receives generated, statically typed subscription bindings. Implementations
    /// own mailbox and transport lifecycle; generated delegates own message graph
    /// copying, main-thread assignment, conditional clearing, and disposal. The
    /// registrar records each typed registration outcome on its binding rather
    /// than asking generated user code to interpret transport failures.
    /// </summary>
    public interface ITerunRos2SubscriptionRegistrar
    {
        void Register<T>(
            TerunRos2GeneratedContract contract,
            Func<T, TerunRos2CopyContext, T> copy,
            Action<T> dispose,
            Action<T> apply,
            Func<T, bool> clearIfOwned,
            Func<T, T, bool> valuesEqual,
            Func<bool> consumeTrigger,
            Func<bool> canApply)
            where T : ROS2.Message, new();

        void RegisterStream<TTransport, TSample>(
            TerunRos2GeneratedContract contract,
            Func<bool> tryAdmitInput,
            Func<TTransport, TerunRos2CopyContext, TSample> materializeOwned,
            Action<TSample> transferOwned,
            Action clearOwned,
            Func<bool> cancelAdmissionCredit = null)
            where TTransport : ROS2.Message, new();
    }
}
#endif
