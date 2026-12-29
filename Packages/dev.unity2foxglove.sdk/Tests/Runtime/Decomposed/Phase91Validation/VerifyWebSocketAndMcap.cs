// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 91 validation for minimal ROS 2 CDR payload writing.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Unity2Foxglove.Ros2Bridge;
using Unity.FoxgloveSDK.Transport;
using Unity.FoxgloveSDK.Util;
using Foxglove.Schemas;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase91Validation.
    /// </summary>
    public static partial class Phase91Validation
    {
        private static void VerifyWebSocketAndMcap()
        {
            var samples = BuildSamples();
            var registry = new DefaultSchemaRegistry();
            Ros2MsgSchemasSetup.RegisterSchemas(registry);
            var transport = new Phase91FakeTransport();
            using var session = new FoxgloveSession("phase91-session", transport, schemaRegistry: registry);
            session.EnableRos2BridgeSchemas();
            transport.SimulateConnect(1);

            for (var i = 0; i < samples.Count; i++)
            {
                var channelId = (uint)(i + 1);
                session.RegisterRos2MsgSchemaChannel(channelId, samples[i].Topic, samples[i].SchemaName);
                var channel = FirstAdvertisedChannel(transport.LastBroadcastText);
                Check(channel?["encoding"]?.ToString() == "cdr"
                      && channel?["schemaEncoding"]?.ToString() == "ros2msg"
                      && channel?["schemaName"]?.ToString() == samples[i].SchemaName,
                    "91F-1: WebSocket advertise uses cdr/ros2msg for " + samples[i].SchemaName);
                transport.SimulateText(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":" + (100 + i) + ",\"channelId\":" + channelId + "}]}");
                session.PublishRos2Cdr(channelId, samples[i].Payload, SampleTimeNs + (ulong)i);
            }

            Check(transport.SentBinaries.Count == samples.Count,
                "91F-2: WebSocket publishes one MessageData frame per subscribed ROS2 CDR sample");
            for (var i = 0; i < samples.Count; i++)
            {
                Check(BinaryEncoding.TryDecodeServerMessageData(transport.SentBinaries[i], out var subId, out var logTime, out var payload)
                      && subId == 100 + (uint)i
                      && logTime == SampleTimeNs + (ulong)i
                      && payload.SequenceEqual(samples[i].Payload),
                    "91F-3: WebSocket MessageData payload survives unchanged for " + samples[i].SchemaName);
            }

            using var stream = new MemoryStream();
            using (var recorder = new McapRecorder(stream))
            {
                using var mcapSession = new FoxgloveSession("phase91-mcap", new Phase91FakeTransport(), schemaRegistry: registry);
                mcapSession.SetRecorder(recorder);
                for (var i = 0; i < samples.Count; i++)
                {
                    var channelId = (uint)(i + 1);
                    mcapSession.RegisterRos2MsgSchemaChannel(channelId, samples[i].Topic, samples[i].SchemaName);
                    mcapSession.PublishRos2Cdr(channelId, samples[i].Payload, SampleTimeNs + (ulong)i);
                }
                mcapSession.SetRecorder(null);
                recorder.Close();
            }

            stream.Position = 0;
            using var indexed = new McapIndexedReader(stream, leaveOpen: true);
            Check(indexed.Schemas.Count == samples.Count
                  && indexed.Schemas.All(schema => schema.Encoding == "ros2msg")
                  && indexed.Channels.Count == samples.Count
                  && indexed.Channels.All(channel => channel.MessageEncoding == "cdr"),
                "91F-4: MCAP stores ROS2 msg schemas and CDR channels");
            var messages = indexed.ReadMessages();
            Check(messages.Count == samples.Count
                  && messages.All(message => HasCdrHeader(message.Data)),
                "91F-5: MCAP stores CDR payload bytes with encapsulation headers");
        }

        private static void VerifyBoundary()
        {
            var runtimeRoot = Path.Combine(TestRepoRootLocator.FindRepoRoot(), "Packages", "dev.unity2foxglove.sdk", "Runtime");
            var componentsRoot = Path.Combine(runtimeRoot, "Components");
            var publishersRoot = Path.Combine(runtimeRoot, "Schemas", "Proto", "Publishers");
            Check(Directory.Exists(componentsRoot), "91G-0: Runtime Components source root exists");
            Check(Directory.Exists(publishersRoot), "91G-0b: Runtime Proto publisher source root exists");

            var bridgeCodecs = ReadRepoText("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeMcapCodecs.cs");

            Check(SourceTreeAvoids(componentsRoot, "PublisherEffectiveEncoding.Cdr", "GlobalEncoding.Cdr"),
                "91G-1: Phase91 does not add publisher or global CDR output modes");
            Check(SourceTreeAvoids(publishersRoot, "PublishRos2Cdr"),
                "91G-2: product publishers do not call the low-level ROS2 CDR helper directly");
            Check(
                SyntaxTreeContainsIdentifiers(
                    "#if UNITY_5_3_OR_NEWER && UNITY_STANDALONE_WIN && !UNITY_EDITOR\nclass C { void M() { session.PublishRos2Cdr(channelId, payload); } }\n#endif",
                    "PublishRos2Cdr")
                && SyntaxTreeContainsIdentifiers(
                    "#if UNITY_5_3_OR_NEWER\n#if UNITY_STANDALONE_WIN && !UNITY_EDITOR\nclass C { void M() { var e = GlobalEncoding.Cdr; } }\n#endif\n#endif",
                    "PublisherEffectiveEncoding.Cdr", "GlobalEncoding.Cdr")
                && SyntaxTreeContainsIdentifiers(
                    "#if UNITY_EDITOR\nclass C {}\n#elif UNITY_5_3_OR_NEWER && !UNITY_SERVER\nclass C { void M() { var e = PublisherEffectiveEncoding.Cdr; } }\n#endif",
                    "PublisherEffectiveEncoding.Cdr", "GlobalEncoding.Cdr")
                && !SyntaxTreeContainsIdentifiers(
                    "#if UNITY_5_3_OR_NEWER && !UNITY_EDITOR\n// session.PublishRos2Cdr(channelId, payload);\nclass C { void M() { var s = \"GlobalEncoding.Cdr\"; } }\n#endif",
                    "PublishRos2Cdr", "PublisherEffectiveEncoding.Cdr", "GlobalEncoding.Cdr"),
                "91G-2b: AST boundary scanner covers compound &&, !, #elif, and nested #if branches while ignoring comments and strings");
            // 91G-3 migrated to Ros2ForUnityLifecycleAndBridgeCatalogContractsTests.
            var publishRos2CdrSignatures = new[]
            {
                "public static void PublishRos2Cdr( this FoxgloveRuntime runtime, uint channelId, byte[] payload)",
                "public static void PublishRos2Cdr( this FoxgloveRuntime runtime, uint channelId, byte[] payload, ulong logTimeNs)",
                "public static void PublishRos2Cdr( this FoxgloveSession session, uint channelId, byte[] payload)",
                "public static void PublishRos2Cdr( this FoxgloveSession session, uint channelId, byte[] payload, ulong logTimeNs)",
            };
            var publishRos2CdrMethods = publishRos2CdrSignatures
                .Select(signature => PhaseValidationSourceHelpers.RequiredSourceMethod(bridgeCodecs, signature))
                .ToArray();
            Check(publishRos2CdrMethods.Length == publishRos2CdrSignatures.Length
                  && publishRos2CdrMethods.All(method =>
                  {
                      var root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("class C { " + method + " }").GetRoot();
                      var hasValidate = root.DescendantNodes()
                          .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>()
                          .Any(inv => inv.Expression.ToString().EndsWith("Validate", StringComparison.Ordinal)
                                      && inv.ArgumentList.Arguments.Count == 1
                                      && inv.ArgumentList.Arguments[0].Expression.ToString() == "payload");
                      var hasCoalesceAssign = root.DescendantNodes()
                          .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.AssignmentExpressionSyntax>()
                          .Any(a => a.Kind() == Microsoft.CodeAnalysis.CSharp.SyntaxKind.CoalesceAssignmentExpression
                                    && a.Left.ToString() == "payload");
                      return hasValidate && !hasCoalesceAssign;
                  }),
                "91G-4: every Bridge-owned PublishRos2Cdr overload validates payload without null-coalescing to empty");
        }

        private static List<Phase91Sample> BuildSamples()
        {
            var pointFrame = BuildPointCloudFrame();
            var k = new[] { 100.0, 0, 320, 0, 100, 240, 0, 0, 1 };
            var r = new[] { 1.0, 0, 0, 0, 1, 0, 0, 0, 1 };
            var p = new[] { 100.0, 0, 320, 0, 0, 100, 240, 0, 0, 0, 1, 0 };
            var scene = new SceneUpdateMessage();
            scene.Entities.Add(new SceneEntity
            {
                Timestamp = new FoxgloveTime { Sec = 8, Nsec = 9 },
                FrameId = "world",
                Id = "cube",
                Cubes = new List<CubePrimitive> { new CubePrimitive { Size = new FoxgloveVector3 { X = 1, Y = 1, Z = 1 } } }
            });

            return new List<Phase91Sample>
            {
                new Phase91Sample("/phase91/frame_transform", Ros2CdrFrameTransformBuilder.SchemaName,
                    Ros2CdrFrameTransformBuilder.Serialize(new FrameTransformMessage
                    {
                        Timestamp = new FoxgloveTime { Sec = 1, Nsec = 2 },
                        ParentFrameId = "world",
                        ChildFrameId = "child",
                        Rotation = new FoxgloveQuaternion { W = 1 }
                    })),
                new Phase91Sample("/phase91/compressed_image", Ros2CdrCompressedImageBuilder.SchemaName,
                    Ros2CdrCompressedImageBuilder.Serialize(SampleTimeNs, "camera", new byte[] { 0xff, 0xd8, 0xff }, "jpeg")),
                new Phase91Sample("/phase91/camera_calibration", Ros2CdrCameraCalibrationBuilder.SchemaName,
                    Ros2CdrCameraCalibrationBuilder.Serialize(SampleTimeNs, "camera", 640, 480, "plumb_bob", Array.Empty<double>(), k, r, p)),
                new Phase91Sample("/phase91/laser_scan", Ros2CdrLaserScanBuilder.SchemaName,
                    Ros2CdrLaserScanBuilder.Serialize(SampleTimeNs, "laser", -1, 1, new[] { 1.0, 2.0 }, Array.Empty<double>())),
                new Phase91Sample("/phase91/point_cloud", Ros2CdrPointCloudBuilder.SchemaName,
                    Ros2CdrPointCloudBuilder.Serialize(pointFrame)),
                new Phase91Sample("/phase91/compressed_point_cloud", Ros2CdrCompressedPointCloudBuilder.SchemaName,
                    Ros2CdrCompressedPointCloudBuilder.Serialize(pointFrame, new byte[] { 1, 2, 3, 4 })),
                new Phase91Sample("/phase91/scene", Ros2CdrSceneUpdateBuilder.SchemaName,
                    Ros2CdrSceneUpdateBuilder.Serialize(scene)),
            };
        }

        private static PointCloudFrame BuildPointCloudFrame()
        {
            var frame = new PointCloudFrame { UnixNs = 1_700_000_123_456_789_012UL, FrameId = "lidar" };
            frame.Points.Add(new PointCloudPoint(1, 2, 3) { Intensity = 0.5f, Ring = 2 });
            frame.Points.Add(new PointCloudPoint(4, 5, 6) { Intensity = 0.75f, Ring = 3 });
            return frame;
        }

        private static (int sec, uint nsec) ReadTime(Ros2CdrTestReader reader)
        {
            return (reader.ReadInt32(), reader.ReadUInt32());
        }

        private static (int sec, uint nsec) ReadDuration(Ros2CdrTestReader reader)
        {
            return (reader.ReadInt32(), reader.ReadUInt32());
        }

        private static double[] ReadVector3(Ros2CdrTestReader reader)
        {
            return new[] { reader.ReadFloat64(), reader.ReadFloat64(), reader.ReadFloat64() };
        }

        private static double[] ReadQuaternion(Ros2CdrTestReader reader)
        {
            return new[] { reader.ReadFloat64(), reader.ReadFloat64(), reader.ReadFloat64(), reader.ReadFloat64() };
        }

        private static bool ReadPose(Ros2CdrTestReader reader)
        {
            ReadVector3(reader);
            ReadQuaternion(reader);
            return true;
        }

        private static double[] ReadColor(Ros2CdrTestReader reader)
        {
            return new[] { reader.ReadFloat64(), reader.ReadFloat64(), reader.ReadFloat64(), reader.ReadFloat64() };
        }

        private static bool ReadPackedField(Ros2CdrTestReader reader, string name, uint offset, PointCloudPackedNumericType type)
        {
            return reader.ReadString() == name
                   && reader.ReadUInt32() == offset
                   && reader.ReadUInt8() == (byte)type;
        }

        private static bool HasCdrHeader(byte[] payload)
        {
            return payload != null && payload.Length >= 4 && payload[0] == 0 && payload[1] == 1 && payload[2] == 0 && payload[3] == 0;
        }

        private static JToken FirstAdvertisedChannel(string json)
        {
            var adv = JObject.Parse(json);
            return (adv["channels"] as JArray)?[0];
        }

        private static bool Throws<T>(Action action) where T : Exception
        {
            try
            {
                action();
                return false;
            }
            catch (T)
            {
                return true;
            }
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + name);

            _passed++;
            Console.WriteLine("[PASS] " + name);
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = TestRepoRootLocator.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException("Could not find repository root.");

            var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                throw new FileNotFoundException("Required validation source file was not found.", path);

            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static List<string[]> EnumeratePreprocessorSymbolCombinations(string source)
        {
            const int maxExactSymbols = 8;
            const int maxComponentSymbols = 12;

            var initialRoot = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(source).GetRoot();
            var blocks = new List<HashSet<string>>();
            HashSet<string> currentBlock = null;
            var depth = 0;

            static void CollectConditionSymbols(Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionSyntax condition, HashSet<string> target)
            {
                if (condition == null)
                    return;
                foreach (var id in condition.DescendantNodesAndSelf().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax>())
                {
                    var name = id.Identifier.ValueText;
                    if (!string.Equals(name, "true", StringComparison.Ordinal)
                        && !string.Equals(name, "false", StringComparison.Ordinal))
                        target.Add(name);
                }
            }

            foreach (var trivia in initialRoot.DescendantTrivia(descendIntoTrivia: true))
            {
                var structure = trivia.GetStructure();
                if (structure is Microsoft.CodeAnalysis.CSharp.Syntax.IfDirectiveTriviaSyntax ifDir)
                {
                    if (depth == 0)
                        currentBlock = new HashSet<string>(StringComparer.Ordinal);
                    depth++;
                    CollectConditionSymbols(ifDir.Condition, currentBlock);
                }
                else if (structure is Microsoft.CodeAnalysis.CSharp.Syntax.ElifDirectiveTriviaSyntax elifDir)
                {
                    currentBlock ??= new HashSet<string>(StringComparer.Ordinal);
                    CollectConditionSymbols(elifDir.Condition, currentBlock);
                }
                else if (structure is Microsoft.CodeAnalysis.CSharp.Syntax.EndIfDirectiveTriviaSyntax)
                {
                    if (depth > 0)
                        depth--;
                    if (depth == 0 && currentBlock != null)
                    {
                        if (currentBlock.Count > 0)
                            blocks.Add(currentBlock);
                        currentBlock = null;
                    }
                }
            }

            if (currentBlock != null && currentBlock.Count > 0)
                blocks.Add(currentBlock);

            var allSymbols = new HashSet<string>(StringComparer.Ordinal);
            foreach (var block in blocks)
                allSymbols.UnionWith(block);

            if (allSymbols.Count == 0)
                return new List<string[]> { Array.Empty<string>() };

            var components = new List<string[]>();
            if (allSymbols.Count <= maxExactSymbols)
            {
                components.Add(allSymbols.OrderBy(s => s, StringComparer.Ordinal).ToArray());
            }
            else
            {
                var merged = new List<HashSet<string>>();
                foreach (var block in blocks)
                {
                    var combined = new HashSet<string>(block, StringComparer.Ordinal);
                    for (var i = merged.Count - 1; i >= 0; i--)
                    {
                        if (merged[i].Overlaps(combined))
                        {
                            combined.UnionWith(merged[i]);
                            merged.RemoveAt(i);
                        }
                    }
                    merged.Add(combined);
                }

                foreach (var comp in merged)
                {
                    if (comp.Count > maxComponentSymbols)
                    {
                        throw new InvalidOperationException(
                            "Preprocessor directive block exceeds fail-closed symbol enumeration cap ("
                            + comp.Count + " > " + maxComponentSymbols + ").");
                    }
                    components.Add(comp.OrderBy(s => s, StringComparer.Ordinal).ToArray());
                }
            }

            var maxCombinations = components.Max(c => 1 << c.Length);
            var result = new List<string[]>(maxCombinations);
            var active = new List<string>();
            for (var index = 0; index < maxCombinations; index++)
            {
                active.Clear();
                foreach (var comp in components)
                {
                    var mask = index & ((1 << comp.Length) - 1);
                    for (var bit = 0; bit < comp.Length; bit++)
                    {
                        if ((mask & (1 << bit)) != 0)
                            active.Add(comp[bit]);
                    }
                }
                result.Add(active.Count == 0 ? Array.Empty<string>() : active.ToArray());
            }

            return result;
        }

        private static bool SyntaxTreeContainsIdentifiers(string source, params string[] needles)
        {
            foreach (var symbolSet in EnumeratePreprocessorSymbolCombinations(source))
            {
                var options = symbolSet.Length == 0
                    ? Microsoft.CodeAnalysis.CSharp.CSharpParseOptions.Default
                    : Microsoft.CodeAnalysis.CSharp.CSharpParseOptions.Default.WithPreprocessorSymbols(symbolSet);
                var syntaxRoot = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree
                    .ParseText(source, options)
                    .GetRoot();
                foreach (var node in syntaxRoot.DescendantNodes())
                {
                    if (node is Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax memberAccess)
                    {
                        var text = memberAccess.ToString();
                        if (needles.Any(needle => string.Equals(text, needle, StringComparison.Ordinal)))
                            return true;
                        var right = memberAccess.Name.Identifier.ValueText;
                        string left = null;
                        if (memberAccess.Expression is Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax leftId)
                            left = leftId.Identifier.ValueText;
                        else if (memberAccess.Expression is Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax leftMa)
                            left = leftMa.Name.Identifier.ValueText;
                        if (left != null)
                        {
                            var dotted = left + "." + right;
                            if (needles.Any(needle => string.Equals(dotted, needle, StringComparison.Ordinal)))
                                return true;
                        }
                    }
                    else if (node is Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax identifier)
                    {
                        var text = identifier.Identifier.ValueText;
                        if (needles.Any(needle => string.Equals(text, needle, StringComparison.Ordinal)))
                            return true;
                    }
                }
            }

            return false;
        }

        private static bool SourceTreeContains(string root, params string[] needles)
        {
            foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (SyntaxTreeContainsIdentifiers(File.ReadAllText(path), needles))
                    return true;
            }

            return false;
        }

        private static bool SourceTreeAvoids(string root, params string[] needles)
            => !SourceTreeContains(root, needles);

        private sealed class Phase91Sample
        {
            public Phase91Sample(string topic, string schemaName, byte[] payload)
            {
                Topic = topic;
                SchemaName = schemaName;
                Payload = payload;
            }

            public string Topic { get; }
            public string SchemaName { get; }
            public byte[] Payload { get; }
        }

        private sealed class Phase91FakeTransport : IFoxgloveTransport
        {
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;

            public bool IsRunning { get; private set; }
            public string LastSentText;
            public string LastBroadcastText;
            public readonly List<byte[]> SentBinaries = new List<byte[]>();

            /// <summary>
            /// Validation method for Start.
            /// </summary>
            /// <param name="host">Host address used by the validation client or listener.</param>
            /// <param name="port">TCP port used by the validation client or listener.</param>
            public void Start(string host, int port) => IsRunning = true;
            /// <summary>
            /// Validation method for Stop.
            /// </summary>
            public void Stop() => IsRunning = false;
            /// <summary>
            /// Validation method for BroadcastText.
            /// </summary>
            /// <param name="json">JSON payload used by the transport stub.</param>
            public void BroadcastText(string json) => LastBroadcastText = json;
            /// <summary>
            /// Validation method for BroadcastBinary.
            /// </summary>
            /// <param name="data">Binary payload used by the transport stub.</param>
            public void BroadcastBinary(byte[] data) { }
            /// <summary>
            /// Validation method for SendText.
            /// </summary>
            /// <param name="clientId">Foxglove client identifier used by the transport stub.</param>
            /// <param name="json">JSON payload used by the transport stub.</param>
            public void SendText(uint clientId, string json) => LastSentText = json;
            /// <summary>
            /// Validation method for SendBinary.
            /// </summary>
            /// <param name="clientId">Foxglove client identifier used by the transport stub.</param>
            /// <param name="data">Binary payload used by the transport stub.</param>
            public void SendBinary(uint clientId, byte[] data) => SentBinaries.Add(data);
            /// <summary>
            /// Validation method for Dispose.
            /// </summary>
            public void Dispose() { }
            /// <summary>
            /// Validation method for SimulateConnect.
            /// </summary>
            /// <param name="clientId">Foxglove client identifier used by the transport stub.</param>
            public void SimulateConnect(uint clientId) => OnClientConnected?.Invoke(clientId);
            /// <summary>
            /// Validation method for SimulateText.
            /// </summary>
            /// <param name="clientId">Foxglove client identifier used by the transport stub.</param>
            /// <param name="json">JSON payload used by the transport stub.</param>
            public void SimulateText(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
        }
    }
}
