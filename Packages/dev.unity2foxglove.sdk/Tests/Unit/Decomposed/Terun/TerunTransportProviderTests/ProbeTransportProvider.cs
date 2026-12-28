// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Locks the neutral, Manager-local Terun transport provider contract.

using System;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.Tests
{
    public sealed partial class TerunTransportProviderTests
    {
        internal sealed class ProbeTransportProvider : ITerunTransportProvider
        {
            public ProbeTransportProvider(string id, TerunTransportCapabilities capabilities)
            {
                Id = new TerunTransportId(id);
                CapabilitiesValue = capabilities;
            }

            public TerunTransportId Id { get; }
            public TerunTransportCapabilities CapabilitiesValue { get; set; }
            public TerunTransportCapabilities Capabilities => CapabilitiesValue;
            public Action OnLifecycle { get; set; }
            public bool ThrowLifecycle { get; set; }
            public bool Reject { get; set; }
            public ulong? SessionGenerationOverride { get; set; }
            public string SessionIdOverride { get; set; }
            public string StatusIdOverride { get; set; }
            public int Captures { get; private set; }
            public ProbeTransportSession Last { get; private set; }

            public TerunTransportLifecycleState LifecycleState
            {
                get
                {
                    if (ThrowLifecycle)
                        throw new InvalidOperationException("hostile lifecycle getter");
                    var callback = OnLifecycle;
                    OnLifecycle = null;
                    callback?.Invoke();
                    return TerunTransportLifecycleState.Available;
                }
            }

            public bool TryCaptureSession(ulong generation, out ITerunTransportSession session, out string reason)
            {
                Captures++;
                if (Reject)
                {
                    session = null;
                    reason = "probe reject";
                    return false;
                }

                Last = new ProbeTransportSession(
                    SessionIdOverride == null ? Id : new TerunTransportId(SessionIdOverride),
                    Capabilities,
                    SessionGenerationOverride ?? generation)
                {
                    StatusIdOverride = StatusIdOverride,
                };
                session = Last;
                reason = string.Empty;
                return true;
            }
        }

        internal sealed class FakeProvider : ITerunTransportProvider
        {
            internal FakeProvider(
                string id,
                TerunTransportCapabilities capabilities,
                TerunTransportLifecycleState lifecycleState = TerunTransportLifecycleState.Available)
            {
                Id = new TerunTransportId(id);
                Capabilities = capabilities;
                LifecycleState = lifecycleState;
            }

            public TerunTransportId Id { get; }
            public TerunTransportCapabilities Capabilities { get; }
            public TerunTransportLifecycleState LifecycleState { get; }
            internal int CaptureCount { get; private set; }
            internal FakeSession LastCapturedSession { get; private set; }

            public bool TryCaptureSession(
                ulong generation,
                out ITerunTransportSession session,
                out string reason)
            {
                CaptureCount++;
                LastCapturedSession = new FakeSession(Id, Capabilities, generation);
                session = LastCapturedSession;
                reason = string.Empty;
                return true;
            }
        }

        private sealed class ReentrantMutationProvider : ITerunTransportProvider
        {
            private readonly Action _mutate;
            private bool _mutated;

            internal ReentrantMutationProvider(TerunTransportId id, Action mutate)
            {
                Id = id;
                _mutate = mutate;
            }

            public TerunTransportId Id { get; }

            public TerunTransportCapabilities Capabilities
                => TerunTransportCapabilities.Publish;

            public TerunTransportLifecycleState LifecycleState
            {
                get
                {
                    if (!_mutated)
                    {
                        _mutated = true;
                        _mutate();
                    }

                    return TerunTransportLifecycleState.Available;
                }
            }

            public bool TryCaptureSession(
                ulong generation,
                out ITerunTransportSession session,
                out string reason)
            {
                session = null;
                reason = "not used";
                return false;
            }
        }
        internal sealed class FakeEmitterContribution :
            ITerunTransportEmitterContribution
        {
            public string ProviderId => "unity2foxglove.example";
            public string HintNameSuffix => "transport";

            public void Emit(
                in TerunTransportEmitterContext context,
                StringBuilder output)
            {
                output.AppendLine(
                    "namespace Demo { partial class Source { private const int ProviderMarker = 1; } }");
            }
        }

        private sealed class OrdinaryProvider :
            ITerunTransportProvider
        {
            private readonly System.Collections.Generic.IList<string> _calls;
            private readonly bool _failPublish;

            internal OrdinaryProvider(
                string id,
                System.Collections.Generic.IList<string> calls,
                bool failPublish)
            {
                Id = new TerunTransportId(id);
                _calls = calls;
                _failPublish = failPublish;
            }

            public TerunTransportId Id { get; }
            public TerunTransportCapabilities Capabilities =>
                TerunTransportCapabilities.Publish;
            public TerunTransportLifecycleState LifecycleState =>
                TerunTransportLifecycleState.Available;

            public bool TryCaptureSession(
                ulong generation,
                out ITerunTransportSession session,
                out string reason)
            {
                session = new OrdinarySession(
                    Id,
                    generation,
                    _calls,
                    _failPublish);
                reason = string.Empty;
                return true;
            }
        }

        internal sealed class OrdinarySession :
            ITerunTransportSession,
            ITerunOrdinaryPayloadMapper
        {
            private readonly System.Collections.Generic.IList<string> _calls;
            private readonly bool _failPublish;
            private readonly TerunTransportPublishResult? _publishResult;

            internal OrdinarySession(
                TerunTransportId id,
                ulong generation,
                System.Collections.Generic.IList<string> calls,
                bool failPublish)
            {
                Id = id;
                Generation = generation;
                _calls = calls;
                _failPublish = failPublish;
            }

            internal OrdinarySession(
                TerunTransportId id,
                ulong generation,
                System.Collections.Generic.IList<string> calls,
                TerunTransportPublishResult publishResult)
            {
                Id = id;
                Generation = generation;
                _calls = calls;
                _publishResult = publishResult;
            }

            public TerunTransportId Id { get; }
            public TerunTransportCapabilities Capabilities =>
                TerunTransportCapabilities.Publish;
            public ulong Generation { get; }
            public string StableMapperId => Id.Value + ".ordinary";

            public bool TryMap(
                in TerunOrdinaryPayloadRequest request,
                out TerunOrdinaryPayloadContribution contribution,
                out string reason)
            {
                contribution = new TerunOrdinaryPayloadContribution(
                    request.LogicalSchemaName,
                    new byte[] { 1 },
                    "fixture",
                    "fixture");
                reason = string.Empty;
                return true;
            }

            public TerunTransportPublishResult Publish(
                in TerunTransportPublishRoute route)
            {
                _calls.Add(Id.Value);
                if (_failPublish)
                    throw new InvalidOperationException("fixture failure");
                return _publishResult
                       ?? TerunTransportPublishResult.Accepted();
            }

            public TerunTransportSubscribeResult Subscribe(
                in TerunTransportSubscribeRoute route)
                => TerunTransportSubscribeResult.Rejected("not used");

            public void Dispose()
            {
            }
        }

        internal sealed class FakeSession :
            ITerunTransportSession,
            ITerunTransportStatusSource
        {
            internal FakeSession(
                TerunTransportId id,
                TerunTransportCapabilities capabilities,
                ulong generation)
            {
                Id = id;
                Capabilities = capabilities;
                Generation = generation;
            }

            public TerunTransportId Id { get; }
            public TerunTransportCapabilities Capabilities { get; }
            public ulong Generation { get; }
            internal bool Disposed { get; private set; }
            internal TerunTransportCapabilities LastStatusDirections
            {
                get;
                private set;
            }

            public TerunTransportStatusSnapshot CaptureStatus(
                TerunTransportCapabilities selectedDirections)
            {
                LastStatusDirections = selectedDirections;
                var publishSelected =
                    (selectedDirections
                     & TerunTransportCapabilities.Publish) != 0;
                var subscribeSelected =
                    (selectedDirections
                     & TerunTransportCapabilities.Subscribe) != 0;
                return new TerunTransportStatusSnapshot(
                    Id,
                    Generation,
                    new TerunTransportDirectionStatus(
                        TerunTransportDirection.Publish,
                        publishSelected,
                        publishSelected
                            ? TerunTransportObservedState.Ready
                            : TerunTransportObservedState.Stopped,
                        0,
                        0,
                        0),
                    new TerunTransportDirectionStatus(
                        TerunTransportDirection.Subscribe,
                        subscribeSelected,
                        subscribeSelected
                            ? TerunTransportObservedState.Ready
                            : TerunTransportObservedState.Stopped,
                        0,
                        0,
                        0));
            }

            public TerunTransportPublishResult Publish(in TerunTransportPublishRoute route)
                => TerunTransportPublishResult.Accepted();

            public TerunTransportSubscribeResult Subscribe(in TerunTransportSubscribeRoute route)
                => TerunTransportSubscribeResult.Rejected("not used");

            public void Dispose()
            {
                Disposed = true;
            }
        }

        internal sealed class GeneratedSource :
            ITerunGeneratedTransportSource
        {
            public int TerunTransport_MemberCount => 0;

            public ITerunGeneratedMemberAccess TerunTransport_GetMember(
                int index)
                => throw new ArgumentOutOfRangeException(nameof(index));

            public ulong TerunTransport_GetCaptureSequence(int topicIndex)
                => 0;
        }

        internal sealed class GeneratedSession :
            ITerunTransportSession,
            ITerunGeneratedTransportSession
        {
            private readonly System.Collections.Generic.IList<string> _calls;
            private readonly TerunTransportPublishResult _result;

            internal GeneratedSession(
                string id,
                System.Collections.Generic.IList<string> calls,
                TerunTransportPublishResult result,
                ulong generation = 186)
            {
                Id = new TerunTransportId(id);
                _calls = calls;
                _result = result;
                Generation = generation;
            }

            public TerunTransportId Id { get; }
            public TerunTransportCapabilities Capabilities =>
                TerunTransportCapabilities.Publish;
            public ulong Generation { get; }

            public TerunTransportPublishResult PublishGenerated(
                in TerunGeneratedTransportPublishRequest request)
            {
                _calls.Add(Id.Value);
                return _result;
            }

            public TerunTransportPublishResult Publish(
                in TerunTransportPublishRoute route)
                => throw new NotSupportedException();

            public TerunTransportSubscribeResult Subscribe(
                in TerunTransportSubscribeRoute route)
                => TerunTransportSubscribeResult.Rejected("not used");

            public void Dispose()
            {
            }
        }

        internal sealed class OwnershipSession :
            ITerunTransportSession,
            ITerunGeneratedTransportSession,
            ITerunGeneratedTransportOwnership
        {
            private readonly System.Collections.Generic.IList<string> _calls;
            private readonly string _ownedTopic;

            internal OwnershipSession(
                string id,
                System.Collections.Generic.IList<string> calls,
                string ownedTopic)
            {
                Id = new TerunTransportId(id);
                _calls = calls;
                _ownedTopic = ownedTopic;
            }

            public TerunTransportId Id { get; }
            public TerunTransportCapabilities Capabilities =>
                TerunTransportCapabilities.Publish;
            public ulong Generation => 181;

            public bool OwnsGeneratedTopic(
                in TerunGeneratedTransportPublishRequest request)
                => string.Equals(
                    request.Topic,
                    _ownedTopic,
                    StringComparison.Ordinal);

            public TerunTransportPublishResult PublishGenerated(
                in TerunGeneratedTransportPublishRequest request)
            {
                _calls.Add(Id.Value);
                return TerunTransportPublishResult.Accepted();
            }

            public TerunTransportPublishResult Publish(
                in TerunTransportPublishRoute route)
                => throw new NotSupportedException();

            public TerunTransportSubscribeResult Subscribe(
                in TerunTransportSubscribeRoute route)
                => TerunTransportSubscribeResult.Rejected("not used");

            public void Dispose()
            {
            }
        }

        internal sealed class FakeDetachedLease : ITerunDetachedRetirementLease
        {
            public bool Disposed { get; private set; }

            public void Dispose()
            {
                Disposed = true;
            }
        }

        internal sealed class BlockingDetachedLease : ITerunDetachedRetirementLease
        {
            internal System.Threading.ManualResetEventSlim DisposeEntered { get; } =
                new System.Threading.ManualResetEventSlim(false);

            internal System.Threading.ManualResetEventSlim AllowDispose { get; } =
                new System.Threading.ManualResetEventSlim(false);

            public void Dispose()
            {
                DisposeEntered.Set();
                Assert.True(AllowDispose.Wait(TimeSpan.FromSeconds(2)));
            }
        }

        internal sealed class ThrowingDetachedLease : ITerunDetachedRetirementLease
        {
            public void Dispose()
                => throw new InvalidOperationException("test cleanup failure");
        }
    }
}
