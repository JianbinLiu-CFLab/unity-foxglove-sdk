// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using Foxglove.Schemas;
using Google.Protobuf;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "173-105")]
    public sealed class Phase173105ReviewTests
    {
        [Fact]
        public void CompressedVideoBuilderUsesSharedEmptyByteString()
        {
            var nullPayload = CameraCompressedVideoBuilder.Create(1, "camera", null);
            var emptyPayload = CameraCompressedVideoBuilder.Create(1, "camera", Array.Empty<byte>());

            Assert.Same(ByteString.Empty, nullPayload.Data);
            Assert.Same(ByteString.Empty, emptyPayload.Data);
        }

        [Fact]
        public void McapDataLoaderProblemsAreImmutableAfterConstruction()
        {
            var problem = new McapDataLoaderProblem(
                McapDataLoaderProblemSeverity.Warning,
                "message",
                "Code",
                "tip");

            Assert.Equal(McapDataLoaderProblemSeverity.Warning, problem.Severity);
            Assert.Equal("message", problem.Message);
            Assert.Equal("Code", problem.Code);
            Assert.Equal("tip", problem.Tip);
            Assert.All(
                typeof(McapDataLoaderProblem).GetProperties().Where(property => property.DeclaringType == typeof(McapDataLoaderProblem)),
                property => Assert.Null(property.SetMethod));
        }

        [Fact]
        public void Ros2CameraNodeCleanupLogsFailures()
            => new UnitPhase173102To109AndWorkflowContractsTests().Phase173103To107ReviewContractsHold();

        [Fact]
        public void ChineseSecureWssDocsListTokenLeakSurfaces()
            => new UnitPhase173102To109AndWorkflowContractsTests().Phase173103To107ReviewContractsHold();

        [Fact]
        public void ReplayObjectAdapterSourceShapeTestsUseSharedSourceHelper()
            => new UnitPhase173102To109AndWorkflowContractsTests().Phase173103To107ReviewContractsHold();
    }
}
