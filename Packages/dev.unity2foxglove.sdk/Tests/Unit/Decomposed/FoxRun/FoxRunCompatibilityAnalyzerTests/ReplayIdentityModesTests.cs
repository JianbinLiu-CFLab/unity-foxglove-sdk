// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/FoxRun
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

namespace Unity.FoxgloveSDK.UnitTests.FoxRun
{
    public sealed partial class FoxRunCompatibilityAnalyzerTests
    {
        [Fact]
        public void ReplayIdentityModesRespectConflictedAuthorities()
        {
            var first = Manifest("first", "c", "b", "p");
            var second = Manifest("second", "c", "b", "p");
            FoxRunSchemaInfoRegistry.ClearForTests();
            try
            {
                FoxRunSchemaInfoRegistry.RegisterGenerated(first);
                FoxRunSchemaInfoRegistry.RegisterGenerated(second);
                var recorded = FoxRunSchemaMcapMetadata.CreateRecord(first);
                Assert.True(FoxRunSchemaMcapMetadata.Evaluate(recorded, first, SchemaIdentityMode.Warn).IsBlocking);
                var skipped = FoxRunSchemaMcapMetadata.Evaluate(recorded, first, SchemaIdentityMode.Off);
                Assert.False(skipped.IsBlocking);
                Assert.Equal(FoxRunReplaySchemaGuardState.Skipped, skipped.State);
                Assert.Equal(skipped.State, FoxRunSchemaMcapMetadata.EvaluateRecordedJson(
                    "{", first, SchemaIdentityMode.Off).State);
            }
            finally
            {
                FoxRunSchemaInfoRegistry.ClearForTests();
            }
        }
    }
}
