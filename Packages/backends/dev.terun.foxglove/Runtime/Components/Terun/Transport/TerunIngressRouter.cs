// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Text;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.Imu;
using Unity.FoxgloveSDK.Schemas.PointCloud;

namespace Unity.FoxgloveSDK.Components
{
    public interface ITerunIngressSession : ITerunTransportSession
    {
        TerunTransportPublishResult PublishIngress(in TerunIngressFrame frame);
    }

    public interface ITerunPointCloudIngressAdmission
    {
        TerunTransportPublishResult TryAdmitPointCloud(int pointCount, int byteCount);
    }

    public enum TerunIngressTimeDomain
    {
        RosHeader,
        RosSimulation
    }

    public readonly struct TerunIngressFrame
    {
        internal TerunIngressFrame(TerunTransportId source, TerunTransportId origin,
            ulong generation, ulong sequence, string topic, PackedPointCloudFrame cloud,
            SensorCompressedImageFrame image, ImuNativeFrame imu, TerunIngressTimeDomain timeDomain)
        {
            TimeDomain = timeDomain;
            SourceTransportId = source;
            OriginProviderId = origin;
            Generation = generation;
            Sequence = sequence;
            Topic = topic;
            Cloud = cloud;
            Image = image;
            Imu = imu;
        }

        public TerunTransportId SourceTransportId { get; }
        public TerunTransportId OriginProviderId { get; }
        public ulong Generation { get; }
        public ulong Sequence { get; }
        public string Topic { get; }
        public TerunIngressTimeDomain TimeDomain { get; }
        public string FrameId => Cloud?.FrameId ?? Image?.FrameId ?? Imu?.FrameId;
        public ulong SourceTimeNs => Cloud?.UnixNs ?? Image?.UnixNs ?? Imu?.UnixNs ?? 0;
        public PackedPointCloudFrame Cloud { get; }
        public SensorCompressedImageFrame Image { get; }
        public ImuNativeFrame Imu { get; }
    }

    public sealed class TerunIngressRouter
    {
        private readonly TerunTransportId _source;
        private readonly TerunTransportId _origin;
        private TerunIngressTimeDomain _domain;
        private ulong _generation;
        private ulong _sequence;

        public TerunIngressRouter(TerunTransportId sourceTransportId, TerunTransportId originProviderId)
            : this(sourceTransportId, originProviderId, TerunIngressTimeDomain.RosHeader)
        {
        }

        public TerunIngressRouter(TerunTransportId sourceTransportId, TerunTransportId originProviderId,
            TerunIngressTimeDomain domain)
        {
            SetTimeDomain(domain);
            _source = new TerunTransportId(sourceTransportId.Value);
            _origin = new TerunTransportId(originProviderId.Value);
        }

        public string LastError { get; private set; }

        public void SetTimeDomain(TerunIngressTimeDomain domain)
        {
            if (domain != TerunIngressTimeDomain.RosHeader && domain != TerunIngressTimeDomain.RosSimulation)
                throw new ArgumentOutOfRangeException(nameof(domain));
            _domain = domain;
        }

        public TerunOrdinaryTransportFanoutResult Publish(TerunTransportSessionSnapshot session,
            PackedPointCloudFrame cloud, long maxFrameBytes)
            => Dispatch(session, cloud?.Topic, cloud, null, null, maxFrameBytes);

        public TerunOrdinaryTransportFanoutResult Publish(TerunTransportSessionSnapshot session,
            string topic, SensorCompressedImageFrame image, long maxFrameBytes)
            => Dispatch(session, topic, null, image, null, maxFrameBytes);

        public TerunOrdinaryTransportFanoutResult Publish(TerunTransportSessionSnapshot session,
            string topic, ImuNativeFrame imu)
            => Dispatch(session, topic, null, null, imu, 0);

        private TerunOrdinaryTransportFanoutResult Dispatch(TerunTransportSessionSnapshot session,
            string topic, PackedPointCloudFrame cloud, SensorCompressedImageFrame image,
            ImuNativeFrame imu, long maxFrameBytes)
        {
            LastError = string.Empty;
            if (session == null || session.IsDisposed)
                return default;

            int accepted = 0, rejected = 0, unavailable = 0, failed = 0;
            var owned = default(TerunIngressFrame);
            var validated = false;
            string invalidFrame = null;
            var receivers = session.PublishTransports;
            for (int i = 0; i < receivers.Count && !session.IsDisposed; i++)
            {
                if (!(receivers[i] is ITerunIngressSession receiver))
                    continue;
                var id = session.PublishTransportIds[i];
                if (id == _source || id == _origin
                    || !TerunOrdinaryTransportFanout.IsSelected(id, session.InheritedPublishIds))
                    continue;

                TerunTransportPublishResult result;
                try
                {
                    if (receiver.Generation != session.Generation)
                        continue;
                    if (!validated)
                    {
                        validated = true;
                        var bytes = cloud?.Data ?? image?.Data;
                        var frameId = cloud?.FrameId ?? image?.FrameId ?? imu?.FrameId ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(topic) || Encoding.UTF8.GetByteCount(frameId) > 256)
                            invalidFrame = "Missing ingress topic or frame ID exceeds 256 bytes.";
                        else if (imu == null && (bytes == null || bytes.Length == 0 || bytes.LongLength > maxFrameBytes))
                            invalidFrame = "Invalid ingress frame size.";
                    }
                    if (invalidFrame != null)
                    {
                        LastError = invalidFrame;
                        rejected++;
                        continue;
                    }
                    result = cloud != null && receiver is ITerunPointCloudIngressAdmission admission
                        ? admission.TryAdmitPointCloud(cloud.ValidCount, cloud.Data.Length)
                        : TerunTransportPublishResult.Accepted();
                    if (result.State == TerunTransportRouteResultState.Accepted)
                    {
                        if (owned.Topic == null)
                            owned = Capture(session.Generation, topic, cloud, image, imu);
                        result = receiver.PublishIngress(in owned);
                    }
                }
                catch (Exception exception)
                {
                    TerunProviderDiagnostics.Record(id.Value, "PublishIngress", exception, session.Generation, topic);
                    LastError = exception.Message;
                    failed++;
                    continue;
                }

                if (result.State != TerunTransportRouteResultState.Accepted)
                    LastError = result.Reason;
                switch (result.State)
                {
                    case TerunTransportRouteResultState.Accepted: accepted++; break;
                    case TerunTransportRouteResultState.Rejected: rejected++; break;
                    case TerunTransportRouteResultState.Unavailable: unavailable++; break;
                    default: failed++; break;
                }
            }
            var matched = accepted + rejected + unavailable + failed;
            return new TerunOrdinaryTransportFanoutResult(matched, accepted, rejected, unavailable, failed);
        }

        private TerunIngressFrame Capture(ulong generation, string topic, PackedPointCloudFrame cloud,
            SensorCompressedImageFrame image, ImuNativeFrame imu)
        {
            if (_generation != generation)
            {
                _generation = generation;
                _sequence = 0;
            }
            if (cloud != null)
            {
                var fields = new PointCloudPackedField[cloud.Fields.Count];
                for (int i = 0; i < fields.Length; i++)
                    fields[i] = cloud.Fields[i];
                cloud = new PackedPointCloudFrame(cloud.UnixNs, cloud.FrameId, cloud.Height,
                    cloud.Width, fields, cloud.PointStep, (byte[])cloud.Data.Clone(), cloud.IsDense,
                    topic, cloud.IsMotionCompensatedVisualization, validCount: cloud.ValidCount);
            }
            else if (image != null)
                image = new SensorCompressedImageFrame(image.UnixNs, image.FrameId,
                    (byte[])image.Data.Clone(), image.Format, topic);
            return new TerunIngressFrame(_source, _origin, generation, _sequence++, topic, cloud, image, imu, _domain);
        }
    }
}
