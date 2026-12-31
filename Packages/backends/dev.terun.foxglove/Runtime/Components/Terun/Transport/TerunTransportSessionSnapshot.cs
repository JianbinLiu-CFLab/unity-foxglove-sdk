// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Extracted from TerunTransportProviderRegistry.cs (TerunTransportSessionSnapshot).

using System;
using System.Collections.Generic;
using System.Threading;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// Frozen set of provider sessions. Registry changes cannot alter this
    /// instance; disposal releases each unique captured session exactly once.
    /// </summary>
    public sealed class TerunTransportSessionSnapshot : IDisposable
    {
        private readonly ITerunTransportSession[] _allSessions;
        private readonly IReadOnlyList<TerunTransportId> _publishIdView;
        private readonly IReadOnlyList<ITerunTransportSession> _publishView;
        private readonly IReadOnlyList<ITerunTransportSession> _allView;
        private int _disposed;

        internal TerunTransportSessionSnapshot(
            ulong generation,
            ITerunTransportSession[] publishTransports,
            ITerunTransportSession subscribeTransport,
            ITerunTransportSession[] allSessions)
        {
            Generation = generation;
            var publishCopy = (ITerunTransportSession[])publishTransports.Clone();
            _publishView = Array.AsReadOnly(publishCopy);
            var publishIds = new TerunTransportId[publishCopy.Length];
            for (var index = 0; index < publishCopy.Length; index++)
                publishIds[index] = publishCopy[index].Id;
            _publishIdView = Array.AsReadOnly(publishIds);
            SubscribeTransport = subscribeTransport;
            _allSessions = (ITerunTransportSession[])allSessions.Clone();
            _allView = Array.AsReadOnly(_allSessions);
        }

        public ulong Generation { get; }
        internal bool IsDisposed => Volatile.Read(ref _disposed) != 0;
        internal IReadOnlyList<TerunTransportId> InheritedPublishIds { get; set; }
        public IReadOnlyList<TerunTransportId> PublishTransportIds =>
            _publishIdView;
        public IReadOnlyList<ITerunTransportSession> PublishTransports => _publishView;
        public IReadOnlyList<ITerunTransportSession> AllTransports => _allView;
        public ITerunTransportSession SubscribeTransport { get; }

        public bool TryGetPublishTransport(
            TerunTransportId id,
            out ITerunTransportSession session)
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
            TerunTransportId id,
            out ITerunTransportSession session)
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
        public IReadOnlyList<TerunTransportStatusSnapshot> CaptureStatuses()
        {
            var result = new List<TerunTransportStatusSnapshot>(
                _allSessions.Length);
            for (var index = 0; index < _allSessions.Length; index++)
            {
                var session = _allSessions[index];
                var selectedDirections = SelectedDirections(session);
                TerunTransportStatusSnapshot status;
                try
                {
                    if (!(session is ITerunTransportStatusSource source))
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
                                 & TerunTransportCapabilities.Publish) != 0)
                            || status.Subscribe.Selected
                            != ((selectedDirections
                                 & TerunTransportCapabilities.Subscribe) != 0))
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

        private TerunTransportCapabilities SelectedDirections(
            ITerunTransportSession session)
        {
            var selected = (TerunTransportCapabilities)0;
            for (var index = 0; index < _publishView.Count; index++)
            {
                if (ReferenceEquals(_publishView[index], session))
                {
                    selected |= TerunTransportCapabilities.Publish;
                    break;
                }
            }
            if (ReferenceEquals(SubscribeTransport, session))
                selected |= TerunTransportCapabilities.Subscribe;
            return selected;
        }

        private static TerunTransportStatusSnapshot FailureStatus(
            ITerunTransportSession session,
            TerunTransportCapabilities selectedDirections,
            string code,
            string message)
        {
            var diagnostic = new TerunTransportDiagnostic(code, message);
            var publishSelected =
                (selectedDirections
                 & TerunTransportCapabilities.Publish) != 0;
            var subscribeSelected =
                (selectedDirections
                 & TerunTransportCapabilities.Subscribe) != 0;
            return new TerunTransportStatusSnapshot(
                session.Id,
                session.Generation,
                publishSelected
                    ? new TerunTransportDirectionStatus(
                        TerunTransportDirection.Publish,
                        selected: true,
                        TerunTransportObservedState.Failed,
                        0,
                        0,
                        0,
                        diagnostic)
                    : TerunTransportDirectionStatus.Unselected(
                        TerunTransportDirection.Publish),
                subscribeSelected
                    ? new TerunTransportDirectionStatus(
                        TerunTransportDirection.Subscribe,
                        selected: true,
                        TerunTransportObservedState.Failed,
                        0,
                        0,
                        0,
                        diagnostic)
                    : TerunTransportDirectionStatus.Unselected(
                        TerunTransportDirection.Subscribe));
        }
    }
}
