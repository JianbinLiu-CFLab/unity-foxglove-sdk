// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class ManagerMcapCodecAndBoundaryContractsTests
    {
        private static readonly string P45McRepoRoot = P45McFindRepoRoot();

        [Fact]
        public void ManagerBoundaryEncodingAssetAndMcapReaderContractsHold()
        {
            var jpegPipe = P45McParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraJpegPipeline.cs");
            Assert.True(jpegPipe.DescendantNodes().OfType<LockStatementSyntax>()
                .Count(l => l.Expression.ToString() == "_queueGate") >= 4);

            var clientEvts = P45McParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs");
            Assert.Contains(
                clientEvts.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "evt.Encoding");

            var inputHub = P45McParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveInputHub.cs");
            var onClientMsg = inputHub.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "OnClientMessage");
            var onClientParams = onClientMsg.ParameterList.Parameters;
            Assert.Contains(onClientParams, p => p.Type?.ToString() == "string" && p.Identifier.ValueText == "encoding");
            Assert.Contains(onClientParams, p => p.Type?.ToString() == "byte[]" && p.Identifier.ValueText == "payload");
            Assert.Contains(
                onClientMsg.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.Expression.ToString() == "encoding");

            var testLogGen = P45McParse("Unity2Foxglove/Assets/Scripts/Generated/TestLog_FoxRun.g.cs");
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "/phase185/messagepack/full-duplex");
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText.StartsWith("__BuildFoxRunMessagePack_", StringComparison.Ordinal));
            Assert.Contains(
                testLogGen.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FoxRunEncoding.MessagePack");

            var paramStore = P45McParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Registries/FoxgloveParameterStore.cs");
            var getWireEnum = paramStore.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "GetWireParameters"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "IEnumerable<string>");
            Assert.Contains(
                getWireEnum.DescendantNodes().OfType<ForEachStatementSyntax>(),
                f => f.Identifier.ValueText == "name" && f.Expression.ToString() == "names");
            Assert.Empty(getWireEnum.DescendantNodes().OfType<LockStatementSyntax>());
            var getWireList = paramStore.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "GetWireParameters"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "IReadOnlyList<string>");
            Assert.Contains(
                getWireList.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_lock");

            var recDecoder = P45McParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapRecordDecoder.cs");
            Assert.Contains(
                recDecoder.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "ArraySegment<byte>"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 3
                    && o.ArgumentList.Arguments[0].Expression.ToString() == "content"
                    && o.ArgumentList.Arguments[1].Expression.ToString() == "off"
                    && o.ArgumentList.Arguments[2].Expression.ToString() == "(int)compSize");

            var streaming = P45McParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapStreamingReader.cs");
            Assert.Contains(
                streaming.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "byte[]"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_recordHeaderBuffer"));

            var indexed = P45McParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapIndexedReader.cs");
            Assert.Contains(
                indexed.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("VisitSequentialMessages", StringComparison.Ordinal));

            var dataLoader = P45McParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            var getBackfill = dataLoader.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "GetBackfill");
            Assert.Contains(
                getBackfill.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("ReadLatestBefore", StringComparison.Ordinal));
            Assert.DoesNotContain(
                getBackfill.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "StartTimeNs" && a.Right.ToString() == "0");

            var assetReg = P45McParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Assets/FoxgloveAssetRegistry.cs");
            Assert.Contains(
                assetReg.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "FileSystemPathComparison");
            Assert.Contains(
                assetReg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith(".StartsWith", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "rootPrefix"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "comparison");
            Assert.Contains(
                assetReg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "string.Equals"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "resolved"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "normalizedRoot"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "comparison");

            var mgrEditorTrees = P45McParseWithPartials("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var longFieldCalls = mgrEditorTrees.SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(i => i.Expression.ToString() == "EditorGUILayout.LongField" && i.ArgumentList.Arguments.Count == 2)
                .ToList();
            Assert.Contains(longFieldCalls, i =>
                i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax l && l.Token.ValueText == "Queued Frames"
                && i.ArgumentList.Arguments[1].Expression.ToString() == "stats.TotalQueuedFrames");
            Assert.Contains(longFieldCalls, i =>
                i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax l && l.Token.ValueText == "Dropped Data Frames"
                && i.ArgumentList.Arguments[1].Expression.ToString() == "stats.TotalDroppedDataFrames");

            var mgrServerText = File.ReadAllText(P45McPath("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs"));
            var mgrServerCheck = P45McCheckEnableMessageEncodingCalls(mgrServerText);
            Assert.True(mgrServerCheck.MinCallsPerProfile > 0);
            Assert.Empty(mgrServerCheck.DisallowedCalls);
            Assert.NotEmpty(P45McCheckEnableMessageEncodingCalls(
                "#if UNITY_5_3_OR_NEWER\nclass C { void M() { _runtime.EnableMessageEncoding(\"custom\"); } }\n#endif").DisallowedCalls);
            Assert.NotEmpty(P45McCheckEnableMessageEncodingCalls(
                "#if UNITY_5_3_OR_NEWER && UNITY_STANDALONE_WIN && !UNITY_EDITOR\nclass C { void M() { _runtime.EnableMessageEncoding(\"custom\"); } }\n#endif").DisallowedCalls);

            var bridgeCodecs = P45McParse(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeMcapCodecs.cs");
            Assert.Contains(
                bridgeCodecs.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "runtime.EnableMessageEncoding"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "MessageEncoding");

            var mgrProviders = P45McParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            var demandProp = mgrProviders.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "HasOrdinaryTransportDemand");
            Assert.DoesNotContain(
                demandProp.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "IsRunning");

            var mgrMain = P45McParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            Assert.Contains(
                mgrMain.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_defaultPublisherEncoding"
                    && v.Initializer?.Value.ToString() == "GlobalEncoding.Protobuf"));

            var pubBase = P45McParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            Assert.Contains(
                pubBase.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                c => c.Condition.ToString() == "_manager != null"
                    && c.WhenTrue.ToString() == "_manager.DefaultPublisherEncoding"
                    && c.WhenFalse.ToString() == "GlobalEncoding.Json");

            var csproj = XDocument.Load(P45McPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.Contains(
                csproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), "Phase120BValidation.cs", StringComparison.Ordinal));
        }

        [Fact]
        public void Ros2RuntimeContextProfilerSmokeAndOverlayContractsHold()
        {
            var lyricalTrees = P45McParseWithPartials(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var lyricalCtor = lyricalTrees.SelectMany(t => t.DescendantNodes().OfType<ConstructorDeclarationSyntax>())
                .First(c => c.Identifier.ValueText == "ROS2ForUnity");
            var winIf = lyricalCtor.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.ToString() == "GetOS() == Platform.Windows" && s.Else != null);
            Assert.NotNull(winIf);

            var rtAsmdef = JObject.Parse(File.ReadAllText(P45McPath(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Unity2Foxglove.Ros2ForUnity.asmdef")));
            var edAsmdef = JObject.Parse(File.ReadAllText(P45McPath(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Unity2Foxglove.Ros2ForUnity.Editor.asmdef")));
            Assert.Equal(true, (bool?)rtAsmdef["autoReferenced"]);
            Assert.Equal(true, (bool?)edAsmdef["autoReferenced"]);
            var r2fuReadmeLines = File.ReadLines(P45McPath("Packages/dev.unity2foxglove.ros2forunity/README.md")).ToList();
            Assert.Contains(r2fuReadmeLines, l => l.IndexOf("autoReferenced=true", StringComparison.Ordinal) >= 0);
            Assert.Contains(r2fuReadmeLines, l => l.IndexOf("predefined project assemblies", StringComparison.Ordinal) >= 0);

            var r2fuCtx = CSharpSyntaxTree.ParseText(
                File.ReadAllText(P45McPath(
                    "Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 For Unity External Adapter/Phase110Ros2ForUnityContext.cs")),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN")).GetCompilationUnitRoot();
            foreach (var propName in new[] { "IsAvailable", "Status", "StatusMessage" })
            {
                var statusProp = r2fuCtx.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                    .Single(p => p.Identifier.ValueText == propName);
                Assert.DoesNotContain(
                    statusProp.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => i.Expression.ToString() == "TryEnsureReady"
                         || i.Expression.ToString().EndsWith("AddComponent<ROS2UnityComponent>", StringComparison.Ordinal));
            }

            var pc2Builder = P45McParse(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrSensorPointCloud2Builder.cs");
            var serializeMethods = pc2Builder.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Identifier.ValueText == "Serialize" || m.Identifier.ValueText == "SerializeOwned")
                .ToList();
            Assert.Contains(serializeMethods, m => m.Identifier.ValueText == "Serialize" && m.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.True(serializeMethods.Count >= 4);
            Assert.All(serializeMethods, m =>
                Assert.DoesNotContain(
                    m.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => i.Expression.ToString().EndsWith("EnsureLittleEndianRuntime", StringComparison.Ordinal)));

            var pcEditor = CSharpSyntaxTree.ParseText(
                File.ReadAllText(P45McPath("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs")),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR")).GetCompilationUnitRoot();
            var onEnable = pcEditor.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "OnEnable");
            var allFindProps = pcEditor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "serializedObject.FindProperty");
            var onEnableFindProps = onEnable.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "serializedObject.FindProperty");
            Assert.True(allFindProps > 0 && allFindProps == onEnableFindProps);

            var overlay = P45McParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveDebugOverlay.cs");
            Assert.Contains(
                overlay.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("PublishJson", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.Count == 4
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "topic"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "\"\""
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "envelope"
                    && i.ArgumentList.Arguments[3].Expression.ToString() == "timestamp");

            var mgrSetup = P45McParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            var pubSidecar = mgrSetup.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "PublishPendingRecordingSidecar");
            Assert.True(pubSidecar.Modifiers.Any(SyntaxKind.PrivateKeyword) && pubSidecar.ReturnType.ToString() == "bool");

            var smoke = CSharpSyntaxTree.ParseText(
                File.ReadAllText(P45McPath("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs")),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR", "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN")).GetCompilationUnitRoot();
            var batchRunner = smoke.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "BatchRunner");
            Assert.Contains(
                batchRunner.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "EnsureExecutorStarted");

            var codeGen = P45McParse("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs");
            Assert.Contains(
                codeGen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FoxgloveSourceEmitter.GeneratedSourceName"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "kv.Key.Ns"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "kv.Key.ClassName");

            var csproj = XDocument.Load(P45McPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.Contains(
                csproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), "Phase164_25Validation.cs", StringComparison.Ordinal));
        }

        private static string P45McPath(string relativePath)
            => Path.Combine(P45McRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static CompilationUnitSyntax P45McParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P45McPath(relativePath))).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> P45McParseWithPartials(string relativePath)
        {
            var full = P45McPath(relativePath);
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetCompilationUnitRoot()
            };
            var dir = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            if (dir != null)
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(sibling)).GetCompilationUnitRoot());
                var decomposed = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposed))
                {
                    foreach (var part in Directory.GetFiles(decomposed, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                        list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(part)).GetCompilationUnitRoot());
                }
            }
            return list;
        }

        private static readonly string[][] P45McUnitySymbolProfiles =
        {
            Array.Empty<string>(),
            new[] { "UNITY_5_3_OR_NEWER" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_LINUX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_OSX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_LINUX", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_OSX", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE", "UNITY_STANDALONE_WIN" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE", "UNITY_STANDALONE_LINUX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE", "UNITY_STANDALONE_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE", "UNITY_STANDALONE_LINUX", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
        };

        private static (int MinCallsPerProfile, List<string> DisallowedCalls) P45McCheckEnableMessageEncodingCalls(string source)
        {
            var seenProfiles = new HashSet<string>(StringComparer.Ordinal);
            var profiles = new List<string[]>();
            foreach (var preset in P45McUnitySymbolProfiles)
            {
                var key = string.Join("|", preset.OrderBy(s => s, StringComparer.Ordinal));
                if (seenProfiles.Add(key))
                    profiles.Add(preset);
            }

            foreach (var dynamicSet in P45McEnumeratePreprocessorSymbolCombinations(source))
            {
                var key = string.Join("|", dynamicSet.OrderBy(s => s, StringComparer.Ordinal));
                if (seenProfiles.Add(key))
                    profiles.Add(dynamicSet);
            }

            var minCalls = int.MaxValue;
            var disallowed = new List<string>();
            foreach (var symbols in profiles)
            {
                var parseOptions = symbols.Length == 0
                    ? CSharpParseOptions.Default
                    : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
                var treeRoot = CSharpSyntaxTree.ParseText(source, parseOptions).GetCompilationUnitRoot();
                var enableCalls = treeRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Where(i => i.Expression.ToString().EndsWith("EnableMessageEncoding", StringComparison.Ordinal))
                    .ToList();
                if (enableCalls.Count < minCalls)
                    minCalls = enableCalls.Count;
                foreach (var call in enableCalls)
                {
                    if (call.ArgumentList.Arguments.Count != 1
                        || call.ArgumentList.Arguments[0].Expression.ToString() != "MsgPackEncoding")
                    {
                        disallowed.Add(call.ToString());
                    }
                }
            }

            return (profiles.Count == 0 ? 0 : minCalls, disallowed);
        }

        private static List<string[]> P45McEnumeratePreprocessorSymbolCombinations(string source)
        {
            const int maxExactSymbols = 8;
            const int maxComponentSymbols = 12;

            var initialRoot = CSharpSyntaxTree.ParseText(source).GetRoot();
            var blocks = new List<HashSet<string>>();
            HashSet<string> currentBlock = null;
            var depth = 0;

            static void CollectSymbols(ExpressionSyntax condition, HashSet<string> target)
            {
                if (condition == null)
                    return;
                foreach (var id in condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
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
                if (structure is IfDirectiveTriviaSyntax ifDir)
                {
                    if (depth == 0)
                        currentBlock = new HashSet<string>(StringComparer.Ordinal);
                    depth++;
                    CollectSymbols(ifDir.Condition, currentBlock);
                }
                else if (structure is ElifDirectiveTriviaSyntax elifDir)
                {
                    currentBlock ??= new HashSet<string>(StringComparer.Ordinal);
                    CollectSymbols(elifDir.Condition, currentBlock);
                }
                else if (structure is EndIfDirectiveTriviaSyntax)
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

        private static string P45McFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
