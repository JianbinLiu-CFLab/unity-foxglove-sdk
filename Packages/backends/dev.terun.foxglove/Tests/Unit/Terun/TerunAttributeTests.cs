// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: TerunAttribute construction, defaults, validation and usage constraints.

using System.Text;
using System;
using Terun;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>TerunAttribute constructor arguments, defaults and attribute usage.</summary>
    [Trait("Domain", "Terun")]
    public sealed class TerunAttributeTests
    {
        /// <summary>
        /// Verifies TerunAttribute stores the topic, leaves
        /// <c>Hz</c> unspecified, and defaults <c>SchemaName</c> to null.
        /// </summary>
        [Fact]
        public void TerunAttribute()
        {
            var attr = new global::Terun.TerunAttribute("/test/topic");
            Assert.True(attr.Topic == "/test/topic", "Attribute Topic stored correctly");
            Assert.True(attr.Hz == -1f, "Default Hz is unspecified");
            Assert.True(attr.SchemaName == null, "Default SchemaName is null");
        }

        /// <summary>
        /// Null topic in constructor must throw
        /// <c>ArgumentNullException</c>.
        /// </summary>
        [Fact]
        public void TerunAttributeTopic()
        {
            try
            {
                new global::Terun.TerunAttribute(null);
                throw new Exception("Expected ArgumentNullException");
            }
            catch (ArgumentNullException)
            {
                Assert.True(true, "Null topic throws ArgumentNullException");
            }
        }

        /// <summary>
        /// Custom <c>Hz</c> value must be stored as set.
        /// </summary>
        [Fact]
        public void TerunAttributeHz()
        {
            var attr = new global::Terun.TerunAttribute("/t") { Hz = 30f };
            Assert.True(attr.Hz == 30f, "Custom Hz stored");
        }

        /// <summary>
        /// Custom <c>SchemaName</c> value must be stored as set.
        /// </summary>
        [Fact]
        public void TerunAttributeSchemaName()
        {
            var attr = new global::Terun.TerunAttribute("/t") { SchemaName = "foxglove.Point3" };
            Assert.True(attr.SchemaName == "foxglove.Point3", "Custom SchemaName stored");
        }

        /// <summary>
        /// Verifies <c>TerunAttribute</c> has <c>AllowMultiple=true</c>
        /// and is valid on fields and properties.
        /// </summary>
        [Fact]
        public void TerunAllowMultiple()
        {
            var attrs = typeof(global::Terun.TerunAttribute).GetCustomAttributes(
                typeof(AttributeUsageAttribute), false);
            Assert.True(attrs.Length > 0, "AttributeUsage defined on TerunAttribute");
            var usage = (AttributeUsageAttribute)attrs[0];
            Assert.True(usage.AllowMultiple, "AllowMultiple is true");
            Assert.True((usage.ValidOn & (AttributeTargets.Field | AttributeTargets.Property)) != 0,
                "ValidOn includes Field and Property");
        }
    }
}
