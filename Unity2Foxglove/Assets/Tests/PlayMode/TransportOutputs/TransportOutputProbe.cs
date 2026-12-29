using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.PointCloud;

namespace Unity2Foxglove.Tests.PlayMode
{
    /// <summary>In-memory output that runs next to the WebSocket output and records what it receives.</summary>
    internal sealed class TransportOutputProbe : ITerunTransportProvider
    {
        internal const string InheritedId = "tests.output.inherited";
        internal const string ExplicitId = "tests.output.explicit";

        internal TransportOutputProbe(string id = InheritedId) => Id = new TerunTransportId(id);

        internal bool FailPublishes { get; set; }
        internal List<TransportOutputSession> Sessions { get; } = new List<TransportOutputSession>();
        internal TransportOutputSession Current => Sessions[Sessions.Count - 1];
        public TerunTransportId Id { get; }
        public TerunTransportCapabilities Capabilities => TerunTransportCapabilities.Publish;
        public TerunTransportLifecycleState LifecycleState => TerunTransportLifecycleState.Available;

        public bool TryCaptureSession(ulong generation, out ITerunTransportSession session, out string reason)
        {
            var captured = new TransportOutputSession(this, generation);
            Sessions.Add(captured);
            session = captured;
            reason = string.Empty;
            return true;
        }
    }

    internal readonly struct TransportOutputSample
    {
        internal TransportOutputSample(string topic, object value, ulong time, ulong sequence)
            => (Topic, Value, Time, Sequence) = (topic, value, time, sequence);

        internal readonly string Topic;
        internal readonly object Value;
        internal readonly ulong Time;
        internal readonly ulong Sequence;
    }

    internal sealed class TransportOutputSession : ITerunTransportSession, ITerunGeneratedTransportSession,
        ITerunOrdinaryValueSession, ITerunIngressSession
    {
        private readonly TransportOutputProbe _owner;

        internal TransportOutputSession(TransportOutputProbe owner, ulong generation)
        {
            _owner = owner;
            Generation = generation;
        }

        internal List<TransportOutputSample> Samples { get; } = new List<TransportOutputSample>();
        internal int PublishAttempts { get; private set; }
        internal List<TerunIngressFrame> IngressFrames { get; } = new List<TerunIngressFrame>();
        internal bool IsDisposed { get; private set; }
        public TerunTransportId Id => _owner.Id;
        public ulong Generation { get; }
        public TerunTransportCapabilities Capabilities => TerunTransportCapabilities.Publish;
        public string StableMapperId => Id.Value;

        public bool HasOrdinaryDemand(Type valueType) => !IsDisposed;

        public bool TryPublishOrdinaryValue(
            in TerunOrdinaryPayloadRequest request, out TerunTransportPublishResult result)
        {
            result = Record(request.Topic, request.Value, request.LogTimeNs, request.Sequence);
            return true;
        }

        public TerunTransportPublishResult PublishGenerated(in TerunGeneratedTransportPublishRequest request)
        {
            object value = null;
            for (var index = 0; index < request.Source.TerunTransport_MemberCount; index++)
            {
                var member = request.Source.TerunTransport_GetMember(index);
                if (member.Topic == request.Topic)
                    value = member.ReadBoxed();
            }
            return Record(request.Topic, value, request.LogTimeNs, request.CaptureSequence);
        }

        public TerunTransportPublishResult PublishIngress(in TerunIngressFrame frame)
        {
            if (IsDisposed)
                return TerunTransportPublishResult.Unavailable("stopped");
            IngressFrames.Add(frame);
            return TerunTransportPublishResult.Accepted();
        }

        public bool TryMap(in TerunOrdinaryPayloadRequest request,
            out TerunOrdinaryPayloadContribution contribution, out string reason)
            => throw new NotSupportedException();

        public TerunTransportPublishResult Publish(in TerunTransportPublishRoute route)
            => throw new NotSupportedException();

        public TerunTransportSubscribeResult Subscribe(in TerunTransportSubscribeRoute route)
            => throw new NotSupportedException();

        public void Dispose() => IsDisposed = true;

        private TerunTransportPublishResult Record(string topic, object value, ulong time, ulong sequence)
        {
            PublishAttempts++;
            if (IsDisposed)
                return TerunTransportPublishResult.Unavailable("stopped");
            if (_owner.FailPublishes)
                throw new InvalidOperationException("Output offline.");
            Samples.Add(new TransportOutputSample(topic, Own(value), time, sequence));
            return TerunTransportPublishResult.Accepted();
        }

        private static object Own(object value)
            => value is PackedPointCloudFrame frame
                ? new PackedPointCloudFrame(frame.UnixNs, frame.FrameId, frame.Height, frame.Width, frame.Fields,
                    frame.PointStep, (byte[])frame.Data.Clone(), frame.IsDense, frame.Topic,
                    frame.IsMotionCompensatedVisualization, validCount: frame.ValidCount)
                : value;
    }
}
