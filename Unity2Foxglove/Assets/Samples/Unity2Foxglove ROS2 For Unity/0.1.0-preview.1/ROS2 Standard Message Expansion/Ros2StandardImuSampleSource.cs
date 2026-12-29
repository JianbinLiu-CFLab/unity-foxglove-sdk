// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Sample
// Purpose: Owns synthetic IMU sample data for the ROS2 standard message sample.

using System;
using UnityEngine;

[DisallowMultipleComponent]
[AddComponentMenu("Foxglove/ROS2 For Unity/Standard IMU Source")]
public sealed class Ros2StandardImuSampleSource : MonoBehaviour
{
    [Header("IMU")]
    [SerializeField] private string _frameId = "base_link";
    [SerializeField] private Vector3 _angularVelocityRadPerSecond = new Vector3(0f, 0f, 0.1f);
    [SerializeField] private Vector3 _linearAccelerationMetersPerSecondSquared = new Vector3(0f, 0f, 9.80665f);

    [Header("Status")]
    [SerializeField] private string _statusMessage = "Ready.";
    [SerializeField] private int _publishedCount;
    [SerializeField] private string _lastError = string.Empty;

    public string FrameId => Ros2StandardMessagesCommon.CleanFrameId(_frameId, "base_link");

    public void RecordPublished()
    {
        _publishedCount++;
        _lastError = string.Empty;
        _statusMessage = "Published IMU=" + _publishedCount + ".";
    }

    public void RecordError(string error)
    {
        _lastError = error;
        _statusMessage = error;
    }

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
    public sensor_msgs.msg.Imu CreateImu(int sec, uint nanosec)
    {
        var orientationCovariance = new[] { 0.01d, 0d, 0d, 0d, 0.01d, 0d, 0d, 0d, 0.01d };
        var angularCovariance = new[] { 0.02d, 0d, 0d, 0d, 0.02d, 0d, 0d, 0d, 0.02d };
        var linearCovariance = new[] { 0.04d, 0d, 0d, 0d, 0.04d, 0d, 0d, 0d, 0.04d };

        Ros2StandardMessagesCommon.ValidateFixedArrayLength(orientationCovariance, 9, "IMU orientation covariance double[9]");
        Ros2StandardMessagesCommon.ValidateFixedArrayLength(angularCovariance, 9, "IMU angular_velocity covariance double[9]");
        Ros2StandardMessagesCommon.ValidateFixedArrayLength(linearCovariance, 9, "IMU linear_acceleration covariance double[9]");

        var message = new sensor_msgs.msg.Imu
        {
            Header = Ros2StandardMessagesCommon.CreateHeader(FrameId, sec, nanosec),
            Orientation = Ros2StandardMessagesCommon.IdentityRotation(),
            Angular_velocity = Ros2StandardMessagesCommon.CreateVector3(_angularVelocityRadPerSecond),
            Linear_acceleration = Ros2StandardMessagesCommon.CreateVector3(_linearAccelerationMetersPerSecondSquared)
        };
        Array.Copy(orientationCovariance, message.Orientation_covariance, orientationCovariance.Length);
        Array.Copy(angularCovariance, message.Angular_velocity_covariance, angularCovariance.Length);
        Array.Copy(linearCovariance, message.Linear_acceleration_covariance, linearCovariance.Length);
        return message;
    }
#endif
}
