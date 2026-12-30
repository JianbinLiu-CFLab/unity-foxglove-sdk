// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Direct, reflection-free generated member access shared with providers.

using System;
using System.Collections.Generic;
using System.Linq;
using Terun;

namespace Unity.FoxgloveSDK.Components
{
    public interface ITerunGeneratedMemberAccess
    {
        string StableMemberId { get; }
        Type ValueType { get; }
        string Topic { get; }
        string LogicalSchemaName { get; }
        TerunFlow Flow { get; }
        IReadOnlyList<string> PublishTransportIds { get; }
        string SubscribeTransportId { get; }
        TerunEncoding DeclaredEncoding { get; }
        TerunDeliveryPolicy DeliveryPolicy { get; }
        bool CanRead { get; }
        bool CanWrite { get; }
        object ReadBoxed();
        bool TryWriteBoxed(object value);
    }

    /// <summary>
    /// Neutral generated surface. Optional Provider partials consume the same
    /// stable accessors without reflecting over user fields or properties.
    /// </summary>
    public interface ITerunGeneratedTransportSource
    {
        int TerunTransport_MemberCount { get; }
        ITerunGeneratedMemberAccess TerunTransport_GetMember(int index);
        ulong TerunTransport_GetCaptureSequence(int topicIndex);
    }

    /// <summary>
    /// A generated partial constructs this once with direct method-group
    /// delegates. Provider hot paths invoke those delegates and never inspect
    /// fields or properties through reflection.
    /// </summary>
    public sealed class TerunGeneratedMemberAccess<T> : ITerunGeneratedMemberAccess
    {
        private readonly Func<T> _read;
        private readonly Action<T> _write;
        private readonly IReadOnlyList<string> _publishTransportIds;

        public TerunGeneratedMemberAccess(
            string stableMemberId,
            Func<T> read,
            Action<T> write = null)
            : this(
                stableMemberId,
                string.Empty,
                string.Empty,
                TerunFlow.Publish,
                null,
                null,
                (TerunEncoding)0,
                TerunDeliveryPolicy.ProviderDefault,
                read,
                write)
        {
        }

        public TerunGeneratedMemberAccess(
            string stableMemberId,
            string topic,
            string logicalSchemaName,
            TerunFlow flow,
            IReadOnlyList<string> publishTransportIds,
            string subscribeTransportId,
            TerunEncoding declaredEncoding,
            TerunDeliveryPolicy deliveryPolicy,
            Func<T> read,
            Action<T> write = null)
        {
            if (string.IsNullOrWhiteSpace(stableMemberId))
                throw new ArgumentException(
                    "Stable member ID cannot be empty.",
                    nameof(stableMemberId));
            StableMemberId = stableMemberId;
            Topic = topic ?? string.Empty;
            LogicalSchemaName = logicalSchemaName ?? string.Empty;
            Flow = flow;
            _publishTransportIds = publishTransportIds == null
                ? null
                : Array.AsReadOnly(
                    publishTransportIds
                        .Select(value => new TerunTransportId(value).Value)
                        .OrderBy(value => value, StringComparer.Ordinal)
                        .Distinct(StringComparer.Ordinal)
                        .ToArray());
            SubscribeTransportId = subscribeTransportId == null
                ? null
                : new TerunTransportId(subscribeTransportId).Value;
            DeclaredEncoding = declaredEncoding;
            DeliveryPolicy = deliveryPolicy;
            _read = read;
            _write = write;
            if (_read == null && _write == null)
                throw new ArgumentException(
                    "At least one generated accessor is required.");
        }

        public string StableMemberId { get; }
        public Type ValueType => typeof(T);
        public string Topic { get; }
        public string LogicalSchemaName { get; }
        public TerunFlow Flow { get; }
        public IReadOnlyList<string> PublishTransportIds =>
            _publishTransportIds;
        public string SubscribeTransportId { get; }
        public TerunEncoding DeclaredEncoding { get; }
        public TerunDeliveryPolicy DeliveryPolicy { get; }
        public bool CanRead => _read != null;
        public bool CanWrite => _write != null;

        public T Read()
            => _read != null
                ? _read()
                : throw new InvalidOperationException(
                    "This generated member is write-only.");

        public object ReadBoxed() => Read();

        public bool TryWrite(T value)
        {
            if (_write == null)
                return false;
            _write(value);
            return true;
        }

        public bool TryWriteBoxed(object value)
        {
            if (_write == null || !(value is T typed))
                return false;
            _write(typed);
            return true;
        }
    }
}
