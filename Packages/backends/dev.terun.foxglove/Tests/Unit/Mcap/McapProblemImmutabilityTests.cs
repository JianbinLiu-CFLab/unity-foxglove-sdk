// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: McapDataLoaderProblem immutability test.

using System.Linq;
using System;
using Foxglove.Schemas;
using Google.Protobuf;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapProblemImmutabilityTests
    {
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
    }
}
