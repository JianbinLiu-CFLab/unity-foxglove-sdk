// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Portable Terun subscription QoS mapping through the common R2FU API.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Runtime.ExceptionServices;
using Unity.FoxgloveSDK.Components;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>
    /// Temporary native QoS ownership. R2FU copies the policy during synchronous
    /// endpoint creation, so callers dispose this object as soon as registration
    /// returns.
    /// </summary>
    internal interface ITerunRos2NativeQosProfile : IDisposable
    {
        ROS2.QualityOfServiceProfile NativeProfile { get; }

        void SetHistory(ROS2.HistoryPolicy history, int depth);

        void SetPolicies(
            ROS2.HistoryPolicy history,
            int depth,
            ROS2.ReliabilityPolicy reliability,
            ROS2.DurabilityPolicy durability);
    }

    /// <summary>Injectable creation seam for native-free mapping tests.</summary>
    internal interface ITerunRos2NativeQosProfileFactory
    {
        ITerunRos2NativeQosProfile Create(ROS2.QosPresetProfile preset);
    }

    /// <summary>Maps resolved portable ROS 2 policies to one common R2FU QoS profile.</summary>
    internal static class Ros2ForUnityNativeQosMapper
    {
        private const string InvalidQosDiagnostic =
            "Terun native QoS must be a fully resolved portable ROS 2 policy.";
        private const string UnsupportedSurfaceDiagnostic =
            "The selected ROS2 runtime does not expose the required QoS policy surface.";

        private static readonly ITerunRos2NativeQosProfileFactory DefaultFactory =
            new Ros2ForUnityQosProfileFactory();

        internal static TerunRos2RegistrationResult TryCreate(
            TerunResolvedQos qos,
            out ITerunRos2NativeQosProfile profile)
            => TryCreate(qos, DefaultFactory, out profile);

        internal static TerunRos2RegistrationResult TryCreate(
            TerunResolvedQos qos,
            ITerunRos2NativeQosProfileFactory factory,
            out ITerunRos2NativeQosProfile profile)
        {
            if (factory == null)
                throw new ArgumentNullException(nameof(factory));

            profile = null;
            if (!IsResolved(qos))
            {
                return TerunRos2RegistrationResult.Failure(
                    TerunRos2RegistrationError.UnsupportedQos,
                    InvalidQosDiagnostic);
            }

            ITerunRos2NativeQosProfile created = null;
            try
            {
                created = factory.Create(MapPreset(qos.Profile));
                if (created == null)
                    throw new InvalidOperationException("Native QoS factory returned no profile.");

                Configure(created, qos);
                profile = created;
                return TerunRos2RegistrationResult.Success();
            }
            catch (Exception exception)
            {
                try
                {
                    created?.Dispose();
                }
                catch
                {
                    // Preserve the mapping failure; the partial profile is no longer published.
                }

                if (!TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
                    ExceptionDispatchInfo.Capture(exception).Throw();

                var unsupported = IsMissingPolicySurface(exception);
                return TerunRos2RegistrationResult.Failure(
                    unsupported
                        ? TerunRos2RegistrationError.UnsupportedQos
                        : TerunRos2RegistrationError.BackendFailure,
                    unsupported
                        ? UnsupportedSurfaceDiagnostic
                        : exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static void Configure(
            ITerunRos2NativeQosProfile profile,
            TerunResolvedQos qos)
        {
            profile.SetPolicies(
                MapHistory(qos.History),
                qos.Depth,
                MapReliability(qos.Reliability),
                MapDurability(qos.Durability));
        }

        private static bool IsResolved(TerunResolvedQos qos)
            => (qos.Profile == TerunQosProfile.Default
                || qos.Profile == TerunQosProfile.SensorData
                || qos.Profile == TerunQosProfile.SystemDefault)
               && (qos.Reliability == TerunQosReliability.SystemDefault
                   || qos.Reliability == TerunQosReliability.Reliable
                   || qos.Reliability == TerunQosReliability.BestEffort)
               && (qos.Durability == TerunQosDurability.SystemDefault
                   || qos.Durability == TerunQosDurability.Volatile
                   || qos.Durability == TerunQosDurability.TransientLocal)
               && (qos.History == TerunQosHistory.SystemDefault
                   || qos.History == TerunQosHistory.KeepLast
                   || qos.History == TerunQosHistory.KeepAll)
               && (qos.History == TerunQosHistory.KeepLast
                   ? qos.Depth > 0
                   : qos.Depth == 0);

        private static ROS2.HistoryPolicy MapHistory(TerunQosHistory history)
        {
            switch (history)
            {
                case TerunQosHistory.SystemDefault:
                    return ROS2.HistoryPolicy.QOS_POLICY_HISTORY_SYSTEM_DEFAULT;
                case TerunQosHistory.KeepLast:
                    return ROS2.HistoryPolicy.QOS_POLICY_HISTORY_KEEP_LAST;
                case TerunQosHistory.KeepAll:
                    return ROS2.HistoryPolicy.QOS_POLICY_HISTORY_KEEP_ALL;
                default:
                    throw new ArgumentOutOfRangeException(nameof(history));
            }
        }

        private static ROS2.QosPresetProfile MapPreset(TerunQosProfile profile)
        {
            switch (profile)
            {
                case TerunQosProfile.Default:
                    return ROS2.QosPresetProfile.DEFAULT;
                case TerunQosProfile.SensorData:
                    return ROS2.QosPresetProfile.SENSOR_DATA;
                case TerunQosProfile.SystemDefault:
                    return ROS2.QosPresetProfile.SYSTEM_DEFAULT;
                default:
                    throw new ArgumentOutOfRangeException(nameof(profile));
            }
        }

        private static ROS2.ReliabilityPolicy MapReliability(TerunQosReliability reliability)
        {
            switch (reliability)
            {
                case TerunQosReliability.SystemDefault:
                    return ROS2.ReliabilityPolicy.QOS_POLICY_RELIABILITY_SYSTEM_DEFAULT;
                case TerunQosReliability.Reliable:
                    return ROS2.ReliabilityPolicy.QOS_POLICY_RELIABILITY_RELIABLE;
                case TerunQosReliability.BestEffort:
                    return ROS2.ReliabilityPolicy.QOS_POLICY_RELIABILITY_BEST_EFFORT;
                default:
                    throw new ArgumentOutOfRangeException(nameof(reliability));
            }
        }

        private static ROS2.DurabilityPolicy MapDurability(TerunQosDurability durability)
        {
            switch (durability)
            {
                case TerunQosDurability.SystemDefault:
                    return ROS2.DurabilityPolicy.QOS_POLICY_DURABILITY_SYSTEM_DEFAULT;
                case TerunQosDurability.Volatile:
                    return ROS2.DurabilityPolicy.QOS_POLICY_DURABILITY_VOLATILE;
                case TerunQosDurability.TransientLocal:
                    return ROS2.DurabilityPolicy.QOS_POLICY_DURABILITY_TRANSIENT_LOCAL;
                default:
                    throw new ArgumentOutOfRangeException(nameof(durability));
            }
        }

        private static bool IsMissingPolicySurface(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is MissingMethodException
                    || current is TypeLoadException
                    || current is EntryPointNotFoundException
                    || current is NotSupportedException)
                    return true;
            }

            return false;
        }

        private sealed class Ros2ForUnityQosProfileFactory : ITerunRos2NativeQosProfileFactory
        {
            public ITerunRos2NativeQosProfile Create(ROS2.QosPresetProfile preset)
                => new Ros2ForUnityQosProfile(new ROS2.QualityOfServiceProfile(preset));
        }

        private sealed class Ros2ForUnityQosProfile : ITerunRos2NativeQosProfile
        {
            private ROS2.QualityOfServiceProfile _profile;

            public Ros2ForUnityQosProfile(ROS2.QualityOfServiceProfile profile)
            {
                _profile = profile ?? throw new ArgumentNullException(nameof(profile));
            }

            public ROS2.QualityOfServiceProfile NativeProfile
                => _profile ?? throw new ObjectDisposedException(nameof(Ros2ForUnityQosProfile));

            public void SetHistory(ROS2.HistoryPolicy history, int depth)
                => NativeProfile.SetHistory(history, depth);

            public void SetPolicies(
                ROS2.HistoryPolicy history,
                int depth,
                ROS2.ReliabilityPolicy reliability,
                ROS2.DurabilityPolicy durability)
                => NativeProfile.SetPolicies(history, depth, reliability, durability);

            public void Dispose()
            {
                var profile = _profile;
                _profile = null;
                profile?.Dispose();
            }
        }
    }
}
#endif
