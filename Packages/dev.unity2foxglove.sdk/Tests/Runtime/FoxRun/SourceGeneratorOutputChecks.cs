// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests
// Purpose: FoxRun source generator output: topic grouping, decomposition, naming and schema text emitted by FoxgloveSourceEmitter.EmitClass.

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Editor;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// FoxRun source generator output: topic grouping, decomposition, naming and schema text emitted by FoxgloveSourceEmitter.EmitClass.
    /// Called in order by <see cref="Phase31Validation.Validate"/>.
    /// </summary>
    internal static class SourceGeneratorOutputChecks
    {
        /// <summary>One field emits one topic and its GetTopic case.</summary>
        internal static void VerifySingleTopic()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("_health", "System.Int32", "/debug/health", 10f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Check(output.Contains("FoxgloveLog_TopicCount => 1"), "topic count");
            Check(output.Contains("case 0: return new FoxgloveLogTopicInfo"), "GetTopic case 0");
        }

        /// <summary>Fields on the same topic share one topic and one captured sample.</summary>
        internal static void VerifyTwoFieldsSameTopic()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("_x", "System.Single", "/pos", 10f, ""),
                new("_y", "System.Single", "/pos", 10f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Check(output.Contains("FoxgloveLog_TopicCount => 1"), "grouped topic count");
            Check(
                output.Contains(
                    "[\"x\"] = __foxRunCapture_0_0, [\"y\"] = __foxRunCapture_0_1"),
                "grouped fields in JSON use the one-sample capture");
        }

        /// <summary>Fields on different topics emit one switch case each.</summary>
        internal static void VerifyTwoTopics()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("_hp", "System.Int32", "/hp", 5f, ""),
                new("_mana", "System.Int32", "/mana", 5f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Check(output.Contains("FoxgloveLog_TopicCount => 2"), "two-topic count");
            Check(output.Contains("case 0:") && output.Contains("case 1:"), "two switch cases");
            Check(!output.Contains("case 2:"), "no extra case");
        }

        /// <summary>A Vector3 field is published as x, y and z from one captured sample.</summary>
        internal static void VerifyVector3Decomp()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new(
                    "_pos",
                    "UnityEngine.Vector3",
                    "/pos",
                    10f,
                    "",
                    FoxRunGenerationDescriptorConstants.InheritEncoding,
                    typeShape: FoxRunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector3)))
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Check(
                output.Contains(
                    "new Dictionary<string, object> { [\"x\"] = __foxRunCapture_0_0.x, [\"y\"] = __foxRunCapture_0_0.y, [\"z\"] = __foxRunCapture_0_0.z }"),
                "Vector3 decomp uses the one-sample capture");
        }

        /// <summary>A Quaternion field is published as x, y, z and w from one captured sample.</summary>
        internal static void VerifyQuaternionDecomp()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new(
                    "_rot",
                    "UnityEngine.Quaternion",
                    "/rot",
                    10f,
                    "",
                    FoxRunGenerationDescriptorConstants.InheritEncoding,
                    typeShape: FoxRunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Quaternion)))
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Check(
                output.Contains(
                    "new Dictionary<string, object> { [\"x\"] = __foxRunCapture_0_0.x, [\"y\"] = __foxRunCapture_0_0.y, [\"z\"] = __foxRunCapture_0_0.z, [\"w\"] = __foxRunCapture_0_0.w }"),
                "Quaternion decomp uses the one-sample capture");
        }

        /// <summary>A Color field is published as r, g, b and a from one captured sample.</summary>
        internal static void VerifyColorDecomp()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new(
                    "_color",
                    "UnityEngine.Color",
                    "/color",
                    10f,
                    "",
                    FoxRunGenerationDescriptorConstants.InheritEncoding,
                    typeShape: FoxRunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Color)))
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Check(
                output.Contains(
                    "new Dictionary<string, object> { [\"r\"] = __foxRunCapture_0_0.r, [\"g\"] = __foxRunCapture_0_0.g, [\"b\"] = __foxRunCapture_0_0.b, [\"a\"] = __foxRunCapture_0_0.a }"),
                "Color decomp uses the one-sample capture");
        }

        /// <summary>Leading underscores are removed from published field names.</summary>
        internal static void VerifyUnderscoreStrip()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("___value", "System.Single", "/val", 10f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("MyGame", "Player", members);
            Check(
                output.Contains("[\"value\"] = __foxRunCapture_0_0"),
                "underscore strip: value in captured JSON");
            Check(
                !output.Contains("[\"___value\"]"),
                "underscore not raw in JSON");
        }

        /// <summary>A class in the global namespace is emitted without a namespace block.</summary>
        internal static void VerifyGlobalNamespace()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("_val", "System.Int32", "/val", 10f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("", "GlobalClass", members);
            Check(!output.Contains("namespace "), "no namespace block");
            Check(output.Contains("partial class GlobalClass"), "class declaration");
        }

        /// <summary>The declared schema name is passed to PublishJson.</summary>
        internal static void VerifySchemaName()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("_a", "System.Int32", "/t", 10f, "my.Schema"),
                new("_b", "System.Int32", "/t", 10f, "my.Schema")
            };
            var output = FoxgloveSourceEmitter.EmitClass("NS", "C", members);
            Check(output.Contains("PublishJson(\"/t\", \"my.Schema\""), "schema name in PublishJson");
        }

        /// <summary>Generated code has the auto-generated header, Preserve attribute and log source members.</summary>
        internal static void VerifyOutputStructure()
        {
            var members = new List<FoxgloveSourceEmitter.TopicMember>
            {
                new("_hp", "System.Int32", "/hp", 10f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("Foo", "Bar", members);
            Check(output.Contains("// <auto-generated/>"), "auto-gen header");
            Check(output.Contains("#pragma warning disable"), "pragma");
            Check(output.Contains("[Preserve]"), "[Preserve] attribute");
            Check(output.Contains("IFoxgloveLogSource"), "interface impl");
            Check(output.Contains("FoxgloveLog_TopicCount"), "TopicCount");
            Check(output.Contains("FoxgloveLog_GetTopic"), "GetTopic");
            Check(output.Contains("FoxgloveLog_Publish"), "Publish");
        }

        static void Check(bool condition, string description)
        {
            if (!condition)
                throw new Exception($"[Phase31] Check failed: {description}");
        }
    }
}
