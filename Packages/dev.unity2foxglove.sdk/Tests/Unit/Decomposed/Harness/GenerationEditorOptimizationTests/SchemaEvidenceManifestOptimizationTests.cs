// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-68/69/70/71/72/73 generation and editor optimization checks.

using System;
using System.IO;
using System.Text.Json;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{

    [Trait("Phase", "140-71")]
    [Trait("Domain", "Harness")]
    public sealed class SchemaEvidenceManifestOptimizationTests
    {
        [Fact]
        public void SchemaEvidencePathsAndSettingsCacheProjectState()
        {
            var settings = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidenceSettings.cs");

            Assert.Equal(1, TestSources.Count(settings, "Unity2FoxgloveSchemaEvidencePaths.ResolveCurrentEvidenceRoot()"));
        }

        [Fact]
        public void Phase14071MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_71Validation.cs", "--phase140-71", "Phase140_71Validation.Validate");
    }
}
