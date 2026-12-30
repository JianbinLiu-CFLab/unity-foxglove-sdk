// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Behavioral contract tests for MediaFoundationH264EncoderSidecar output sample extraction and timestamp propagation.

using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using Foxglove.Schemas.Video;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    /// <summary>
    /// Verifies that MediaFoundationH264EncoderSidecar.ExtractOutputSample reads encoded bytes,
    /// resolves registered capture timestamps, normalizes H.264 access units, and enqueues
    /// timestamped EncodedVideoAccessUnit instances on the real output path.
    /// </summary>
    [Trait("Domain", "Sensors")]
    public sealed class MediaFoundationOutputTimestampContractTests
    {
        private static readonly byte[] ValidAnnexBIdrSample =
        {
            0x00, 0x00, 0x00, 0x01, 0x67, 0x42, 0x00, 0x1E,
            0x00, 0x00, 0x00, 0x01, 0x68, 0xCE, 0x38, 0x80,
            0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x21
        };

        private static readonly byte[] ValidAnnexBSliceSample =
        {
            0x00, 0x00, 0x00, 0x01, 0x41, 0x9A, 0x22, 0x11
        };

        [Fact]
        public void MediaFoundationExtractOutputSamplePropagatesRegisteredTimestampsToEncodedAccessUnits()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var registerMethod = typeof(MediaFoundationH264EncoderSidecar).GetMethod("RegisterSampleTimestamp", flags);
            var extractMethod = typeof(MediaFoundationH264EncoderSidecar).GetMethod("ExtractOutputSample", flags);
            var mapField = typeof(MediaFoundationH264EncoderSidecar).GetField("_sampleTimestampNsByTime", flags);
            Assert.NotNull(registerMethod);
            Assert.NotNull(extractMethod);
            Assert.NotNull(mapField);

            using var sidecar = new MediaFoundationH264EncoderSidecar();
            var timestampMap = (IDictionary)mapField.GetValue(sidecar);
            Assert.NotNull(timestampMap);

            const long firstSampleTime = 333_333L;
            const ulong firstCaptureNs = 1_700_000_001_000_000_123UL;
            const long secondSampleTime = 666_666L;
            const ulong secondCaptureNs = 1_700_000_001_033_333_456UL;

            registerMethod.Invoke(sidecar, new object[] { firstSampleTime, firstCaptureNs });
            registerMethod.Invoke(sidecar, new object[] { secondSampleTime, secondCaptureNs });
            Assert.Equal(2, timestampMap.Count);

            var idrSample = BuildManagedMfSample(firstSampleTime, ValidAnnexBIdrSample);
            try
            {
                extractMethod.Invoke(sidecar, new[] { idrSample.Instance });
            }
            finally
            {
                idrSample.ReleaseNativeMemory();
            }

            var sliceSample = BuildManagedMfSample(secondSampleTime, ValidAnnexBSliceSample);
            try
            {
                extractMethod.Invoke(sidecar, new[] { sliceSample.Instance });
            }
            finally
            {
                sliceSample.ReleaseNativeMemory();
            }

            var unknownSample = BuildManagedMfSample(999_999L, ValidAnnexBSliceSample);
            try
            {
                extractMethod.Invoke(sidecar, new[] { unknownSample.Instance });
            }
            finally
            {
                unknownSample.ReleaseNativeMemory();
            }

            Assert.Empty(timestampMap);
            Assert.Equal(3, sidecar.OutputQueueDepth);

            Assert.True(sidecar.TryDequeueEncodedAccessUnit(out var firstUnit));
            Assert.Equal(firstCaptureNs, firstUnit.TimestampNs);
            Assert.Equal(ValidAnnexBIdrSample, firstUnit.Data);

            Assert.True(sidecar.TryDequeueEncodedAccessUnit(out var secondUnit));
            Assert.Equal(secondCaptureNs, secondUnit.TimestampNs);
            Assert.Equal(ValidAnnexBSliceSample, secondUnit.Data);

            Assert.True(sidecar.TryDequeueEncodedAccessUnit(out var unknownUnit));
            Assert.Equal(0UL, unknownUnit.TimestampNs);
            Assert.Equal(ValidAnnexBSliceSample, unknownUnit.Data);

            Assert.False(sidecar.TryDequeueEncodedAccessUnit(out _));
            Assert.Equal(0, sidecar.OutputQueueDepth);

            // Verify output queue bound enforcement on the same real extraction path.
            for (var index = 0; index < sidecar.MaxOutputQueue + 1; index++)
            {
                var sampleTime = 1_000_000L + index;
                var captureNs = 2_000_000_000UL + (ulong)index;
                registerMethod.Invoke(sidecar, new object[] { sampleTime, captureNs });
                var sample = BuildManagedMfSample(sampleTime, ValidAnnexBSliceSample);
                try
                {
                    extractMethod.Invoke(sidecar, new[] { sample.Instance });
                }
                finally
                {
                    sample.ReleaseNativeMemory();
                }
            }

            Assert.Equal(sidecar.MaxOutputQueue, sidecar.OutputQueueDepth);
            Assert.Contains("output queue full", sidecar.LastDiagnosticLine, StringComparison.OrdinalIgnoreCase);

            for (var index = 0; index < sidecar.MaxOutputQueue; index++)
            {
                Assert.True(sidecar.TryDequeueEncodedAccessUnit(out var queued));
                Assert.Equal(2_000_000_000UL + (ulong)index, queued.TimestampNs);
            }

            Assert.False(sidecar.TryDequeueEncodedAccessUnit(out _));
        }

        private static ManagedMfSampleHandle BuildManagedMfSample(long sampleTime, byte[] payload)
        {
            var nativePtr = Marshal.AllocHGlobal(Math.Max(1, payload.Length));
            try
            {
                if (payload.Length > 0)
                    Marshal.Copy(payload, 0, nativePtr, payload.Length);

                var pair = DynamicMfTypes.Value;
                var buffer = Activator.CreateInstance(pair.BufferType, nativePtr, payload.Length);
                var sample = Activator.CreateInstance(pair.SampleType, sampleTime, buffer);
                Assert.NotNull(sample);
                return new ManagedMfSampleHandle(sample, nativePtr);
            }
            catch
            {
                Marshal.FreeHGlobal(nativePtr);
                throw;
            }
        }

        private sealed class ManagedMfSampleHandle
        {
            private IntPtr _nativePtr;

            public ManagedMfSampleHandle(object instance, IntPtr nativePtr)
            {
                Instance = instance;
                _nativePtr = nativePtr;
            }

            public object Instance { get; }

            public void ReleaseNativeMemory()
            {
                if (_nativePtr != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(_nativePtr);
                    _nativePtr = IntPtr.Zero;
                }
            }
        }

        private static readonly Lazy<(Type BufferType, Type SampleType)> DynamicMfTypes =
            new Lazy<(Type BufferType, Type SampleType)>(() => BuildDynamicMfTypes());

        private static (Type BufferType, Type SampleType) BuildDynamicMfTypes()
        {
            var sidecarType = typeof(MediaFoundationH264EncoderSidecar);
            var mfBufferType = sidecarType.GetNestedType("IMFMediaBuffer", BindingFlags.NonPublic);
            var mfSampleType = sidecarType.GetNestedType("IMFSample", BindingFlags.NonPublic);
            Assert.NotNull(mfBufferType);
            Assert.NotNull(mfSampleType);

            var asmName = new AssemblyName("Plan228MfProbeDynamic_" + Guid.NewGuid().ToString("N"));
            var asmBuilder = AssemblyBuilder.DefineDynamicAssembly(asmName, AssemblyBuilderAccess.Run);
            var modBuilder = asmBuilder.DefineDynamicModule("Main");

            var ignoreAttrCtor = EmitIgnoresAccessChecksToAttribute(modBuilder);
            asmBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                ignoreAttrCtor,
                new object[] { sidecarType.Assembly.GetName().Name }));

            var bufferType = EmitManagedBufferType(modBuilder, mfBufferType);
            var sampleType = EmitManagedSampleType(modBuilder, mfSampleType, mfBufferType);
            return (bufferType, sampleType);
        }

        private static ConstructorInfo EmitIgnoresAccessChecksToAttribute(ModuleBuilder modBuilder)
        {
            var attrBuilder = modBuilder.DefineType(
                "System.Runtime.CompilerServices.IgnoresAccessChecksToAttribute",
                TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class,
                typeof(Attribute));

            var usageCtor = typeof(AttributeUsageAttribute).GetConstructor(new[] { typeof(AttributeTargets) });
            var allowMultipleProp = typeof(AttributeUsageAttribute).GetProperty(nameof(AttributeUsageAttribute.AllowMultiple));
            attrBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                usageCtor,
                new object[] { AttributeTargets.Assembly },
                new[] { allowMultipleProp },
                new object[] { true }));

            var field = attrBuilder.DefineField("_assemblyName", typeof(string), FieldAttributes.Private | FieldAttributes.InitOnly);
            var ctor = attrBuilder.DefineConstructor(
                MethodAttributes.Public,
                CallingConventions.Standard,
                new[] { typeof(string) });
            var ctorIl = ctor.GetILGenerator();
            ctorIl.Emit(OpCodes.Ldarg_0);
            ctorIl.Emit(OpCodes.Call, typeof(Attribute).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null));
            ctorIl.Emit(OpCodes.Ldarg_0);
            ctorIl.Emit(OpCodes.Ldarg_1);
            ctorIl.Emit(OpCodes.Stfld, field);
            ctorIl.Emit(OpCodes.Ret);

            var prop = attrBuilder.DefineProperty("AssemblyName", PropertyAttributes.None, typeof(string), Type.EmptyTypes);
            var getter = attrBuilder.DefineMethod(
                "get_AssemblyName",
                MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
                typeof(string),
                Type.EmptyTypes);
            var getterIl = getter.GetILGenerator();
            getterIl.Emit(OpCodes.Ldarg_0);
            getterIl.Emit(OpCodes.Ldfld, field);
            getterIl.Emit(OpCodes.Ret);
            prop.SetGetMethod(getter);

            var created = attrBuilder.CreateType();
            return created.GetConstructor(new[] { typeof(string) });
        }

        private static Type EmitManagedBufferType(ModuleBuilder modBuilder, Type mfBufferType)
        {
            var tb = modBuilder.DefineType(
                "Plan228MfProbe.ManagedMfMediaBuffer",
                TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class,
                typeof(object),
                new[] { mfBufferType });

            var ptrField = tb.DefineField("_pointer", typeof(IntPtr), FieldAttributes.Private);
            var lenField = tb.DefineField("_length", typeof(int), FieldAttributes.Private);

            var ctor = tb.DefineConstructor(
                MethodAttributes.Public,
                CallingConventions.Standard,
                new[] { typeof(IntPtr), typeof(int) });
            var ctorIl = ctor.GetILGenerator();
            ctorIl.Emit(OpCodes.Ldarg_0);
            ctorIl.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes));
            ctorIl.Emit(OpCodes.Ldarg_0);
            ctorIl.Emit(OpCodes.Ldarg_1);
            ctorIl.Emit(OpCodes.Stfld, ptrField);
            ctorIl.Emit(OpCodes.Ldarg_0);
            ctorIl.Emit(OpCodes.Ldarg_2);
            ctorIl.Emit(OpCodes.Stfld, lenField);
            ctorIl.Emit(OpCodes.Ret);

            foreach (var ifaceMethod in mfBufferType.GetMethods())
            {
                var paramTypes = ifaceMethod.GetParameters().Select(p => p.ParameterType).ToArray();
                var mb = tb.DefineMethod(
                    ifaceMethod.Name,
                    MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                    ifaceMethod.ReturnType,
                    paramTypes);
                tb.DefineMethodOverride(mb, ifaceMethod);
                var il = mb.GetILGenerator();
                switch (ifaceMethod.Name)
                {
                    case "Lock":
                        il.Emit(OpCodes.Ldarg_1);
                        il.Emit(OpCodes.Ldarg_0);
                        il.Emit(OpCodes.Ldfld, ptrField);
                        il.Emit(OpCodes.Stind_I);
                        il.Emit(OpCodes.Ldarg_2);
                        il.Emit(OpCodes.Ldarg_0);
                        il.Emit(OpCodes.Ldfld, lenField);
                        il.Emit(OpCodes.Stind_I4);
                        il.Emit(OpCodes.Ldarg_3);
                        il.Emit(OpCodes.Ldarg_0);
                        il.Emit(OpCodes.Ldfld, lenField);
                        il.Emit(OpCodes.Stind_I4);
                        il.Emit(OpCodes.Ldc_I4_0);
                        il.Emit(OpCodes.Ret);
                        break;
                    case "GetCurrentLength":
                    case "GetMaxLength":
                        il.Emit(OpCodes.Ldarg_1);
                        il.Emit(OpCodes.Ldarg_0);
                        il.Emit(OpCodes.Ldfld, lenField);
                        il.Emit(OpCodes.Stind_I4);
                        il.Emit(OpCodes.Ldc_I4_0);
                        il.Emit(OpCodes.Ret);
                        break;
                    case "SetCurrentLength":
                        il.Emit(OpCodes.Ldarg_0);
                        il.Emit(OpCodes.Ldarg_1);
                        il.Emit(OpCodes.Stfld, lenField);
                        il.Emit(OpCodes.Ldc_I4_0);
                        il.Emit(OpCodes.Ret);
                        break;
                    default:
                        il.Emit(OpCodes.Ldc_I4_0);
                        il.Emit(OpCodes.Ret);
                        break;
                }
            }

            return tb.CreateType();
        }

        private static Type EmitManagedSampleType(ModuleBuilder modBuilder, Type mfSampleType, Type mfBufferType)
        {
            var tb = modBuilder.DefineType(
                "Plan228MfProbe.ManagedMfSample",
                TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class,
                typeof(object),
                new[] { mfSampleType });

            var timeField = tb.DefineField("_sampleTime", typeof(long), FieldAttributes.Private);
            var bufField = tb.DefineField("_buffer", mfBufferType, FieldAttributes.Private);

            var ctor = tb.DefineConstructor(
                MethodAttributes.Public,
                CallingConventions.Standard,
                new[] { typeof(long), typeof(object) });
            var ctorIl = ctor.GetILGenerator();
            ctorIl.Emit(OpCodes.Ldarg_0);
            ctorIl.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes));
            ctorIl.Emit(OpCodes.Ldarg_0);
            ctorIl.Emit(OpCodes.Ldarg_1);
            ctorIl.Emit(OpCodes.Stfld, timeField);
            ctorIl.Emit(OpCodes.Ldarg_0);
            ctorIl.Emit(OpCodes.Ldarg_2);
            ctorIl.Emit(OpCodes.Castclass, mfBufferType);
            ctorIl.Emit(OpCodes.Stfld, bufField);
            ctorIl.Emit(OpCodes.Ret);

            foreach (var ifaceMethod in mfSampleType.GetMethods())
            {
                var parameters = ifaceMethod.GetParameters();
                var paramTypes = parameters.Select(p => p.ParameterType).ToArray();
                var mb = tb.DefineMethod(
                    ifaceMethod.Name,
                    MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                    ifaceMethod.ReturnType,
                    paramTypes);
                tb.DefineMethodOverride(mb, ifaceMethod);
                var il = mb.GetILGenerator();
                switch (ifaceMethod.Name)
                {
                    case "GetSampleTime":
                        il.Emit(OpCodes.Ldarg_1);
                        il.Emit(OpCodes.Ldarg_0);
                        il.Emit(OpCodes.Ldfld, timeField);
                        il.Emit(OpCodes.Stind_I8);
                        il.Emit(OpCodes.Ldc_I4_0);
                        il.Emit(OpCodes.Ret);
                        break;
                    case "ConvertToContiguousBuffer":
                        il.Emit(OpCodes.Ldarg_1);
                        il.Emit(OpCodes.Ldarg_0);
                        il.Emit(OpCodes.Ldfld, bufField);
                        il.Emit(OpCodes.Stind_Ref);
                        il.Emit(OpCodes.Ldc_I4_0);
                        il.Emit(OpCodes.Ret);
                        break;
                    case "GetBufferByIndex":
                        il.Emit(OpCodes.Ldarg_2);
                        il.Emit(OpCodes.Ldarg_0);
                        il.Emit(OpCodes.Ldfld, bufField);
                        il.Emit(OpCodes.Stind_Ref);
                        il.Emit(OpCodes.Ldc_I4_0);
                        il.Emit(OpCodes.Ret);
                        break;
                    case "GetBufferCount":
                        il.Emit(OpCodes.Ldarg_1);
                        il.Emit(OpCodes.Ldc_I4_1);
                        il.Emit(OpCodes.Stind_I4);
                        il.Emit(OpCodes.Ldc_I4_0);
                        il.Emit(OpCodes.Ret);
                        break;
                    default:
                        for (var i = 0; i < parameters.Length; i++)
                        {
                            if (parameters[i].IsOut && parameters[i].ParameterType.IsByRef)
                            {
                                il.Emit(OpCodes.Ldarg, i + 1);
                                il.Emit(OpCodes.Initobj, parameters[i].ParameterType.GetElementType());
                            }
                        }

                        il.Emit(OpCodes.Ldc_I4_0);
                        il.Emit(OpCodes.Ret);
                        break;
                }
            }

            return tb.CreateType();
        }
    }
}
