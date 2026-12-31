// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Session source composition contract retained after legacy runner retirement.

using System.Threading.Tasks;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Phase", "140-35")]
    [Trait("Domain", "Harness")]
    public partial class FoxgloveSessionCompositionTests
    {
        [Fact]
        public Task FoxgloveSessionCompositionHasValidSyntaxAndContainsAllMethods()
            => VerifyFoxgloveSessionCompositionHasValidSyntaxAndContainsAllMethodsAsync();
    }
}
