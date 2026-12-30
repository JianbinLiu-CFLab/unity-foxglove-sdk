// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Runtime DTO for generated Terun declaring-type metadata.

using System;
using System.Collections.Generic;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>Generated metadata for one declaring type that owns Terun topics.</summary>
    public sealed class TerunSchemaTypeInfo
    {
        public string DeclaringType { get; }
        public IReadOnlyList<TerunSchemaContractInfo> Contracts { get; }

        public TerunSchemaTypeInfo(
            string declaringType,
            IReadOnlyList<TerunSchemaContractInfo> contracts)
        {
            DeclaringType = declaringType ?? string.Empty;
            Contracts = new List<TerunSchemaContractInfo>(contracts ?? Array.Empty<TerunSchemaContractInfo>()).AsReadOnly();
        }
    }
}
