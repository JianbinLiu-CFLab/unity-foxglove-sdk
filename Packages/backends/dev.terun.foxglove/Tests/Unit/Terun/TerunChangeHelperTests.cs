// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunChangeHelperTests
    {
        [Fact]
        public void ChangeHelperTreatsNegativeEpsilonAsZero()
        {
            Assert.False(TerunChangeHelper.FloatChanged(1f, 1f, -0.001f));
            Assert.False(TerunChangeHelper.DoubleChanged(1d, 1d, -0.001d));
            Assert.True(TerunChangeHelper.FloatChanged(1.001f, 1f, -0.001f));
            Assert.True(TerunChangeHelper.DoubleChanged(1.001d, 1d, -0.001d));
        }

        [Fact]
        public void TerunChangeHelperHandlesNaNFiniteEpsilonSignedZeroAndExtremes()
        {
            Assert.False(TerunChangeHelper.FloatChanged(float.NaN, float.NaN, 0f));
            Assert.False(TerunChangeHelper.DoubleChanged(double.NaN, double.NaN, 0f));

            Assert.True(TerunChangeHelper.FloatChanged(float.NaN, 1f, 0f));
            Assert.True(TerunChangeHelper.DoubleChanged(double.NaN, 1.0, 0f));

            Assert.False(TerunChangeHelper.FloatChanged(5f, 5f, 0f));
            Assert.False(TerunChangeHelper.DoubleChanged(5.0, 5.0, 0f));

            Assert.False(TerunChangeHelper.FloatChanged(5f, 5.0001f, 0.001f));
            Assert.False(TerunChangeHelper.DoubleChanged(5.0, 5.0001, 0.001));

            Assert.True(TerunChangeHelper.FloatChanged(5f, 5.002f, 0.001f));
            Assert.True(TerunChangeHelper.DoubleChanged(5.0, 5.002, 0.001));

            Assert.False(TerunChangeHelper.FloatChanged(0f, -0f, 0f));
            Assert.False(TerunChangeHelper.DoubleChanged(0.0, -0.0, 0f));

            Assert.True(TerunChangeHelper.FloatChanged(1f, 1.0001f, 0f));
            Assert.True(TerunChangeHelper.DoubleChanged(1.0, 1.0001, 0f));

            Assert.False(TerunChangeHelper.FloatChanged(float.MaxValue, float.MaxValue, 0f));
            Assert.True(TerunChangeHelper.FloatChanged(float.MaxValue, float.MinValue, 0f));
        }

        [Fact]
        public void FoxgloveSourceEmitterUsesSharedTerunChangeHelperWithoutInlineCopiesAndPreservesFallback()
        {
            var floatOutput = FoxgloveSourceEmitter.EmitClass("Test", "FloatRef",
                new List<FoxgloveSourceEmitter.TopicMember> { BuildChangeTopicMember("_val", "System.Single", "/test/f") });
            Assert.DoesNotContain("__terun_float_changed", floatOutput, StringComparison.Ordinal);
            Assert.DoesNotContain("__terun_double_changed", floatOutput, StringComparison.Ordinal);
            Assert.Contains("global::Unity.FoxgloveSDK.Components.TerunChangeHelper.FloatChanged", floatOutput, StringComparison.Ordinal);

            var doubleOutput = FoxgloveSourceEmitter.EmitClass("Test", "DoubleRef",
                new List<FoxgloveSourceEmitter.TopicMember> { BuildChangeTopicMember("_val", "System.Double", "/test/d") });
            Assert.Contains("global::Unity.FoxgloveSDK.Components.TerunChangeHelper.DoubleChanged", doubleOutput, StringComparison.Ordinal);

            foreach (var (memberName, typeName, topic) in new[]
            {
                ("_pos3", "UnityEngine.Vector3", "/test/v3"),
                ("_pos2", "UnityEngine.Vector2", "/test/v2"),
                ("_rot", "UnityEngine.Quaternion", "/test/q"),
                ("_col", "UnityEngine.Color", "/test/c"),
            })
            {
                var emitted = FoxgloveSourceEmitter.EmitClass("Test", "VecRef",
                    new List<FoxgloveSourceEmitter.TopicMember> { BuildChangeTopicMember(memberName, typeName, topic) });
                Assert.Contains("global::Unity.FoxgloveSDK.Components.TerunChangeHelper.FloatChanged", emitted, StringComparison.Ordinal);
            }

            var fallbackExpr = FoxgloveSourceEmitter.ChangeExpr("_val", "SomeCustomType", "__last", 0f);
            Assert.Contains("EqualityComparer<SomeCustomType>", fallbackExpr, StringComparison.Ordinal);
        }

        private static FoxgloveSourceEmitter.TopicMember BuildChangeTopicMember(string name, string type, string topic)
        {
            TerunTypeShape typeShape = type switch
            {
                "UnityEngine.Vector2" => TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector2)),
                "UnityEngine.Vector3" => TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector3)),
                "UnityEngine.Quaternion" => TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Quaternion)),
                "UnityEngine.Color" => TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Color)),
                _ => null,
            };

            return new FoxgloveSourceEmitter.TopicMember(
                name,
                type,
                topic,
                10f,
                "",
                policy: (int)TerunPolicy.Change,
                tolerance: 0.001f,
                typeShape: typeShape);
        }
    }
}
