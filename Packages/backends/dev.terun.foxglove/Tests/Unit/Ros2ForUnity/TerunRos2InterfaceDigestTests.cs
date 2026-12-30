// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class TerunRos2InterfaceDigestTests
    {
        [Fact]
        public void IdentityUsesTheOneStaticSourcePackageAndInitialRosRevision()
        {
            Assert.Equal(
                "dev.terun.ros2.interfaces",
                TerunRos2InterfaceIdentity.UnityPackageId);
            Assert.Equal(
                "terun_interfaces_v1",
                TerunRos2InterfaceIdentity.DefaultRosPackageName);
            Assert.Equal(
                TerunRos2InterfaceIdentity.DefaultRosPackageName,
                TerunRos2InterfaceIdentity.BuildRosPackageName(1));
            Assert.Equal(
                "ExamplePayloadEnvelope",
                TerunRos2InterfaceIdentity.BuildEnvelopeMessageName("ExamplePayload"));
            Assert.True(TerunRos2InterfaceIdentity.TryParseRosPackageRevision("project_interfaces_v1", out var initialRevision));
            Assert.Equal(1, initialRevision);
            Assert.Equal("project_interfaces_v2", TerunRos2InterfaceIdentity.BuildRosPackageName("project_interfaces_v1", 2));
        }

        [Fact]
        public void PayloadIdentityUsesTheRos2UpperCamelMessageGrammar()
        {
            var identity = TerunRos2CustomIdentity.BuildPayloadIdentity(
                "Example.Namespace.PayloadState",
                "canonical-shape");

            Assert.Matches("^[A-Z][A-Za-z0-9]*$", identity);
            Assert.DoesNotContain("_", identity, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("terun_interfaces_v1", true)]
        [InlineData("a", false)]
        [InlineData("a_1", true)]
        [InlineData("foo__bar", false)]
        [InlineData("Unity2Foxglove", false)]
        [InlineData("1interfaces", false)]
        [InlineData("interfaces-1", false)]
        [InlineData("interfaces_", false)]
        [InlineData("", false)]
        public void RosPackageNameGrammarIsStable(string packageName, bool expected)
            => Assert.Equal(expected, TerunRos2InterfaceIdentity.IsValidRosPackageName(packageName));

        [Fact]
        public void DigestIsStableAcrossInputOrderAndTextLineEndings()
        {
            var first = TerunRos2InterfaceDigest.Compute(
                TerunRos2InterfaceIdentity.InterfaceSchemaVersion,
                new[]
                {
                    new TerunRos2InterfaceDigestInput("Ros2Package~/msg/Example.msg", "int32 count\r\n"),
                    new TerunRos2InterfaceDigestInput("package.json", "{\"name\":\"example\"}\n")
                });
            var second = TerunRos2InterfaceDigest.Compute(
                TerunRos2InterfaceIdentity.InterfaceSchemaVersion,
                new[]
                {
                    new TerunRos2InterfaceDigestInput("package.json", "{\"name\":\"example\"}\r\n"),
                    new TerunRos2InterfaceDigestInput("Ros2Package~\\msg\\Example.msg", "int32 count\n")
                });

            Assert.Equal(first, second);
            Assert.Equal("324223d1e43b92d10e92adbeb8fe572b445243b2aa2b3f2aa45dedd720fcd6e0", first);
            Assert.Matches("^[0-9a-f]{64}$", first);
        }

        [Fact]
        public void DigestChangesForOneByteDifference()
        {
            var baseline = TerunRos2InterfaceDigest.Compute(
                TerunRos2InterfaceIdentity.InterfaceSchemaVersion,
                new[] { new TerunRos2InterfaceDigestInput("msg/Example.msg", "int32 count\n") });
            var changed = TerunRos2InterfaceDigest.Compute(
                TerunRos2InterfaceIdentity.InterfaceSchemaVersion,
                new[] { new TerunRos2InterfaceDigestInput("msg/Example.msg", "int32 count\n#\n") });

            Assert.NotEqual(baseline, changed);
        }

        [Fact]
        public void DigestRejectsDuplicatePathsAndUnknownVersion()
        {
            Assert.Throws<ArgumentException>(() => TerunRos2InterfaceDigest.Compute(
                TerunRos2InterfaceIdentity.InterfaceSchemaVersion,
                new[]
                {
                    new TerunRos2InterfaceDigestInput("msg/Example.msg", "a\n"),
                    new TerunRos2InterfaceDigestInput("msg\\Example.msg", "b\n")
                }));
            Assert.Throws<ArgumentOutOfRangeException>(() => TerunRos2InterfaceDigest.Compute(
                99,
                new[] { new TerunRos2InterfaceDigestInput("msg/Example.msg", "a\n") }));
        }

        [Fact]
        public void LockSerializationIsDeterministicAndRejectsMalformedInput()
        {
            var contract = new TerunRos2InterfaceContractLock(
                "Example.Component",
                "State",
                "/example/state",
                "dto-canonical",
                "ExamplePayload",
                "ExamplePayloadEnvelope",
                "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789");
            var value = new TerunRos2InterfaceLock(
                TerunRos2InterfaceIdentity.LockSchemaVersion,
                TerunRos2InterfaceIdentity.InterfaceSchemaVersion,
                TerunRos2InterfaceIdentity.UnityPackageId,
                TerunRos2InterfaceIdentity.DefaultRosPackageName,
                1,
                "2.0.0",
                TerunRos2InterfaceIdentity.NamingPolicyVersion,
                "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210",
                new[] { contract });

            var json = TerunRos2InterfaceJsonWriter.WriteLock(value);
            var reparsed = TerunRos2InterfaceLock.Parse(json);

            Assert.Equal(json, TerunRos2InterfaceJsonWriter.WriteLock(reparsed));
            Assert.Equal("ExamplePayloadEnvelope", reparsed.Contracts[0].EnvelopeMessageName);
            Assert.Throws<FormatException>(() => TerunRos2InterfaceLock.Parse("{\"lockSchemaVersion\":1}"));
        }

        [Fact]
        public void LockAllowsDistinctContractsToShareOneIdenticalRosMessagePair()
        {
            var inbound = CreateContract("Inbound", "/example/inbound");
            var outbound = CreateContract("Outbound", "/example/outbound");

            var value = CreateLock(inbound, outbound);

            Assert.Equal(2, value.Contracts.Count);
            Assert.Single(value.Contracts.Select(contract => contract.PayloadMessageName).Distinct(StringComparer.Ordinal));
            Assert.Single(value.Contracts.Select(contract => contract.EnvelopeMessageName).Distinct(StringComparer.Ordinal));
            Assert.Equal(
                TerunRos2InterfaceJsonWriter.WriteLock(value),
                TerunRos2InterfaceJsonWriter.WriteLock(TerunRos2InterfaceLock.Parse(TerunRos2InterfaceJsonWriter.WriteLock(value))));
        }

        [Fact]
        public void LockRejectsCaseCollidingSharedRosMessagePair()
        {
            var inbound = CreateContract("Inbound", "/example/inbound");
            var outbound = new TerunRos2InterfaceContractLock(
                "Example.Component",
                "Outbound",
                "/example/outbound",
                "dto-canonical",
                "examplepayload",
                "examplepayloadenvelope",
                "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789");

            Assert.Throws<ArgumentException>(() => CreateLock(inbound, outbound));
        }

        private static TerunRos2InterfaceLock CreateLock(params TerunRos2InterfaceContractLock[] contracts)
            => new TerunRos2InterfaceLock(
                TerunRos2InterfaceIdentity.LockSchemaVersion,
                TerunRos2InterfaceIdentity.InterfaceSchemaVersion,
                TerunRos2InterfaceIdentity.UnityPackageId,
                TerunRos2InterfaceIdentity.DefaultRosPackageName,
                1,
                "2.0.0",
                TerunRos2InterfaceIdentity.NamingPolicyVersion,
                "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210",
                contracts);

        private static TerunRos2InterfaceContractLock CreateContract(string memberName, string topic)
            => new TerunRos2InterfaceContractLock(
                "Example.Component",
                memberName,
                topic,
                "dto-canonical",
                "ExamplePayload",
                "ExamplePayloadEnvelope",
                "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789");
    }
}
