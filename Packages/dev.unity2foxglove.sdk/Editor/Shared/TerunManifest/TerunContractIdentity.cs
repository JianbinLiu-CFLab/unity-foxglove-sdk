// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/FoxRunManifest
// Purpose: The names that count for contract hashes and automatic Protobuf field numbers.

using System;

namespace Unity.FoxgloveSDK.Editor
{
    /// <summary>
    /// Contract hashes and automatic Protobuf field numbers are computed with the names of version 1.9.
    /// So a declaration keeps its identity, and older recordings still match it.
    /// </summary>
    internal static class TerunContractIdentity
    {
        internal const string SectionKey = "foxrun";
        /// <summary>The key of this section in the evidence files that version 1.9 wrote next to a recording.</summary>
        internal const string OldSidecarSection = "foxRun";

        internal static string Generator(string name)
            => string.Equals(name, "Terun", StringComparison.Ordinal) ? "FoxRun" : name;

        internal static string SchemaName(string name, string encoding)
            => string.Equals(encoding, "protobuf", StringComparison.Ordinal) ? Replace(name, "terun.", "unity2foxglove.foxrun.") : name;

        internal static string DiagnosticId(string id) => Replace(id, "TERUN", "FOXRUN");

        private static string Replace(string text, string prefix, string oldPrefix)
            => text != null && text.StartsWith(prefix, StringComparison.Ordinal) ? oldPrefix + text.Substring(prefix.Length) : text;
    }
}
