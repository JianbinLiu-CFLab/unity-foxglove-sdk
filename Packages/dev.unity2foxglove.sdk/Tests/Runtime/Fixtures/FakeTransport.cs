// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Fixtures
// Purpose: In-process Foxglove transport for recording validation.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>Records per-client text sends and broadcast calls.</summary>
    internal class FakeTransport : IFoxgloveTransport
    {
        private readonly ConcurrentDictionary<uint, List<string>> _sentTexts
            = new ConcurrentDictionary<uint, List<string>>();

        public uint BroadcastTextCallCount { get; private set; }
        public bool IsRunning => true;
        public event Action<uint> OnClientConnected;
        public event Action<uint> OnClientDisconnected;
        public event Action<uint, string> OnTextReceived;
        public event Action<uint, byte[]> OnBinaryReceived;

        public void Start(string host, int port) { }
        public void Stop() { }
        public void Dispose() { }

        public void SendText(uint clientId, string json)
        {
            _sentTexts.AddOrUpdate(clientId,
                _ => new List<string> { json },
                (_, list) => { list.Add(json); return list; });
        }

        public void SendBinary(uint clientId, byte[] data) { }

        public void BroadcastText(string json)
        {
            BroadcastTextCallCount++;
        }

        public void BroadcastBinary(byte[] data) { }

        public uint SentTextCount(uint clientId)
        {
            _sentTexts.TryGetValue(clientId, out var list);
            return (uint)(list?.Count ?? 0);
        }

        public string LastSentText(uint clientId)
        {
            _sentTexts.TryGetValue(clientId, out var list);
            return list?.LastOrDefault();
        }

        public void SimulateConnect(uint clientId)
        {
            OnClientConnected?.Invoke(clientId);
        }
    }
}
