// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Small typed transport seam for native subscription lifecycle tests.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using Unity.FoxgloveSDK.Components;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>Stable failure classes exposed by native subscription registration.</summary>
    public enum TerunRos2RegistrationError
    {
        None = 0,
        RuntimeUnavailable = 1,
        UnsupportedMessageType = 2,
        UnsupportedQos = 3,
        RegistrationRejected = 4,
        InvalidSubscriptionToken = 5,
        BackendFailure = 6,
        StaleGeneration = 7,
        Stopped = 8,
        TeardownFailure = 9,
        ApplyFailure = 10,
        InvalidPublisherToken = 11,
        PublisherBackendFailure = 12,
        PublishFailure = 13,
        TypesupportUnavailable = 14,
        NativeRuntimeSurfaceUnavailable = 15
    }

    /// <summary>
    /// Converts internal backend outcomes into public diagnostic text. Backend
    /// and exception messages can contain middleware configuration, so public
    /// diagnostics deliberately expose only a stable error-class explanation.
    /// </summary>
    internal static class TerunRos2PublicDiagnostic
    {
        private const int MaximumFailureKindLength = 96;
        private const string NativeIdentityFailurePrefix = "NativeLibraryLoadError.Identity.";

        internal static string Describe(TerunRos2RegistrationError error, string failureKind = "")
        {
            switch (error)
            {
                case TerunRos2RegistrationError.None:
                    return string.Empty;
                case TerunRos2RegistrationError.RuntimeUnavailable:
                    return "The native ROS2 runtime is unavailable or not ready.";
                case TerunRos2RegistrationError.UnsupportedMessageType:
                    return "The requested ROS2 message type is not supported by the active runtime.";
                case TerunRos2RegistrationError.UnsupportedQos:
                    return "The requested ROS2 QoS preset is not supported by the active runtime.";
                case TerunRos2RegistrationError.RegistrationRejected:
                    return "The native ROS2 subscription registration was rejected.";
                case TerunRos2RegistrationError.InvalidSubscriptionToken:
                    return "The native ROS2 subscription returned an invalid ownership token.";
                case TerunRos2RegistrationError.BackendFailure:
                    return "The native ROS2 backend failed while operating the subscription.";
                case TerunRos2RegistrationError.StaleGeneration:
                    return "The native ROS2 subscription belongs to an inactive session.";
                case TerunRos2RegistrationError.Stopped:
                    return "The native ROS2 subscription binding is stopped.";
                case TerunRos2RegistrationError.TeardownFailure:
                    return "The native ROS2 subscription did not complete teardown.";
                case TerunRos2RegistrationError.ApplyFailure:
                    return "The native ROS2 subscription could not apply the copied message.";
                case TerunRos2RegistrationError.InvalidPublisherToken:
                    return "The native ROS2 publisher returned an invalid ownership token.";
                case TerunRos2RegistrationError.PublisherBackendFailure:
                    return "The native ROS2 backend failed while operating the publisher.";
                case TerunRos2RegistrationError.PublishFailure:
                    return "The native ROS2 publisher could not publish the mapped message.";
                case TerunRos2RegistrationError.TypesupportUnavailable:
                    return "The selected custom ROS2 typesupport add-on is not ready.";
                case TerunRos2RegistrationError.NativeRuntimeSurfaceUnavailable:
                    if (failureKind.StartsWith(NativeIdentityFailurePrefix, StringComparison.Ordinal))
                        return "The loaded native ROS2 library has a different identity. Please restart the Editor.";
                    return "The selected native ROS2 runtime surface is unavailable for this contract.";
                default:
                    return "The native ROS2 subscription failed.";
            }
        }

        internal static string ExtractFailureKind(string diagnostic)
        {
            if (string.IsNullOrEmpty(diagnostic))
                return string.Empty;
            var separator = diagnostic.IndexOf(':');
            var length = separator >= 0 ? separator : diagnostic.Length;
            if (length == 0 || length > MaximumFailureKindLength)
                return string.Empty;
            for (var index = 0; index < length; index++)
            {
                var character = diagnostic[index];
                if (!(char.IsLetterOrDigit(character) || character == '.' || character == '_'))
                    return string.Empty;
            }
            return diagnostic.Substring(0, length);
        }

        internal static string ReportNativeLoadFailure(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (!(current is ROS2.NativeLibraryLoadError failure))
                    continue;

                var kind = $"NativeLibraryLoadError.{failure.Stage}.Win32_{failure.Win32Error}";
                var path = failure.CandidatePath ?? string.Empty;
                var maximumLength = TerunRos2RegistrationResult.MaximumDiagnosticLength;
                if (path.Length > maximumLength)
                    path = "..." + path.Substring(path.Length - maximumLength + 3);
                var safePath = path.ToCharArray();
                for (var index = 0; index < safePath.Length; index++)
                {
                    if (char.IsControl(safePath[index]))
                        safePath[index] = '?';
                }
                var guidance = failure.Stage == ROS2.NativeLibraryLoadStage.Identity
                    ? " Please restart the Editor."
                    : string.Empty;
                UnityEngine.Debug.LogWarning("[Terun ROS2] " + kind + ": " + new string(safePath) + guidance);
                return kind;
            }
            return null;
        }
    }

    /// <summary>Bounded, transport-independent registration outcome.</summary>
    public readonly struct TerunRos2RegistrationResult
    {
        public const int MaximumDiagnosticLength = 512;

        private TerunRos2RegistrationResult(
            bool succeeded,
            TerunRos2RegistrationError error,
            string diagnostic)
        {
            Succeeded = succeeded;
            Error = error;
            FailureKind = TerunRos2PublicDiagnostic.ExtractFailureKind(diagnostic);
            Diagnostic = TerunRos2PublicDiagnostic.Describe(error, FailureKind);
        }

        public bool Succeeded { get; }
        public TerunRos2RegistrationError Error { get; }
        public string Diagnostic { get; }
        /// <summary>Bounded exception-class hint for local diagnostics; never carries backend message text.</summary>
        public string FailureKind { get; }

        public static TerunRos2RegistrationResult Success()
            => new TerunRos2RegistrationResult(true, TerunRos2RegistrationError.None, string.Empty);

        public static TerunRos2RegistrationResult Failure(
            TerunRos2RegistrationError error,
            string diagnostic)
        {
            if (error == TerunRos2RegistrationError.None)
                error = TerunRos2RegistrationError.BackendFailure;
            return new TerunRos2RegistrationResult(false, error, diagnostic);
        }

    }

    /// <summary>
    /// Opaque transport subscription ownership. A backend must never advertise
    /// a null or unusable token as successful registration.
    /// </summary>
    internal interface ITerunRos2NativeSubscriptionToken
    {
        bool IsUsable { get; }
    }

    /// <summary>
    /// Opaque transport publisher ownership. The custom typed publisher host
    /// never exposes a raw R2FU publisher to generated DTO code.
    /// </summary>
    internal interface ITerunRos2NativePublisherToken
    {
        bool IsUsable { get; }
    }

    /// <summary>Backend-only result that carries the transport ownership token.</summary>
    internal readonly struct TerunRos2NativeBackendRegistration
    {
        private TerunRos2NativeBackendRegistration(
            bool succeeded,
            ITerunRos2NativeSubscriptionToken token,
            TerunRos2RegistrationError error,
            string diagnostic)
        {
            Succeeded = succeeded;
            Token = token;
            Error = error;
            Diagnostic = diagnostic ?? string.Empty;
        }

        public bool Succeeded { get; }
        public ITerunRos2NativeSubscriptionToken Token { get; }
        public TerunRos2RegistrationError Error { get; }
        public string Diagnostic { get; }

        public static TerunRos2NativeBackendRegistration Success(
            ITerunRos2NativeSubscriptionToken token)
            => new TerunRos2NativeBackendRegistration(
                true,
                token,
                TerunRos2RegistrationError.None,
                string.Empty);

        public static TerunRos2NativeBackendRegistration Failure(
            TerunRos2RegistrationError error,
            string diagnostic)
            => new TerunRos2NativeBackendRegistration(false, null, error, diagnostic);
        public static TerunRos2NativeBackendRegistration Failure(
            TerunRos2RegistrationError error,
            string diagnostic,
            ITerunRos2NativeSubscriptionToken token)
            => new TerunRos2NativeBackendRegistration(false, token, error, diagnostic);
    }

    /// <summary>Backend-only result that carries a typed publisher token.</summary>
    internal readonly struct TerunRos2NativePublisherRegistration
    {
        private TerunRos2NativePublisherRegistration(
            bool succeeded,
            ITerunRos2NativePublisherToken token,
            TerunRos2RegistrationError error,
            string diagnostic)
        {
            Succeeded = succeeded;
            Token = token;
            Error = error;
            FailureKind = TerunRos2PublicDiagnostic.ExtractFailureKind(diagnostic);
            Diagnostic = TerunRos2PublicDiagnostic.Describe(error, FailureKind);
        }

        public bool Succeeded { get; }
        public ITerunRos2NativePublisherToken Token { get; }
        public TerunRos2RegistrationError Error { get; }
        public string Diagnostic { get; }
        /// <summary>Bounded exception-class hint for local diagnostics; never carries backend message text.</summary>
        public string FailureKind { get; }

        public static TerunRos2NativePublisherRegistration Success(
            ITerunRos2NativePublisherToken token)
            => new TerunRos2NativePublisherRegistration(
                true,
                token,
                TerunRos2RegistrationError.None,
                string.Empty);

        public static TerunRos2NativePublisherRegistration Failure(
            TerunRos2RegistrationError error,
            string diagnostic)
            => new TerunRos2NativePublisherRegistration(false, null, error, diagnostic);

        public static TerunRos2NativePublisherRegistration Failure(
            TerunRos2RegistrationError error,
            string diagnostic,
            ITerunRos2NativePublisherToken token)
            => new TerunRos2NativePublisherRegistration(false, token, error, diagnostic);
    }

    /// <summary>
    /// Typed R2FU endpoint seam. Production code adapts an already-owned node;
    /// tests can inject a managed backend without creating a live ROS graph.
    /// Before throwing or returning a failure, an implementation must roll back
    /// every partially created endpoint and node lease. A successful result must
    /// carry the only token needed to detach that endpoint.
    /// The supplied QoS profile is borrowed and remains valid only for this
    /// synchronous call. R2FU endpoint creation copies its policies before
    /// returning; implementations must not retain the wrapper or native profile.
    /// </summary>
    internal interface ITerunRos2NativeBackend
    {
        TerunRos2NativeBackendRegistration Register<T>(
            TerunRos2GeneratedContract contract,
            ITerunRos2NativeQosProfile qosProfile,
            Action<T> callback)
            where T : ROS2.Message, new();

        void RemoveSubscription(ITerunRos2NativeSubscriptionToken token);

        bool ReleaseNodeOwnership();
    }

    /// <summary>
    /// Typed R2FU publisher seam for Phase181 custom ROS2 interfaces. Endpoint
    /// creation is closed-generic; no byte serialization or runtime type lookup
    /// is permitted on this path.
    /// </summary>
    internal interface ITerunRos2NativePublisherBackend
    {
        TerunRos2NativePublisherRegistration Register<T>(
            TerunRos2CustomPublisherContract contract,
            TerunResolvedQos qos)
            where T : ROS2.Message, new();

        bool TryPublish<T>(ITerunRos2NativePublisherToken token, T message)
            where T : ROS2.Message, new();

        void RemovePublisher(ITerunRos2NativePublisherToken token);

        bool ReleaseNodeOwnership();
    }
}
#endif
