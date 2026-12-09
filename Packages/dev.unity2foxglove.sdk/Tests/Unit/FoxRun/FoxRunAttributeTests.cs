// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/FoxRun
// Purpose: FoxRunAttribute construction, defaults, validation and usage constraints.

using System.Text;
using System;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.FoxRun
{
    /// <summary>FoxRunAttribute constructor arguments, defaults and attribute usage.</summary>
    [Trait("Domain", "FoxRun")]
    public sealed class FoxRunAttributeTests
    {
        /// <summary>
        /// Verifies FoxRunAttribute stores the topic, leaves
        /// <c>Hz</c> unspecified, and defaults <c>SchemaName</c> to null.
        /// </summary>
        [Fact]
        public void FoxRunAttribute()
        {
            var attr = new Components.FoxRunAttribute("/test/topic");
            Assert.True(attr.Topic == "/test/topic", "Attribute Topic stored correctly");
            Assert.True(attr.Hz == -1f, "Default Hz is unspecified");
            Assert.True(attr.SchemaName == null, "Default SchemaName is null");
        }

        /// <summary>
        /// Null topic in constructor must throw
        /// <c>ArgumentNullException</c>.
        /// </summary>
        [Fact]
        public void FoxRunAttributeTopic()
        {
            try
            {
                new Components.FoxRunAttribute(null);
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
        public void FoxRunAttributeHz()
        {
            var attr = new Components.FoxRunAttribute("/t") { Hz = 30f };
            Assert.True(attr.Hz == 30f, "Custom Hz stored");
        }

        /// <summary>
        /// Custom <c>SchemaName</c> value must be stored as set.
        /// </summary>
        [Fact]
        public void FoxRunAttributeSchemaName()
        {
            var attr = new Components.FoxRunAttribute("/t") { SchemaName = "foxglove.Point3" };
            Assert.True(attr.SchemaName == "foxglove.Point3", "Custom SchemaName stored");
        }

        /// <summary>
        /// Verifies <c>FoxRunAttribute</c> has <c>AllowMultiple=true</c>
        /// and is valid on fields and properties.
        /// </summary>
        [Fact]
        public void FoxRunAllowMultiple()
        {
            var attrs = typeof(Components.FoxRunAttribute).GetCustomAttributes(
                typeof(AttributeUsageAttribute), false);
            Assert.True(attrs.Length > 0, "AttributeUsage defined on FoxRunAttribute");
            var usage = (AttributeUsageAttribute)attrs[0];
            Assert.True(usage.AllowMultiple, "AllowMultiple is true");
            Assert.True((usage.ValidOn & (AttributeTargets.Field | AttributeTargets.Property)) != 0,
                "ValidOn includes Field and Property");
        }
    }
}
