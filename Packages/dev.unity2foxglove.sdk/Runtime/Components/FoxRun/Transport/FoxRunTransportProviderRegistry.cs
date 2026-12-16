// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/FoxRun/Transport
// Purpose: Manager-local provider registration, conflict detection, and session capture.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Unity.FoxgloveSDK.Components
{
    public enum FoxRunTransportRegistrationResult
    {
        Added = 1,
        AlreadyRegistered = 2,
        Conflict = 3
    }

    public enum FoxRunTransportProviderResolutionState
    {
        Absent = 1,
        Sole = 2,
        Conflicted = 3,
        CapabilityMismatch = 4,
        Unavailable = 5
    }

    public readonly struct FoxRunTransportProviderResolution
    {
        internal FoxRunTransportProviderResolution(
            FoxRunTransportProviderResolutionState state,
            IFoxRunTransportProvider provider)
        {
            State = state;
            Provider = provider;
        }

        public FoxRunTransportProviderResolutionState State { get; }
        public IFoxRunTransportProvider Provider { get; }
    }

    public enum FoxRunTransportSessionCaptureFailure
    {
        None = 0,
        Missing = 1,
        Conflict = 2,
        CapabilityMismatch = 3,
        Unavailable = 4,
        ProviderRejected = 5,
        ProviderFailed = 6
    }

    public readonly struct FoxRunTransportSessionCaptureError
    {
        internal FoxRunTransportSessionCaptureError(
            FoxRunTransportSessionCaptureFailure code,
            FoxRunTransportId transportId,
            string reason)
        {
            Code = code;
            TransportId = transportId;
            Reason = reason ?? string.Empty;
        }

        public FoxRunTransportSessionCaptureFailure Code { get; }
        public FoxRunTransportId TransportId { get; }
        public string Reason { get; }
    }

    /// <summary>
    /// Frozen set of provider sessions. Registry changes cannot alter this
    /// instance; disposal releases each unique captured session exactly once.
    /// </summary>
    public sealed class FoxRunTransportSessionSnapshot : IDisposable
    {
        private readonly IFoxRunTransportSession[] _allSessions;
        private readonly IReadOnlyList<FoxRunTransportId> _publishIdView;
        private readonly IReadOnlyList<IFoxRunTransportSession> _publishView;
        private readonly IReadOnlyList<IFoxRunTransportSession> _allView;
        private int _disposed;

        internal FoxRunTransportSessionSnapshot(
            ulong generation,
            IFoxRunTransportSession[] publishTransports,
            IFoxRunTransportSession subscribeTransport,
            IFoxRunTransportSession[] allSessions)
        {
            Generation = generation;
            var publishCopy = (IFoxRunTransportSession[])publishTransports.Clone();
            _publishView = Array.AsReadOnly(publishCopy);
            var publishIds = new FoxRunTransportId[publishCopy.Length];
            for (var index = 0; index < publishCopy.Length; index++)
                publishIds[index] = publishCopy[index].Id;
            _publishIdView = Array.AsReadOnly(publishIds);
            SubscribeTransport = subscribeTransport;
            _allSessions = (IFoxRunTransportSession[])allSessions.Clone();
            _allView = Array.AsReadOnly(_allSessions);
        }

        public ulong Generation { get; }
        internal bool IsDisposed => Volatile.Read(ref _disposed) != 0;
        internal IReadOnlyList<FoxRunTransportId> InheritedPublishIds { get; set; }
        public IReadOnlyList<FoxRunTransportId> PublishTransportIds =>
            _publishIdView;
        public IReadOnlyList<IFoxRunTransportSession> PublishTransports => _publishView;
        public IReadOnlyList<IFoxRunTransportSession> AllTransports => _allView;
        public IFoxRunTransportSession SubscribeTransport { get; }

        public bool TryGetPublishTransport(
            FoxRunTransportId id,
            out IFoxRunTransportSession session)
        {
            for (var index = 0; index < _publishView.Count; index++)
            {
                if (_publishView[index].Id != id)
                    continue;
                session = _publishView[index];
                return true;
            }

            session = null;
            return false;
        }

        public bool TryGetSession(
            FoxRunTransportId id,
            out IFoxRunTransportSession session)
        {
            if (TryGetPublishTransport(id, out session))
                return true;
            if (SubscribeTransport != null
                && SubscribeTransport.Id == id)
            {
                session = SubscribeTransport;
                return true;
            }
            session = null;
            return false;
        }

        /// <summary>
        /// Captures one immutable observed status per unique frozen session.
        /// A selected Provider without a valid status source is reported as a
        /// bounded failure instead of being inferred Ready from configuration.
        /// </summary>
        public IReadOnlyList<FoxRunTransportStatusSnapshot> CaptureStatuses()
        {
            var result = new List<FoxRunTransportStatusSnapshot>(
                _allSessions.Length);
            for (var index = 0; index < _allSessions.Length; index++)
            {
                var session = _allSessions[index];
                var selectedDirections = SelectedDirections(session);
                FoxRunTransportStatusSnapshot status;
                try
                {
                    if (!(session is IFoxRunTransportStatusSource source))
                    {
                        status = FailureStatus(
                            session,
                            selectedDirections,
                            "FOXTRANSPORT001",
                            "Selected Provider session does not expose observed status.");
                    }
                    else
                    {
                        status = source.CaptureStatus(selectedDirections);
                        if (status.ProviderId != session.Id
                            || status.Generation != session.Generation
                            || status.Publish.Selected
                            != ((selectedDirections
                                 & FoxRunTransportCapabilities.Publish) != 0)
                            || status.Subscribe.Selected
                            != ((selectedDirections
                                 & FoxRunTransportCapabilities.Subscribe) != 0))
                        {
                            status = FailureStatus(
                                session,
                                selectedDirections,
                                "FOXTRANSPORT002",
                                "Provider returned observed status with mismatched identity, generation, or selected directions.");
                        }
                    }
                }
                catch (Exception exception)
                {
                    status = FailureStatus(
                        session,
                        selectedDirections,
                        "FOXTRANSPORT003",
                        "Provider status capture failed: " + exception.Message);
                }
                result.Add(status);
            }

            result.Sort((left, right) => string.CompareOrdinal(
                left.ProviderId.Value,
                right.ProviderId.Value));
            return result.AsReadOnly();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            Exception first = null;
            for (var i = _allSessions.Length - 1; i >= 0; i--)
            {
                try
                {
                    _allSessions[i].Dispose();
                }
                catch (Exception ex)
                {
                    first ??= ex;
                }
            }

            if (first != null)
                throw first;
        }

        private FoxRunTransportCapabilities SelectedDirections(
            IFoxRunTransportSession session)
        {
            var selected = (FoxRunTransportCapabilities)0;
            for (var index = 0; index < _publishView.Count; index++)
            {
                if (ReferenceEquals(_publishView[index], session))
                {
                    selected |= FoxRunTransportCapabilities.Publish;
                    break;
                }
            }
            if (ReferenceEquals(SubscribeTransport, session))
                selected |= FoxRunTransportCapabilities.Subscribe;
            return selected;
        }

        private static FoxRunTransportStatusSnapshot FailureStatus(
            IFoxRunTransportSession session,
            FoxRunTransportCapabilities selectedDirections,
            string code,
            string message)
        {
            var diagnostic = new FoxRunTransportDiagnostic(code, message);
            var publishSelected =
                (selectedDirections
                 & FoxRunTransportCapabilities.Publish) != 0;
            var subscribeSelected =
                (selectedDirections
                 & FoxRunTransportCapabilities.Subscribe) != 0;
            return new FoxRunTransportStatusSnapshot(
                session.Id,
                session.Generation,
                publishSelected
                    ? new FoxRunTransportDirectionStatus(
                        FoxRunTransportDirection.Publish,
                        selected: true,
                        FoxRunTransportObservedState.Failed,
                        0,
                        0,
                        0,
                        diagnostic)
                    : FoxRunTransportDirectionStatus.Unselected(
                        FoxRunTransportDirection.Publish),
                subscribeSelected
                    ? new FoxRunTransportDirectionStatus(
                        FoxRunTransportDirection.Subscribe,
                        selected: true,
                        FoxRunTransportObservedState.Failed,
                        0,
                        0,
                        0,
                        diagnostic)
                    : FoxRunTransportDirectionStatus.Unselected(
                        FoxRunTransportDirection.Subscribe));
        }
    }

    /// <summary>
    /// One Manager-owned registry. It deliberately has no static provider
    /// collection and represents duplicate IDs as conflicts.
    /// </summary>
    public sealed class FoxRunTransportProviderRegistry
    {
        private readonly object _gate = new object();
        private readonly Dictionary<FoxRunTransportId, List<IFoxRunTransportProvider>>
            _providers = new Dictionary<FoxRunTransportId, List<IFoxRunTransportProvider>>();
        private readonly Dictionary<IFoxRunTransportProvider, RegisteredProvider>
            _registeredProviders = new Dictionary<IFoxRunTransportProvider, RegisteredProvider>(
                ReferenceIdentityComparer<IFoxRunTransportProvider>.Instance);

        public FoxRunTransportRegistrationResult Register(IFoxRunTransportProvider provider)
        {
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));
            var id = new FoxRunTransportId(provider.Id.Value);
            var capabilities = provider.Capabilities;
            ValidateCapabilities(capabilities);
            var registered = new RegisteredProvider(provider, id, capabilities);

            lock (_gate)
            {
                if (_registeredProviders.ContainsKey(provider))
                    return FoxRunTransportRegistrationResult.AlreadyRegistered;
                if (!_providers.TryGetValue(id, out var instances))
                {
                    instances = new List<IFoxRunTransportProvider>(1);
                    _providers.Add(id, instances);
                }
                _registeredProviders.Add(provider, registered);
                instances.Add(registered);
                return instances.Count == 1
                    ? FoxRunTransportRegistrationResult.Added
                    : FoxRunTransportRegistrationResult.Conflict;
            }
        }

        public bool Unregister(IFoxRunTransportProvider provider)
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

        public FoxRunTransportProviderResolution Resolve(
            FoxRunTransportId id,
            FoxRunTransportCapabilities requiredCapability)
        {
            ValidateSingleCapability(requiredCapability);
            lock (_gate)
                return ResolveLocked(id, requiredCapability);
        }

        public bool TryCaptureSession(
            FoxRunTransportSelection selection,
            ulong generation,
            out FoxRunTransportSessionSnapshot snapshot,
            out FoxRunTransportSessionCaptureError failure)
        {
            if (selection == null)
                throw new ArgumentNullException(nameof(selection));

            IFoxRunTransportProvider[] publishProviders;
            IFoxRunTransportProvider subscribeProvider = null;
            try
            {
                lock (_gate)
                {
                    publishProviders = new IFoxRunTransportProvider[
                        selection.PublishTransportIds.Count];
                    for (var i = 0; i < publishProviders.Length; i++)
                    {
                        var id = selection.PublishTransportIds[i];
                        var resolution = ResolveLocked(id, FoxRunTransportCapabilities.Publish);
                        if (!TryMapResolution(resolution, id, out publishProviders[i], out failure))
                        {
                            snapshot = null;
                            return false;
                        }
                    }

                    if (selection.SubscriptionsEnabled)
                    {
                        var id = selection.SubscribeTransportId.Value;
                        var resolution = ResolveLocked(id, FoxRunTransportCapabilities.Subscribe);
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
                failure = new FoxRunTransportSessionCaptureError(
                    FoxRunTransportSessionCaptureFailure.ProviderFailed,
                    default,
                    ex.Message);
                snapshot = null;
                return false;
            }

            var uniqueProviders = new List<IFoxRunTransportProvider>();
            AddUniqueByReference(uniqueProviders, publishProviders);
            if (subscribeProvider != null)
                AddUniqueByReference(uniqueProviders, new[] { subscribeProvider });

            var captured = new Dictionary<IFoxRunTransportProvider, IFoxRunTransportSession>(
                ReferenceIdentityComparer<IFoxRunTransportProvider>.Instance);
            try
            {
                foreach (var provider in uniqueProviders)
                {
                    IFoxRunTransportSession session = null;
                    string reason;
                    try
                    {
                        var accepted = provider is RegisteredProvider registered
                            ? registered.TryFreezeSession(generation, out session, out reason)
                            : provider.TryCaptureSession(generation, out session, out reason);
                        if (!accepted || session == null)
                        {
                            failure = new FoxRunTransportSessionCaptureError(
                                FoxRunTransportSessionCaptureFailure.ProviderRejected,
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
                        failure = new FoxRunTransportSessionCaptureError(
                            FoxRunTransportSessionCaptureFailure.ProviderFailed,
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
                        failure = new FoxRunTransportSessionCaptureError(
                            FoxRunTransportSessionCaptureFailure.ProviderFailed,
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
                    if (!(entry.Value is IFoxRunDeferredTransportSession deferred))
                        continue;
                    try
                    {
                        deferred.StartOutput();
                    }
                    catch (Exception ex)
                    {
                        failure = new FoxRunTransportSessionCaptureError(
                            FoxRunTransportSessionCaptureFailure.ProviderFailed, entry.Key.Id, ex.Message);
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
                snapshot = new FoxRunTransportSessionSnapshot(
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

        private FoxRunTransportProviderResolution ResolveLocked(
            FoxRunTransportId id,
            FoxRunTransportCapabilities requiredCapability)
        {
            if (!_providers.TryGetValue(id, out var instances) || instances.Count == 0)
                return new FoxRunTransportProviderResolution(
                    FoxRunTransportProviderResolutionState.Absent,
                    null);
            if (instances.Count != 1)
                return new FoxRunTransportProviderResolution(
                    FoxRunTransportProviderResolutionState.Conflicted,
                    null);

            var provider = instances[0];
            if ((provider.Capabilities & requiredCapability) != requiredCapability)
                return new FoxRunTransportProviderResolution(
                    FoxRunTransportProviderResolutionState.CapabilityMismatch,
                    provider);
            if (provider.LifecycleState != FoxRunTransportLifecycleState.Available)
                return new FoxRunTransportProviderResolution(
                    FoxRunTransportProviderResolutionState.Unavailable,
                    provider);

            if (!_providers.TryGetValue(id, out var currentInstances)
                || currentInstances.Count != 1
                || !ReferenceEquals(currentInstances[0], provider))
            {
                return new FoxRunTransportProviderResolution(
                    FoxRunTransportProviderResolutionState.Conflicted,
                    null);
            }

            return new FoxRunTransportProviderResolution(
                FoxRunTransportProviderResolutionState.Sole,
                provider);
        }

        private static bool TryMapResolution(
            FoxRunTransportProviderResolution resolution,
            FoxRunTransportId id,
            out IFoxRunTransportProvider provider,
            out FoxRunTransportSessionCaptureError failure)
        {
            provider = resolution.Provider;
            switch (resolution.State)
            {
                case FoxRunTransportProviderResolutionState.Sole:
                    failure = default;
                    return true;
                case FoxRunTransportProviderResolutionState.Absent:
                    failure = Error(FoxRunTransportSessionCaptureFailure.Missing, id, "Provider is not registered.");
                    return false;
                case FoxRunTransportProviderResolutionState.Conflicted:
                    failure = Error(FoxRunTransportSessionCaptureFailure.Conflict, id, "Provider ID is conflicted.");
                    return false;
                case FoxRunTransportProviderResolutionState.CapabilityMismatch:
                    failure = Error(
                        FoxRunTransportSessionCaptureFailure.CapabilityMismatch,
                        id,
                        "Provider does not support the selected direction.");
                    return false;
                case FoxRunTransportProviderResolutionState.Unavailable:
                    failure = Error(
                        FoxRunTransportSessionCaptureFailure.Unavailable,
                        id,
                        "Provider is unavailable.");
                    return false;
                default:
                    throw new ArgumentOutOfRangeException(nameof(resolution));
            }
        }

        private static FoxRunTransportSessionCaptureError Error(
            FoxRunTransportSessionCaptureFailure code,
            FoxRunTransportId id,
            string reason)
            => new FoxRunTransportSessionCaptureError(code, id, reason);

        private static void AddUniqueByReference(
            ICollection<IFoxRunTransportProvider> destination,
            IEnumerable<IFoxRunTransportProvider> values)
        {
            foreach (var value in values)
            {
                if (destination.Any(existing => ReferenceEquals(existing, value)))
                    continue;
                destination.Add(value);
            }
        }

        private static void DisposeCaptured(IEnumerable<IFoxRunTransportSession> sessions)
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

        private static void ValidateCapabilities(FoxRunTransportCapabilities capabilities)
        {
            var known = FoxRunTransportCapabilities.Publish
                        | FoxRunTransportCapabilities.Subscribe;
            if (capabilities == 0 || (capabilities & ~known) != 0)
                throw new ArgumentOutOfRangeException(nameof(capabilities));
        }

        private static void ValidateSingleCapability(
            FoxRunTransportCapabilities capability)
        {
            if (capability != FoxRunTransportCapabilities.Publish
                && capability != FoxRunTransportCapabilities.Subscribe)
                throw new ArgumentOutOfRangeException(nameof(capability));
        }

        private sealed class RegisteredProvider : IFoxRunTransportProvider
        {
            private readonly IFoxRunTransportProvider _inner;

            internal RegisteredProvider(
                IFoxRunTransportProvider inner,
                FoxRunTransportId id,
                FoxRunTransportCapabilities capabilities)
            {
                _inner = inner;
                Id = id;
                Capabilities = capabilities;
            }

            public FoxRunTransportId Id { get; }
            public FoxRunTransportCapabilities Capabilities { get; }
            public FoxRunTransportLifecycleState LifecycleState
                => _inner.LifecycleState;

            public bool TryCaptureSession(
                ulong generation,
                out IFoxRunTransportSession session,
                out string reason)
                => _inner.TryCaptureSession(generation, out session, out reason);

            internal bool TryFreezeSession(
                ulong generation,
                out IFoxRunTransportSession session,
                out string reason)
                => _inner is IFoxRunDeferredSessionProvider deferred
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
