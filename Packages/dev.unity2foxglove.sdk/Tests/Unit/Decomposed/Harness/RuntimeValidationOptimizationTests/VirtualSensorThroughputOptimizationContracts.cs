// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-94 Roslyn AST contracts for virtual sensor throughput validation optimizations.

using System.Text.RegularExpressions;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "140-94")]
    [Trait("Domain", "Harness")]
    public sealed class VirtualSensorThroughputOptimizationTests
    {
        [Fact]
        public void SharedMethodExtractorIgnoresBracesInsideLiteralsAndComments()
        {
            const string source = @"
private static void Probe()
{
    var json = ""}"";
    var character = '}';
    // }
    /* } */
    KeepThisStatement();
}

private static void Next() { }
";

            var method = TestSources.ExtractMethod(source, "private static void Probe()");

            Assert.True(Regex.IsMatch(method, Regex.Escape("KeepThisStatement();"), RegexOptions.CultureInvariant));
            Assert.False(Regex.IsMatch(method, Regex.Escape("private static void Next()"), RegexOptions.CultureInvariant));
        }
    }
}
