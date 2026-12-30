// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Compatibility taxonomy, metadata version and policy vectors.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed partial class TerunCompatibilityAnalyzerTests
    {
        [Fact]
        public void ReplayIdentityModesRespectConflictedAuthorities()
        {
            var first = Manifest("first", "c", "b", "p");
            var second = Manifest("second", "c", "b", "p");
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                TerunSchemaInfoRegistry.RegisterGenerated(first);
                TerunSchemaInfoRegistry.RegisterGenerated(second);
                var recorded = TerunSchemaMcapMetadata.CreateRecord(first);
                Assert.True(TerunSchemaMcapMetadata.Evaluate(recorded, first, SchemaIdentityMode.Warn).IsBlocking);
                var skipped = TerunSchemaMcapMetadata.Evaluate(recorded, first, SchemaIdentityMode.Off);
                Assert.False(skipped.IsBlocking);
                Assert.Equal(TerunReplaySchemaGuardState.Skipped, skipped.State);
                Assert.Equal(skipped.State, TerunSchemaMcapMetadata.EvaluateRecordedJson(
                    "{", first, SchemaIdentityMode.Off).State);
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }
    }
}
