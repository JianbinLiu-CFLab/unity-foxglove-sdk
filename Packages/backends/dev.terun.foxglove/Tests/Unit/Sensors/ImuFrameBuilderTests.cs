using System;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Foxglove.Schemas;
using Google.Protobuf;
using Unity.FoxgloveSDK.Schemas.Imu;
using Unity.FoxgloveSDK.UnitTests.Harness;
using UnityEngine;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Phase", "187-R4-G03")]
    [Trait("Domain", "Sensors")]
    public sealed class ImuFrameBuilderTests
    {
        [Fact]
        public void ImuNativeFrameRejectsNonFiniteValues()
        {
            Assert.Throws<ArgumentException>(() => new ImuNativeFrame(
                1, "imu", new System.Numerics.Vector3(float.NaN, 0, 0),
                System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity, true));
        }

        /// <summary>ImuMessageBuilder round-trips covariances, preserves unknown/default markers, and rejects invalid lengths or non-finite values.</summary>
        [Fact]
        public void ImuSerializerRoundTripsCovarianceAndRejectsInvalidLengthsOrNonFiniteValues()
        {
            var ori = new[] { 1.1d, 0.1d, 0.2d, 0.3d, 1.2d, 0.4d, 0.5d, 0.6d, 1.3d };
            var ang = new[] { 2.1d, 0.7d, 0.8d, 0.9d, 2.2d, 1.0d, 1.1d, 1.2d, 2.3d };
            var lin = new[] { 3.1d, 1.3d, 1.4d, 1.5d, 3.2d, 1.6d, 1.7d, 1.8d, 3.3d };

            var cov = ReadCovariances(ImuMessageBuilder.Serialize(
                1_234_567_890UL, "imu",
                new Vector3 { x = 1f, y = 2f, z = 3f },
                new Vector3 { x = 4f, y = 5f, z = 6f },
                new Quaternion { w = 1f },
                includeOrientation: true, ori, ang, lin));
            Assert.Equal(ori, cov[6]);
            Assert.Equal(ang, cov[7]);
            Assert.Equal(lin, cov[8]);

            var disabledCov = ReadCovariances(ImuMessageBuilder.Serialize(
                1_234_567_890UL, "imu",
                new Vector3 { x = 1f, y = 2f, z = 3f },
                new Vector3 { x = 4f, y = 5f, z = 6f },
                new Quaternion { w = 1f },
                includeOrientation: false, ori, ang, lin));
            Assert.Equal(-1d, disabledCov[6][0]);
            Assert.All(disabledCov[6].Skip(1), v => Assert.Equal(0d, v));
            Assert.Equal(ang, disabledCov[7]);
            Assert.Equal(lin, disabledCov[8]);

            var discardedCov = ReadCovariances(ImuMessageBuilder.Serialize(
                1_234_567_890UL, "imu",
                new Vector3 { x = 1f, y = 2f, z = 3f },
                new Vector3 { x = 4f, y = 5f, z = 6f },
                new Quaternion { w = 1f },
                includeOrientation: false, null, ang, lin));
            Assert.Equal(-1d, discardedCov[6][0]);
            Assert.All(discardedCov[6].Skip(1), v => Assert.Equal(0d, v));

            var legacyOn = ReadCovariances(ImuMessageBuilder.Serialize(
                1_234_567_890UL, "imu", new Vector3(), new Vector3(), new Quaternion { w = 1f }, includeOrientation: true));
            Assert.All(legacyOn[6], v => Assert.Equal(0d, v));
            Assert.All(legacyOn[7], v => Assert.Equal(0d, v));
            Assert.All(legacyOn[8], v => Assert.Equal(0d, v));

            var legacyOff = ReadCovariances(ImuMessageBuilder.Serialize(
                1_234_567_890UL, "imu", new Vector3(), new Vector3(), new Quaternion { w = 1f }, includeOrientation: false));
            Assert.Equal(-1d, legacyOff[6][0]);
            Assert.All(legacyOff[6].Skip(1), v => Assert.Equal(0d, v));

            Assert.Throws<ArgumentException>(() => ImuMessageBuilder.Serialize(1UL, "imu", new Vector3(), new Vector3(), new Quaternion { w = 1f }, true, Array.Empty<double>(), ang, lin));
            Assert.Throws<ArgumentException>(() => ImuMessageBuilder.Serialize(1UL, "imu", new Vector3(), new Vector3(), new Quaternion { w = 1f }, true, ori, new[] { 1d, 2d }, lin));
            Assert.Throws<ArgumentException>(() => ImuMessageBuilder.Serialize(1UL, "imu", new Vector3(), new Vector3(), new Quaternion { w = 1f }, true, ori, ang, new[] { 1d, 2d, 3d }));
            Assert.Throws<ArgumentException>(() => ImuMessageBuilder.Serialize(1UL, "imu", new Vector3 { x = float.NaN }, new Vector3(), new Quaternion { w = 1f }, true, ori, ang, lin));
            Assert.Throws<ArgumentException>(() => ImuMessageBuilder.Serialize(1UL, "imu", new Vector3(), new Vector3 { y = float.PositiveInfinity }, new Quaternion { w = 1f }, true, ori, ang, lin));
            Assert.Throws<ArgumentException>(() => ImuMessageBuilder.Serialize(1UL, "imu", new Vector3(), new Vector3(), new Quaternion { z = float.NegativeInfinity, w = 1f }, true, ori, ang, lin));
            Assert.Throws<ArgumentException>(() => ImuMessageBuilder.Serialize(1UL, "imu", new Vector3(), new Vector3(), new Quaternion { w = 1f }, true, new[] { double.NaN, 0, 0, 0, 1, 0, 0, 0, 1 }, ang, lin));
        }

        private static Dictionary<int, double[]> ReadCovariances(byte[] payload)
        {
            var result = new Dictionary<int, double[]>(capacity: 3);
            var input = new CodedInputStream(payload);
            uint tag;
            while ((tag = input.ReadTag()) != 0)
            {
                var field = WireFormat.GetTagFieldNumber(tag);
                if (field >= 6 && field <= 8)
                {
                    var length = input.ReadLength();
                    Assert.Equal(0, length % sizeof(double));
                    var values = new double[length / sizeof(double)];
                    for (var i = 0; i < values.Length; i++)
                        values[i] = input.ReadDouble();
                    result[field] = values;
                    continue;
                }
                input.SkipLastField();
            }
            return result;
        }

        [Fact]
        public void ImuBuilderValidatesFiniteVectorsContractHolds()
        {
            var imuBuilderRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/ImuMessageBuilder.cs");
            Assert.True(imuBuilderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "double.IsNaN"));
            Assert.True(imuBuilderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "double.IsInfinity"));
            Assert.True(imuBuilderRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "ValidateFiniteVector"));
        }

        private static SyntaxNode UsvParse(string relativePath)
        {
            var full = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }
}
}
