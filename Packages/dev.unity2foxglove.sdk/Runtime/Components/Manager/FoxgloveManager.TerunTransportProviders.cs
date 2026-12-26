// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Manager-local neutral Terun transport selection and session capture.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Unity.FoxgloveSDK.IO;
using UnityEngine;
using UnityEngine.Serialization;

namespace Unity.FoxgloveSDK.Components
{
    public partial class FoxgloveManager
    {
        [FormerlySerializedAs("_foxRunPublishTransportIds")]
        [SerializeField]
        private string[] _terunPublishTransportIds =
        {
            FoxgloveWebSocketTransport.Id
        };

        [FormerlySerializedAs("_foxRunSubscribeTransportId")]
        [SerializeField]
        private string _terunSubscribeTransportId =
            FoxgloveWebSocketTransport.Id;

        private readonly TerunTransportProviderRegistry
            _terunTransportProviderRegistry =
                new TerunTransportProviderRegistry();

        private BuiltInFoxgloveTransportProvider _builtInFoxgloveTransportProvider;
        private TerunTransportSessionSnapshot _activeTerunTransportSession;
        private TerunTransportSessionCaptureError?
            _lastTerunTransportSessionCaptureError;
        private readonly TerunTransportCoordinator _terunTransportCoordinator =
            new TerunTransportCoordinator();
        private bool _startServerAfterTransportCapture;

        /// <summary>Frozen neutral Provider sessions for the current Manager lifetime.</summary>
        public TerunTransportSessionSnapshot ActiveTerunTransportSession =>
            _activeTerunTransportSession;

        /// <summary>
        /// Current observed Provider states. With no captured session this is
        /// empty; configured capture failures remain explicit through
        /// <see cref="LastTerunTransportSessionCaptureError"/>.
        /// </summary>
        public IReadOnlyList<TerunTransportStatusSnapshot>
            CaptureTerunTransportStatuses()
            => _activeTerunTransportSession?.CaptureStatuses()
               ?? Array.Empty<TerunTransportStatusSnapshot>();

        public IReadOnlyList<TerunTransportRetirementInfo>
            CaptureRetiredTerunTransportWorkers()
            => TerunTransportRetirementOwner.Shared.CaptureRetired();

        public IReadOnlyList<TerunTransportRetirementExitInfo>
            CaptureTerunTransportWorkerFinalExits()
            => TerunTransportRetirementOwner.Shared.CaptureFinalExits();

        public TerunTransportSessionCaptureError?
            LastTerunTransportSessionCaptureError =>
                _lastTerunTransportSessionCaptureError;

        /// <summary>Canonical configured publish IDs for the next Manager session.</summary>
        public IReadOnlyList<TerunTransportId> ConfiguredTerunPublishTransportIds
        {
            get
            {
                return TerunTransportSelection.TryCreate(
                    _terunPublishTransportIds ?? Array.Empty<string>(),
                    subscriptionsEnabled: false,
                    subscribeTransportId: null,
                    out var selection,
                    out _)
                        ? selection.PublishTransportIds
                        : Array.Empty<TerunTransportId>();
            }
        }

        /// <summary>Configured subscribe ID for the next Manager session.</summary>
        public TerunTransportId ConfiguredTerunSubscribeTransportId =>
            TerunTransportId.TryCreate(
                _terunSubscribeTransportId,
                out var configured)
                    ? configured
                    : default;

        /// <summary>
        /// Register one same-GameObject Provider. Duplicate instances claiming
        /// the same ID remain conflicted until only one is registered.
        /// </summary>
        public TerunTransportRegistrationResult RegisterTerunTransportProvider(
            ITerunTransportProvider provider)
        {
            if (provider is Component component
                && !ReferenceEquals(component.gameObject, gameObject))
            {
                throw new InvalidOperationException(
                    "Terun transport Providers must register with the Manager on the same GameObject.");
            }

            return _terunTransportProviderRegistry.Register(provider);
        }

        /// <summary>Idempotently remove one Provider from next-session selection.</summary>
        public bool UnregisterTerunTransportProvider(
            ITerunTransportProvider provider)
            => _terunTransportProviderRegistry.Unregister(provider);

        /// <summary>
        /// Replaces the next-session neutral selection. Active snapshots are
        /// immutable and are not recaptured.
        /// </summary>
        public void ConfigureTerunTransports(
            IEnumerable<string> publishTransportIds,
            bool subscriptionsEnabled,
            string subscribeTransportId)
        {
            var selection = new TerunTransportSelection(
                publishTransportIds,
                subscriptionsEnabled,
                subscribeTransportId);
            var publish = new string[selection.PublishTransportIds.Count];
            for (var i = 0; i < publish.Length; i++)
                publish[i] = selection.PublishTransportIds[i].Value;
            _terunPublishTransportIds = publish;
            _terunSubscribeTransportId = selection.SubscribeTransportId?.Value
                                          ?? string.Empty;
            _enableTerunInbound = subscriptionsEnabled;
        }

        internal bool BeginTerunTransportSessionIfNeeded()
        {
            if (_activeTerunTransportSession != null)
                return true;

            EnsureBuiltInFoxgloveProviderRegistered();
            RegisterSameObjectTransportProviders();

            var generation = Math.Max(
                _terunPublishSessionState.Current.SessionGeneration,
                _terunSubscriptionSessionState.Current.SessionGeneration);
            if (generation == ulong.MaxValue)
                throw new InvalidOperationException(
                    "Terun transport session generation is exhausted.");

            if (!TryCreateCapturedTransportSelection(
                    out var selection,
                    out var selectionReason))
            {
                var configuredText = _enableTerunInbound
                    ? _terunSubscribeTransportId
                    : (_terunPublishTransportIds ?? Array.Empty<string>())
                        .FirstOrDefault();
                TerunTransportId.TryCreate(
                    configuredText,
                    out var configuredId);
                return ReportTerunTransportSessionCaptureFailure(
                    new TerunTransportSessionCaptureError(
                        TerunTransportSessionCaptureFailure.Missing,
                        configuredId,
                        "Configured transport selection is invalid: "
                        + selectionReason));
            }

            var inherited = ConfiguredTerunPublishTransportIds;
            if (!_terunTransportProviderRegistry.TryCaptureSession(
                    selection,
                    generation + 1UL,
                    out _activeTerunTransportSession,
                    out var failure))
            {
                return ReportTerunTransportSessionCaptureFailure(
                    failure);
            }

            _lastTerunTransportSessionCaptureError = null;
            TerunProviderDiagnostics.BeginGeneration(
                _activeTerunTransportSession.Generation);
            _terunTransportCoordinator.SetSession(_activeTerunTransportSession, inherited);
            return true;
        }

        internal void EndTerunTransportSession()
        {
            var snapshot = _activeTerunTransportSession;
            _activeTerunTransportSession = null;
            _terunTransportCoordinator.ClearSession();
            snapshot?.Dispose();
        }

        internal TerunTransportPublishResult PublishTerunTransport(
            string providerId,
            in TerunTransportPublishRoute route)
        {
            TerunTransportId id;
            try
            {
                id = new TerunTransportId(providerId);
            }
            catch (ArgumentException ex)
            {
                return TerunTransportPublishResult.Rejected(ex.Message);
            }

            var snapshot = _activeTerunTransportSession;
            if (snapshot == null
                || !snapshot.TryGetPublishTransport(id, out var session))
            {
                return TerunTransportPublishResult.Unavailable(
                    "The selected Provider is not present in the frozen transport session.");
            }

            try
            {
                return session.Publish(in route);
            }
            catch (Exception ex)
            {
                TerunProviderDiagnostics.Record(
                    session.Id.Value,
                    "Publish",
                    ex,
                    session.Generation,
                    route.Topic);
                return TerunTransportPublishResult.Failed(ex.Message);
            }
        }

        /// <summary>
        /// Maps and publishes one ordinary publisher value through a selected,
        /// frozen Provider session. No optional package type crosses this API.
        /// </summary>
        public TerunTransportPublishResult PublishOrdinaryTransport(
            string providerId,
            in TerunOrdinaryPayloadRequest request)
        {
            if (SuppressLivePublishersForReplay)
                return TerunTransportPublishResult.Unavailable("Live publishing is disabled during replay.");
            TerunTransportId id;
            try
            {
                id = new TerunTransportId(providerId);
            }
            catch (ArgumentException exception)
            {
                return TerunTransportPublishResult.Rejected(exception.Message);
            }

            var snapshot = _activeTerunTransportSession;
            if (snapshot == null
                || !snapshot.TryGetPublishTransport(id, out var session))
            {
                return TerunTransportPublishResult.Unavailable(
                    "The selected Provider is not present in the frozen transport session.");
            }
            if (!(session is ITerunOrdinaryPayloadMapper mapper))
            {
                return TerunTransportPublishResult.Rejected(
                    "The selected Provider does not map ordinary publisher payloads.");
            }

            try
            {
                if (mapper is ITerunOrdinaryValueSession typed
                    && typed.TryPublishOrdinaryValue(in request, out var result))
                    return result;
                if (!mapper.TryMap(in request, out var contribution, out var reason))
                {
                    return TerunTransportPublishResult.Rejected(reason);
                }

                var route = new TerunTransportPublishRoute(
                    request.StablePublisherId,
                    request.Topic,
                    contribution.LogicalSchemaName,
                    contribution.Payload,
                    request.LogTimeNs,
                    request.Sequence,
                    request.DeliveryPolicy,
                    contribution.MessageEncoding,
                    contribution.SchemaEncoding);
                return session.Publish(in route);
            }
            catch (Exception exception)
            {
                TerunProviderDiagnostics.Record(
                    session.Id.Value,
                    "PublishOrdinary",
                    exception,
                    session.Generation,
                    request.Topic);
                return TerunTransportPublishResult.Failed(exception.Message);
            }
        }

        /// <summary>
        /// True when the frozen session holds an ordinary-payload Provider
        /// mapper selected by the same inherited IDs that ordinary fan-out uses.
        /// </summary>
        public bool HasOrdinaryTransportDemand
        {
            get
            {
                var sessions = _activeTerunTransportSession?.PublishTransports;
                if (sessions == null || SuppressLivePublishersForReplay)
                    return false;
                for (var index = 0; index < sessions.Count; index++)
                    if (sessions[index] is ITerunOrdinaryPayloadMapper
                        && _terunTransportCoordinator.SelectsOrdinary(sessions[index].Id))
                        return true;
                return false;
            }
        }

        /// <summary>
        /// Fan out one captured ordinary value to every selected Provider
        /// mapper in the frozen session. The value is captured once by the
        /// publisher; each Provider owns only its wire mapping.
        /// </summary>
        public TerunOrdinaryTransportFanoutResult PublishOrdinaryTransports(
            in TerunOrdinaryPayloadRequest request)
        {
            return SuppressLivePublishersForReplay ? default : _terunTransportCoordinator.PublishOrdinary(in request);
        }

        /// <summary>
        /// Fan out one captured generated topic to each selected Provider
        /// which owns a physical emitter for that generated source.
        /// </summary>
        public TerunGeneratedTransportFanoutResult
            PublishGeneratedTransports(
                ITerunGeneratedTransportSource source,
                int topicIndex,
                string topic,
                IReadOnlyList<string> explicitTransportIds,
                ulong logTimeNs,
                string suppressedTransportId = "",
                ulong suppressedGeneration = 0)
        {
            if (SuppressLivePublishersForReplay)
                return default;
            return _terunTransportCoordinator.PublishGenerated(
                source,
                topicIndex,
                topic,
                explicitTransportIds,
                logTimeNs,
                suppressedTransportId,
                suppressedGeneration);
        }

        internal bool IsActiveTerunPublishTransport(
            string transportId,
            ulong generation)
        {
            if (generation == 0
                || string.IsNullOrWhiteSpace(transportId))
            {
                return false;
            }
            TerunTransportId id;
            try
            {
                id = new TerunTransportId(transportId);
            }
            catch (ArgumentException)
            {
                return false;
            }
            return _activeTerunTransportSession != null
                   && _activeTerunTransportSession.TryGetPublishTransport(
                       id,
                       out var session)
                   && session.Generation == generation;
        }

        /// <summary>Resolve one schema from a frozen Provider session.</summary>
        public bool TryResolveTransportSchema(
            string providerId,
            in TerunTransportSchemaRequest request,
            out TerunTransportSchemaContribution contribution,
            out string reason)
        {
            contribution = default;
            reason = string.Empty;
            TerunTransportId id;
            try
            {
                id = new TerunTransportId(providerId);
            }
            catch (ArgumentException exception)
            {
                reason = exception.Message;
                return false;
            }

            var snapshot = _activeTerunTransportSession;
            if (snapshot == null
                || !snapshot.TryGetPublishTransport(id, out var session))
            {
                reason =
                    "The selected Provider is not present in the frozen transport session.";
                return false;
            }
            if (!(session is ITerunTransportSchemaContributor contributor))
            {
                reason = "The selected Provider does not contribute schemas.";
                return false;
            }
            try
            {
                if (!contributor.TryResolveSchema(
                        in request,
                        out contribution,
                        out reason))
                {
                    contribution = default;
                    return false;
                }
                if (string.IsNullOrWhiteSpace(contribution.StableSchemaId))
                {
                    contribution = default;
                    reason =
                        "Provider returned an invalid schema contribution without a stable schema ID.";
                    return false;
                }
                return true;
            }
            catch (Exception exception)
            {
                contribution = default;
                reason = exception.Message;
                return false;
            }
        }

        /// <summary>
        /// Builds one immutable-by-convention decode-options snapshot. Caller
        /// factories retain order and precede Provider and SDK built-ins.
        /// </summary>
        public McapDecodeOptions CreateMcapDecodeOptionsSnapshot(
            McapDecodeOptions callerOptions = null)
        {
            callerOptions ??= new McapDecodeOptions();
            var snapshot = new McapDecodeOptions
            {
                UseBuiltInDecoders = callerOptions.UseBuiltInDecoders,
                FailurePolicy = callerOptions.FailurePolicy,
                DecoderFactories = new List<IMcapMessageDecoderFactory>()
            };
            var stableIds = new HashSet<string>(StringComparer.Ordinal);
            AppendStableFactories(
                callerOptions.DecoderFactories,
                snapshot.DecoderFactories,
                stableIds);

            var sessions = _activeTerunTransportSession?.AllTransports;
            if (sessions == null)
                return snapshot;
            for (var index = 0; index < sessions.Count; index++)
            {
                if (!(sessions[index] is ITerunMcapDecoderContribution contribution))
                    continue;
                var factory = contribution.CreateFactory();
                AppendStableFactories(
                    new[] { factory },
                    snapshot.DecoderFactories,
                    stableIds);
            }
            return snapshot;
        }

        private static void AppendStableFactories(
            IEnumerable<IMcapMessageDecoderFactory> source,
            ICollection<IMcapMessageDecoderFactory> destination,
            ISet<string> stableIds)
        {
            if (source == null)
                return;
            foreach (var factory in source)
            {
                if (factory == null)
                {
                    throw new ArgumentException(
                        "MCAP decoder factory snapshots reject null entries.",
                        nameof(source));
                }
                if (!(factory is IStableMcapMessageDecoderFactory stable)
                    || string.IsNullOrWhiteSpace(stable.StableDecoderId))
                {
                    throw new ArgumentException(
                        "MCAP decoder factories require a non-empty stable decoder ID.",
                        nameof(source));
                }
                if (!stableIds.Add(stable.StableDecoderId))
                {
                    throw new ArgumentException(
                        "Duplicate MCAP decoder factory ID: "
                        + stable.StableDecoderId,
                        nameof(source));
                }
                destination.Add(factory);
            }
        }

        private bool TryCreateCapturedTransportSelection(
            out TerunTransportSelection selection,
            out string reason)
        {
            var configured = _terunPublishTransportIds
                             ?? Array.Empty<string>();
            var publishIds = new HashSet<string>(
                configured,
                StringComparer.Ordinal);
            var loaded =
                TerunLoadedSceneContractProbe.CaptureLoadedScenes();
            foreach (var id in loaded.ExplicitPublishTransportIds)
                publishIds.Add(id);

            var publish = new string[publishIds.Count];
            publishIds.CopyTo(publish);
            Array.Sort(publish, StringComparer.Ordinal);
            return TerunTransportSelection.TryCreate(
                publish,
                _enableTerunInbound,
                _enableTerunInbound
                    ? _terunSubscribeTransportId
                    : null,
                out selection,
                out reason);
        }

        private bool ReportTerunTransportSessionCaptureFailure(
            TerunTransportSessionCaptureError failure)
        {
            var shouldReport =
                !_lastTerunTransportSessionCaptureError.HasValue
                || _lastTerunTransportSessionCaptureError.Value.Code
                    != failure.Code
                || _lastTerunTransportSessionCaptureError.Value.TransportId
                    != failure.TransportId
                || !string.Equals(
                    _lastTerunTransportSessionCaptureError.Value.Reason,
                    failure.Reason,
                    StringComparison.Ordinal);
            _lastTerunTransportSessionCaptureError = failure;
            if (shouldReport)
            {
                Debug.LogWarning(
                    "[Terun] Transport session capture failed closed for '"
                    + (failure.TransportId.Value ?? "<unconfigured>")
                    + "': "
                    + failure.Reason);
            }
            return false;
        }

        private void EnsureBuiltInFoxgloveProviderRegistered()
        {
            _builtInFoxgloveTransportProvider ??=
                new BuiltInFoxgloveTransportProvider(this);
            _terunTransportProviderRegistry.Register(
                _builtInFoxgloveTransportProvider);
        }

        private void RegisterSameObjectTransportProviders()
        {
            var components = GetComponents<MonoBehaviour>();
            for (var i = 0; i < components.Length; i++)
            {
                if (components[i] == null)
                    continue;
                if (!components[i].isActiveAndEnabled)
                    continue;
                if (components[i] is ITerunTransportProvider provider)
                    RegisterTerunTransportProvider(provider);
            }
        }

        private sealed class BuiltInFoxgloveTransportProvider :
            ITerunTransportProvider
        {
            private readonly FoxgloveManager _manager;

            internal BuiltInFoxgloveTransportProvider(FoxgloveManager manager)
            {
                _manager = manager;
            }

            public TerunTransportId Id => FoxgloveWebSocketTransport.TransportId;
            public TerunTransportCapabilities Capabilities =>
                TerunTransportCapabilities.Publish
                | TerunTransportCapabilities.Subscribe;
            public TerunTransportLifecycleState LifecycleState =>
                TerunTransportLifecycleState.Available;

            public bool TryCaptureSession(
                ulong generation,
                out ITerunTransportSession session,
                out string reason)
            {
                session = new BuiltInFoxgloveTransportSession(_manager, generation);
                reason = string.Empty;
                return true;
            }
        }

        private sealed class BuiltInFoxgloveTransportSession :
            ITerunTransportSession,
            ITerunTransportStatusSource
        {
            private FoxgloveManager _manager;

            internal BuiltInFoxgloveTransportSession(
                FoxgloveManager manager,
                ulong generation)
            {
                _manager = manager;
                Generation = generation;
            }

            public TerunTransportId Id => FoxgloveWebSocketTransport.TransportId;
            public TerunTransportCapabilities Capabilities =>
                TerunTransportCapabilities.Publish
                | TerunTransportCapabilities.Subscribe;
            public ulong Generation { get; }

            public TerunTransportStatusSnapshot CaptureStatus(
                TerunTransportCapabilities selectedDirections)
            {
                var manager = _manager;
                var state = manager != null && manager.IsRunning
                    ? TerunTransportObservedState.Ready
                    : TerunTransportObservedState.Stopped;
                var publishSelected =
                    (selectedDirections
                     & TerunTransportCapabilities.Publish) != 0;
                var subscribeSelected =
                    (selectedDirections
                     & TerunTransportCapabilities.Subscribe) != 0;
                return new TerunTransportStatusSnapshot(
                    Id,
                    Generation,
                    publishSelected
                        ? new TerunTransportDirectionStatus(
                            TerunTransportDirection.Publish,
                            selected: true,
                            state,
                            0,
                            0,
                            0)
                        : TerunTransportDirectionStatus.Unselected(
                            TerunTransportDirection.Publish),
                    subscribeSelected
                        ? new TerunTransportDirectionStatus(
                            TerunTransportDirection.Subscribe,
                            selected: true,
                            state,
                            0,
                            0,
                            0)
                        : TerunTransportDirectionStatus.Unselected(
                            TerunTransportDirection.Subscribe));
            }

            public TerunTransportPublishResult Publish(
                in TerunTransportPublishRoute route)
            {
                var manager = _manager;
                if (manager == null)
                    return TerunTransportPublishResult.Unavailable(
                        "Foxglove transport session has ended.");

                var payload = ExactArray(route.Payload);
                try
                {
                    switch (route.MessageEncoding)
                    {
                        case "json":
                            manager.PublishTerunJsonBytes(
                                route.Topic,
                                route.LogicalSchemaName,
                                payload,
                                route.LogTimeNs);
                            return TerunTransportPublishResult.Accepted();
                        case "protobuf":
                            manager.PublishProtoFromTerun(
                                route.Topic,
                                route.LogicalSchemaName,
                                payload,
                                route.LogTimeNs);
                            return TerunTransportPublishResult.Accepted();
                        case "msgpack":
                            manager.PublishTerunMessagePackBytes(
                                route.Topic,
                                payload,
                                route.LogTimeNs);
                            return TerunTransportPublishResult.Accepted();
                        default:
                            return TerunTransportPublishResult.Rejected(
                                "Foxglove transport requires json, protobuf, or msgpack encoding.");
                    }
                }
                catch (Exception ex)
                {
                    TerunProviderDiagnostics.Record(
                        Id.Value,
                        "Publish",
                        ex,
                        Generation,
                        route.Topic);
                    return TerunTransportPublishResult.Failed(ex.Message);
                }
            }

            public TerunTransportSubscribeResult Subscribe(
                in TerunTransportSubscribeRoute route)
                => TerunTransportSubscribeResult.Unavailable(
                    "Generated Foxglove subscription bindings own inbound registration.");

            public void Dispose()
            {
                _manager = null;
            }

            private static byte[] ExactArray(ReadOnlyMemory<byte> payload)
            {
                if (MemoryMarshal.TryGetArray(payload, out var segment)
                    && segment.Array != null
                    && segment.Offset == 0
                    && segment.Count == segment.Array.Length)
                {
                    return segment.Array;
                }

                return payload.ToArray();
            }
        }
    }
}
