// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Runtime/Mapping
// Purpose: Registers closed value conversions for generated and ordinary publishers.

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun
{
    internal interface IRerunValueMapper
    {
        bool TryMap(object value, out FoxRunOrdinaryPayloadContribution contribution, out string reason);
    }

    public sealed class RerunMappingRegistry
    {
        private const long ExactLimit = 1L << 53;
        private static readonly Quaternion Identity = new Quaternion(0, 0, 0, 1);

        private static readonly Dictionary<Type, IRerunValueMapper> Mappers =
            new Dictionary<Type, IRerunValueMapper>
            {
                [typeof(byte)] = Scalar<byte>(v => v),
                [typeof(sbyte)] = Scalar<sbyte>(v => v),
                [typeof(short)] = Scalar<short>(v => v),
                [typeof(ushort)] = Scalar<ushort>(v => v),
                [typeof(int)] = Scalar<int>(v => v),
                [typeof(uint)] = Scalar<uint>(v => v),
                [typeof(long)] = Scalar<long>(v => v),
                [typeof(ulong)] = Scalar<ulong>(v => v),
                [typeof(float)] = Scalar<float>(v => v),
                [typeof(double)] = Scalar<double>(v => v),
                [typeof(bool)] = Scalar<bool>(v => v ? 1d : 0d),
                [typeof(string)] = new ValueMapper<string>(RerunTransportEncoding.Text),
                [typeof(Vector2)] = Transform<Vector2>(v => new Pose(new Vector3(v.x, v.y, 0), Identity)),
                [typeof(Vector3)] = Transform<Vector3>(v => new Pose(v, Identity)),
                [typeof(Quaternion)] = Transform<Quaternion>(v => new Pose(default, v)),
                [typeof(Pose)] = Transform<Pose>(v => v)
            };

        private readonly Dictionary<Type, IRerunValueMapper> _custom = new Dictionary<Type, IRerunValueMapper>();

        public void RegisterScalar<T>(Func<T, double> convert)
        {
            if (convert == null)
                throw new ArgumentNullException(nameof(convert));
            Register<T>(Scalar(convert));
        }

        public void RegisterText<T>(Func<T, string> convert)
        {
            if (convert == null)
                throw new ArgumentNullException(nameof(convert));
            Register<T>(new ValueMapper<T>(value => RerunTransportEncoding.Text(
                convert(value) ?? throw new ArgumentException("A mapped TextLog cannot be null."))));
        }

        public void RegisterUnityPose<T>(Func<T, Pose> convert)
        {
            if (convert == null)
                throw new ArgumentNullException(nameof(convert));
            Register<T>(Transform(convert));
        }

        private void Register<T>(IRerunValueMapper mapper)
        {
            var type = typeof(T);
            lock (_custom)
            {
                if (Mappers.ContainsKey(type) || _custom.ContainsKey(type) || RerunSensorMapper.Supports(type)
                    || Nullable.GetUnderlyingType(type) != null || type.IsAbstract || type.IsInterface)
                    throw new ArgumentException("Register a unique concrete sensor type.");
                _custom.Add(type, mapper);
            }
        }

        internal RerunMappingRegistry Snapshot()
        {
            var result = new RerunMappingRegistry();
            lock (_custom)
                foreach (var pair in _custom)
                    result._custom.Add(pair.Key, pair.Value);
            return result;
        }

        internal bool TryMap(object value, out FoxRunOrdinaryPayloadContribution contribution, out string reason)
        {
            contribution = default;
            if (value is long signed && (signed < -ExactLimit || signed > ExactLimit)
                || value is ulong unsigned && unsigned > ExactLimit)
            {
                reason = "Rerun scalar integers must be within +/-2^53 for exact double precision.";
                return false;
            }
            if (value == null || !Mappers.TryGetValue(value.GetType(), out var mapper)
                && !_custom.TryGetValue(value.GetType(), out mapper))
            {
                reason = "Rerun has no registered mapper for this value.";
                return false;
            }
            return mapper.TryMap(value, out contribution, out reason);
        }

        private static IRerunValueMapper Scalar<T>(Func<T, double> convert)
            => new ValueMapper<T>(v => RerunTransportEncoding.Scalar(convert(v)));

        private static IRerunValueMapper Transform<T>(Func<T, Pose> convert)
            => new ValueMapper<T>(v =>
            {
                var pose = convert(v);
                return RerunTransportEncoding.RightHandedTransform(
                    RerunFrameTransformConverter.FromUnity(pose.position, pose.rotation));
            });

        private sealed class ValueMapper<T> : IRerunValueMapper
        {
            private readonly Func<T, FoxRunOrdinaryPayloadContribution> _encode;

            internal ValueMapper(Func<T, FoxRunOrdinaryPayloadContribution> encode)
                => _encode = encode;

            public bool TryMap(object value, out FoxRunOrdinaryPayloadContribution contribution, out string reason)
            {
                try
                {
                    contribution = _encode((T)value);
                    reason = string.Empty;
                    return true;
                }
                catch (ArgumentException exception)
                {
                    contribution = default;
                    reason = exception.Message;
                    return false;
                }
            }
        }
    }
}
