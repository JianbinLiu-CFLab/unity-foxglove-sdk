using System;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Serializable]
    internal sealed class ReplayPoseReference
    {
        public string sha256;
        public long startNs;
        public long endNs;
        public ReplayPoseRow[] rows;

        internal ReplayPoseRow Row(string name) =>
            Array.Find(rows, row => row.name == name)
            ?? throw new InvalidOperationException($"Missing golden row {name}.");
    }

    [Serializable]
    internal sealed class ReplayPoseRow
    {
        public string name;
        public long requestedNs;
        public long effectiveNs;
        public ReplayPoseTarget[] targets;
    }

    [Serializable]
    internal sealed class ReplayPoseTarget
    {
        public string child;
        public string parent;
        public int channelId;
        public string topic;
        public long sourceNs;
        public bool hasReference;
        public Vector3 position;
        public Quaternion rotation;
    }

    internal readonly struct ReplayPoseReading
    {
        internal readonly int TargetId;
        internal readonly int ParentId;
        internal readonly Vector3 Position;
        internal readonly Quaternion Rotation;

        internal ReplayPoseReading(Transform target)
        {
            TargetId = target != null ? target.GetInstanceID() : 0;
            ParentId = target != null && target.parent != null ? target.parent.GetInstanceID() : 0;
            Position = target != null ? target.localPosition : default;
            Rotation = target != null ? target.localRotation : default;
        }

        internal bool SharesBinding(ReplayPoseReading other) =>
            TargetId != 0 && ParentId != 0 && TargetId == other.TargetId && ParentId == other.ParentId;

        internal static bool BelongsToControlledHierarchy(Transform target)
        {
            if (target == null || target.GetComponentInParent<Animator>(true) != null)
                return false;
            foreach (var body in target.GetComponentsInParent<Rigidbody>(true))
            {
                if (!body.isKinematic)
                    return false;
            }
            foreach (var body in target.GetComponentsInParent<Rigidbody2D>(true))
            {
                if (body.bodyType == RigidbodyType2D.Dynamic)
                    return false;
            }
            return true;
        }
    }

    internal readonly struct ReplayPoseError
    {
        internal const double PositionLimitMetres = 0.001d;
        internal const double RotationLimitDegrees = 0.1d;

        internal readonly double PositionMetres;
        internal readonly double RotationDegrees;

        private ReplayPoseError(double positionMetres, double rotationDegrees)
        {
            PositionMetres = positionMetres;
            RotationDegrees = rotationDegrees;
        }

        internal bool IsValid =>
            !double.IsNaN(PositionMetres) && !double.IsInfinity(PositionMetres)
            && !double.IsNaN(RotationDegrees) && !double.IsInfinity(RotationDegrees);

        internal bool IsWithinTolerance =>
            IsValid && PositionMetres <= PositionLimitMetres && RotationDegrees <= RotationLimitDegrees;

        internal bool ExceedsBothTolerances =>
            IsValid && PositionMetres > PositionLimitMetres && RotationDegrees > RotationLimitDegrees;

        internal static ReplayPoseError Measure(
            Vector3 expectedPosition, Quaternion expectedRotation, ReplayPoseReading actual) =>
            Measure(expectedPosition, expectedRotation, actual.Position, actual.Rotation);

        internal static ReplayPoseError Measure(
            Vector3 expectedPosition, Quaternion expectedRotation, Vector3 position, Quaternion rotation)
        {
            var dx = (double)expectedPosition.x - position.x;
            var dy = (double)expectedPosition.y - position.y;
            var dz = (double)expectedPosition.z - position.z;
            return new ReplayPoseError(
                Math.Sqrt(dx * dx + dy * dy + dz * dz), AngleDegrees(expectedRotation, rotation));
        }

        internal static double AngleDegrees(Quaternion expected, Quaternion observed)
        {
            double ax = expected.x, ay = expected.y, az = expected.z, aw = expected.w;
            double bx = observed.x, by = observed.y, bz = observed.z, bw = observed.w;
            var aNorm = Math.Sqrt(ax * ax + ay * ay + az * az + aw * aw);
            var bNorm = Math.Sqrt(bx * bx + by * by + bz * bz + bw * bw);
            if (aNorm == 0 || bNorm == 0 || double.IsInfinity(aNorm) || double.IsInfinity(bNorm))
                return double.NaN;

            var similarity = Math.Abs((ax * bx + ay * by + az * bz + aw * bw) / (aNorm * bNorm));
            var clamped = Math.Min(1d, Math.Max(0d, similarity));
            return 2d * Math.Acos(clamped) * 180d / Math.PI;
        }
    }
}
