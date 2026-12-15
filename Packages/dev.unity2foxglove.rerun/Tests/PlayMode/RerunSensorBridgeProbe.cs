// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

#if RERUN_SENSOR_BRIDGE_TEST
using System;
using System.IO;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun.PlayModeTests
{
    internal sealed class RerunSensorBridgeProbe : IFoxRunTransportProvider, IFoxRunTransportSession,
        IFoxRunOrdinaryPayloadMapper
    {
        private readonly Ros2BridgeTransportProvider _mapper;
        private int _received;
        private byte[] _payload;
        private ulong _time;
        private ulong _sequence;

        internal RerunSensorBridgeProbe(Transform parent)
        {
            var mapper = new GameObject("inactive-bridge-mapper");
            mapper.SetActive(false);
            mapper.transform.SetParent(parent);
            _mapper = mapper.AddComponent<Ros2BridgeTransportProvider>();
        }

        public FoxRunTransportId Id => new FoxRunTransportId("test.ros2.cdr");
        public FoxRunTransportCapabilities Capabilities => FoxRunTransportCapabilities.Publish;
        public FoxRunTransportLifecycleState LifecycleState => FoxRunTransportLifecycleState.Available;
        public ulong Generation { get; private set; }
        public string StableMapperId => Id.Value;

        public bool TryCaptureSession(ulong generation, out IFoxRunTransportSession session, out string reason)
        {
            Generation = generation;
            session = this;
            reason = string.Empty;
            return true;
        }

        public bool TryMap(in FoxRunOrdinaryPayloadRequest request,
            out FoxRunOrdinaryPayloadContribution contribution, out string reason)
            => _mapper.TryMap(in request, out contribution, out reason);

        public FoxRunTransportPublishResult Publish(in FoxRunTransportPublishRoute route)
        {
            if (route.Topic == "/points")
            {
                _received++;
                _time = route.LogTimeNs;
                _sequence = route.Sequence;
                _payload = route.Payload.ToArray();
            }
            return FoxRunTransportPublishResult.Accepted();
        }

        internal void VerifyBridgeCloud(string root, ulong captureTime)
        {
            Assert.That(_received, Is.EqualTo(1));
            Assert.That(_sequence, Is.EqualTo(1UL));
            Assert.That(_time, Is.EqualTo(captureTime));
            File.WriteAllBytes(Path.Combine(root, "points.cdr"), _payload);
        }

        public FoxRunTransportSubscribeResult Subscribe(in FoxRunTransportSubscribeRoute route)
            => throw new NotSupportedException();

        void IDisposable.Dispose() { }
    }
}
#endif
