// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Architecture
// Purpose: Pins the public generated/native registration seam and ROS-free emitter boundary.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Phase", "179-B")]
    [Trait("Domain", "Architecture")]
    public sealed class TerunRos2NativeBoundaryTests
    {
        [Fact]
        public void GeneratedCodeCanImplementAndCallTheSubscriptionSeam()
        {
            Assert.True(typeof(ITerunRos2SubscriptionSource).IsVisible);
            Assert.True(typeof(ITerunRos2SubscriptionRegistrar).IsVisible);
            Assert.Equal(
                new[] { typeof(ITerunRos2SubscriptionRegistrar) },
                typeof(ITerunRos2SubscriptionSource)
                    .GetMethod(nameof(ITerunRos2SubscriptionSource.TerunRos2RegisterSubscriptions))
                    .GetParameters().Select(parameter => parameter.ParameterType));

            var register = typeof(ITerunRos2SubscriptionRegistrar)
                .GetMethod(nameof(ITerunRos2SubscriptionRegistrar.Register));
            var message = Assert.Single(register.GetGenericArguments());
            AssertNewableRosMessage(message);
            Assert.Equal(typeof(TerunRos2GeneratedContract), register.GetParameters()[0].ParameterType);
            Assert.Equal(
                typeof(Func<,,>).MakeGenericType(message, typeof(TerunRos2CopyContext), message),
                register.GetParameters()[1].ParameterType);

            var stream = typeof(ITerunRos2SubscriptionRegistrar)
                .GetMethod(nameof(ITerunRos2SubscriptionRegistrar.RegisterStream));
            AssertNewableRosMessage(stream.GetGenericArguments()[0]);
            Assert.Equal(typeof(TerunRos2GeneratedContract), stream.GetParameters()[0].ParameterType);
        }

        [Fact]
        public void GeneratedContractDeclaresEveryQosFieldWithItsExplicitFlag()
        {
            Assert.True(typeof(TerunRos2GeneratedContract).IsVisible);
            foreach (var constructor in typeof(TerunRos2GeneratedContract).GetConstructors())
            {
                var parameters = constructor.GetParameters()
                    .ToDictionary(parameter => parameter.Name, parameter => parameter.ParameterType);
                Assert.Equal(typeof(TerunFlow), parameters["mode"]);
                Assert.Equal(typeof(TerunRos2RouteEndpoint), parameters["source"]);
                Assert.Equal(typeof(TerunQosProfile), parameters["qosProfile"]);
                Assert.Equal(typeof(TerunQosReliability), parameters["qosReliability"]);
                Assert.Equal(typeof(TerunQosDurability), parameters["qosDurability"]);
                Assert.Equal(typeof(TerunQosHistory), parameters["qosHistory"]);
                Assert.Equal(typeof(int), parameters["qosDepth"]);
                foreach (var field in new[] { "Profile", "Reliability", "Durability", "History", "Depth" })
                    Assert.Equal(typeof(bool), parameters["hasExplicitQos" + field]);
            }

            var resolve = typeof(TerunRos2GeneratedContract).GetMethod(
                nameof(TerunRos2GeneratedContract.ResolveQos), new[] { typeof(TerunResolvedQos) });
            Assert.NotNull(resolve);
            Assert.Null(typeof(TerunRos2GeneratedContract).GetProperty("RateHz"));
            Assert.Null(typeof(TerunRos2GeneratedContract).GetProperty("ForceIntervalSeconds"));
        }

        [Fact]
        [Trait("Phase", "184-G")]
        public void NativeAssemblyCanReachSharedFatalExceptionPolicy()
        {
            using var native = StructuredConfigContract.LoadJsonDocument(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef");
            using var adapter = StructuredConfigContract.LoadJsonDocument(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Unity2Foxglove.Ros2ForUnity.asmdef");
            Assert.Contains(adapter.RootElement.GetProperty("name").GetString(), Strings(native, "references"));

            Assert.False(typeof(TerunRos2NativeExceptionPolicy).IsVisible);
            Assert.Contains(
                typeof(TerunRos2NativeExceptionPolicy).Assembly.GetCustomAttributes<InternalsVisibleToAttribute>(),
                friend => friend.AssemblyName == native.RootElement.GetProperty("name").GetString());
        }

        [Fact]
        public void CustomTypesupportCatalogIsPublicAndFreeOfRosTypes()
        {
            Assert.True(typeof(ITerunRos2CustomTypesupportCatalog).IsVisible);
            Assert.False(typeof(TerunRos2CustomTypesupportReadinessCode).IsVisible);
            var register = typeof(TerunRos2CustomTypesupportCatalogRegistry).GetMethod(
                nameof(TerunRos2CustomTypesupportCatalogRegistry.Register),
                BindingFlags.Public | BindingFlags.Static);
            Assert.Equal(
                new[] { typeof(ITerunRos2CustomTypesupportCatalog) },
                register.GetParameters().Select(parameter => parameter.ParameterType));

            foreach (var type in new[]
                     {
                         typeof(ITerunRos2CustomTypesupportCatalog),
                         typeof(TerunRos2CustomTypesupportTypeMapEntry)
                     })
            {
                Assert.All(type.GetProperties(), property => Assert.False(
                    typeof(ROS2.Message).Assembly == property.PropertyType.Assembly,
                    type.Name + "." + property.Name));
            }

            using var core = StructuredConfigContract.LoadJsonDocument(
                "Packages/dev.unity2foxglove.sdk/Runtime/Unity.FoxgloveSDK.asmdef");
            Assert.All(
                Strings(core, "references").Concat(Strings(core, "defineConstraints")),
                value => Assert.False(
                    value.IndexOf("ROS2", StringComparison.OrdinalIgnoreCase) >= 0
                    || value.IndexOf("CustomTypesupport", StringComparison.OrdinalIgnoreCase) >= 0,
                    value));
        }

        private static void AssertNewableRosMessage(Type parameter)
        {
            Assert.Equal(new[] { typeof(ROS2.Message) }, parameter.GetGenericParameterConstraints());
            Assert.True(parameter.GenericParameterAttributes.HasFlag(
                GenericParameterAttributes.DefaultConstructorConstraint));
        }

        private static IEnumerable<string> Strings(JsonDocument assembly, string property)
            => assembly.RootElement.GetProperty(property).EnumerateArray().Select(value => value.GetString()).ToArray();
    }
}
#endif
