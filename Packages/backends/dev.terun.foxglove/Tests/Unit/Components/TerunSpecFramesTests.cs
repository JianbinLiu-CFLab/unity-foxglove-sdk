// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.UnitTests.Harness;
using UnityEngine;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Components
{
    /// <summary>Verifies Foxglove coordinate conversion against language-neutral spec vectors.</summary>
    public sealed class TerunSpecFramesTests
    {
        [Fact]
        public void AllDeclaredFoxgloveFrameVectorsPassForwardAndInverse()
        {
            var vectors = TerunSpecVectorLoader.LoadActiveVectors("frames.foxglove");
            Assert.NotEmpty(vectors);

            var executed = 0;
            foreach (var vector in vectors)
            {
                Assert.Equal("numeric", vector.Level);
                Assert.True(vector.Tolerance > 0.0, $"{vector.Id}: tolerance must be positive.");

                if (vector.Expected.TryGetProperty("position", out var expectedPosEl))
                {
                    var fru = TerunSpecVectorLoader.ReadDoubleArray(vector.Input.GetProperty("physicalFruMeters"));
                    var expectedPos = TerunSpecVectorLoader.ReadDoubleArray(expectedPosEl);
                    var unityInput = PhysicalFruToUnity(fru);

                    var actual = CoordinateConverter.UnityToFoxglovePosition(unityInput);
                    AssertVec3Close(vector.Id + " forward", expectedPos, actual, vector.Tolerance);

                    var roundtrip = CoordinateConverter.FoxgloveToUnityPosition(
                        new Vector3((float)expectedPos[0], (float)expectedPos[1], (float)expectedPos[2]));
                    AssertVec3Close(vector.Id + " inverse", ToArray(unityInput), roundtrip, vector.Tolerance);
                }
                else if (vector.Expected.TryGetProperty("quaternionXyzw", out var expectedQuatEl))
                {
                    var axisFru = TerunSpecVectorLoader.ReadDoubleArray(vector.Input.GetProperty("axisFru"));
                    var angleDeg = vector.Input.GetProperty("angleDeg").GetDouble();
                    var forwardAfterFru = TerunSpecVectorLoader.ReadDoubleArray(vector.Input.GetProperty("forwardAfterFru"));
                    var upAfterFru = TerunSpecVectorLoader.ReadDoubleArray(vector.Input.GetProperty("upAfterFru"));
                    var expectedQuat = TerunSpecVectorLoader.ReadDoubleArray(expectedQuatEl);

                    var unityInput = PhysicalRightHandRotationToUnity(axisFru, angleDeg);
                    // Validate our own physical-to-Unity input mapping using forwardAfter/upAfter before checking product output.
                    AssertVec3Close(
                        vector.Id + " unity-input forwardAfter",
                        ToArray(PhysicalFruToUnity(forwardAfterFru)),
                        RotateByQuaternion(unityInput, new Vector3(0f, 0f, 1f)),
                        vector.Tolerance);
                    AssertVec3Close(
                        vector.Id + " unity-input upAfter",
                        ToArray(PhysicalFruToUnity(upAfterFru)),
                        RotateByQuaternion(unityInput, new Vector3(0f, 1f, 0f)),
                        vector.Tolerance);

                    var actual = CoordinateConverter.UnityToFoxgloveRotation(unityInput);
                    AssertQuatClose(vector.Id + " forward", expectedQuat, actual, vector.Tolerance);

                    var inverse = CoordinateConverter.FoxgloveToUnityRotation(
                        new Quaternion((float)expectedQuat[0], (float)expectedQuat[1], (float)expectedQuat[2], (float)expectedQuat[3]));
                    AssertQuatClose(vector.Id + " inverse", new double[] { unityInput.x, unityInput.y, unityInput.z, unityInput.w }, inverse, vector.Tolerance);
                }
                else if (vector.Expected.TryGetProperty("angularVelocityRadPerSec", out var expectedAngEl))
                {
                    var axisFru = TerunSpecVectorLoader.ReadDoubleArray(vector.Input.GetProperty("axisFru"));
                    var rate = vector.Input.GetProperty("rateRadPerSec").GetDouble();
                    var expectedAng = TerunSpecVectorLoader.ReadDoubleArray(expectedAngEl);

                    var unityInput = PhysicalRightHandSpinToUnityLeftHand(axisFru, rate);
                    // Cross-check the Unity left-hand spin vector against physical forward velocity (left-hand cross product in Unity).
                    var axisRh = Normalize(new Vector3((float)axisFru[0], (float)-axisFru[1], (float)axisFru[2]));
                    var omegaRh = new Vector3(
                        (float)(axisRh.x * rate),
                        (float)(axisRh.y * rate),
                        (float)(axisRh.z * rate));
                    var expectedVelocityRh = Cross(omegaRh, new Vector3(1f, 0f, 0f));
                    var expectedVelocityUnity = new Vector3(-expectedVelocityRh.y, expectedVelocityRh.z, expectedVelocityRh.x);
                    var actualVelocityUnity = Cross(unityInput, new Vector3(0f, 0f, 1f));
                    AssertVec3Close(
                        vector.Id + " unity-input spin velocity",
                        ToArray(expectedVelocityUnity),
                        actualVelocityUnity,
                        vector.Tolerance);

                    var actual = CoordinateConverter.UnityToFoxgloveAngularVelocity(unityInput);
                    AssertVec3Close(vector.Id + " forward", expectedAng, actual, vector.Tolerance);

                    var inverse = CoordinateConverter.FoxgloveToUnityAngularVelocity(
                        new Vector3((float)expectedAng[0], (float)expectedAng[1], (float)expectedAng[2]));
                    AssertVec3Close(vector.Id + " inverse", ToArray(unityInput), inverse, vector.Tolerance);
                }
                else
                {
                    throw new InvalidOperationException($"Unrecognized frames.foxglove vector shape for '{vector.Id}'.");
                }

                executed++;
            }

            Assert.Equal(vectors.Count, executed);
            Assert.True(executed > 0);
        }

        private static Vector3 PhysicalFruToUnity(double[] fru)
            => new Vector3((float)fru[1], (float)fru[2], (float)fru[0]);

        private static Quaternion PhysicalRightHandRotationToUnity(double[] axisFru, double angleDeg)
        {
            var unityAxis = Normalize(PhysicalFruToUnity(axisFru));
            // Unity is left-handed, so a physical right-hand rotation rotates by -angleDeg around unityAxis.
            var halfRad = -angleDeg * Math.PI / 360.0;
            var sin = Math.Sin(halfRad);
            var cos = Math.Cos(halfRad);
            return new Quaternion(
                (float)(unityAxis.x * sin),
                (float)(unityAxis.y * sin),
                (float)(unityAxis.z * sin),
                (float)cos);
        }

        private static Vector3 PhysicalRightHandSpinToUnityLeftHand(double[] axisFru, double rateRadPerSec)
        {
            var unityAxis = Normalize(PhysicalFruToUnity(axisFru));
            // Unity angular velocity follows the left-hand rule, negating the physical right-hand spin axis.
            return new Vector3(
                (float)(-unityAxis.x * rateRadPerSec),
                (float)(-unityAxis.y * rateRadPerSec),
                (float)(-unityAxis.z * rateRadPerSec));
        }

        private static Vector3 Normalize(Vector3 v)
        {
            var length = Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
            return new Vector3((float)(v.x / length), (float)(v.y / length), (float)(v.z / length));
        }

        private static Vector3 Cross(Vector3 a, Vector3 b)
            => new Vector3(
                a.y * b.z - a.z * b.y,
                a.z * b.x - a.x * b.z,
                a.x * b.y - a.y * b.x);

        private static Vector3 RotateByQuaternion(Quaternion q, Vector3 v)
        {
            var qv = new Vector3(q.x, q.y, q.z);
            var t = Cross(qv, v);
            var tx = 2f * t.x;
            var ty = 2f * t.y;
            var tz = 2f * t.z;
            var tVec = new Vector3(tx, ty, tz);
            var c = Cross(qv, tVec);
            return new Vector3(
                v.x + q.w * tx + c.x,
                v.y + q.w * ty + c.y,
                v.z + q.w * tz + c.z);
        }

        private static double[] ToArray(Vector3 v) => new double[] { v.x, v.y, v.z };

        private static void AssertVec3Close(string label, double[] expected, Vector3 actual, double tolerance)
        {
            Assert.True(
                Math.Abs(expected[0] - actual.x) <= tolerance
                && Math.Abs(expected[1] - actual.y) <= tolerance
                && Math.Abs(expected[2] - actual.z) <= tolerance,
                $"{label}: expected ({expected[0]}, {expected[1]}, {expected[2]}), actual ({actual.x}, {actual.y}, {actual.z}), tol={tolerance}");
        }

        private static void AssertQuatClose(string label, double[] expected, Quaternion actual, double tolerance)
        {
            var actualVec = new double[] { actual.x, actual.y, actual.z, actual.w };
            var actualNorm = Math.Sqrt(
                actualVec[0] * actualVec[0] + actualVec[1] * actualVec[1]
                + actualVec[2] * actualVec[2] + actualVec[3] * actualVec[3]);
            var expectedNorm = Math.Sqrt(
                expected[0] * expected[0] + expected[1] * expected[1]
                + expected[2] * expected[2] + expected[3] * expected[3]);
            Assert.True(Math.Abs(actualNorm - 1.0) <= tolerance, $"{label}: actual quaternion norm {actualNorm} outside 1 +/- {tolerance}");
            Assert.True(Math.Abs(expectedNorm - 1.0) <= tolerance, $"{label}: expected quaternion norm {expectedNorm} outside 1 +/- {tolerance}");

            var a0 = actualVec[0] / actualNorm;
            var a1 = actualVec[1] / actualNorm;
            var a2 = actualVec[2] / actualNorm;
            var a3 = actualVec[3] / actualNorm;
            var e0 = expected[0] / expectedNorm;
            var e1 = expected[1] / expectedNorm;
            var e2 = expected[2] / expectedNorm;
            var e3 = expected[3] / expectedNorm;
            if (a0 * e0 + a1 * e1 + a2 * e2 + a3 * e3 < 0.0)
            {
                a0 = -a0;
                a1 = -a1;
                a2 = -a2;
                a3 = -a3;
            }

            var diff = Math.Sqrt(
                (a0 - e0) * (a0 - e0) + (a1 - e1) * (a1 - e1)
                + (a2 - e2) * (a2 - e2) + (a3 - e3) * (a3 - e3));
            var sum = Math.Sqrt(
                (a0 + e0) * (a0 + e0) + (a1 + e1) * (a1 + e1)
                + (a2 + e2) * (a2 + e2) + (a3 + e3) * (a3 + e3));
            var angleErr = 4.0 * Math.Atan2(diff, sum);
            Assert.True(
                angleErr <= tolerance,
                $"{label}: expected ({expected[0]}, {expected[1]}, {expected[2]}, {expected[3]}), actual ({actual.x}, {actual.y}, {actual.z}, {actual.w}), angleErr={angleErr}, tol={tolerance}");
        }
    }
}
