// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Manager-local provider registration, conflict detection, and session capture.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// One Manager-owned registry. It deliberately has no static provider
    /// collection and represents duplicate IDs as conflicts.
    /// </summary>
    public sealed class TerunTransportProviderRegistry
    {
        private readonly object _gate = new object();
        private readonly Dictionary<TerunTransportId, List<ITerunTransportProvider>>
            _providers = new Dictionary<TerunTransportId, List<ITerunTransportProvider>>();
        private readonly Dictionary<ITerunTransportProvider, RegisteredProvider>
            _registeredProviders = new Dictionary<ITerunTransportProvider, RegisteredProvider>(
                ReferenceIdentityComparer<ITerunTransportProvider>.Instance);

        public TerunTransportRegistrationResult Register(ITerunTransportProvider provider)
        {
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));
            var id = new TerunTransportId(provider.Id.Value);
            var capabilities = provider.Capabilities;
            ValidateCapabilities(capabilities);
            var registered = new RegisteredProvider(provider, id, capabilities);

            lock (_gate)
            {
                if (_registeredProviders.ContainsKey(provider))
                    return TerunTransportRegistrationResult.AlreadyRegistered;
                if (!_providers.TryGetValue(id, out var instances))
                {
                    instances = new List<ITerunTransportProvider>(1);
                    _providers.Add(id, instances);
                }
                _registeredProviders.Add(provider, registered);
                instances.Add(registered);
                return instances.Count == 1
                    ? TerunTransportRegistrationResult.Added
                    : TerunTransportRegistrationResult.Conflict;
            }
        }

        public bool Unregister(ITerunTransportProvider provider)
        {
            if (provider == null)
                return false;

            lock (_gate)
            {
                if (!_registeredProviders.TryGetValue(provider, out var registered))
                    return false;
                var id = registered.Id;
                if (!_providers.TryGetValue(id, out var instances))
                {
                    _registeredProviders.Remove(provider);
                    return false;
                }

                var removed = false;
                for (var i = instances.Count - 1; i >= 0; i--)
                {
                    if (!ReferenceEquals(instances[i], registered))
                        continue;
                    instances.RemoveAt(i);
                    removed = true;
                }

                if (instances.Count == 0)
                    _providers.Remove(id);
                _registeredProviders.Remove(provider);
                return removed;
            }
        }

        public TerunTransportProviderResolution Resolve(
            TerunTransportId id,
            TerunTransportCapabilities requiredCapability)
        {
            ValidateSingleCapability(requiredCapability);
            lock (_gate)
                return ResolveLocked(id, requiredCapability);
        }

        public bool TryCaptureSession(
            TerunTransportSelection selection,
            ulong generation,
            out TerunTransportSessionSnapshot snapshot,
            out TerunTransportSessionCaptureError failure)
        {
            if (selection == null)
                throw new ArgumentNullException(nameof(selection));

            ITerunTransportProvider[] publishProviders;
            ITerunTransportProvider subscribeProvider = null;
            try
            {
                lock (_gate)
                {
                    publishProviders = new ITerunTransportProvider[
                        selection.PublishTransportIds.Count];
                    for (var i = 0; i < publishProviders.Length; i++)
                    {
                        var id = selection.PublishTransportIds[i];
                        var resolution = ResolveLocked(id, TerunTransportCapabilities.Publish);
                        if (!TryMapResolution(resolution, id, out publishProviders[i], out failure))
                        {
                            snapshot = null;
                            return false;
                        }
                    }

                    if (selection.SubscriptionsEnabled)
                    {
                        var id = selection.SubscribeTransportId.Value;
                        var resolution = ResolveLocked(id, TerunTransportCapabilities.Subscribe);
                        if (!TryMapResolution(resolution, id, out subscribeProvider, out failure))
                        {
                            snapshot = null;
                            return false;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // Provider metadata is external code; contain failures before
                // entering the session-acquisition phase.
                failure = new TerunTransportSessionCaptureError(
                    TerunTransportSessionCaptureFailure.ProviderFailed,
                    default,
                    ex.Message);
                snapshot = null;
                return false;
            }

            var uniqueProviders = new List<ITerunTransportProvider>();
            AddUniqueByReference(uniqueProviders, publishProviders);
            if (subscribeProvider != null)
                AddUniqueByReference(uniqueProviders, new[] { subscribeProvider });

            var captured = new Dictionary<ITerunTransportProvider, ITerunTransportSession>(
                ReferenceIdentityComparer<ITerunTransportProvider>.Instance);
            try
            {
                foreach (var provider in uniqueProviders)
                {
                    ITerunTransportSession session = null;
                    string reason;
                    try
                    {
                        var accepted = provider is RegisteredProvider registered
                            ? registered.TryFreezeSession(generation, out session, out reason)
                            : provider.TryCaptureSession(generation, out session, out reason);
                        if (!accepted || session == null)
                        {
                            failure = new TerunTransportSessionCaptureError(
                                TerunTransportSessionCaptureFailure.ProviderRejected,
                                provider.Id,
                                string.IsNullOrWhiteSpace(reason)
                                    ? "Provider rejected session capture."
                                    : reason);
                            if (session != null)
                                DisposeCaptured(new[] { session });
                            DisposeCaptured(captured.Values);
                            snapshot = null;
                            return false;
                        }
                    }
                    catch (Exception ex)
                    {
                        if (session != null)
                            DisposeCaptured(new[] { session });
                        failure = new TerunTransportSessionCaptureError(
                            TerunTransportSessionCaptureFailure.ProviderFailed,
                            provider.Id,
                            ex.Message);
                        DisposeCaptured(captured.Values);
                        snapshot = null;
                        return false;
                    }

                    bool mismatched;
                    try
                    {
                        mismatched = session.Id != provider.Id
                            || session.Generation != generation
                            || (session.Capabilities & provider.Capabilities) != provider.Capabilities;
                    }
                    catch
                    {
                        // Ownership begins as soon as a provider returns a
                        // non-null session; contain hostile metadata getters.
                        DisposeCaptured(new[] { session });
                        throw;
                    }
                    if (mismatched)
                    {
                        DisposeCaptured(new[] { session });
                        failure = new TerunTransportSessionCaptureError(
                            TerunTransportSessionCaptureFailure.ProviderFailed,
                            provider.Id,
                            "Provider returned a session with mismatched identity, generation, or capabilities.");
                        DisposeCaptured(captured.Values);
                        snapshot = null;
                        return false;
                    }

                    captured.Add(provider, session);
                }

                foreach (var entry in captured)
                {
                    if (!(entry.Value is ITerunDeferredTransportSession deferred))
                        continue;
                    try
                    {
                        deferred.StartOutput();
                    }
                    catch (Exception ex)
                    {
                        failure = new TerunTransportSessionCaptureError(
                            TerunTransportSessionCaptureFailure.ProviderFailed, entry.Key.Id, ex.Message);
                        DisposeCaptured(captured.Values);
                        snapshot = null;
                        return false;
                    }
                }

                var publishSessions = publishProviders
                    .Select(provider => captured[provider])
                    .ToArray();
                var subscribeSession = subscribeProvider == null
                    ? null
                    : captured[subscribeProvider];
                snapshot = new TerunTransportSessionSnapshot(
                    generation,
                    publishSessions,
                    subscribeSession,
                    captured.Values.ToArray());
                failure = default;
                return true;
            }
            catch
            {
                DisposeCaptured(captured.Values);
                throw;
            }
        }

        private TerunTransportProviderResolution ResolveLocked(
            TerunTransportId id,
            TerunTransportCapabilities requiredCapability)
        {
            if (!_providers.TryGetValue(id, out var instances) || instances.Count == 0)
                return new TerunTransportProviderResolution(
                    TerunTransportProviderResolutionState.Absent,
                    null);
            if (instances.Count != 1)
                return new TerunTransportProviderResolution(
                    TerunTransportProviderResolutionState.Conflicted,
                    null);

            var provider = instances[0];
            if ((provider.Capabilities & requiredCapability) != requiredCapability)
                return new TerunTransportProviderResolution(
                    TerunTransportProviderResolutionState.CapabilityMismatch,
                    provider);
            if (provider.LifecycleState != TerunTransportLifecycleState.Available)
                return new TerunTransportProviderResolution(
                    TerunTransportProviderResolutionState.Unavailable,
                    provider);

            if (!_providers.TryGetValue(id, out var currentInstances)
                || currentInstances.Count != 1
                || !ReferenceEquals(currentInstances[0], provider))
            {
                return new TerunTransportProviderResolution(
                    TerunTransportProviderResolutionState.Conflicted,
                    null);
            }

            return new TerunTransportProviderResolution(
                TerunTransportProviderResolutionState.Sole,
                provider);
        }

        private static bool TryMapResolution(
            TerunTransportProviderResolution resolution,
            TerunTransportId id,
            out ITerunTransportProvider provider,
            out TerunTransportSessionCaptureError failure)
        {
            provider = resolution.Provider;
            switch (resolution.State)
            {
                case TerunTransportProviderResolutionState.Sole:
                    failure = default;
                    return true;
                case TerunTransportProviderResolutionState.Absent:
                    failure = Error(TerunTransportSessionCaptureFailure.Missing, id, "Provider is not registered.");
                    return false;
                case TerunTransportProviderResolutionState.Conflicted:
                    failure = Error(TerunTransportSessionCaptureFailure.Conflict, id, "Provider ID is conflicted.");
                    return false;
                case TerunTransportProviderResolutionState.CapabilityMismatch:
                    failure = Error(
                        TerunTransportSessionCaptureFailure.CapabilityMismatch,
                        id,
                        "Provider does not support the selected direction.");
                    return false;
                case TerunTransportProviderResolutionState.Unavailable:
                    failure = Error(
                        TerunTransportSessionCaptureFailure.Unavailable,
                        id,
                        "Provider is unavailable.");
                    return false;
                default:
                    throw new ArgumentOutOfRangeException(nameof(resolution));
            }
        }

        private static TerunTransportSessionCaptureError Error(
            TerunTransportSessionCaptureFailure code,
            TerunTransportId id,
            string reason)
            => new TerunTransportSessionCaptureError(code, id, reason);

        private static void AddUniqueByReference(
            ICollection<ITerunTransportProvider> destination,
            IEnumerable<ITerunTransportProvider> values)
        {
            foreach (var value in values)
            {
                if (destination.Any(existing => ReferenceEquals(existing, value)))
                    continue;
                destination.Add(value);
            }
        }

        private static void DisposeCaptured(IEnumerable<ITerunTransportSession> sessions)
        {
            foreach (var session in sessions.Reverse())
            {
                try
                {
                    session.Dispose();
                }
                catch
                {
                    // Preserve the original capture failure. Provider teardown
                    // diagnostics remain provider-owned.
                }
            }
        }

        private static void ValidateCapabilities(TerunTransportCapabilities capabilities)
        {
            var known = TerunTransportCapabilities.Publish
                        | TerunTransportCapabilities.Subscribe;
            if (capabilities == 0 || (capabilities & ~known) != 0)
                throw new ArgumentOutOfRangeException(nameof(capabilities));
        }

        private static void ValidateSingleCapability(
            TerunTransportCapabilities capability)
        {
            if (capability != TerunTransportCapabilities.Publish
                && capability != TerunTransportCapabilities.Subscribe)
                throw new ArgumentOutOfRangeException(nameof(capability));
        }

        private sealed class RegisteredProvider : ITerunTransportProvider
        {
            private readonly ITerunTransportProvider _inner;

            internal RegisteredProvider(
                ITerunTransportProvider inner,
                TerunTransportId id,
                TerunTransportCapabilities capabilities)
            {
                _inner = inner;
                Id = id;
                Capabilities = capabilities;
            }

            public TerunTransportId Id { get; }
            public TerunTransportCapabilities Capabilities { get; }
            public TerunTransportLifecycleState LifecycleState
                => _inner.LifecycleState;

            public bool TryCaptureSession(
                ulong generation,
                out ITerunTransportSession session,
                out string reason)
                => _inner.TryCaptureSession(generation, out session, out reason);

            internal bool TryFreezeSession(
                ulong generation,
                out ITerunTransportSession session,
                out string reason)
                => _inner is ITerunDeferredSessionProvider deferred
                    ? deferred.TryFreezeSession(generation, out session, out reason)
                    : _inner.TryCaptureSession(generation, out session, out reason);
        }

        private sealed class ReferenceIdentityComparer<T> : IEqualityComparer<T>
            where T : class
        {
            internal static readonly ReferenceIdentityComparer<T> Instance =
                new ReferenceIdentityComparer<T>();

            public bool Equals(T x, T y) => ReferenceEquals(x, y);

            public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
