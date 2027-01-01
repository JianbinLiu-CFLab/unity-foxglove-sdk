// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunDescriptor
// Purpose: Extracted from TerunGenerationDescriptorComparer.cs (TerunGenerationDescriptorComparison).

using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.FoxgloveSDK.Editor
{
    public sealed class TerunGenerationDescriptorComparison
    {
        public readonly IReadOnlyList<string> SemanticDifferences;
        public readonly IReadOnlyList<string> ProvenanceDifferences;

        public TerunGenerationDescriptorComparison(IReadOnlyList<string> semanticDifferences, IReadOnlyList<string> provenanceDifferences)
            : this(semanticDifferences, provenanceDifferences, copyInputs: true)
        {
        }

        internal TerunGenerationDescriptorComparison(
            IReadOnlyList<string> semanticDifferences,
            IReadOnlyList<string> provenanceDifferences,
            bool copyInputs)
        {
            SemanticDifferences = ToReadOnly(semanticDifferences, copyInputs);
            ProvenanceDifferences = ToReadOnly(provenanceDifferences, copyInputs);
        }

        private static IReadOnlyList<string> ToReadOnly(IReadOnlyList<string> values, bool copyInputs)
        {
            if (values == null)
                return Array.Empty<string>();
            if (!copyInputs && values is List<string> list)
                return list.AsReadOnly();
            return values.ToList().AsReadOnly();
        }

        public bool IsSemanticEqual => SemanticDifferences.Count == 0;

        public bool IsProvenanceEqual => ProvenanceDifferences.Count == 0;
    }
}
