// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using NUnit.Framework;
using Unity.RerunSDK.Unity;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunCoordinateConverterTests
    {
        [Test]
        public void ToRerunRotationPreservesTransformedVectorsForObliqueAxes()
        {
            var rotations = new[]
            {
                Quaternion.AngleAxis(72f, new Vector3(2f, -3f, 1f).normalized),
                Quaternion.AngleAxis(131.5f, new Vector3(-1f, 4f, -2f).normalized),
                Quaternion.AngleAxis(-47f, new Vector3(3f, 1f, 5f).normalized),
            };
            var vectors = new[]
            {
                new Vector3(3f, -1f, 2f),
                new Vector3(-1.5f, 2.25f, 0.75f),
                new Vector3(0.4f, 0.8f, -1.2f),
            };

            foreach (var q in rotations)
            {
                var rerunQ = RerunCoordinateConverter.ToRerunRotation(q);
                foreach (var v in vectors)
                {
                    var expected = RerunCoordinateConverter.ToRerunPosition(q * v);
                    var actual = rerunQ * RerunCoordinateConverter.ToRerunPosition(v);
                    Assert.Less(Vector3.Distance(expected, actual), 1e-5f, $"q={q}, v={v}, expected={expected}, actual={actual}");
                }
            }
        }

        [Test]
        public void ZeroQuaternionProducesIdentityRotation()
        {
            var actual = RerunCoordinateConverter.ToRerunRotation(new Quaternion(0f, 0f, 0f, 0f));
            Assert.Less(Quaternion.Angle(Quaternion.identity, actual), 1e-5f, $"actual={actual}");
        }
    }
}
