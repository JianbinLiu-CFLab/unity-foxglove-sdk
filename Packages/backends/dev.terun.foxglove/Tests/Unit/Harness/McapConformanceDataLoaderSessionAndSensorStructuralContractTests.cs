// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, XML, and comment-trivia structural contracts for MCAP conformance wiring, DataLoader/remote HTTP hardening, session synchronization, protobuf builders, and virtual sensor guards.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for MCAP official conformance tooling, DataLoader and remote
    /// HTTP optimizations, session/registry thread safety, protobuf builder allocation boundaries,
    /// and LiDAR/IMU safety guards.
    /// </summary>
    public sealed class McapConformanceDataLoaderSessionAndSensorStructuralContractTests
    {
        private const string RuntimeTestsCsprojRelPath =
            "Packages/backends/dev.terun.foxglove/Tests/FoxgloveSdk.TestSurface.props";

        /// <summary>
        /// Verifies the MCAP conformance console project, mode switches, JSON/reader/writer
        /// normalization, and split Python wrapper contract.
        /// </summary>
        [Fact]
        public void McapConformanceConsoleAndWrapperContractsHold()
        {
            var csproj = XDocument.Load(ResolveFile("Packages/backends/dev.terun.foxglove/Tests/McapConformance/Unity2Foxglove.McapConformance.csproj"));
            Assert.Equal("Microsoft.NET.Sdk", (string)csproj.Root.Attribute("Sdk"));
            var packageRefs = csproj.Descendants()
                .Where(e => e.Name.LocalName == "PackageReference")
                .Select(e => (string)e.Attribute("Include"))
                .ToList();
            Assert.Contains("Newtonsoft.Json", packageRefs);
            Assert.Contains("ZstdSharp.Port", packageRefs);

            var program = ParseTree("Packages/backends/dev.terun.foxglove/Tests/McapConformance/Program.cs");
            var switchLabels = program.DescendantNodes().OfType<CaseSwitchLabelSyntax>()
                .Select(c => ExtractString(c.Value))
                .Where(s => s != null)
                .ToList();
            foreach (var mode in new[] { "read-streamed", "read-indexed", "write" })
                Assert.Contains(mode, switchLabels);

            var json = ParseTree("Packages/backends/dev.terun.foxglove/Tests/McapConformance/McapConformanceJson.cs");
            var jsonStrings = GatherStringValues(json);
            foreach (var key in new[] { "records", "schemas", "channels", "messages", "statistics" })
                Assert.Contains(key, jsonStrings);
            Assert.NotNull(FindMethod(json, "Field"));
            Assert.NotNull(FindMethod(json, "ByteArray"));

            var reader = ParseTree("Packages/backends/dev.terun.foxglove/Tests/McapConformance/McapConformanceReader.cs");
            Assert.NotNull(FindMethod(reader, "ReadStreamed"));
            Assert.NotNull(FindMethod(reader, "ReadIndexed"));
            Assert.Contains(GatherStringValues(reader), s => s == "SummaryOffset");
            var readerIds = reader.DescendantTokens()
                .Where(t => t.IsKind(SyntaxKind.IdentifierToken))
                .Select(t => t.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var id in new[] { "OpcodeMessageIndex", "OpcodeSummaryOffset", "McapIndexedReader", "McapSequentialReadLimits" })
                Assert.Contains(id, readerIds);

            var writer = ParseTree("Packages/backends/dev.terun.foxglove/Tests/McapConformance/McapConformanceWriter.cs");
            Assert.Contains(writer.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "options.UseChunking");
            Assert.NotNull(FindMethod(writer, "Unsupported"));

            var wrapperDir = Path.GetDirectoryName(ResolveFile("Scripts/mcap/conformance/run_phase121_conformance.py"));
            var splitDir = Path.Combine(wrapperDir, "run_phase121_conformance");
            var allWrapperLines = Directory.GetFiles(splitDir, "*.py")
                .OrderBy(p => p, StringComparer.Ordinal)
                .SelectMany(p => File.ReadAllLines(p))
                .ToList();
            foreach (var needle in new[]
            {
                "OFFICIAL_REPOSITORY_URL",
                "def prepare_official_checkout(",
                "def prepare_data_directory(",
                "build/mcap-conformance",
                "--report-path",
                "phase121-conformance-report.json",
                "externalToolingStatus",
                "EXPECTED_OBSERVED_COMMIT",
                "def write_skipped_report(",
                "Scripts/mcap/conformance/csharp-runners",
                "--depth",
                "\"git\"",
            })
            {
                Assert.Contains(allWrapperLines, l => l.IndexOf(needle, StringComparison.Ordinal) >= 0);
            }
            var commitLine = Assert.Single(allWrapperLines, l => l.TrimStart().StartsWith("EXPECTED_OBSERVED_COMMIT", StringComparison.Ordinal));
            var commitMatch = System.Text.RegularExpressions.Regex.Match(commitLine, "\"([0-9a-f]{40})\"");
            Assert.True(commitMatch.Success, $"EXPECTED_OBSERVED_COMMIT must pin a lowercase 40-hex commit: {commitLine}");
        }

        /// <summary>
        /// Verifies remote MCAP dispose timeout, XML docs for CORS and Windows ACL boundaries,
        /// decoder registry reload resets, pooled ranged HTTP copies, cached manifest bytes, and
        /// shared empty arrays across DataLoader and remote files.
        /// </summary>
        [Fact]
        public void DataLoaderAndRemoteHttpHardeningContractsHold()
        {
            var server = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapHttpServer.cs");
            var disposeTimeout = FindFieldDeclarator(server, "DisposeWaitTimeout");
            Assert.NotNull(disposeTimeout.Initializer);
            Assert.Equal("TimeSpan.FromMilliseconds(50)", disposeTimeout.Initializer.Value.ToString());

            var optionsComments = GatherCommentTrivia(ParseTree("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapHttpOptions.cs"));
            Assert.Contains(optionsComments, c => c.IndexOf("wildcard CORS", StringComparison.Ordinal) >= 0);
            Assert.Contains(optionsComments, c => c.IndexOf("loopback MCAP", StringComparison.Ordinal) >= 0);
            Assert.Contains(optionsComments, c => c.IndexOf("http.sys URL ACL", StringComparison.Ordinal) >= 0);
            Assert.Contains(optionsComments, c => c.IndexOf("non-loopback", StringComparison.Ordinal) >= 0);

            var decodeReg = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs", "UNITY_5_3_OR_NEWER");
            Assert.Contains(decodeReg.DescendantNodes().OfType<AttributeSyntax>(),
                a => a.Name.ToString().IndexOf("RuntimeInitializeOnLoadMethod", StringComparison.Ordinal) >= 0);
            Assert.True(HasCall(decodeReg, "FactoryDiagnostics.Clear"));
            Assert.Contains(decodeReg.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "BuiltInFactories"
                    && a.Right.ToString() == "CreateBuiltInFactoriesLazy()");

            var router = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapHttpRouter.cs");
            var copy = router.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "CopyAndCloseAsync" && m.ParameterList.Parameters.Count == 4);
            Assert.True(HasCall(copy, "ArrayPool<byte>.Shared.Rent", "81920"));
            Assert.Contains(copy.DescendantNodes().OfType<FinallyClauseSyntax>(),
                f => HasCall(f.Block, "ArrayPool<byte>.Shared.Return", "buffer"));
            Assert.True(HasCall(router, "_source.GetManifestBytes"));

            var dataSource = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapDataSourcePrototype.cs");
            Assert.NotNull(FindFieldDeclarator(dataSource, "_cachedManifestBytes"));
            Assert.NotNull(FindMethod(dataSource, "GetManifestBytes"));

            foreach (var rel in new[]
            {
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoaderMessage.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoaderSchema.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDecodedDataLoaderTypes.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapHttpRouter.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapManifestMapper.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapModels.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/DataLoader/McapFoxgloveProtobufDecoderFactory.cs",
            })
            {
                foreach (var symbols in new[] { Array.Empty<string>(), new[] { "UNITY_5_3_OR_NEWER" } })
                {
                    var tree = ParseTree(rel, symbols);
                    Assert.False(tree.DescendantNodes().OfType<ArrayCreationExpressionSyntax>().Any(
                        a => a.Type.ElementType.ToString() == "byte"
                            && a.Type.RankSpecifiers.Count == 1
                            && a.Type.RankSpecifiers[0].Sizes.Count == 1
                            && a.Type.RankSpecifiers[0].Sizes[0].ToString() == "0"));
                }
            }

            var loader = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            Assert.Contains(loader.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && r.Expression.ToString() == "Array.Empty<McapDataLoaderMessage>()");
        }

        /// <summary>
        /// Verifies session warning-set locking, volatile runtime backfill read, interlocked
        /// broadcast time throttling, post-lock graph topic removal, atomic connection-graph
        /// subscribe snapshot, and parameter subscribe-all documentation.
        /// </summary>
        [Fact]
        public void SessionSynchronizationAndGraphAtomicityContractsHold()
        {
            var session = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.cs");
            var warnLock = FindFieldDeclarator(session, "_subscriptionBudgetWarnedClientsLock");
            var warnLockDecl = Assert.IsType<FieldDeclarationSyntax>(warnLock.Parent.Parent);
            Assert.Contains(warnLockDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(warnLockDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(warnLockDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("object", warnLockDecl.Declaration.Type.ToString());
            Assert.NotNull(warnLock.Initializer);
            Assert.True(
                (warnLock.Initializer.Value is ImplicitObjectCreationExpressionSyntax implicitNew
                    && implicitNew.ArgumentList.Arguments.Count == 0)
                || (warnLock.Initializer.Value is ObjectCreationExpressionSyntax obj
                    && obj.Type.ToString() == "object"
                    && (obj.ArgumentList == null || obj.ArgumentList.Arguments.Count == 0)));
            var sessionLifecycle = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/Decomposed/FoxgloveSession/FoxgloveSession.Lifecycle.cs");
            var sessionTransport = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/Decomposed/FoxgloveSession/FoxgloveSession.TransportEvents.cs");
            Assert.Contains(sessionLifecycle.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_subscriptionBudgetWarnedClientsLock");
            Assert.Contains(sessionTransport.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_subscriptionBudgetWarnedClientsLock");

            var connection = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Connection.cs");
            Assert.Contains(connection.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_subscriptionBudgetWarnedClientsLock");
            Assert.Contains(connection.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                c => c.Expression.ToString() == "Volatile.Read(ref _runtime)"
                    && c.WhenNotNull.ToString() == ".RequestReplaySubscriberBackfill()");

            var sessionPub = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/Decomposed/FoxgloveSession/FoxgloveSession.TimeAndEncoding.cs");
            Assert.True(HasCall(sessionPub, "_timeBroadcaster.TryReserveBroadcast", "DateTime.UtcNow.Ticks", "rateHz")
                || HasCall(session, "_timeBroadcaster.TryReserveBroadcast", "DateTime.UtcNow.Ticks", "rateHz"));

            var broadcaster = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionTimeBroadcaster.cs");
            var reserve = FindMethod(broadcaster, "TryReserveBroadcast");
            Assert.True(HasCall(reserve, "Interlocked.Read", "ref _lastBroadcastTicks"));
            Assert.Contains(reserve.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.CompareExchange"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].ToString() == "ref _lastBroadcastTicks");

            var clientPublish = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionClientPublishHandler.cs");
            var removeClient = FindMethod(clientPublish, "RemoveClient");
            Assert.Contains(removeClient.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "removedGraphTopics");
            var lockStmt = removeClient.DescendantNodes().OfType<LockStatementSyntax>()
                .First(l => l.Expression.ToString() == "_clientChannelsLock");
            var graphCall = removeClient.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "_graph.RemoveClientPublishedTopic");
            Assert.True(graphCall.SpanStart > lockStmt.Span.End);

            var graphReg = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Core/Registries/ConnectionGraphRegistry.cs");
            var subAndSnap = FindMethod(graphReg, "SubscribeAndGetSnapshot");
            Assert.Contains(subAndSnap.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Equal("ConnectionGraphUpdate", subAndSnap.ReturnType.ToString());
            Assert.Single(subAndSnap.ParameterList.Parameters);
            Assert.Equal("uint", subAndSnap.ParameterList.Parameters[0].Type?.ToString());
            Assert.Equal("clientId", subAndSnap.ParameterList.Parameters[0].Identifier.ValueText);
            Assert.Contains(subAndSnap.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && r.Expression.ToString() == "BuildSnapshotLocked()");

            var graphHandler = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionGraphHandler.cs");
            Assert.True(HasCall(graphHandler, "_graph.SubscribeAndGetSnapshot", "clientId"));

            var paramComments = GatherCommentTrivia(ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Core/Registries/ParameterSubscriptionRegistry.cs"));
            Assert.Contains(paramComments, c => c.IndexOf("cannot narrow the subscription", StringComparison.Ordinal) >= 0);
            Assert.Contains(paramComments, c => c.IndexOf("unsubscribe first", StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// Verifies deterministic DFS protobuf schema subset ordering, legacy video publisher
        /// obsolescence, wrapped LaserScan angle documentation, direct packed-point array writes,
        /// read-only list helpers, cached protobuf parsers, and computed IMU payload sizes.
        /// </summary>
        [Fact]
        public void ProtobufBuildersAndTypedPublisherContractsHold()
        {
            var schemaReg = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Registry/ProtobufSchemaRegistry.cs");
            Assert.Contains(schemaReg.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "stack"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "new Stack<DependencyFrame>()");
            Assert.True(HasCall(schemaReg, "ordered.Add", "frame.FileName"));

            var legacyVideo = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedVideoCameraPublisher.cs");
            Assert.Contains(legacyVideo.DescendantNodes().OfType<AttributeSyntax>(),
                a => a.Name.ToString() == "Obsolete"
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Count == 2
                    && ExtractString(a.ArgumentList.Arguments[0].Expression) == "Use FoxgloveCameraPublisher with CameraOutputMode.H264Ffmpeg."
                    && a.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.FalseLiteralExpression));

            var laser = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/LaserScanMessageBuilder.cs");
            Assert.Contains(GatherCommentTrivia(laser),
                c => c.IndexOf("Reverse or wrapped angle ranges are valid", StringComparison.Ordinal) >= 0);
            var laserCreate = laser.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "CreateProtobuf" && m.ReturnType.ToString() == "Foxglove.LaserScan");
            Assert.True(HasCall(laserCreate, "ToRequiredReadOnlyList"));
            Assert.True(HasCall(laserCreate, "ToReadOnlyListOrEmpty"));

            var packTree = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");
            var pack = packTree.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "Pack" && m.ParameterList.Parameters.Count == 3);
            Assert.Contains(pack.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                a => a.Type.ToString() == "byte[capacity]");
            Assert.Contains(pack.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "MemoryStream"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 5
                    && o.ArgumentList.Arguments[0].ToString() == "data"
                    && o.ArgumentList.Arguments[1].ToString() == "0"
                    && o.ArgumentList.Arguments[2].ToString() == "capacity"
                    && o.ArgumentList.Arguments[3].ToString() == "true"
                    && o.ArgumentList.Arguments[4].ToString() == "true");

            var pcBuilderComments = GatherCommentTrivia(ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/PointCloudMessageBuilder.cs"));
            Assert.Contains(pcBuilderComments, c => c.IndexOf("call <see cref=\"Build(PointCloudFrame)\"/> to share one", StringComparison.Ordinal) >= 0);
            Assert.Contains(pcBuilderComments, c => c.IndexOf("packed-data scan", StringComparison.Ordinal) >= 0);

            var cal = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/CameraCalibrationMessageBuilder.cs");
            var calCreate = cal.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "CreateProtobuf" && m.ReturnType.ToString() == "Foxglove.CameraCalibration");
            Assert.True(HasCall(calCreate, "ToReadOnlyListOrEmpty"));

            var factory = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/DataLoader/McapFoxgloveProtobufDecoderFactory.cs");
            Assert.NotNull(FindFieldDeclarator(factory, "s_parserCache"));
            Assert.True(HasCall(factory, "s_parserCache.GetOrAdd"));

            var imuBuilder = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/ImuMessageBuilder.cs");
            Assert.True(HasCall(imuBuilder, "ComputeDoubleMessagePayloadSize"));
        }

        /// <summary>
        /// Verifies VirtualLidar self-hit mask warnings, scheduler partial-column budgeting and
        /// separate invalidation diagnostics, and VirtualImu local rate normalization and drop
        /// reporting.
        /// </summary>
        [Fact]
        public void VirtualLidarAndImuSafetyGuardContractsHold()
        {
            var lidar = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs");
            var lidarStrings = GatherStringValues(lidar);
            Assert.Contains(lidarStrings, s => s.IndexOf("Physics layers included in LiDAR raycasts", StringComparison.Ordinal) >= 0
                && s.IndexOf("own layer to avoid self-collision returns", StringComparison.Ordinal) >= 0);
            var start = FindMethod(lidar, "Start");
            Assert.True(HasCall(start, "WarnIfOwnLayerIncludedInRaycastMask"));
            var warnSelf = FindMethod(lidar, "WarnIfOwnLayerIncludedInRaycastMask");
            Assert.Contains(warnSelf.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LeftShiftExpression)
                    && b.Left.ToString() == "1"
                    && b.Right.ToString() == "gameObject.layer");
            Assert.Contains(GatherStringValues(warnSelf),
                s => s.IndexOf("includes this GameObject's layer", StringComparison.Ordinal) >= 0);

            var scheduler = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            var schedule = FindMethod(scheduler, "SchedulePendingScan");
            Assert.Contains(schedule.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "commandBudget"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "Math.Max(1, maxRaycastCommandsPerFixedUpdate)");
            Assert.Contains(schedule.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LessThanExpression)
                    && b.Left.ToString() == "batchCount"
                    && b.Right.ToString() == "commandBudget");
            Assert.Contains(schedule.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>(),
                p => p.IsKind(SyntaxKind.PostIncrementExpression) && p.Operand.ToString() == "scanColumnCursor");
            Assert.Contains(scheduler.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon != null
                    && a.NameColon.Name.Identifier.ValueText == "profileInvalidation"
                    && a.Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Contains(GatherStringValues(scheduler),
                s => s.IndexOf("timingOverrun={8} profileInvalidation={9}", StringComparison.Ordinal) >= 0);

            var imu = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            Assert.True(HasCall(imu, "ImuSubStep.NormalizeRateHz", "_globalPhysicsRateHzOverride")
                || HasCall(imu, "NormalizeRateHz", "_globalPhysicsRateHzOverride"));
            var fixedUpdate = FindMethod(imu, "FixedUpdate");
            Assert.Contains(fixedUpdate.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                c => c.Condition.ToString() == "initializedEpochThisTick"
                    && c.WhenTrue.ToString() == "linearBody"
                    && c.WhenFalse.ToString() == "_lastBodyAcceleration");
            var update = FindMethod(imu, "Update");
            Assert.True(HasCall(update, "LogDroppedSamplesIfNeeded"));
            Assert.Contains(imu.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "_queue.DroppedCount");
        }

        private static void AssertRuntimeProjectIncludes(string fileName)
        {
            var doc = XDocument.Load(ResolveFile(RuntimeTestsCsprojRelPath));
            var includes = doc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToList();
            Assert.Contains(includes, inc => inc.Replace('\\', '/').EndsWith(fileName, StringComparison.Ordinal));
        }

        private static List<string> GatherStringValues(SyntaxNode root)
        {
            var results = new List<string>();
            foreach (var token in root.DescendantTokens())
            {
                if (token.IsKind(SyntaxKind.StringLiteralToken)
                    || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                {
                    results.Add(token.ValueText);
                }
            }

            return results;
        }

        private static List<string> GatherCommentTrivia(SyntaxNode root)
        {
            return root.DescendantTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                .Select(t => t.ToFullString())
                .ToList();
        }

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && (expectedArgs.Length == 0
                        || (i.ArgumentList.Arguments.Count == expectedArgs.Length
                            && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok))));
        }

        private static string ExtractString(ExpressionSyntax expr)
        {
            return expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression)
                ? lit.Token.ValueText
                : null;
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
        }
    }
}
