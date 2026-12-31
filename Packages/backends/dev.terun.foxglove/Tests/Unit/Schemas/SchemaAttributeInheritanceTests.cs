// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Protocol;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Domain", "Schemas")]
    public sealed class SchemaAttributeInheritanceTests
    {
        [Fact]
        public void FoxgloveSchemaAttributeDoesNotFlowToSubclasses()
        {
            var inherited = Attribute.GetCustomAttribute(
                typeof(DerivedSchemaDto),
                typeof(FoxgloveSchemaAttribute),
                inherit: true);

            Assert.Null(inherited);
            Assert.Equal("review.Base", Attribute.GetCustomAttribute(
                typeof(BaseSchemaDto),
                typeof(FoxgloveSchemaAttribute)) is FoxgloveSchemaAttribute attr ? attr.SchemaName : null);
        }

        [FoxgloveSchema("review.Base")]
        private class BaseSchemaDto
        {
        }

        private sealed class DerivedSchemaDto : BaseSchemaDto
        {
        }
    }
}
