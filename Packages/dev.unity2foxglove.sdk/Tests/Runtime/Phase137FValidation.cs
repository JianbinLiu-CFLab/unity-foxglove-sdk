// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 137F runtime orchestration decoupling guard.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase137FValidation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 137F Tests ---");
            _passed = 0;

            VerifySessionFactoryExists();
            VerifyReplayOrchestratorExists();
            VerifyTickCoordinatorExists();
            VerifyFoxgloveRuntimeDelegates();
            VerifyNoCircularDependency();
            VerifyStartNreSafety();
            VerifyOrchestratorAttachRollback();

            Console.WriteLine("Phase 137F: " + _passed + " checks passed.\n");
        }

        private static void VerifySessionFactoryExists()
        {
            var path = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/SessionFactory.cs";
            Check(File.Exists(path), "137F-1: SessionFactory.cs exists");
            var root = CSharpSyntaxTree.ParseText(PhaseValidationSourceHelpers.ReadRequiredRepoText(path)).GetRoot();
            var cls = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .FirstOrDefault(c => c.Identifier.ValueText == "SessionFactory");
            Check(cls != null
                  && cls.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))
                  && cls.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)),
                "137F-2: SessionFactory is internal static class");
            Check(cls != null && cls.Members.OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "Create" && m.ReturnType.ToString() == "FoxgloveSession"),
                "137F-3: SessionFactory.Create method exists");
        }

        private static void VerifyReplayOrchestratorExists()
        {
            var path = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayOrchestrator.cs";
            Check(File.Exists(path), "137F-4: ReplayOrchestrator.cs exists");
            var root = CSharpSyntaxTree.ParseText(PhaseValidationSourceHelpers.ReadRequiredRepoText(path)).GetRoot();
            var cls = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .FirstOrDefault(c => c.Identifier.ValueText == "ReplayOrchestrator");
            Check(cls != null && cls.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword)),
                "137F-5: ReplayOrchestrator is internal class");
            Check(cls != null && cls.Members.OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "Attach" && m.ReturnType.ToString() == "void"),
                "137F-6: Attach method exists");
            Check(cls != null && cls.Members.OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "Detach" && m.ReturnType.ToString() == "void"),
                "137F-7: Detach method exists");
        }

        private static void VerifyTickCoordinatorExists()
        {
            var path = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/TickCoordinator.cs";
            Check(File.Exists(path), "137F-8: TickCoordinator.cs exists");
            var root = CSharpSyntaxTree.ParseText(PhaseValidationSourceHelpers.ReadRequiredRepoText(path)).GetRoot();
            var cls = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .FirstOrDefault(c => c.Identifier.ValueText == "TickCoordinator");
            Check(cls != null && cls.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword)),
                "137F-9: TickCoordinator is internal class");
            Check(cls != null && cls.Members.OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "Tick" && m.ReturnType.ToString() == "void"),
                "137F-10: Tick method exists");
        }

        private static void VerifyFoxgloveRuntimeDelegates()
        {
            var path = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.cs";
            var root = CSharpSyntaxTree.ParseText(PhaseValidationSourceHelpers.ReadRequiredRepoText(path)).GetRoot();
            var fieldNames = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables.Select(v => v.Identifier.ValueText))
                .ToArray();
            Check(fieldNames.Any(n => string.Equals(n, "_replayOrchestrator", StringComparison.Ordinal)),
                "137F-11: FoxgloveRuntime uses ReplayOrchestrator");
            Check(fieldNames.Any(n => string.Equals(n, "_tickCoordinator", StringComparison.Ordinal)),
                "137F-12: FoxgloveRuntime uses TickCoordinator");
            Check(root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("SessionFactory.Create"))),
                "137F-13: Start() delegates to SessionFactory");
        }

        private static void VerifyNoCircularDependency()
        {
            var factory = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/SessionFactory.cs");
            var orchestrator = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayOrchestrator.cs");
            var coordinator = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/TickCoordinator.cs");

            Check(!factory.Contains("ReplayOrchestrator") && !factory.Contains("TickCoordinator"),
                "137F-14: SessionFactory has no circular dependency");
            Check(!orchestrator.Contains("TickCoordinator") && !orchestrator.Contains("SessionFactory"),
                "137F-15: ReplayOrchestrator has no circular dependency");
            Check(!coordinator.Contains("ReplayOrchestrator") && !coordinator.Contains("SessionFactory"),
                "137F-16: TickCoordinator has no circular dependency");
        }

        /// <summary>
        /// BUG 1 regression: when transport throws during Start(),
        /// the catch block must not NRE on session?.Dispose().
        /// </summary>
        private static void VerifyStartNreSafety()
        {
            var transport = new ThrowOnStartTransport();
            var runtime = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry());
            Exception caught = null;
            try
            {
                runtime.Start("phase137f-nre", "127.0.0.1", 0);
            }
            catch (Exception ex)
            {
                caught = ex;
            }
            Check(caught != null, "137F-17: failed Start() throws exception");
            Check(caught.Message.Contains("ThrowOnStart"),
                "137F-18: failed Start() preserves original exception");
            Check(transport.WasStarted, "137F-19: transport.Start was reached before throw");
            runtime.Dispose();
        }

        /// <summary>
        /// BUG 2 regression: Attach writes fields before subscribing and
        /// rolls back on failure (Detach called inside catch).
        /// </summary>
        private static void VerifyOrchestratorAttachRollback()
        {
            var orchestratorPath =
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayOrchestrator.cs";
            var attachMethod = CSharpSyntaxTree.ParseText(PhaseValidationSourceHelpers.ReadRequiredRepoText(orchestratorPath))
                .GetRoot()
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Attach");

            var forwarderWrite = attachMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .FirstOrDefault(a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("_replayForwarder = replayForwarder")));
            var subscribeEvent = attachMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .FirstOrDefault(a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("replay.OnReplayMessage += replayForwarder")));
            Check(forwarderWrite != null && subscribeEvent != null && forwarderWrite.SpanStart < subscribeEvent.SpanStart,
                "137F-20: field writes before event subscription in Attach");

            var catchClause = attachMethod.DescendantNodes().OfType<CatchClauseSyntax>()
                .FirstOrDefault(c => subscribeEvent != null && c.SpanStart > subscribeEvent.SpanStart);
            var catchIndex = catchClause?.SpanStart ?? -1;
            var detachRollback = catchIndex >= 0
                ? (catchClause.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .FirstOrDefault(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("Detach(replay)")))?.SpanStart ?? -1)
                : -1;
            Check(catchIndex >= 0 && detachRollback >= 0,
                "137F-21: Attach rolls back with Detach on subscription failure");

            var registerChannels = attachMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("replay.RegisterChannels(session)")));
            Check(registerChannels != null && forwarderWrite != null && registerChannels.SpanStart < forwarderWrite.SpanStart,
                "137F-22: RegisterChannels before event wiring in Attach");
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
            {
                Console.WriteLine("[FAIL] " + label);
                throw new InvalidOperationException("Phase 137F validation failed: " + label);
            }

            Console.WriteLine("[PASS] " + label);
            _passed++;
        }

        private sealed class ThrowOnStartTransport : IFoxgloveTransport
        {
            public bool WasStarted;
            public bool IsRunning { get; private set; }

            public void Start(string host, int port)
            {
                WasStarted = true;
                throw new InvalidOperationException("ThrowOnStart");
            }

            public void Stop() { }
            public void Dispose() { }

            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived { add { } remove { } }
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
            public void SendText(uint clientId, string text) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void BroadcastText(string text) { }
            public void BroadcastBinary(byte[] data) { }
        }
    }
}
