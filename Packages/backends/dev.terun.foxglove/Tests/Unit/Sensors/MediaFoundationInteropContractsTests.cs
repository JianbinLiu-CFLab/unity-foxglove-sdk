// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Foxglove.Schemas.Video;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class MediaFoundationInteropContractsTests
    {
        [Fact]
        public void MediaFoundationComInteropLayoutAndMarshalingContracts()
        {
            var sidecarType = typeof(MediaFoundationH264EncoderSidecar);
            var mfAttributes = sidecarType.GetNestedType("IMFAttributes", BindingFlags.NonPublic);
            var mfSample = sidecarType.GetNestedType("IMFSample", BindingFlags.NonPublic);
            var mfTransform = sidecarType.GetNestedType("IMFTransform", BindingFlags.NonPublic);
            Assert.NotNull(mfAttributes);
            Assert.NotNull(mfSample);
            Assert.NotNull(mfTransform);

            // IMFSample must be flattened (no CLR interface inheritance from IMFAttributes) so its COM vtable matches native layout.
            Assert.Empty(mfSample.GetInterfaces());
            var sampleMethods = mfSample.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            Assert.True(sampleMethods.Length > mfAttributes.GetMethods().Length,
                "Flattened IMFSample must declare all IMFAttributes vtable slots plus IMFSample methods.");

            // GetBlob must marshal the byte[] output buffer as UnmanagedType.LPArray.
            var getBlob = mfAttributes.GetMethod("GetBlob");
            Assert.NotNull(getBlob);
            var blobBufferParam = getBlob.GetParameters().Single(p => p.ParameterType == typeof(byte[]));
            var marshalAttr = blobBufferParam.GetCustomAttribute<MarshalAsAttribute>();
            Assert.NotNull(marshalAttr);
            Assert.Equal(UnmanagedType.LPArray, marshalAttr.Value);

            // IMFTransform.ProcessOutput must use [PreserveSig], return int, and take IntPtr pOutputSamples.
            var processOutput = mfTransform.GetMethod("ProcessOutput");
            Assert.NotNull(processOutput);
            Assert.NotNull(processOutput.GetCustomAttribute<PreserveSigAttribute>());
            Assert.Equal(typeof(int), processOutput.ReturnType);
            var outputSamplesParam = processOutput.GetParameters().Single(p => p.Name == "pOutputSamples");
            Assert.Equal(typeof(IntPtr), outputSamplesParam.ParameterType);
        }
    }
}
