// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Pure JSON and text formatting helpers for the topic contract
// service of FoxgloveManager.

using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components.Publishing.Session;

namespace Unity.FoxgloveSDK.Components
{
    internal static class TopicContractResponseBuilder
    {
        internal static string Describe(TopicContract contract)
            => "schema=" + Bound(contract.SchemaName)
               + ", encoding=" + Bound(contract.Encoding)
               + ", owner=" + Bound(contract.OwnerKind)
               + ", shape=" + Bound(contract.ShapeIdentity)
               + ", schemaEncoding=" + Bound(contract.SchemaEncoding)
               + ", schemaFingerprint=" + Bound(contract.SchemaFingerprint)
               + ", scope=" + contract.Scope;

        internal static string Bound(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= 96)
                return value ?? string.Empty;
            return value.Substring(0, 96);
        }

        internal static JObject Create(
            int claimCount,
            int conflictCount,
            int totalClaimCount,
            int totalConflictCount,
            bool responseTruncated,
            JArray claims,
            JArray conflicts)
            => new JObject
            {
                ["contractVersion"] = 1,
                ["claimCount"] = claimCount,
                ["conflictCount"] = conflictCount,
                ["totalClaimCount"] = totalClaimCount,
                ["totalConflictCount"] = totalConflictCount,
                ["responseTruncated"] = responseTruncated,
                ["claims"] = claims,
                ["conflicts"] = conflicts
            };

        internal static JObject CreateLimitExceeded(
            int totalClaimCount,
            int totalConflictCount)
            => new JObject
            {
                ["contractVersion"] = 1,
                ["claimCount"] = 0,
                ["conflictCount"] = 0,
                ["totalClaimCount"] = totalClaimCount,
                ["totalConflictCount"] = totalConflictCount,
                ["responseTruncated"] = true,
                ["error"] = "response_limit_exceeded",
                ["claims"] = new JArray(),
                ["conflicts"] = new JArray()
            };

        internal static JObject ToJson(TopicContract contract)
            => new JObject
            {
                ["topic"] = contract.Topic,
                ["schemaName"] = contract.SchemaName,
                ["encoding"] = contract.Encoding,
                ["ownerKind"] = contract.OwnerKind,
                ["shapeIdentity"] = contract.ShapeIdentity,
                ["schemaEncoding"] = contract.SchemaEncoding,
                ["schemaFingerprint"] = contract.SchemaFingerprint,
                ["scope"] = contract.Scope.ToString()
            };
    }
}
