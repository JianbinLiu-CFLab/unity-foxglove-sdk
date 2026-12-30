// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Unit tests for FoxgloveSourceEmitter.EmitClass topic grouping, decomposition, naming, and schema output.

using System.Collections.Generic;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Verifies emitted source structure, grouping, decomposition, and naming rules for FoxgloveSourceEmitter.</summary>
    [Trait("Domain", "Terun")]
    public sealed class SourceGeneratorEmissionTests
    {
        [Fact]
        public void SingleTopicEmitsCountAndCase()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("_health", "System.Int32", "/debug/health", 10f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Assert.Contains("FoxgloveLog_TopicCount => 1", output);
            Assert.Contains("case 0: return new FoxgloveLogTopicInfo", output);
        }

        [Fact]
        public void TwoFieldsOnSameTopicShareOneCapture()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("_x", "System.Single", "/pos", 10f, ""),
                new("_y", "System.Single", "/pos", 10f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Assert.Contains("FoxgloveLog_TopicCount => 1", output);
            Assert.Contains("[\"x\"] = __terunCapture_0_0, [\"y\"] = __terunCapture_0_1", output);
        }

        [Fact]
        public void TwoTopicsEmitDistinctSwitchCases()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("_hp", "System.Int32", "/hp", 5f, ""),
                new("_mana", "System.Int32", "/mana", 5f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Assert.Contains("FoxgloveLog_TopicCount => 2", output);
            Assert.Contains("case 0:", output);
            Assert.Contains("case 1:", output);
            Assert.DoesNotContain("case 2:", output);
        }

        [Fact]
        public void Vector3DecomposesFromOneCapturedSample()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new(
                    "_pos",
                    "UnityEngine.Vector3",
                    "/pos",
                    10f,
                    "",
                    TerunGenerationDescriptorConstants.InheritEncoding,
                    typeShape: TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector3)))
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Assert.Contains(
                "new Dictionary<string, object> { [\"x\"] = __terunCapture_0_0.x, [\"y\"] = __terunCapture_0_0.y, [\"z\"] = __terunCapture_0_0.z }",
                output);
        }

        [Fact]
        public void QuaternionDecomposesFromOneCapturedSample()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new(
                    "_rot",
                    "UnityEngine.Quaternion",
                    "/rot",
                    10f,
                    "",
                    TerunGenerationDescriptorConstants.InheritEncoding,
                    typeShape: TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Quaternion)))
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Assert.Contains(
                "new Dictionary<string, object> { [\"x\"] = __terunCapture_0_0.x, [\"y\"] = __terunCapture_0_0.y, [\"z\"] = __terunCapture_0_0.z, [\"w\"] = __terunCapture_0_0.w }",
                output);
        }

        [Fact]
        public void ColorDecomposesFromOneCapturedSample()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new(
                    "_color",
                    "UnityEngine.Color",
                    "/color",
                    10f,
                    "",
                    TerunGenerationDescriptorConstants.InheritEncoding,
                    typeShape: TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Color)))
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Assert.Contains(
                "new Dictionary<string, object> { [\"r\"] = __terunCapture_0_0.r, [\"g\"] = __terunCapture_0_0.g, [\"b\"] = __terunCapture_0_0.b, [\"a\"] = __terunCapture_0_0.a }",
                output);
        }

        [Fact]
        public void LeadingUnderscoresAreStrippedFromJsonFieldNames()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("___value", "System.Single", "/val", 10f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Assert.Contains("[\"value\"] = __terunCapture_0_0", output);
            Assert.DoesNotContain("[\"___value\"]", output);
        }

        [Fact]
        public void GlobalNamespaceClassOmitsNamespaceBlock()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("_val", "System.Int32", "/val", 10f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("", "GlobalClass", members);
            Assert.DoesNotContain("namespace ", output);
            Assert.Contains("partial class GlobalClass", output);
        }

        [Fact]
        public void DeclaredSchemaNameFlowsToPublishJson()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("_a", "System.Int32", "/t", 10f, "my.Schema"),
                new("_b", "System.Int32", "/t", 10f, "my.Schema")
            };
            var output = FoxgloveSourceEmitter.EmitClass("NS", "C", members);
            Assert.Contains("PublishJson(\"/t\", \"my.Schema\"", output);
        }

        [Fact]
        public void EmittedOutputIncludesStandardHeaderAndLogSourceMembers()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("_hp", "System.Int32", "/hp", 10f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("Foo", "Bar", members);
            Assert.Contains("// <auto-generated/>", output);
            Assert.Contains("#pragma warning disable", output);
            Assert.Contains("[Preserve]", output);
            Assert.Contains("IFoxgloveLogSource", output);
            Assert.Contains("FoxgloveLog_TopicCount", output);
            Assert.Contains("FoxgloveLog_GetTopic", output);
            Assert.Contains("FoxgloveLog_Publish", output);
        }
    }
}
