// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Reflection;
using Terun;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed class TerunEncodingResolverTests
    {
        [Fact]
        public void PublicEncodingValuesRemainSerializedAsOneTwoThreeWithZeroReserved()
        {
            Assert.Equal(1, (int)TerunEncoding.Protobuf);
            Assert.Equal(2, (int)TerunEncoding.JSON);
            Assert.Equal(3, (int)(TerunEncoding)3);
            Assert.False(Enum.IsDefined(typeof(TerunEncoding), 0));
            Assert.Equal(
                new[] { "Protobuf", "JSON", "MessagePack" },
                Enum.GetNames(typeof(TerunEncoding)));
        }

        [Fact]
        public void InheritResolvesToTheManagerProtobufDefault()
        {
            Assert.Equal(
                TerunEncoding.Protobuf,
                TerunEncodingResolver.Resolve((TerunEncoding)0, TerunEncoding.Protobuf));
        }

        [Fact]
        public void ExplicitJsonWinsOverTheManagerDefault()
        {
            Assert.Equal(
                TerunEncoding.JSON,
                TerunEncodingResolver.Resolve(TerunEncoding.JSON, TerunEncoding.Protobuf));
        }

        [Fact]
        public void ManagerDefaultRejectsSourceOnlyInheritState()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                TerunEncodingResolver.ValidateProfileDefault((TerunEncoding)0));
        }

        [Fact]
        public void ManagerDefaultRejectsUnknownEnumState()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                TerunEncodingResolver.ValidateProfileDefault((TerunEncoding)99));
        }

        [Fact]
        public void WebSocketWireResolverRoundTripsAllFoxgloveEncodingsAndRejectsRos2Cdr()
        {
            Assert.Equal(
                "protobuf",
                TerunEncodingResolver.ToProtocolEncoding(TerunEncoding.Protobuf));
            Assert.Equal(
                "json",
                TerunEncodingResolver.ToProtocolEncoding(TerunEncoding.JSON));
            Assert.Equal(
                "msgpack",
                TerunEncodingResolver.ToProtocolEncoding((TerunEncoding)3));
            Assert.Equal(
                (TerunEncoding)3,
                TerunEncodingResolver.FromProtocolEncoding("msgpack"));
            Assert.Throws<ArgumentException>(() =>
                TerunEncodingResolver.FromProtocolEncoding("ros2"));
            Assert.Throws<ArgumentException>(() =>
                TerunEncodingResolver.FromProtocolEncoding("cdr"));
        }

        [Theory]
        [InlineData(TerunFlow.Publish, TerunEncoding.Protobuf)]
        [InlineData(TerunFlow.Subscribe, TerunEncoding.JSON)]
        public void InheritResolvesUsingTheDefaultForItsFlowDirection(
            TerunFlow mode,
            TerunEncoding expected)
        {
            var resolved = InvokeDirectionalResolver(
                (TerunEncoding)0,
                mode,
                TerunEncoding.Protobuf,
                TerunEncoding.JSON);

            Assert.Equal(expected, resolved);
        }

        [Fact]
        public void BidirectionalInheritIsRejectedInsteadOfChoosingOneDirectionalDefault()
        {
            var exception = Assert.Throws<TargetInvocationException>(() => InvokeDirectionalResolver(
                (TerunEncoding)0,
                TerunFlow.PublishAndSubscribe,
                TerunEncoding.Protobuf,
                TerunEncoding.JSON));

            Assert.IsType<ArgumentException>(exception.InnerException);
        }

        [Theory]
        [InlineData(TerunFlow.Publish)]
        [InlineData(TerunFlow.Subscribe)]
        [InlineData(TerunFlow.PublishAndSubscribe)]
        public void ExplicitMessagePackIsConcreteForEveryFoxgloveFlow(TerunFlow mode)
        {
            Assert.Equal(
                (TerunEncoding)3,
                InvokeDirectionalResolver(
                    (TerunEncoding)3,
                    mode,
                    TerunEncoding.Protobuf,
                    TerunEncoding.JSON));
        }

        [Fact]
        public void InheritedMessagePackDefaultsRemainDirectionallyIndependent()
        {
            Assert.Equal(
                (TerunEncoding)3,
                InvokeDirectionalResolver(
                    (TerunEncoding)0,
                    TerunFlow.Publish,
                    (TerunEncoding)3,
                    TerunEncoding.JSON));
            Assert.Equal(
                (TerunEncoding)3,
                InvokeDirectionalResolver(
                    (TerunEncoding)0,
                    TerunFlow.Subscribe,
                    TerunEncoding.Protobuf,
                    (TerunEncoding)3));
        }

        [Fact]
        public void LegacyJsonPolicyMigratesBothDirectionalDefaultsExactlyOnce()
        {
            var first = InvokePolicyMigration(
                serializationVersion: 0,
                legacyDefault: TerunEncoding.JSON,
                publishDefault: TerunEncoding.Protobuf,
                subscriptionDefault: TerunEncoding.Protobuf);

            Assert.Equal(1, first.SerializationVersion);
            Assert.Equal(TerunEncoding.JSON, first.PublishDefault);
            Assert.Equal(TerunEncoding.JSON, first.SubscriptionDefault);

            var second = InvokePolicyMigration(
                serializationVersion: first.SerializationVersion,
                legacyDefault: TerunEncoding.Protobuf,
                publishDefault: first.PublishDefault,
                subscriptionDefault: first.SubscriptionDefault);

            Assert.Equal(1, second.SerializationVersion);
            Assert.Equal(TerunEncoding.JSON, second.PublishDefault);
            Assert.Equal(TerunEncoding.JSON, second.SubscriptionDefault);
        }

        [Theory]
        [InlineData((TerunEncoding)0)]
        [InlineData((TerunEncoding)99)]
        public void LegacyNonConcretePolicyMigratesSafelyToProtobuf(TerunEncoding legacyDefault)
        {
            var migrated = InvokePolicyMigration(
                serializationVersion: 0,
                legacyDefault: legacyDefault,
                publishDefault: TerunEncoding.JSON,
                subscriptionDefault: TerunEncoding.JSON);

            Assert.Equal(1, migrated.SerializationVersion);
            Assert.Equal(TerunEncoding.Protobuf, migrated.PublishDefault);
            Assert.Equal(TerunEncoding.Protobuf, migrated.SubscriptionDefault);
        }

        private static TerunEncoding InvokeDirectionalResolver(
            TerunEncoding declared,
            TerunFlow mode,
            TerunEncoding publishDefault,
            TerunEncoding subscriptionDefault)
        {
            var method = typeof(TerunEncodingResolver).GetMethod(
                "Resolve",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: new[]
                {
                    typeof(TerunEncoding),
                    typeof(TerunFlow),
                    typeof(TerunEncoding),
                    typeof(TerunEncoding)
                },
                modifiers: null);

            Assert.NotNull(method);
            return (TerunEncoding)method!.Invoke(
                null,
                new object[] { declared, mode, publishDefault, subscriptionDefault })!;
        }

        private static (int SerializationVersion, TerunEncoding PublishDefault, TerunEncoding SubscriptionDefault)
            InvokePolicyMigration(
                int serializationVersion,
                TerunEncoding legacyDefault,
                TerunEncoding publishDefault,
                TerunEncoding subscriptionDefault)
        {
            var type = typeof(TerunEncodingResolver).Assembly.GetType(
                "Unity.FoxgloveSDK.Components.TerunEncodingPolicyMigration");
            Assert.NotNull(type);
            var method = type!.GetMethod(
                "Migrate",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: new[]
                {
                    typeof(int).MakeByRefType(),
                    typeof(TerunEncoding),
                    typeof(TerunEncoding).MakeByRefType(),
                    typeof(TerunEncoding).MakeByRefType()
                },
                modifiers: null);

            Assert.NotNull(method);
            object[] arguments = { serializationVersion, legacyDefault, publishDefault, subscriptionDefault };
            method!.Invoke(null, arguments);
            return ((int)arguments[0], (TerunEncoding)arguments[2], (TerunEncoding)arguments[3]);
        }
    }
}
