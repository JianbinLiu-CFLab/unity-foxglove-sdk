// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Extracted from TerunSubscriptionCatalog.cs (TerunSubscriptionCatalogServiceSchemas).

using System;
using Terun;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Protocol;

namespace Unity.FoxgloveSDK.Components
{
    // Foxglove renders a JSON service form by recursively reading object and array item types.
    // Keep the catalog schemas complete even though summary and selected-topic responses omit
    // optional fields at different times.
    internal static class TerunSubscriptionCatalogServiceSchemas
    {
        internal const string Request =
            "{\"type\":\"object\",\"properties\":{\"topic\":{\"type\":\"string\"},\"includeDescriptor\":{\"type\":\"boolean\"}}}";

        internal static readonly string Response = BuildResponse();

        internal static ServiceDescriptor Describe(string serviceName)
        {
            return new ServiceDescriptor
            {
                Name = serviceName,
                Type = "terun.SubscriptionContracts",
                Request = new ServiceSchemaDescriptor
                {
                    Encoding = "json",
                    SchemaName = "terun.SubscriptionContractsRequest",
                    Schema = Request
                },
                Response = new ServiceSchemaDescriptor
                {
                    Encoding = "json",
                    SchemaName = "terun.SubscriptionContractsResponse",
                    Schema = Response
                }
            };
        }

        private static string BuildResponse()
        {
            var fields = new JObject
            {
                ["name"] = TypeSchema("string"),
                ["type"] = TypeSchema("string"),
                ["nullable"] = TypeSchema("boolean"),
                ["array"] = TypeSchema("boolean"),
                ["protobufFieldNumber"] = TypeSchema("integer"),
                ["typeShape"] = NullableTypeSchema("object"),
                ["normalizedSchedule"] = NullableTypeSchema("object")
            };
            var contracts = new JObject
            {
                ["declaringType"] = TypeSchema("string"),
                ["topic"] = TypeSchema("string"),
                ["flow"] = TypeSchema("string"),
                ["encoding"] = TypeSchema("string"),
                ["schemaName"] = TypeSchema("string"),
                ["wireSchemaName"] = TypeSchema("string"),
                ["logicalSchemaName"] = TypeSchema("string"),
                ["subscribeAvailable"] = TypeSchema("boolean"),
                ["publishTransportIds"] = NullableArraySchema("string"),
                ["subscribeTransportId"] = NullableTypeSchema("string"),
                ["unavailableDiagnosticId"] = TypeSchema("string"),
                ["unavailableReason"] = TypeSchema("string"),
                ["hz"] = TypeSchema("number"),
                ["isStream"] = TypeSchema("boolean"),
                ["writableFieldCount"] = TypeSchema("integer"),
                ["protobufDescriptorAvailable"] = TypeSchema("boolean"),
                ["protobufDescriptorDigest"] = TypeSchema("string"),
                ["fields"] = ArraySchema(fields),
                ["protobufDescriptorBase64"] = TypeSchema("string")
            };
            var response = new JObject
            {
                ["type"] = "object",
                ["properties"] = new JObject
                {
                    ["version"] = TypeSchema("integer"),
                    ["subscriptionsEnabled"] = TypeSchema("boolean"),
                    ["subscriptionRateLimitHz"] = TypeSchema("integer"),
                    ["catalogUnavailableReason"] = TypeSchema("string"),
                    ["contracts"] = ArraySchema(contracts)
                }
            };
            return response.ToString(Newtonsoft.Json.Formatting.None);
        }

        private static JObject TypeSchema(string type)
        {
            return new JObject { ["type"] = type };
        }

        private static JObject NullableTypeSchema(string type)
        {
            return new JObject
            {
                ["anyOf"] = new JArray(
                    TypeSchema(type),
                    TypeSchema("null"))
            };
        }

        private static JObject NullableArraySchema(string itemType)
        {
            return new JObject
            {
                ["anyOf"] = new JArray(
                    new JObject
                    {
                        ["type"] = "array",
                        ["items"] = TypeSchema(itemType)
                    },
                    TypeSchema("null"))
            };
        }

        private static JObject ArraySchema(JObject itemProperties)
        {
            return new JObject
            {
                ["type"] = "array",
                ["items"] = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = itemProperties
                }
            };
        }
    }
}
