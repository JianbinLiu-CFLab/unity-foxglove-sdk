// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.Imu;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    [AddComponentMenu("Foxglove/ROS2 For Unity/Ingress Router")]
    [DisallowMultipleComponent]
    public sealed class Ros2ForUnityIngressRouter : MonoBehaviour
    {
        [SerializeField] private FoxgloveManager _manager;
        [SerializeField] private Ros2ForUnityPointCloud2InboundBridge _points;
        [SerializeField] private Ros2ForUnityCompressedImageInboundBridge _images;
        [SerializeField] private Ros2ForUnityImuInboundBridge _imu;

        private Ros2ForUnityPointCloud2InboundBridge _boundPoints;
        private Ros2ForUnityCompressedImageInboundBridge _boundImages;
        private Ros2ForUnityImuInboundBridge _boundImu;

        [SerializeField] private FoxRunIngressTimeDomain _timeDomain;
        private FoxRunIngressRouter _router;

        public FoxRunOrdinaryTransportFanoutResult LastResult { get; private set; }
        public string LastError => _router?.LastError;

        private void OnEnable()
        {
            _router ??= new FoxRunIngressRouter(
                new FoxRunTransportId("ros2.native"), new FoxRunTransportId(FoxRunRos2TransportProvider.IdValue));
            _router.SetTimeDomain(_timeDomain);
            if (_manager == null) _manager = GetComponent<FoxgloveManager>();
            _boundPoints = _points != null ? _points : GetComponent<Ros2ForUnityPointCloud2InboundBridge>();
            _boundImages = _images != null ? _images : GetComponent<Ros2ForUnityCompressedImageInboundBridge>();
            _boundImu = _imu != null ? _imu : GetComponent<Ros2ForUnityImuInboundBridge>();
            if (_boundPoints != null) _boundPoints.FrameReceived += OnPoints;
            if (_boundImages != null) _boundImages.FrameReceived += OnImage;
            if (_boundImu != null) _boundImu.FrameReceived += OnMeasurement;
        }

        private void OnDisable()
        {
            if (_boundPoints != null) _boundPoints.FrameReceived -= OnPoints;
            if (_boundImages != null) _boundImages.FrameReceived -= OnImage;
            if (_boundImu != null) _boundImu.FrameReceived -= OnMeasurement;
        }

        private FoxRunTransportSessionSnapshot Session =>
            _manager == null || _manager.SuppressLivePublishersForReplay ? null : _manager.ActiveFoxRunTransportSession;

        private void OnPoints(PackedPointCloudFrame frame)
            => LastResult = _router.Publish(Session, frame, _boundPoints.MaxFrameBytes);

        private void OnImage(SensorCompressedImageFrame frame)
            => LastResult = _router.Publish(Session, frame.Topic, frame, _boundImages.MaxFrameBytes);

        private void OnMeasurement(ImuNativeFrame frame)
            => LastResult = _router.Publish(Session, _boundImu.SubscriptionTopic, frame);
    }
}
#endif
