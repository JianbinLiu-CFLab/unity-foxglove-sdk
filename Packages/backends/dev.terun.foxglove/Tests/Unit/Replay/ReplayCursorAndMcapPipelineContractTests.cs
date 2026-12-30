// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Behavioral, compiled-IL, allocation, and Roslyn AST contract tests for ReplayController,
// McapDataLoader, and McapRecorder (Plan 229B WS-2).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    /// <summary>
    /// Verifies ReplayController preflight ordering, drain-buffer finally cleanup, unknown-channel
    /// filtering, compiled volatile publication boundaries, unused Linq removal, McapDataLoader
    /// schema-map lookup reuse, and McapRecorder shared SHA256 safety.
    /// </summary>
    [Trait("Domain", "Replay")]
    public sealed class ReplayCursorAndMcapPipelineContractTests
    {
        private static readonly OpCode[] ReplaySingleByteOpCodes = BuildReplaySingleByteTable();
        private static readonly OpCode[] ReplayMultiByteOpCodes = BuildReplayMultiByteTable();

        [Fact]
        public void ReplayControllerPreflightRejectsInvalidMagicWithoutWaitingOnReplayEngineLockAndHasNoUnusedChannelMap()
        {
            var channelMapField = typeof(ReplayController).GetField(
                "_channelMap",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.Null(channelMapField);

            var lockField = typeof(ReplayController).GetField(
                "_replayEngineLock",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(lockField);

            var invalidPath = Path.Combine(
                Path.GetTempPath(),
                "u2f-invalid-magic-" + Guid.NewGuid().ToString("N") + ".mcap");
            File.WriteAllBytes(invalidPath, Encoding.ASCII.GetBytes("NOT_MCAP_HEADER"));
            try
            {
                var logger = new ReplayContractLogger();
                using var controller = new ReplayController(logger, null, null);
                var engineLock = lockField.GetValue(controller);
                Assert.NotNull(engineLock);

                using var lockHeld = new ManualResetEventSlim(false);
                using var releaseLock = new ManualResetEventSlim(false);
                var lockerThread = new Thread(() =>
                {
                    lock (engineLock)
                    {
                        lockHeld.Set();
                        releaseLock.Wait(TimeSpan.FromSeconds(5));
                    }
                }) { IsBackground = true };
                lockerThread.Start();

                Assert.True(lockHeld.Wait(TimeSpan.FromSeconds(2)));
                try
                {
                    // ValidateReplayFileForLoad must fail BEFORE attempting to acquire _replayEngineLock.
                    // The catch path still logs under _replayEngineLock, so verify via direct preflight call
                    // AND verify compiled EnableCore invokes ValidateReplayFileForLoad before Monitor.Enter.
                    Assert.Throws<InvalidDataException>(
                        () => ReplayFileValidator.ValidateReplayFileForLoad(invalidPath));

                    var enableCore = typeof(ReplayController).GetMethod(
                        "EnableCore",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(enableCore);
                    var ilCalls = CollectReplayIlCallTargets(enableCore);
                    var validateIndex = ilCalls.FindIndex(
                        m => m.DeclaringType == typeof(ReplayFileValidator)
                             && m.Name == nameof(ReplayFileValidator.ValidateReplayFileForLoad));
                    var monitorEnterIndex = ilCalls.FindIndex(
                        m => m.DeclaringType == typeof(Monitor) && m.Name == nameof(Monitor.Enter));
                    Assert.True(validateIndex >= 0, "EnableCore did not invoke ValidateReplayFileForLoad.");
                    Assert.True(monitorEnterIndex > validateIndex, "ValidateReplayFileForLoad must run before acquiring _replayEngineLock.");
                }
                finally
                {
                    releaseLock.Set();
                    Assert.True(lockerThread.Join(TimeSpan.FromSeconds(3)));
                }

                // Also verify ReplayController.Enable rejects invalid magic and accepts valid non-Terun MCAP.
                controller.Enable(invalidPath, SchemaIdentityMode.Off);
                Assert.False(controller.IsEnabled);
                Assert.False(string.IsNullOrWhiteSpace(controller.LastEnableFailureMessage));

                var validPath = WritePlainReplayMcapFile(("/replay/plain", "{\"v\":1}", 10_000UL));
                try
                {
                    controller.Enable(validPath, SchemaIdentityMode.Off);
                    Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);
                }
                finally
                {
                    RemoveTempFileIfPresent(validPath);
                }
            }
            finally
            {
                RemoveTempFileIfPresent(invalidPath);
            }
        }

        [Fact]
        public void ReplayControllerApplyTickToSceneSkipsUnknownChannelIdsWhileForwardingKnownTopics()
        {
            var path = WritePlainReplayMcapFile(("/replay/known-topic", "{\"ok\":true}", 50_000UL));
            try
            {
                var logger = new ReplayContractLogger();
                using var controller = new ReplayController(logger, null, null);
                var receivedTopics = new List<string>();
                controller.OnReplayMessageContext += ctx => receivedTopics.Add(ctx.Topic);

                controller.Enable(path, SchemaIdentityMode.Off);
                Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);

                // Remove channel 1 from both _channelContextMap and _channelTopicMap to simulate an unknown channel id.
                var contextMapField = typeof(ReplayController).GetField(
                    "_channelContextMap",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var topicMapField = typeof(ReplayController).GetField(
                    "_channelTopicMap",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(contextMapField);
                Assert.NotNull(topicMapField);
                var contextMap = (System.Collections.IDictionary)contextMapField.GetValue(controller);
                var topicMap = (Dictionary<ushort, string>)topicMapField.GetValue(controller);
                Assert.NotNull(contextMap);
                Assert.NotNull(topicMap);
                Assert.True(contextMap.Contains((ushort)1));
                Assert.True(topicMap.ContainsKey(1));

                var savedContext = contextMap[(ushort)1];
                contextMap.Remove((ushort)1);
                topicMap.Remove(1);
                controller.ApplyTickToScene(100_000UL);
                Assert.Empty(receivedTopics);

                // Restore channel mappings, seek back, and confirm known channel forwards normally.
                contextMap[(ushort)1] = savedContext;
                topicMap[1] = "/replay/known-topic";
                controller.Seek(0UL);
                controller.ApplyTickToScene(100_000UL);
                Assert.Equal(new[] { "/replay/known-topic" }, receivedTopics);
            }
            finally
            {
                RemoveTempFileIfPresent(path);
            }
        }

        [Fact]
        public void ReplayControllerDrainClearsDrainBufferInFinallyBeforeReleasingDrainGuard()
        {
            var path = WritePlainReplayMcapFile(("/replay/drain-clear", "{\"seq\":1}", 10_000UL));
            try
            {
                var logger = new ReplayContractLogger();
                using var controller = new ReplayController(logger, null, null);
                controller.OnReplayMessageContext += _ => throw new InvalidOperationException("listener-boom");

                controller.Enable(path, SchemaIdentityMode.Off);
                Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);

                controller.ApplyTickToScene(20_000UL, deferCallbacks: true);
                controller.DrainReplayCallbacks();

                var drainBufferField = typeof(ReplayController).GetField(
                    "_drainBuffer",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var drainingFlagField = typeof(ReplayController).GetField(
                    "_isDrainingReplayCallbacks",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(drainBufferField);
                Assert.NotNull(drainingFlagField);

                var drainBuffer = (System.Collections.ICollection)drainBufferField.GetValue(controller);
                Assert.NotNull(drainBuffer);
                Assert.Empty(drainBuffer);
                Assert.False((bool)drainingFlagField.GetValue(controller));

                // Roslyn AST check on DrainReplayCallbacks finally block: _drainBuffer.Clear() runs inside lock before flag reset.
                var repoRoot = LocateRepositoryRootDirectory();
                var sourceText = File.ReadAllText(Path.Combine(
                    repoRoot, "Packages", "backends", "dev.terun.foxglove", "Runtime", "Core", "Replay", "ReplayController.cs"));
                var tree = CSharpSyntaxTree.ParseText(sourceText);
                var drainMethod = tree.GetRoot()
                    .DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == nameof(ReplayController.DrainReplayCallbacks));
                var finallyClause = drainMethod.DescendantNodes().OfType<FinallyClauseSyntax>().Single();
                var lockStatement = finallyClause.Block.DescendantNodes().OfType<LockStatementSyntax>().Single();
                Assert.Equal("_replayCallbackDrainGate", lockStatement.Expression.ToString());

                var statements = lockStatement.Statement is BlockSyntax block
                    ? block.Statements.Select(s => s.ToString()).ToList()
                    : new List<string> { lockStatement.Statement.ToString() };
                var clearIdx = statements.FindIndex(s => s.Contains("_drainBuffer.Clear()", StringComparison.Ordinal));
                var resetIdx = statements.FindIndex(s => s.Contains("_isDrainingReplayCallbacks = false", StringComparison.Ordinal));
                Assert.True(clearIdx >= 0 && resetIdx > clearIdx, "Finally block must clear _drainBuffer before resetting _isDrainingReplayCallbacks.");
            }
            finally
            {
                RemoveTempFileIfPresent(path);
            }
        }

        [Fact]
        public void ReplayControllerPublicationAndDiagnosticPropertiesUseCompiledVolatileReadAndWrite()
        {
            foreach (var propertyName in new[]
            {
                nameof(ReplayController.IsEnabled),
                nameof(ReplayController.LastEnableHadSchemaMismatch),
                nameof(ReplayController.LastEnableBlockedBySchemaMismatch),
                nameof(ReplayController.LastEnableFailureMessage),
            })
            {
                var getter = typeof(ReplayController)
                    .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)
                    ?.GetGetMethod();
                Assert.NotNull(getter);
                Assert.Contains(
                    CollectReplayIlCallTargets(getter),
                    m => m.DeclaringType == typeof(Volatile) && m.Name == nameof(Volatile.Read));
            }

            var enableCore = typeof(ReplayController).GetMethod("EnableCore", BindingFlags.Instance | BindingFlags.NonPublic);
            var disableMethod = typeof(ReplayController).GetMethod(nameof(ReplayController.Disable), BindingFlags.Instance | BindingFlags.Public);
            Assert.NotNull(enableCore);
            Assert.NotNull(disableMethod);

            Assert.Contains(
                CollectReplayIlCallTargets(enableCore),
                m => m.DeclaringType == typeof(Volatile) && m.Name == nameof(Volatile.Write));
            Assert.Contains(
                CollectReplayIlCallTargets(disableMethod),
                m => m.DeclaringType == typeof(Volatile) && m.Name == nameof(Volatile.Write));
        }

        [Fact]
        public void ReplayControllerSourcesCarryNoUnusedSystemLinqUsingDirective()
        {
            var repoRoot = LocateRepositoryRootDirectory();
            var replayDir = Path.Combine(
                repoRoot, "Packages", "backends", "dev.terun.foxglove", "Runtime", "Core", "Replay");
            foreach (var file in Directory.GetFiles(replayDir, "ReplayController*.cs", SearchOption.TopDirectoryOnly))
            {
                var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
                var linqUsings = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .Where(u => string.Equals(u.Name?.ToString(), "System.Linq", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(linqUsings);
            }
        }

        [Fact]
        public void McapDataLoaderSchemaReferenceValidationReusesSchemaMapWithZeroExtraHashSetAllocation()
        {
            var mcapStream = BuildMcapWithMissingAndPresentSchemas();
            using var loader = new McapDataLoader(mcapStream);
            var init = loader.Initialize();

            var unknownProblem = Assert.Single(
                init.Problems,
                p => string.Equals(p.Code, "UnknownSchemaId", StringComparison.Ordinal));
            Assert.Equal(McapDataLoaderProblemSeverity.Warning, unknownProblem.Severity);

            var addSchemaMethod = typeof(McapDataLoader).GetMethod(
                "AddSchemaReferenceProblems",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(addSchemaMethod);

            // Compiled-IL verification: no HashSet<ushort> instantiation inside AddSchemaReferenceProblems.
            Assert.DoesNotContain(
                CollectReplayIlCallTargets(addSchemaMethod),
                m => m.IsConstructor && m.DeclaringType == typeof(HashSet<ushort>));

            // Synchronous single-threaded zero-allocation check using a bound delegate (no reflection boxing).
            var addSchemaDelegate = (Action<McapDataLoaderInitialization>)Delegate.CreateDelegate(
                typeof(Action<McapDataLoaderInitialization>),
                loader,
                addSchemaMethod);
            var cleanInit = new McapDataLoaderInitialization();
            cleanInit.Channels.Add(init.Channels.Single(c => c.SchemaId == 1));

            addSchemaDelegate(cleanInit);
            var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++)
                addSchemaDelegate(cleanInit);
            var afterBytes = GC.GetAllocatedBytesForCurrentThread();

            Assert.Equal(0L, afterBytes - beforeBytes);
        }

        [Fact]
        public void McapRecorderUsesSharedNonThreadStaticSha256SafelyUnderConcurrentSchemaRegistration()
        {
            var shaField = typeof(McapRecorder).GetField(
                "SharedSha256",
                BindingFlags.Static | BindingFlags.NonPublic);
            var gateField = typeof(McapRecorder).GetField(
                "Sha256Gate",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(shaField);
            Assert.NotNull(gateField);
            Assert.Equal(typeof(SHA256), shaField.FieldType);
            Assert.False(Attribute.IsDefined(shaField, typeof(ThreadStaticAttribute)));

            var allShaFields = typeof(McapRecorder)
                .GetFields(BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .Where(f => typeof(SHA256).IsAssignableFrom(f.FieldType))
                .ToArray();
            Assert.Single(allShaFields);
            Assert.All(allShaFields, f => Assert.False(Attribute.IsDefined(f, typeof(ThreadStaticAttribute))));

            // Concurrent multi-thread schema registration exercises SharedSha256 under Sha256Gate without corruption.
            var exceptions = new List<Exception>();
            var exGate = new object();
            Parallel.For(0, 16, worker =>
            {
                try
                {
                    using var stream = new MemoryStream();
                    using var recorder = new McapRecorder(stream);
                    for (var i = 0; i < 8; i++)
                    {
                        var schemaText = "{\"type\":\"object\",\"id\":" + i + ",\"worker\":" + worker + "}";
                        recorder.AddChannel((uint)(i + 1), "/concurrent/" + i, "json", "schema." + i, "jsonschema", schemaText);
                        recorder.WriteMessage((uint)(i + 1), (ulong)(i + 1) * 1000UL, Encoding.UTF8.GetBytes("{}"));
                    }
                    recorder.Close();
                    Assert.True(stream.Length > 0);
                }
                catch (Exception ex)
                {
                    lock (exGate)
                        exceptions.Add(ex);
                }
            });
            Assert.Empty(exceptions);
        }

        private static MemoryStream BuildMcapWithMissingAndPresentSchemas()
        {
            var stream = new MemoryStream();
            var writer = new McapWriter(stream);
            writer.WriteMagic();
            writer.WriteHeader("unity", "plan229b-test");
            writer.WriteSchema(1, "valid.Schema", "jsonschema", Encoding.UTF8.GetBytes("{\"type\":\"object\"}"));
            writer.WriteChannel(1, 1, "/valid", "json", null);
            writer.WriteChannel(2, 99, "/missing-schema", "json", null);
            writer.WriteMessage(1, 1, 1000UL, 1000UL, Encoding.UTF8.GetBytes("{}"));
            writer.WriteDataEnd(0);
            var summaryStart = (ulong)stream.Position;
            writer.WriteSchema(1, "valid.Schema", "jsonschema", Encoding.UTF8.GetBytes("{\"type\":\"object\"}"));
            writer.WriteChannel(1, 1, "/valid", "json", null);
            writer.WriteChannel(2, 99, "/missing-schema", "json", null);
            writer.WriteStatistics(1, 1, 2, 0, 0, 0, 1000UL, 1000UL, new Dictionary<ushort, ulong> { [1] = 1 });
            writer.WriteFooter(summaryStart, 0, 0);
            writer.WriteMagic();
            stream.Position = 0;
            return stream;
        }

        private static string WritePlainReplayMcapFile(params (string topic, string json, ulong timeNs)[] entries)
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                "u2f-229b-replay-" + Guid.NewGuid().ToString("N") + ".mcap");
            using (var stream = File.Create(path))
            using (var recorder = new McapRecorder(stream))
            {
                var topicIds = new Dictionary<string, uint>(StringComparer.Ordinal);
                uint nextId = 1;
                foreach (var (topic, json, timeNs) in entries)
                {
                    if (!topicIds.TryGetValue(topic, out var id))
                    {
                        id = nextId++;
                        topicIds[topic] = id;
                        recorder.AddChannel(id, topic, "json", "", "", "");
                    }
                    recorder.WriteMessage(id, timeNs, Encoding.UTF8.GetBytes(json));
                }
                recorder.Close();
            }
            return path;
        }

        private static void RemoveTempFileIfPresent(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    File.Delete(path);
            }
            catch { }
        }

        private static string LocateRepositoryRootDirectory()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }

        private static List<MethodBase> CollectReplayIlCallTargets(MethodBase method)
        {
            var body = method.GetMethodBody();
            Assert.NotNull(body);
            var il = body.GetILAsByteArray();
            Assert.NotNull(il);

            var module = method.Module;
            var genericTypeArgs = method.DeclaringType != null && method.DeclaringType.IsGenericType
                ? method.DeclaringType.GetGenericArguments()
                : Type.EmptyTypes;
            var genericMethodArgs = method.IsGenericMethod
                ? method.GetGenericArguments()
                : Type.EmptyTypes;

            var result = new List<MethodBase>();
            var offset = 0;
            while (offset < il.Length)
            {
                var code = il[offset++];
                var opcode = code == 0xFE ? ReplayMultiByteOpCodes[il[offset++]] : ReplaySingleByteOpCodes[code];
                switch (opcode.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        offset += 1;
                        break;
                    case OperandType.InlineVar:
                        offset += 2;
                        break;
                    case OperandType.InlineMethod:
                    {
                        var token = BitConverter.ToInt32(il, offset);
                        offset += 4;
                        var resolved = module.ResolveMethod(token, genericTypeArgs, genericMethodArgs);
                        if (resolved != null)
                            result.Add(resolved);
                        break;
                    }
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineField:
                    case OperandType.InlineI:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.ShortInlineR:
                        offset += 4;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        offset += 8;
                        break;
                    case OperandType.InlineSwitch:
                    {
                        var count = BitConverter.ToInt32(il, offset);
                        offset += 4 + (count * 4);
                        break;
                    }
                    default:
                        throw new InvalidOperationException("Unsupported IL operand type: " + opcode.OperandType);
                }
            }
            return result;
        }

        private static OpCode[] BuildReplaySingleByteTable()
        {
            var table = new OpCode[256];
            foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.GetValue(null) is OpCode op && op.Size == 1)
                    table[(byte)op.Value] = op;
            }
            return table;
        }

        private static OpCode[] BuildReplayMultiByteTable()
        {
            var table = new OpCode[256];
            foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.GetValue(null) is OpCode op && op.Size == 2)
                    table[(byte)(op.Value & 0xFF)] = op;
            }
            return table;
        }

        [Fact]
        public void ReplayControllerEnableSynchronizesClockActivationUnderEngineLockBeforePublishing()
        {
            // Commit a5cd972b5 intentionally moved _clock?.EnableRange(...) inside the second _replayEngineLock
            // after re-validating ReferenceEquals(_replayEngine, loadedEngine), superseding stale 163-8E.
            var mcapPath = WritePlainReplayMcapFile(("/plan229b/clock_sync", "{\"v\":1}", 5_000_000_000UL));
            try
            {
                var logger = new ReplayContractLogger();
                var clock = new LockObservingRangeClock();
                using var controller = new ReplayController(logger, recordingState: null, clock: clock);

                var lockField = typeof(ReplayController).GetField(
                    "_replayEngineLock",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(lockField);
                var engineLock = lockField.GetValue(controller);
                Assert.NotNull(engineLock);

                clock.AttachObserver(controller, engineLock);
                controller.Enable(mcapPath, SchemaIdentityMode.Off);

                Assert.True(clock.EnableRangeCalled);
                Assert.True(clock.LockWasHeldDuringEnableRange);
                Assert.False(clock.ControllerWasEnabledDuringEnableRange);
                Assert.True(controller.IsEnabled);
                Assert.Equal(5_000_000_000UL, clock.StartNs);
                Assert.Equal(5_000_000_000UL, clock.EndNs);
            }
            finally
            {
                if (File.Exists(mcapPath))
                    File.Delete(mcapPath);
            }
        }

        [Fact]
        public void ReplayEnableRevalidatesEngineIdentityBeforeClockActivation()
        {
            var source = File.ReadAllText(Path.Combine(
                LocateRepositoryRootDirectory(),
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ReplayController.Lifecycle.cs"));
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var method = root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "EnableCore");
            var clockCall = method.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Single(i => i.Expression is MemberBindingExpressionSyntax member
                    && member.Name.Identifier.ValueText == "EnableRange");
            var activationLock = clockCall.Ancestors()
                .OfType<LockStatementSyntax>()
                .First();
            Assert.True(SyntaxFactory.AreEquivalent(
                activationLock.Expression,
                SyntaxFactory.ParseExpression("_replayEngineLock")));

            var block = Assert.IsType<BlockSyntax>(activationLock.Statement);
            var guard = Assert.IsType<IfStatementSyntax>(block.Statements[0]);
            Assert.True(SyntaxFactory.AreEquivalent(
                guard.Condition,
                SyntaxFactory.ParseExpression("!ReferenceEquals(_replayEngine, loadedEngine)")));
            Assert.IsType<ReturnStatementSyntax>(guard.Statement);
            Assert.Null(guard.Else);
            Assert.True(guard.Span.End < clockCall.SpanStart);
        }

        private sealed class LockObservingRangeClock : IRangePlaybackClock
        {
            private ReplayController _controller;
            private object _engineLock;

            public bool EnableRangeCalled { get; private set; }
            public bool LockWasHeldDuringEnableRange { get; private set; }
            public bool ControllerWasEnabledDuringEnableRange { get; private set; }
            public ulong StartNs { get; private set; }
            public ulong EndNs { get; private set; }
            public ulong NowNs => StartNs;

            public void AttachObserver(ReplayController controller, object engineLock)
            {
                _controller = controller;
                _engineLock = engineLock;
            }

            public void EnableRange(ulong startNs, ulong endNs)
            {
                EnableRangeCalled = true;
                StartNs = startNs;
                EndNs = endNs;
                LockWasHeldDuringEnableRange = Monitor.IsEntered(_engineLock);
                ControllerWasEnabledDuringEnableRange = _controller.IsEnabled;
            }
        }

        private sealed class ReplayContractLogger : IFoxgloveLogger
        {
            public List<string> Warnings { get; } = new List<string>();
            public List<string> Errors { get; } = new List<string>();

            void IFoxgloveLogger.LogWarning(string message) => Warnings.Add(message ?? string.Empty);
            void IFoxgloveLogger.LogError(string message) => Errors.Add(message ?? string.Empty);
        }
    }
}
