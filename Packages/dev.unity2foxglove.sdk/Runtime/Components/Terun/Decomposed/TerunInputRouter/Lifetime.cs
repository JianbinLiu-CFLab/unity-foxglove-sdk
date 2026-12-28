// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Focused Terun input router implementation section.

using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using Terun;
using Unity.FoxgloveSDK.Schemas.MsgPack;

namespace Unity.FoxgloveSDK.Components
{
    public sealed partial class TerunInputRouter
    {
        private readonly struct Registration
        {
            public Registration(
                IFoxgloveInputSource source,
                int topicIndex,
                TerunEncoding declaredEncoding,
                bool hasExplicitEncoding,
                TerunFlow mode,
                TerunEncoding subscriptionDefault,
                bool isStream,
                bool isTransactional,
                int maxPayloadBytes,
                FoxgloveMsgPackReadLimits readLimits,
                RegistrationLifetime lifetime)
            {
                Source = source;
                TopicIndex = topicIndex;
                DeclaredEncoding = declaredEncoding;
                HasExplicitEncoding = hasExplicitEncoding;
                Mode = mode;
                IsStream = isStream;
                IsTransactional = isTransactional;
                MaxPayloadBytes = Math.Max(1, maxPayloadBytes);
                ReadLimits = readLimits
                             ?? throw new ArgumentNullException(nameof(readLimits));
                Lifetime = lifetime ?? throw new ArgumentNullException(nameof(lifetime));
                Encoding = TerunEncodingResolver.ToProtocolEncoding(
                    hasExplicitEncoding
                        ? TerunEncodingResolver.ValidateProfileDefault(declaredEncoding)
                        : TerunEncodingResolver.ValidateProfileDefault(subscriptionDefault));
            }

            public IFoxgloveInputSource Source { get; }
            public int TopicIndex { get; }
            public TerunEncoding DeclaredEncoding { get; }
            public bool HasExplicitEncoding { get; }
            public TerunFlow Mode { get; }
            public bool IsStream { get; }
            public bool IsTransactional { get; }
            public int MaxPayloadBytes { get; }
            public FoxgloveMsgPackReadLimits ReadLimits { get; }
            public RegistrationLifetime Lifetime { get; }
            public string Encoding { get; }

            public Registration Resolve(TerunEncoding subscriptionDefault)
                => new(
                    Source,
                    TopicIndex,
                    DeclaredEncoding,
                    HasExplicitEncoding,
                    Mode,
                    subscriptionDefault,
                    IsStream,
                    IsTransactional,
                    MaxPayloadBytes,
                    ReadLimits,
                    Lifetime);
        }

        private readonly struct PendingRegistration
        {
            internal PendingRegistration(string topic, Registration registration)
            {
                Topic = topic ?? string.Empty;
                Registration = registration;
            }

            internal string Topic { get; }
            internal Registration Registration { get; }
        }

        private sealed class RegistrationLifetime
        {
            private const int InitializingState = 0;
            private const int OpenState = 1;
            private const int ClosedState = 2;
            private const int CleanupCompleteState = 3;

            [ThreadStatic]
            private static List<RegistrationLifetime> s_callbackStack;

            private readonly ManualResetEventSlim _initialized = new ManualResetEventSlim();
            private readonly ManualResetEventSlim _cleanupComplete = new ManualResetEventSlim();
            private readonly List<int> _ownedTopicIndices = new List<int>();
            private readonly List<int> _transactionIndices = new List<int>();
            private readonly List<int> _ownedTransactionIndices = new List<int>();
            private int _state = InitializingState;
            private int _inFlight = 1;
            private int _cleanupClaimed;
            private bool _deferCleanup;

            internal bool InCurrentCallback => s_callbackStack?.Contains(this) == true;
            internal void BeginCallback() => (s_callbackStack ??= new List<RegistrationLifetime>()).Add(this);
            internal void EndCallback() => s_callbackStack.RemoveAt(s_callbackStack.Count - 1);

            internal RegistrationLifetime(IFoxgloveInputSource source)
            {
                Source = source ?? throw new ArgumentNullException(nameof(source));
                BeginCallback();
            }

            internal IFoxgloveInputSource Source { get; }
            internal IReadOnlyList<int> OwnedTopicIndices => _ownedTopicIndices;
            internal IReadOnlyList<int> TransactionIndices => _transactionIndices;
            internal IReadOnlyList<int> OwnedTransactionIndices =>
                _ownedTransactionIndices;
            internal bool IsInitializing => Volatile.Read(ref _state) == InitializingState;
            internal bool IsOpen => Volatile.Read(ref _state) == OpenState;
            internal bool WasOpened { get; private set; }

            internal void Open()
            {
                if (Interlocked.CompareExchange(ref _state, OpenState, InitializingState) == InitializingState)
                {
                    WasOpened = true;
                    _initialized.Set();
                }
            }

            internal void Close()
            {
                lock (this)
                {
                    if (_state != CleanupCompleteState)
                        Volatile.Write(ref _state, ClosedState);
                    if (InCurrentCallback)
                        _deferCleanup = true;
                }
                _initialized.Set();
            }

            internal void RecordOwnedTopicIndex(int topicIndex)
            {
                if (!_ownedTopicIndices.Contains(topicIndex))
                    _ownedTopicIndices.Add(topicIndex);
            }

            internal void RecordTransactionIndex(int transactionIndex)
            {
                if (!_transactionIndices.Contains(transactionIndex))
                    _transactionIndices.Add(transactionIndex);
            }

            internal void RecordOwnedTransactionIndex(int transactionIndex)
            {
                if (!_ownedTransactionIndices.Contains(transactionIndex))
                    _ownedTransactionIndices.Add(transactionIndex);
            }

            internal bool TryEnter()
            {
                lock (this)
                {
                    if (!IsOpen)
                        return false;
                    _inFlight++;
                }
                BeginCallback();
                return true;
            }

            internal bool Exit()
            {
                EndCallback();
                lock (this)
                {
                    _inFlight--;
                    if (_inFlight != 0 || _state != ClosedState)
                        return false;
                    Monitor.PulseAll(this);
                    return _deferCleanup;
                }
            }

            internal bool TryClaimCleanup()
                => Interlocked.CompareExchange(ref _cleanupClaimed, 1, 0) == 0;
            internal void WaitUntilInitialized() => _initialized.Wait();
            internal void WaitForCleanup() => _cleanupComplete.Wait();

            internal void WaitForIdle()
            {
                lock (this)
                {
                    while (_inFlight != 0)
                        Monitor.Wait(this);
                }
            }

            internal void CompleteCleanup()
            {
                Volatile.Write(ref _state, CleanupCompleteState);
                _initialized.Set();
                _cleanupComplete.Set();
            }
        }
    }
}
