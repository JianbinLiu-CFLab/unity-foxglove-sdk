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
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraBindingBase.cs");

            Assert.DoesNotContain("catch (Exception) { }", source, StringComparison.Ordinal);
        }

        [Fact]
        public void ChineseSecureWssDocsListTokenLeakSurfaces()
        {
            var docs = TestSources.Text("Packages/dev.unity2foxglove.sdk/Documentation~/zh/15_Secure_WSS.md");

            Assert.Contains("浏览器历史", docs, StringComparison.Ordinal);
            Assert.Contains("代理日志", docs, StringComparison.Ordinal);
            Assert.Contains("客户端诊断信息", docs, StringComparison.Ordinal);
        }

        [Fact]
        public void ReplayObjectAdapterSourceShapeTestsUseSharedSourceHelper()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/Unit/Replay/ReplayObjectAdapterProtobufTests.cs");

            Assert.DoesNotContain("DirectoryNotFoundException", source, StringComparison.Ordinal);
            Assert.DoesNotContain("AppContext.BaseDirectory", source, StringComparison.Ordinal);
        }
    }
}
