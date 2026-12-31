// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime
// Purpose: R2FU Provider-owned QoS vocabulary and strict resolution.

using System;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
#endif

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    public enum TerunQosProfile
    {
        Default = 1,
        SensorData = 2,
        SystemDefault = 3
    }

    public enum TerunQosReliability
    {
        SystemDefault = 1,
        Reliable = 2,
        BestEffort = 3
    }

    public enum TerunQosDurability
    {
        SystemDefault = 1,
        Volatile = 2,
        TransientLocal = 3
    }

    public enum TerunQosHistory
    {
        SystemDefault = 1,
        KeepLast = 2,
        KeepAll = 3
    }

    public enum TerunQosDiagnosticCode
    {
        None = 0,
        InvalidProfile = 1,
        InvalidReliability = 2,
        InvalidDurability = 3,
        InvalidHistory = 4,
        InvalidDepth = 5,
        DepthRequiresKeepLast = 6,
        InvalidInheritedQos = 7
    }

    public readonly struct TerunQosResolution
    {
        internal TerunQosResolution(
            bool success,
            TerunResolvedQos qos,
            TerunQosDiagnosticCode diagnosticCode,
            string diagnosticMessage)
        {
            Success = success;
            Qos = qos;
            DiagnosticCode = diagnosticCode;
            DiagnosticMessage = diagnosticMessage ?? string.Empty;
        }

        public bool Success { get; }
        public TerunResolvedQos Qos { get; }
        public TerunQosDiagnosticCode DiagnosticCode { get; }
        public string DiagnosticMessage { get; }
    }

    public readonly struct TerunResolvedQos :
        IEquatable<TerunResolvedQos>
    {
        public TerunResolvedQos(
            TerunQosProfile profile,
            TerunQosReliability reliability,
            TerunQosDurability durability,
            TerunQosHistory history,
            int depth)
        {
            if (!IsDefined(profile))
                throw new ArgumentOutOfRangeException(nameof(profile));
            if (!IsDefined(reliability))
                throw new ArgumentOutOfRangeException(nameof(reliability));
            if (!IsDefined(durability))
                throw new ArgumentOutOfRangeException(nameof(durability));
            if (!IsDefined(history))
                throw new ArgumentOutOfRangeException(nameof(history));
            if (history == TerunQosHistory.KeepLast)
            {
                if (depth <= 0)
                    throw new ArgumentOutOfRangeException(nameof(depth));
            }
            else if (depth != 0)
            {
                throw new ArgumentException(
                    "ROS 2 QoS depth is valid only with Keep Last history.",
                    nameof(depth));
            }

            Profile = profile;
            Reliability = reliability;
            Durability = durability;
            History = history;
            Depth = depth;
        }

        public TerunQosProfile Profile { get; }
        public TerunQosReliability Reliability { get; }
        public TerunQosDurability Durability { get; }
        public TerunQosHistory History { get; }
        public int Depth { get; }

        public static TerunResolvedQos Default =>
            new(
                TerunQosProfile.Default,
                TerunQosReliability.Reliable,
                TerunQosDurability.Volatile,
                TerunQosHistory.KeepLast,
                10);

        public static TerunResolvedQos SensorData =>
            new(
                TerunQosProfile.SensorData,
                TerunQosReliability.BestEffort,
                TerunQosDurability.Volatile,
                TerunQosHistory.KeepLast,
                5);

        public static TerunResolvedQos SystemDefault =>
            new(
                TerunQosProfile.SystemDefault,
                TerunQosReliability.SystemDefault,
                TerunQosDurability.SystemDefault,
                TerunQosHistory.SystemDefault,
                0);

        public bool Equals(TerunResolvedQos other)
            => Profile == other.Profile
               && Reliability == other.Reliability
               && Durability == other.Durability
               && History == other.History
               && Depth == other.Depth;

        public override bool Equals(object obj)
            => obj is TerunResolvedQos other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = (int)Profile;
                hash = (hash * 397) ^ (int)Reliability;
                hash = (hash * 397) ^ (int)Durability;
                hash = (hash * 397) ^ (int)History;
                return (hash * 397) ^ Depth;
            }
        }

        public static bool operator ==(
            TerunResolvedQos left,
            TerunResolvedQos right)
            => left.Equals(right);

        public static bool operator !=(
            TerunResolvedQos left,
            TerunResolvedQos right)
            => !left.Equals(right);

        internal static bool IsDefined(TerunQosProfile value)
            => value == TerunQosProfile.Default
               || value == TerunQosProfile.SensorData
               || value == TerunQosProfile.SystemDefault;

        internal static bool IsDefined(TerunQosReliability value)
            => value == TerunQosReliability.SystemDefault
               || value == TerunQosReliability.Reliable
               || value == TerunQosReliability.BestEffort;

        internal static bool IsDefined(TerunQosDurability value)
            => value == TerunQosDurability.SystemDefault
               || value == TerunQosDurability.Volatile
               || value == TerunQosDurability.TransientLocal;

        internal static bool IsDefined(TerunQosHistory value)
            => value == TerunQosHistory.SystemDefault
               || value == TerunQosHistory.KeepLast
               || value == TerunQosHistory.KeepAll;
    }

    public static class TerunRos2QosProfileResolver
    {
        public static TerunQosResolution Resolve(
            TerunQosProfile profile,
            bool hasProfile,
            TerunQosReliability reliability,
            bool hasReliability,
            TerunQosDurability durability,
            bool hasDurability,
            TerunQosHistory history,
            bool hasHistory,
            int depth,
            bool hasDepth,
            TerunResolvedQos inherited)
        {
            if (!IsValidResolved(inherited))
            {
                return Failure(
                    TerunQosDiagnosticCode.InvalidInheritedQos,
                    "Inherited ROS 2 QoS is invalid.");
            }
            if (hasProfile && !TerunResolvedQos.IsDefined(profile))
            {
                return Failure(
                    TerunQosDiagnosticCode.InvalidProfile,
                    "Terun QoS profile is invalid.");
            }
            if (hasReliability
                && !TerunResolvedQos.IsDefined(reliability))
            {
                return Failure(
                    TerunQosDiagnosticCode.InvalidReliability,
                    "Terun QoS reliability is invalid.");
            }
            if (hasDurability
                && !TerunResolvedQos.IsDefined(durability))
            {
                return Failure(
                    TerunQosDiagnosticCode.InvalidDurability,
                    "Terun QoS durability is invalid.");
            }
            if (hasHistory && !TerunResolvedQos.IsDefined(history))
            {
                return Failure(
                    TerunQosDiagnosticCode.InvalidHistory,
                    "Terun QoS history is invalid.");
            }
            if (hasDepth && depth <= 0)
            {
                return Failure(
                    TerunQosDiagnosticCode.InvalidDepth,
                    "Terun QoS depth must be positive.");
            }

            var basis = hasProfile ? FromProfile(profile) : inherited;
            var resolvedReliability =
                hasReliability ? reliability : basis.Reliability;
            var resolvedDurability =
                hasDurability ? durability : basis.Durability;
            var resolvedHistory =
                hasHistory ? history : basis.History;
            if (hasDepth
                && resolvedHistory != TerunQosHistory.KeepLast)
            {
                return Failure(
                    TerunQosDiagnosticCode.DepthRequiresKeepLast,
                    "Terun QoS depth is valid only with Keep Last history.");
            }

            var resolvedDepth =
                resolvedHistory == TerunQosHistory.KeepLast
                    ? hasDepth
                        ? depth
                        : basis.History == TerunQosHistory.KeepLast
                          && basis.Depth > 0
                            ? basis.Depth
                            : 10
                    : 0;
            return Success(
                new TerunResolvedQos(
                    hasProfile ? profile : basis.Profile,
                    resolvedReliability,
                    resolvedDurability,
                    resolvedHistory,
                    resolvedDepth));
        }

        public static TerunResolvedQos FromProfile(
            TerunQosProfile profile)
        {
            switch (profile)
            {
                case TerunQosProfile.Default:
                    return TerunResolvedQos.Default;
                case TerunQosProfile.SensorData:
                    return TerunResolvedQos.SensorData;
                case TerunQosProfile.SystemDefault:
                    return TerunResolvedQos.SystemDefault;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(profile));
            }
        }

        private static bool IsValidResolved(TerunResolvedQos value)
            => TerunResolvedQos.IsDefined(value.Profile)
               && TerunResolvedQos.IsDefined(value.Reliability)
               && TerunResolvedQos.IsDefined(value.Durability)
               && TerunResolvedQos.IsDefined(value.History)
               && (value.History == TerunQosHistory.KeepLast
                   ? value.Depth > 0
                   : value.Depth == 0);

        private static TerunQosResolution Success(
            TerunResolvedQos qos)
            => new(
                true,
                qos,
                TerunQosDiagnosticCode.None,
                string.Empty);

        private static TerunQosResolution Failure(
            TerunQosDiagnosticCode code,
            string message)
            => new(false, default, code, message);
    }

    [Serializable]
    internal sealed class TerunRos2QosProfileSettings
    {
#if UNITY_5_3_OR_NEWER
        [SerializeField]
#endif
        private TerunQosProfile _profile =
            TerunQosProfile.Default;
#if UNITY_5_3_OR_NEWER
        [SerializeField]
#endif
        private bool _overrideReliability = false;
#if UNITY_5_3_OR_NEWER
        [SerializeField]
#endif
        private TerunQosReliability _reliability =
            TerunQosReliability.Reliable;
#if UNITY_5_3_OR_NEWER
        [SerializeField]
#endif
        private bool _overrideDurability = false;
#if UNITY_5_3_OR_NEWER
        [SerializeField]
#endif
        private TerunQosDurability _durability =
            TerunQosDurability.Volatile;
#if UNITY_5_3_OR_NEWER
        [SerializeField]
#endif
        private bool _overrideHistory = false;
#if UNITY_5_3_OR_NEWER
        [SerializeField]
#endif
        private TerunQosHistory _history =
            TerunQosHistory.KeepLast;
#if UNITY_5_3_OR_NEWER
        [SerializeField]
#endif
        private bool _overrideDepth = false;
#if UNITY_5_3_OR_NEWER
        [SerializeField, Min(1)]
#endif
        private int _depth = 10;

        internal TerunResolvedQos Resolve()
        {
            var resolution =
                TerunRos2QosProfileResolver.Resolve(
                    _profile,
                    hasProfile: true,
                    _reliability,
                    _overrideReliability,
                    _durability,
                    _overrideDurability,
                    _history,
                    _overrideHistory,
                    _depth,
                    _overrideDepth,
                    TerunResolvedQos.Default);
            if (!resolution.Success)
            {
                throw new InvalidOperationException(
                    "R2FU QoS is invalid: "
                    + resolution.DiagnosticMessage);
            }

            return resolution.Qos;
        }
    }
}
