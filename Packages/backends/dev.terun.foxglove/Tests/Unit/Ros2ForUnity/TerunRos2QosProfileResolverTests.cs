// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Locks official ROS 2 QoS profile and policy resolution.

using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class TerunRos2QosProfileResolverTests
    {
        [Fact]
        public void OfficialBaseProfilesResolveWithoutPolicyRewrites()
        {
            AssertQos(
                Resolve(profile: TerunQosProfile.Default, hasProfile: true).Qos,
                TerunQosProfile.Default,
                TerunQosReliability.Reliable,
                TerunQosDurability.Volatile,
                TerunQosHistory.KeepLast,
                10);
            AssertQos(
                Resolve(profile: TerunQosProfile.SensorData, hasProfile: true).Qos,
                TerunQosProfile.SensorData,
                TerunQosReliability.BestEffort,
                TerunQosDurability.Volatile,
                TerunQosHistory.KeepLast,
                5);
            AssertQos(
                Resolve(profile: TerunQosProfile.SystemDefault, hasProfile: true).Qos,
                TerunQosProfile.SystemDefault,
                TerunQosReliability.SystemDefault,
                TerunQosDurability.SystemDefault,
                TerunQosHistory.SystemDefault,
                0);
        }

        [Fact]
        public void OmittedDeclarationInheritsTheDirectionalProfileExactly()
        {
            var inherited = new TerunResolvedQos(
                TerunQosProfile.SensorData,
                TerunQosReliability.BestEffort,
                TerunQosDurability.TransientLocal,
                TerunQosHistory.KeepLast,
                17);

            var result = TerunRos2QosProfileResolver.Resolve(
                default, false,
                default, false,
                default, false,
                default, false,
                0, false,
                inherited);

            Assert.True(result.Success, result.DiagnosticMessage);
            Assert.Equal(inherited, result.Qos);
        }

        [Fact]
        public void OmittedDeclarationInheritsAllThreeDirectionalDefaultsIndependently()
        {
            var nativePublishDefault = TerunResolvedQos.SensorData;
            var bridgeDefault = new TerunResolvedQos(
                TerunQosProfile.Default,
                TerunQosReliability.Reliable,
                TerunQosDurability.TransientLocal,
                TerunQosHistory.KeepAll,
                0);
            var nativeSubscribeDefault = TerunResolvedQos.SystemDefault;

            var nativePublish = Resolve(inherited: nativePublishDefault);
            var bridge = Resolve(inherited: bridgeDefault);
            var nativeSubscribe = Resolve(inherited: nativeSubscribeDefault);

            Assert.True(nativePublish.Success, nativePublish.DiagnosticMessage);
            Assert.True(bridge.Success, bridge.DiagnosticMessage);
            Assert.True(nativeSubscribe.Success, nativeSubscribe.DiagnosticMessage);
            Assert.Equal(nativePublishDefault, nativePublish.Qos);
            Assert.Equal(bridgeDefault, bridge.Qos);
            Assert.Equal(nativeSubscribeDefault, nativeSubscribe.Qos);
            Assert.NotEqual(nativePublish.Qos, bridge.Qos);
            Assert.NotEqual(nativePublish.Qos, nativeSubscribe.Qos);
            Assert.NotEqual(bridge.Qos, nativeSubscribe.Qos);
        }

        [Fact]
        public void ReliabilityOverrideChangesOnlyReliability()
        {
            var result = Resolve(
                profile: TerunQosProfile.SensorData,
                hasProfile: true,
                reliability: TerunQosReliability.Reliable,
                hasReliability: true);

            Assert.True(result.Success, result.DiagnosticMessage);
            AssertQos(
                result.Qos,
                TerunQosProfile.SensorData,
                TerunQosReliability.Reliable,
                TerunQosDurability.Volatile,
                TerunQosHistory.KeepLast,
                5);
        }

        [Fact]
        public void DurabilityOverrideChangesOnlyDurability()
        {
            var result = Resolve(
                profile: TerunQosProfile.SensorData,
                hasProfile: true,
                durability: TerunQosDurability.TransientLocal,
                hasDurability: true);

            Assert.True(result.Success, result.DiagnosticMessage);
            AssertQos(
                result.Qos,
                TerunQosProfile.SensorData,
                TerunQosReliability.BestEffort,
                TerunQosDurability.TransientLocal,
                TerunQosHistory.KeepLast,
                5);
        }

        [Fact]
        public void HistoryOverrideChangesOnlyHistoryAndItsDepthCoupling()
        {
            var result = Resolve(
                profile: TerunQosProfile.SensorData,
                hasProfile: true,
                history: TerunQosHistory.KeepAll,
                hasHistory: true);

            Assert.True(result.Success, result.DiagnosticMessage);
            AssertQos(
                result.Qos,
                TerunQosProfile.SensorData,
                TerunQosReliability.BestEffort,
                TerunQosDurability.Volatile,
                TerunQosHistory.KeepAll,
                0);
        }

        [Fact]
        public void DepthOverrideChangesOnlyDepth()
        {
            var result = Resolve(
                profile: TerunQosProfile.SensorData,
                hasProfile: true,
                history: TerunQosHistory.KeepLast,
                hasHistory: true,
                depth: 23,
                hasDepth: true);

            Assert.True(result.Success, result.DiagnosticMessage);
            AssertQos(
                result.Qos,
                TerunQosProfile.SensorData,
                TerunQosReliability.BestEffort,
                TerunQosDurability.Volatile,
                TerunQosHistory.KeepLast,
                23);
        }

        [Fact]
        public void OneExplicitFullDuplexContractOverridesEveryDirectionalDefault()
        {
            TerunQosResolution ResolveDirection(TerunResolvedQos inherited)
                => Resolve(
                    profile: TerunQosProfile.SystemDefault,
                    hasProfile: true,
                    reliability: TerunQosReliability.Reliable,
                    hasReliability: true,
                    durability: TerunQosDurability.TransientLocal,
                    hasDurability: true,
                    history: TerunQosHistory.KeepLast,
                    hasHistory: true,
                    depth: 29,
                    hasDepth: true,
                    inherited: inherited);

            var expected = new TerunResolvedQos(
                TerunQosProfile.SystemDefault,
                TerunQosReliability.Reliable,
                TerunQosDurability.TransientLocal,
                TerunQosHistory.KeepLast,
                29);
            var nativePublish = ResolveDirection(TerunResolvedQos.Default);
            var bridgePublish = ResolveDirection(TerunResolvedQos.SensorData);
            var nativeSubscribe = ResolveDirection(TerunResolvedQos.SystemDefault);

            Assert.True(nativePublish.Success, nativePublish.DiagnosticMessage);
            Assert.True(bridgePublish.Success, bridgePublish.DiagnosticMessage);
            Assert.True(nativeSubscribe.Success, nativeSubscribe.DiagnosticMessage);
            Assert.Equal(expected, nativePublish.Qos);
            Assert.Equal(expected, bridgePublish.Qos);
            Assert.Equal(expected, nativeSubscribe.Qos);
        }

        [Fact]
        public void OfficialPolicyOverridesAreNeverDowngraded()
        {
            var result = Resolve(
                reliability: TerunQosReliability.SystemDefault,
                hasReliability: true,
                durability: TerunQosDurability.SystemDefault,
                hasDurability: true,
                history: TerunQosHistory.KeepAll,
                hasHistory: true);

            Assert.True(result.Success, result.DiagnosticMessage);
            AssertQos(
                result.Qos,
                TerunQosProfile.Default,
                TerunQosReliability.SystemDefault,
                TerunQosDurability.SystemDefault,
                TerunQosHistory.KeepAll,
                0);
        }

        [Fact]
        public void KeepLastWithoutDepthUsesTenWhenTheBaseHasNoDepth()
        {
            var result = Resolve(
                profile: TerunQosProfile.SystemDefault,
                hasProfile: true,
                history: TerunQosHistory.KeepLast,
                hasHistory: true);

            Assert.True(result.Success, result.DiagnosticMessage);
            Assert.Equal(TerunQosHistory.KeepLast, result.Qos.History);
            Assert.Equal(10, result.Qos.Depth);
        }

        [Theory]
        [InlineData(TerunQosHistory.KeepAll)]
        [InlineData(TerunQosHistory.SystemDefault)]
        public void ExplicitDepthWithNonKeepLastHistoryFailsClosed(TerunQosHistory history)
        {
            var result = Resolve(
                history: history,
                hasHistory: true,
                depth: 4,
                hasDepth: true);

            Assert.False(result.Success);
            Assert.Equal(
                TerunQosDiagnosticCode.DepthRequiresKeepLast,
                result.DiagnosticCode);
        }

        [Fact]
        public void ExplicitZeroDepthIsNotTreatedAsOmission()
        {
            var result = Resolve(depth: 0, hasDepth: true);

            Assert.False(result.Success);
            Assert.Equal(TerunQosDiagnosticCode.InvalidDepth, result.DiagnosticCode);
        }

        [Fact]
        public void ExplicitZeroProfileIsNotTreatedAsOmission()
        {
            var result = Resolve(profile: default, hasProfile: true);

            Assert.False(result.Success);
            Assert.Equal(TerunQosDiagnosticCode.InvalidProfile, result.DiagnosticCode);
        }

        [Fact]
        public void ExplicitZeroReliabilityIsNotTreatedAsOmission()
        {
            var result = Resolve(
                reliability: default,
                hasReliability: true);

            Assert.False(result.Success);
            Assert.Equal(
                TerunQosDiagnosticCode.InvalidReliability,
                result.DiagnosticCode);
        }

        [Fact]
        public void ExplicitZeroDurabilityIsNotTreatedAsOmission()
        {
            var result = Resolve(
                durability: default,
                hasDurability: true);

            Assert.False(result.Success);
            Assert.Equal(
                TerunQosDiagnosticCode.InvalidDurability,
                result.DiagnosticCode);
        }

        [Fact]
        public void ExplicitZeroHistoryIsNotTreatedAsOmission()
        {
            var result = Resolve(
                history: default,
                hasHistory: true);

            Assert.False(result.Success);
            Assert.Equal(
                TerunQosDiagnosticCode.InvalidHistory,
                result.DiagnosticCode);
        }

        [Fact]
        public void ResolvedValueRejectsContradictoryHistoryAndDepth()
        {
            Assert.Throws<System.ArgumentException>(() => new TerunResolvedQos(
                TerunQosProfile.Default,
                TerunQosReliability.Reliable,
                TerunQosDurability.Volatile,
                TerunQosHistory.KeepAll,
                10));
        }

        private static TerunQosResolution Resolve(
            TerunQosProfile profile = default,
            bool hasProfile = false,
            TerunQosReliability reliability = default,
            bool hasReliability = false,
            TerunQosDurability durability = default,
            bool hasDurability = false,
            TerunQosHistory history = default,
            bool hasHistory = false,
            int depth = 0,
            bool hasDepth = false,
            TerunResolvedQos? inherited = null)
        {
            return TerunRos2QosProfileResolver.Resolve(
                profile, hasProfile,
                reliability, hasReliability,
                durability, hasDurability,
                history, hasHistory,
                depth, hasDepth,
                inherited ?? TerunResolvedQos.Default);
        }

        private static void AssertQos(
            TerunResolvedQos actual,
            TerunQosProfile profile,
            TerunQosReliability reliability,
            TerunQosDurability durability,
            TerunQosHistory history,
            int depth)
        {
            Assert.Equal(profile, actual.Profile);
            Assert.Equal(reliability, actual.Reliability);
            Assert.Equal(durability, actual.Durability);
            Assert.Equal(history, actual.History);
            Assert.Equal(depth, actual.Depth);
        }
    }
}
