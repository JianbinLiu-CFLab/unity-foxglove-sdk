// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Unity.FoxgloveSDK.Core
{
    internal enum ReplayCursorDispatchPath { Range, Snapshot }

    internal enum ReplayCursorDispatchIssue
    {
        QueryFailed, QueueFull, ReplayUnavailable, SeekUnsupported, Cancelled
    }

    internal sealed class ExternalReplayCursorProgress
    {
        private readonly object _gate = new();
        private readonly Func<long> _readTimestamp;
        private readonly long _timestampFrequency;
        private string _scope = Guid.NewGuid().ToString("N");
        private ulong _nextId;
        private ExternalReplayCursorReceipt _latestAccepted;
        private ReplayCursorDispatch? _lastDispatched;
        private ReplayCursorDispatchIssue? _issue;

        internal ExternalReplayCursorProgress(Func<long> readTimestamp = null, long timestampFrequency = 0)
        {
            _readTimestamp = readTimestamp ?? (() => Stopwatch.GetTimestamp());
            _timestampFrequency = timestampFrequency > 0 ? timestampFrequency : Stopwatch.Frequency;
        }

        internal long ReadTimestamp() => _readTimestamp();

        internal string CaptureScope()
        {
            lock (_gate)
                return _scope;
        }

        internal ExternalReplayCursorProgressSnapshot ReadSnapshot(
            string expectedScope, ReplayCursorAdmissionView admission = null)
        {
            lock (_gate)
            {
                if (_scope == null || _scope != expectedScope || (admission != null && !admission.IsCurrent))
                    return null;

                var scope = admission == null ? _latestAccepted?.Scope ?? _scope : ScopeFor(admission);
                var latest = _latestAccepted?.Scope == scope ? _latestAccepted : null;
                double? ageMs = IsOutstanding(latest)
                    ? ElapsedMilliseconds(latest.AdmittedAt, ReadTimestamp())
                    : (double?)null;
                return new ExternalReplayCursorProgressSnapshot(
                    scope, latest, latest == null ? null : _lastDispatched, latest == null ? null : _issue, ageMs);
            }
        }

        internal ExternalReplayCursorReceipt Accept(
            TickCoordinator coordinator, ReplayCursorAdmissionView admission, ReplayCursorRequest request)
        {
            lock (_gate)
            {
                if (_latestAccepted != null && !ReferenceEquals(_latestAccepted.Admission, admission))
                    ClearRecords(_scope);
                _latestAccepted = new ExternalReplayCursorReceipt(
                    coordinator, admission, request, ScopeFor(admission), ++_nextId, ReadTimestamp());
                _issue = null;
                return _latestAccepted;
            }
        }

        internal void RecordDispatch(
            ExternalReplayCursorReceipt receipt, ReplayCursorDispatchPath path, int messageCount, long finishedAt)
        {
            lock (_gate)
            {
                if (_latestAccepted == null || receipt.Scope != _latestAccepted.Scope
                    || (_lastDispatched.HasValue && receipt.Id <= _lastDispatched.Value.Receipt.Id)
                    || (ReferenceEquals(receipt, _latestAccepted) && _issue.HasValue))
                    return;

                _lastDispatched = new ReplayCursorDispatch(
                    receipt, path, messageCount, ElapsedMilliseconds(receipt.AdmittedAt, finishedAt));
            }
        }

        internal void RecordIssue(ExternalReplayCursorReceipt receipt, ReplayCursorDispatchIssue issue)
        {
            lock (_gate)
            {
                if (IsOutstanding(receipt))
                    _issue = issue;
            }
        }

        internal void ResetScope()
        {
            lock (_gate)
            {
                if (_scope != null)
                    ClearRecords(Guid.NewGuid().ToString("N"));
            }
        }

        internal void Revoke()
        {
            lock (_gate)
                ClearRecords(null);
        }

        private void ClearRecords(string scope)
        {
            _scope = scope;
            _nextId = 0;
            _latestAccepted = null;
            _lastDispatched = null;
            _issue = null;
        }

        private bool IsOutstanding(ExternalReplayCursorReceipt receipt)
            => receipt != null && ReferenceEquals(receipt, _latestAccepted) && !_issue.HasValue
                && (!_lastDispatched.HasValue || _lastDispatched.Value.Receipt.Id != receipt.Id);

        private string ScopeFor(ReplayCursorAdmissionView admission) => _scope + "-" + admission.Epoch;

        private double ElapsedMilliseconds(long admittedAt, long observedAt)
            => observedAt > admittedAt ? (observedAt - (double)admittedAt) * 1000d / _timestampFrequency : 0d;
    }

    internal sealed class ExternalReplayCursorReceipt
    {
        private readonly TickCoordinator _coordinator;

        internal ExternalReplayCursorReceipt(
            TickCoordinator coordinator, ReplayCursorAdmissionView admission, ReplayCursorRequest request,
            string scope, ulong id, long admittedAt)
        {
            _coordinator = coordinator;
            Admission = admission;
            Lease = request.GenerationLease;
            Scope = scope;
            Id = id;
            Sequence = request.Sequence;
            TargetTimeNs = request.TimeNs;
            AdmittedAt = admittedAt;
        }

        internal ReplayCursorAdmissionView Admission { get; }
        internal ReplayCursorGenerationLease Lease { get; }
        internal string Scope { get; }
        internal ulong Id { get; }
        internal long Sequence { get; }
        internal ulong TargetTimeNs { get; }
        internal long AdmittedAt { get; }

        internal bool CanDispatch() => _coordinator.CanDispatchExternalCursor(this);

        internal void ReportIssue(ReplayCursorDispatchIssue issue)
            => _coordinator.ReportExternalCursorIssue(this, issue);

        internal void ReportDispatch(
            ReplayController replay, long callbackGeneration, ReplayCursorDispatchPath path, int messageCount)
        {
            var finishedAt = Lease.Progress.ReadTimestamp();
            _coordinator.ReportExternalCursorDispatch(this, replay, callbackGeneration, path, messageCount, finishedAt);
        }
    }

    internal readonly struct ReplayCursorDispatch
    {
        internal ReplayCursorDispatch(
            ExternalReplayCursorReceipt receipt, ReplayCursorDispatchPath path, int messageCount, double latencyMs)
        {
            Receipt = receipt;
            Path = path;
            MessageCount = messageCount;
            LatencyMs = latencyMs;
        }

        internal ExternalReplayCursorReceipt Receipt { get; }
        internal ReplayCursorDispatchPath Path { get; }
        internal int MessageCount { get; }
        internal double LatencyMs { get; }
    }

    internal sealed class ExternalReplayCursorProgressSnapshot
    {
        internal ExternalReplayCursorProgressSnapshot(
            string scope, ExternalReplayCursorReceipt latestAccepted, ReplayCursorDispatch? lastDispatched,
            ReplayCursorDispatchIssue? issue, double? pendingAgeMs)
        {
            Scope = scope;
            LatestAccepted = latestAccepted;
            LastDispatched = lastDispatched;
            Issue = issue;
            PendingAgeMs = pendingAgeMs;
        }

        internal string Scope { get; }
        internal ExternalReplayCursorReceipt LatestAccepted { get; }
        internal ReplayCursorDispatch? LastDispatched { get; }
        internal ReplayCursorDispatchIssue? Issue { get; }
        internal double? PendingAgeMs { get; }

        internal string ToJson()
        {
            var accepted = ReceiptJson(LatestAccepted);
            var dispatched = ReceiptJson(LastDispatched?.Receipt);
            if (LastDispatched.HasValue)
            {
                var finished = LastDispatched.Value;
                dispatched["path"] = finished.Path == ReplayCursorDispatchPath.Range ? "range" : "snapshot";
                dispatched["messageCount"] = finished.MessageCount;
                dispatched["dispatchLatencyMs"] = finished.LatencyMs;
            }

            return new JObject
            {
                ["scope"] = Scope,
                ["latestAccepted"] = accepted,
                ["lastDispatched"] = dispatched,
                ["issue"] = Issue.HasValue ? new JObject
                {
                    ["id"] = LatestAccepted.Id.ToString(CultureInfo.InvariantCulture),
                    ["code"] = IssueCode(Issue.Value)
                } : null,
                ["pendingAgeMs"] = new JValue(PendingAgeMs)
            }.ToString(Formatting.None);
        }

        private static JObject ReceiptJson(ExternalReplayCursorReceipt receipt)
        {
            if (receipt == null)
                return null;

            return new JObject
            {
                ["id"] = receipt.Id.ToString(CultureInfo.InvariantCulture),
                ["sequence"] = receipt.Sequence.ToString(CultureInfo.InvariantCulture),
                ["targetTime"] = new JObject
                {
                    ["sec"] = receipt.TargetTimeNs / 1_000_000_000UL,
                    ["nsec"] = receipt.TargetTimeNs % 1_000_000_000UL
                }
            };
        }

        private static string IssueCode(ReplayCursorDispatchIssue issue)
            => issue switch
            {
                ReplayCursorDispatchIssue.QueryFailed => "queryFailed",
                ReplayCursorDispatchIssue.QueueFull => "queueFull",
                ReplayCursorDispatchIssue.ReplayUnavailable => "replayUnavailable",
                ReplayCursorDispatchIssue.SeekUnsupported => "seekUnsupported",
                ReplayCursorDispatchIssue.Cancelled => "cancelled",
                _ => throw new ArgumentOutOfRangeException(nameof(issue))
            };
    }
}
