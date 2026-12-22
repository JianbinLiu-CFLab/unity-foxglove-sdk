// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Field kinds and defaults of the native gateway options, which size and offset checks cannot see.

using System;
using System.Runtime.InteropServices;
using Unity.FoxgloveSDK.RemoteGateway.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Phase", "238")]
    [Trait("Domain", "Architecture")]
    public sealed class RemoteGatewayOptionsAbiTests
    {
        [Theory]
        [InlineData("SuppressVideoTranscode", typeof(IntPtr))]
        [InlineData("FoxgloveApiTimeoutSecs", typeof(IntPtr))]
        [InlineData("MessageBacklogSize", typeof(UIntPtr))]
        [InlineData("ParameterHandler", typeof(IntPtr))]
        [InlineData("VideoEncoder", typeof(byte))]
        [InlineData("MaxDataTrackMessageSize", typeof(UIntPtr))]
        [InlineData("PointCloudCompression", typeof(IntPtr))]
        public void OptionFieldMatchesNativeKind(string field, Type expected)
        {
            var actual = typeof(RemoteGatewayNativeMethods.FoxgloveGatewayOptions).GetField(field)?.FieldType;

            Assert.Equal(expected, actual);
        }

        [Fact]
        public void UnsetOptionsReachNativeCodeAsZeroDefaults()
        {
            var size = Marshal.SizeOf<RemoteGatewayNativeMethods.FoxgloveGatewayOptions>();
            var bytes = new byte[size];
            var pointer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(default(RemoteGatewayNativeMethods.FoxgloveGatewayOptions), pointer, false);
                Marshal.Copy(pointer, bytes, 0, size);
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }

            Assert.All(bytes, value => Assert.Equal(0, value));
        }
    }
}
