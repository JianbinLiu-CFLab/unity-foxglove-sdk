// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-086 Unity review regression checks.

using System;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "173-086")]
    [Trait("Domain", "UnityReview")]
    public sealed class Phase173086ReviewTests
    {
        [Fact]
        public void Crc32ByteArrayOverloadRejectsNull()
        {
            Assert.Throws<ArgumentNullException>(() => Crc32Helper.Compute((byte[])null));
        }

        [Fact]
        public void McapDecodedMessageProblemsAreLazyUntilNeeded()
        {
            var decoded = new McapDecodedMessage
            {
                Payload = McapDecodedPayload.Raw(Array.Empty<byte>())
            };

            Assert.Empty(decoded.Problems);
            decoded.Problems.Add(new McapDecodeProblem { Code = "phase173-086" });
            Assert.Single(decoded.Problems);
        }

        [Fact]
        public void LidarScanDiagnosticsUsesSingleScanCounterForIntervalAndAverages()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/LidarScanDiagnostics.cs");

            Assert.DoesNotContain("private int _ticks;", source, StringComparison.Ordinal);
        }

        [Fact]
        public void ProtoCatalogClrTypeLookupUsesConsistentLastWriteWinsMap()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Registry/FoxgloveProtoSchemaCatalog.cs");
            var method = TestSources.ExtractMethod(source, "private static Dictionary<Type, FoxgloveProtoSchemaCatalogEntry> BuildEntriesByClrType");

            Assert.DoesNotContain("result.Add(entry.ClrType", method, StringComparison.Ordinal);
        }

        [Fact]
        public void FfmpegH265CreateStartInfoStillEnforcesValidation()
        {
            Assert.Throws<ArgumentException>(() => new Foxglove.Schemas.Video.FfmpegH265EncoderOptions
            {
                Preset = "invalid-preset"
            }.CreateStartInfo());
        }
    }
}
