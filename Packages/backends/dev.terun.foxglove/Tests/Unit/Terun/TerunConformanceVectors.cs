// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>
    /// Stable claim-to-test bindings for the Phase190 managed conformance gate.
    /// Transport, Editor and Player evidence is recorded by their own entrypoints.
    /// </summary>
    public static class TerunConformanceVectors
    {
        /// <summary>Returns the canonical managed test method for each claim.</summary>
        public static IReadOnlyDictionary<string, string> ByClaim { get; } =
            new Dictionary<string, string>
            {
                ["FR-DECL-001"] = nameof(TerunConformanceVectorTests.DeclarationDefaultsVector),
                ["FR-HOST-002"] = nameof(TerunConformanceVectorTests.DualHostVector),
                ["FR-EMIT-003"] = nameof(TerunConformanceVectorTests.SharedEmitterVector),
                ["FR-OUT-004"] = nameof(TerunConformanceVectorTests.OutputFanoutVector),
                ["FR-IN-005"] = nameof(TerunConformanceVectorTests.InputAdmissionVector),
                ["FR-OWN-006"] = nameof(TerunConformanceVectorTests.OwnershipVector),
                ["FR-LIFE-007"] = nameof(TerunConformanceVectorTests.LifecycleVector),
                ["FR-SCHEMA-008"] = nameof(TerunConformanceVectorTests.SchemaReplayVector),
                ["FR-ROS-009"] = nameof(TerunConformanceVectorTests.Ros2MappingSourceVector),
                ["FR-AOT-010"] = nameof(TerunConformanceVectorTests.AotGeneratedSourceVector),
                ["FR-EVID-011"] = nameof(TerunConformanceVectorTests.EvidenceToolingVector),
            };
    }
}
