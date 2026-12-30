using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class Plan230TerunContractBehaviorTests
    {
        [Fact]
        public void ExceptionPolicyKeepsRecoverableFailuresSeparateFromFatalRuntimeFailures()
        {
            Assert.True(TerunExceptionPolicy.IsRecoverable(new InvalidOperationException("recoverable")));
            Assert.False(TerunExceptionPolicy.IsRecoverable(new OutOfMemoryException()));
            Assert.False(TerunExceptionPolicy.IsRecoverable(new StackOverflowException()));
            Assert.False(TerunExceptionPolicy.IsRecoverable(new AccessViolationException()));
            Assert.False(TerunExceptionPolicy.IsRecoverable(new AppDomainUnloadedException()));
        }

        [Theory]
        [InlineData(float.NaN, 0f)]
        [InlineData(float.PositiveInfinity, 0f)]
        [InlineData(float.NegativeInfinity, 0f)]
        [InlineData(-1f, 0f)]
        [InlineData(0f, 0f)]
        [InlineData(2.5f, 2.5f)]
        public void SchemaContractNormalizesInvalidRateWithoutChangingTolerance(float input, float expected)
        {
            var contract = new TerunSchemaContractInfo(
                "Demo.Type", "/demo", "Demo.Type", "json", "contract", "binding", "policy",
                "FixedRate", input, 1.5f, Array.Empty<TerunSchemaFieldInfo>());

            Assert.Equal(expected, contract.Hz);
            Assert.Equal(1.5f, contract.Tolerance);
        }

        [Fact]
        public void JsonSchemaBuilderEmitsAggregateShapesAndRequiredFields()
        {
            var contract = ContractWithFields(
                new TerunSchemaFieldInfo("value", "value", "field", "System.Single", false, false, true),
                new TerunSchemaFieldInfo("pose", "pose", "field", "UnityEngine.Vector3", false, false, true));

            var json = TerunJsonSchemaBuilder.Build(contract);

            Assert.Contains("\"required\":[\"value\",\"pose\"]", json, StringComparison.Ordinal);
            Assert.Contains("\"type\":\"number\"", json, StringComparison.Ordinal);
            Assert.Contains("\"properties\":{\"x\":", json, StringComparison.Ordinal);
            Assert.Contains("\"properties\":{\"x\":{\"anyOf\"", json, StringComparison.Ordinal);
            Assert.Contains("\"z\":", json, StringComparison.Ordinal);
        }

        [Fact]
        public void JsonSchemaBuilderSupportsQuaternionComponentsAndRejectsUnknownType()
        {
            var quaternion = ContractWithFields(
                new TerunSchemaFieldInfo("rotation", "rotation", "field", "Quaternion", false, false, true));

            var json = TerunJsonSchemaBuilder.Build(quaternion);
            Assert.Contains("\"w\":", json, StringComparison.Ordinal);
            Assert.Contains("\"additionalProperties\":false", json, StringComparison.Ordinal);

            var unsupported = ContractWithFields(
                new TerunSchemaFieldInfo("unknown", "unknown", "field", "Demo.Unknown", false, false, true));
            var error = Assert.Throws<InvalidOperationException>(() => TerunJsonSchemaBuilder.Build(unsupported));
            Assert.Contains("Demo.Unknown", error.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void TopicBusReportsSubscriberPresenceBeforeAndAfterUnsubscribe()
        {
            var bus = new TerunTopicBus();
            Action<TerunTopicEnvelope<int>> callback = _ => { };

            bus.Subscribe("/demo", callback);
            Assert.True(bus.HasSubscribers("/demo"));
            Assert.True(bus.Unsubscribe("/demo", callback));
            Assert.False(bus.HasSubscribers("/demo"));
        }

        [Fact]
        public void LocalServiceCallReturnsHandlerFailureAndMissingServiceStatuses()
        {
            var descriptor = new FoxgloveGeneratedServiceDescriptor(
                "demo", "demo.Type", "", "demo.Request", "demo.Response",
                _ => throw new InvalidOperationException("handler failed"));

            var failed = FoxgloveLocalServiceCall.Invoke(descriptor, new JObject(), TimeSpan.FromSeconds(1));
            Assert.Equal(FoxgloveLocalServiceCallStatus.HandlerFailed, failed.Status);
            Assert.Contains("handler failed", failed.Error, StringComparison.Ordinal);

            var missing = FoxgloveLocalServiceCall.Invoke(null, new JObject(), TimeSpan.FromSeconds(1));
            Assert.Equal(FoxgloveLocalServiceCallStatus.MissingService, missing.Status);
        }

        private static TerunSchemaContractInfo ContractWithFields(params TerunSchemaFieldInfo[] fields)
        {
            return new TerunSchemaContractInfo(
                "Demo.Type", "/demo", "Demo.Type", "json", "contract", "binding", "policy",
                "Publish", 1f, 0.1f, new List<TerunSchemaFieldInfo>(fields));
        }
    }
}
