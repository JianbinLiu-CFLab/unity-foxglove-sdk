// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class BinaryEncodingServicesReplayAndDescriptorContractsTests
    {
        private static readonly string P43BeRepoRoot = P43BeFindRepoRoot();

        [Fact]
        public void BinaryEncodingServiceRegistryAndPriorityContractsHold()
        {
            var bin = P43BeParse("Packages/dev.unity2foxglove.sdk/Runtime/Protocol/BinaryEncoding.cs");
            var binFields = bin.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Select(v => v.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("JsonEncodingBytes", binFields);
            Assert.Contains("ProtobufEncodingBytes", binFields);

            var binMethods = bin.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("GetCachedServiceEncodingBytes", binMethods);
            Assert.Contains("WriteU32LEUnchecked", binMethods);
            Assert.Contains("WriteU64LEUnchecked", binMethods);

            var encodeSvcResp = P43BeSingleMethod(bin, "EncodeServerServiceCallResponse");
            Assert.Contains(
                encodeSvcResp.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "GetCachedServiceEncodingBytes"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "encoding");
            Assert.Contains(
                encodeSvcResp.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "WriteU32LEUnchecked");

            var encodeFetchSuccess = P43BeSingleMethod(bin, "EncodeFetchAssetResponseSuccess");
            Assert.Contains(
                encodeFetchSuccess.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "WriteU32LEUnchecked"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "frame"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "6"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "0u");

            Assert.Contains(
                bin.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanExpression) && b.ToString() == "encodingLength > int.MaxValue");
            var playbackDecode = P43BeSingleMethod(bin, "TryDecodePlaybackControlRequest");
            var capGuard = playbackDecode.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition.ToString() == "idLen > MaxPlaybackRequestIdBytes"
                    && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                        .Any(r => r.Expression?.IsKind(SyntaxKind.FalseLiteralExpression) == true));
            var maxIntGuard = playbackDecode.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition.ToString() == "idLen > int.MaxValue"
                    && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                        .Any(r => r.Expression?.IsKind(SyntaxKind.FalseLiteralExpression) == true));
            var idLenCast = playbackDecode.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "idLenInt" && v.Initializer?.Value.ToString() == "(int)idLen");
            Assert.True(capGuard.SpanStart < idLenCast.SpanStart);
            Assert.True(maxIntGuard.SpanStart < idLenCast.SpanStart);

            var svcRegistry = P43BeParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Services/FoxgloveServiceRegistry.cs");
            Assert.Contains(
                svcRegistry.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_pendingCountByClient"));
            var drainMethods = svcRegistry.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Identifier.ValueText == "DrainCompleted" || m.Identifier.ValueText == "DrainCompletedTo")
                .ToList();
            Assert.Contains(
                drainMethods.SelectMany(m => m.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                i => i.Expression.ToString() == "RemovePendingCall");
            Assert.Contains(
                svcRegistry.DescendantNodes().OfType<ParameterSyntax>(),
                p => p.Type?.ToString() == "JToken" && p.Identifier.ValueText == "jsonPayload");
            Assert.Contains(
                svcRegistry.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "JsonPayload" && a.Right.ToString() == "jsonPayload?.DeepClone()");

            var svcCall = P43BeParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Services/FoxgloveServiceCall.cs");
            Assert.Contains(
                svcCall.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "JsonPayload");

            var sessSvc = P43BeParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.Services.cs");
            var handleSvc = P43BeSingleMethod(sessSvc, "HandleServiceCallRequest");
            Assert.Contains(
                handleSvc.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "parsedPayload"
                    && a.Right is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "JToken.Parse");
            var drainSvc = P43BeSingleMethod(sessSvc, "DrainServiceCalls");
            Assert.Contains(
                drainSvc.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "call.JsonPayload");

            var iTransport = P43BeParse("Packages/dev.unity2foxglove.sdk/Runtime/Transport/Abstractions/IFoxgloveTransport.cs");
            Assert.Contains(
                iTransport.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "BroadcastDataBinary");
            var wsBackend = P43BeParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/Decomposed/ManagedWsBackend/ManagedWsBackend.LifecycleAndMessaging.cs");
            var bcastControl = P43BeSingleMethod(wsBackend, "BroadcastBinary");
            Assert.Contains(
                bcastControl.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FramePriority.Control");
            var bcastData = P43BeSingleMethod(wsBackend, "BroadcastDataBinary");
            Assert.Contains(
                bcastData.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FramePriority.Data");

            var scheduler = P43BeParse("Packages/dev.unity2foxglove.sdk/Runtime/Utilities/FixedRatePublishScheduler.cs");
            Assert.Contains(
                scheduler.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.ToString() == "state.LastRateHz != rateHz");

            var timeUtil = P43BeParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/MessageDefinitions/FoxgloveTimeUtil.cs");
            Assert.Contains(
                timeUtil.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => P43BeHasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword)
                    && f.Declaration.Type.ToString() == "long"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "LastUnixNs"));
            Assert.Contains(
                timeUtil.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.CompareExchange"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].ToString() == "ref LastUnixNs");

            var tickCoord = P43BeParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/TickCoordinator.cs");
            var consumeSnap = P43BeSingleMethod(tickCoord, "TryConsumeReplaySceneSnapshot");
            Assert.True(P43BeHasExactMods(consumeSnap, SyntaxKind.PrivateKeyword));
            Assert.Equal("bool", consumeSnap.ReturnType.ToString());
            Assert.Single(consumeSnap.ParameterList.Parameters);
            Assert.Equal("ulong", consumeSnap.ParameterList.Parameters[0].Type?.ToString());
            Assert.Contains(
                tickCoord.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryConsumeReplaySceneSnapshot"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].ToString() == "out var sceneSnapshotTimeNs");

            var orderPolicy = P43BeParse("Packages/dev.unity2foxglove.sdk/Runtime/Utilities/CameraJpegPublishOrderPolicy.cs");
            var policyTrivia = string.Concat(orderPolicy.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.Contains("Equal timestamps are treated", policyTrivia, StringComparison.Ordinal);

            var pcQos = P43BeParse("Packages/dev.unity2foxglove.sdk/Runtime/Utilities/PointCloudQoS.cs");
            var computeStride = P43BeSingleMethod(pcQos, "ComputePackedStride");
            var allFieldsIf = computeStride.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition.ToString() == "hasIntensity && hasReflectivity && hasRing && hasTimeOffset");
            Assert.Contains(allFieldsIf.Statement.DescendantNodesAndSelf().OfType<BreakStatementSyntax>(), _ => true);

            var crc = P43BeParse("Packages/dev.unity2foxglove.sdk/Runtime/Utilities/Crc32Helper.cs");
            var streamCompute = crc.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Compute" && m.ParameterList.Parameters.Count == 2);
            Assert.Contains(
                streamCompute.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ArrayPool<byte>.Shared.Rent");
            Assert.Contains(
                streamCompute.DescendantNodes().OfType<FinallyClauseSyntax>(),
                fin => fin.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(i => i.Expression.ToString() == "ArrayPool<byte>.Shared.Return"));
            Assert.Contains(
                streamCompute.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Math.Min"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "StreamBufferSize"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "remaining");

            var pubBase = P43BeParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var onEnable = P43BeSingleMethod(pubBase, "OnEnable");
            Assert.Contains(
                onEnable.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_publishRateState" && a.Right.ToString() == "default");

            var csproj = XDocument.Load(P43BePath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.Contains(
                csproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), "Phase164_6Validation.cs", StringComparison.Ordinal));
        }

        [Fact]
        public void ReplaySnapshotCacheAndProtobufDescriptorContractsHold()
        {
            var replayEngine = P43BeParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
            Assert.Contains(
                replayEngine.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => P43BeHasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "Dictionary<ushort, SnapshotCandidate>"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_snapshotLatestByChannel"
                        && v.Initializer?.Value is ImplicitObjectCreationExpressionSyntax));
            var replayLoad = P43BeParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/Load.cs");
            var snapshot = replayLoad.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Snapshot" && m.ParameterList.Parameters.Count == 2);
            Assert.Contains(
                snapshot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "latestByChannel"
                    && v.Initializer?.Value.ToString() == "_snapshotLatestByChannel");
            Assert.Contains(
                snapshot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "latestByChannel.Clear");

            var propCache = P43BeParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayPropertyCache.cs");
            Assert.Contains(
                propCache.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "ConcurrentDictionary<PropertyCacheKey, PropertyCacheEntry>");
            var resolveProp = propCache.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Resolve" && m.ParameterList.Parameters.Count == 3);
            Assert.Contains(
                resolveProp.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Cache.GetOrAdd"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "key");

            var readerIdx = P43BeParse("Packages/dev.unity2foxglove.sdk/Tests/Unit/Mcap/McapReaderIndexingTests.cs");
            Assert.Contains(
                readerIdx.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => P43BeHasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "byte[]"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "SimpleFiveMessageMcap"));
            var readerIdxHelper = P43BeParse(
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Decomposed/Mcap/McapReaderIndexingTests/CreateSimpleMessageMcap.cs");
            var createSimple = P43BeSingleMethod(readerIdxHelper, "CreateSimpleMessageMcapBytes");
            Assert.Single(createSimple.ParameterList.Parameters);
            Assert.Equal("int", createSimple.ParameterList.Parameters[0].Type?.ToString());

            var tempHelper = P43BeParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/TempMcapHelper.cs");
            Assert.Contains(
                tempHelper.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => P43BeHasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "List<string>"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_paths"
                        && v.Initializer?.Value.ToString() == "new(16)"));
            Assert.Contains(
                tempHelper.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_paths.Clear");

            var schemas = P43BeParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Generated/Descriptors/FoxgloveSchemas.cs");
            Assert.Contains(
                schemas.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => P43BeHasExactMods(f, SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "byte[]"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "FileDescriptorSetData"
                        && (v.Initializer?.Value.ToString().StartsWith("System.Convert.FromBase64String", StringComparison.Ordinal) ?? false)));

            var protoReg = P43BeParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Registry/ProtobufSchemaRegistry.cs");
            var regAll = P43BeSingleMethod(protoReg, "RegisterAll");
            Assert.Contains(
                regAll.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "RawContent" && a.Right.ToString() == "kv.Value.Bytes");
            var getFds = protoReg.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "GetFileDescriptorSet"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "string");
            Assert.True(P43BeHasExactMods(getFds, SyntaxKind.PublicKeyword));
            Assert.Equal("byte[]", getFds.ReturnType.ToString());
            var fdsParam = Assert.Single(getFds.ParameterList.Parameters);
            Assert.Equal("string", fdsParam.Type?.ToString());
            Assert.Equal("schemaName", fdsParam.Identifier.ValueText);
            Assert.Empty(fdsParam.Modifiers);
            var buildMap = P43BeSingleMethod(protoReg, "BuildDescriptorMap");
            Assert.Contains(
                buildMap.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "neededFiles" && v.Initializer?.Value.ToString() == "new List<string>()");
            Assert.Contains(
                buildMap.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CollectDependencies"
                    && i.ArgumentList.Arguments.Count == 4
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "file.Name"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "fileMap"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "new HashSet<string>()"
                    && i.ArgumentList.Arguments[3].Expression.ToString() == "neededFiles");

            var manifestBuilder = P43BeParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestBuilder.cs");
            var buildProtoSec = P43BeSingleMethod(manifestBuilder, "BuildProtobufRegistrySection");
            Assert.Contains(
                buildProtoSec.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FoxgloveSchemas.FileDescriptorSetSha256");
            Assert.Contains(
                buildProtoSec.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "descriptorData"
                    && v.Initializer?.Value.ToString() == "FoxgloveSchemas.FileDescriptorSetData");
            Assert.Contains(
                buildProtoSec.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.ToString() == "descriptorData == null || descriptorData.Length == 0");

            var csproj = XDocument.Load(P43BePath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compiled = csproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .ToList();
            Assert.Contains(compiled, c => string.Equals(c, "Phase164_47Validation.cs", StringComparison.Ordinal));
            Assert.Contains(compiled, c => string.Equals(c, "Phase164_12Validation.cs", StringComparison.Ordinal));
        }

        private static bool P43BeHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            return actual.SequenceEqual(expected.OrderBy(k => k));
        }

        private static MethodDeclarationSyntax P43BeSingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static string P43BePath(string relativePath)
            => Path.Combine(P43BeRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode P43BeParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P43BePath(relativePath))).GetRoot();

        private static string P43BeFindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }

            throw new DirectoryNotFoundException("Repository root not found.");
        }
    }
}
