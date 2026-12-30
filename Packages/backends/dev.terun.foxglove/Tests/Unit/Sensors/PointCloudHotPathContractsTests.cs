// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class PointCloudHotPathContractsTests
    {
        /// <summary>
        /// Enforces that <c>PackedPointCloudDataBuilder</c> writes packed bytes directly into an
        /// owned array without <c>MemoryStream</c>, <c>BinaryWriter</c>, <c>stream.ToArray()</c>,
        /// <c>ArrayPool&lt;byte&gt;.Shared.Rent</c>, or <c>BitConverter.TryWriteBytes</c>.
        /// </summary>
        [Fact]
        public void PointCloud2BuilderWritesDirectlyToOwnedArray()
            => EnforcePointCloud2OwnedArrayContract();

        public static void EnforcePointCloud2OwnedArrayContract()
        {
            var builderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PackedPointCloudDataBuilder.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                builderRoots,
                "ToArray",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "stream", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                builderRoots,
                "Rent",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "ArrayPool<byte>.Shared", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoObjectCreation(builderRoots, "MemoryStream");
            RoslynNegativeContractAssert.AssertNoObjectCreation(builderRoots, "BinaryWriter");
            RoslynNegativeContractAssert.AssertNoInvocation(
                builderRoots,
                "TryWriteBytes",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "BitConverter", StringComparison.Ordinal));
        }
    }
}
