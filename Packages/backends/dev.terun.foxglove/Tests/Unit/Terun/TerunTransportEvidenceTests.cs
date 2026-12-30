// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Roslyn AST and behavioral contracts for Terun transport client evidence throttling and origin probe binding.

using System;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

using static Unity.FoxgloveSDK.UnitTests.TestHelpers.TerunGeneratorTestHarness;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunTransportEvidenceTests
    {
        [Fact]
        [Trait("Phase", "184-H")]
        public void AcceptanceThrottlesStableTransportClientEvidence()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/"
                + "Phase184TerunProfileAcceptance.cs");
            var syntaxRoot = CSharpSyntaxTree.ParseText(source).GetRoot();

            Assert.True(syntaxRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("_manager.GetTransportStatsSnapshot()"))));
            Assert.True(syntaxRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("stats.ActiveClientCount"))));
            Assert.True(syntaxRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("stats.TotalAcceptedClients"))));
            Assert.Equal(
                1,
                syntaxRoot.DescendantNodes().OfType<LiteralExpressionSyntax>().Count(lit =>
                    lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && string.Equals(lit.Token.ValueText, "PHASE184H_TRANSPORT_CLIENTS", StringComparison.Ordinal)));
            Assert.Equal(
                1,
                syntaxRoot.DescendantNodes().OfType<LiteralExpressionSyntax>().Count(lit =>
                    lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && string.Equals(lit.Token.ValueText, "PHASE184H_TRANSPORT_CLIENTS_OVERFLOW", StringComparison.Ordinal)));

            var acceptance = syntaxRoot.DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .Single(type => type.Identifier.ValueText == "Phase184TerunProfileAcceptance");
            var routeBase = syntaxRoot.DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .Single(type => type.Identifier.ValueText == "Phase184AcceptanceRoute");

            var transportMaximum = acceptance.Members
                .OfType<FieldDeclarationSyntax>()
                .Single(field => field.Declaration.Variables.Any(
                    variable => variable.Identifier.ValueText == "MaximumTransportClientMarkerCount"));
            Assert.True(transportMaximum.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.ConstKeyword)));
            Assert.Equal(
                "8",
                transportMaximum.Declaration.Variables.Single().Initializer?.Value.ToString());

            var sampleInterval = acceptance.Members
                .OfType<FieldDeclarationSyntax>()
                .Single(field => field.Declaration.Variables.Any(
                    variable => variable.Identifier.ValueText == "TransportClientSampleIntervalSeconds"));
            Assert.True(sampleInterval.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.ConstKeyword)));
            var sampleIntervalLiteral = Assert.IsType<LiteralExpressionSyntax>(
                sampleInterval.Declaration.Variables.Single().Initializer?.Value);
            Assert.InRange(
                Assert.IsType<float>(sampleIntervalLiteral.Token.Value),
                0.05f,
                0.1f);

            var routeMaximum = routeBase.Members
                .OfType<FieldDeclarationSyntax>()
                .Single(field => field.Declaration.Variables.Any(
                    variable => variable.Identifier.ValueText == "MaximumMarkerCount"));
            Assert.Equal(
                "64",
                routeMaximum.Declaration.Variables.Single().Initializer?.Value.ToString());

            var runTokenField = acceptance.Members
                .OfType<FieldDeclarationSyntax>()
                .Single(field => field.Declaration.Variables.Any(
                    variable => variable.Identifier.ValueText == "_runToken"));
            Assert.True(runTokenField.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.True(runTokenField.AttributeLists.SelectMany(list => list.Attributes)
                .Any(attribute => attribute.Name.ToString() == "NonSerialized"));
            Assert.False(runTokenField.AttributeLists.SelectMany(list => list.Attributes)
                .Any(attribute => attribute.Name.ToString() == "SerializeField"));

            var updateMethod = acceptance.Members
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "Update");
            var validationGuard = updateMethod.DescendantNodes().OfType<IfStatementSyntax>().FirstOrDefault(ifStmt =>
                SyntaxFactory.AreEquivalent(ifStmt.Condition, SyntaxFactory.ParseExpression("!_contextValidated || _manager == null")));
            var sampleCall = updateMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().FirstOrDefault(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("CaptureTransportClientEvidence()")));
            Assert.True(
                validationGuard != null && sampleCall != null && sampleCall.SpanStart > validationGuard.SpanStart,
                "Transport evidence must be sampled from Update only after context validation.");

            var awakeMethod = acceptance.Members
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "Awake");
            var contextValidated = awakeMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>().FirstOrDefault(a =>
                SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("_contextValidated = true")));
            var resetCall = awakeMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().FirstOrDefault(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("ResetTransportClientEvidence(context.Token)")));
            var armCall = awakeMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().FirstOrDefault(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("route.Arm(context)")));
            var activateCall = awakeMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().FirstOrDefault(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("route.gameObject.SetActive(true)")));
            Assert.True(
                contextValidated != null
                && resetCall != null
                && armCall != null
                && activateCall != null
                && resetCall.SpanStart > contextValidated.SpanStart
                && armCall.SpanStart > resetCall.SpanStart
                && activateCall.SpanStart > armCall.SpanStart,
                "Validated transport evidence must reset before unchanged route activation.");
            Assert.True(awakeMethod.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                lit.IsKind(SyntaxKind.StringLiteralExpression)
                && string.Equals(lit.Token.ValueText, "PHASE184G_CONTEXT_READY", StringComparison.Ordinal)));

            var resetMethod = acceptance.Members
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "ResetTransportClientEvidence");
            Assert.True(resetMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("_runToken = runToken"))));
            Assert.True(resetMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("_transportClientMarkerState.Reset()"))));
            Assert.True(resetMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("_nextTransportClientSampleAt = 0f"))));

            var captureMethod = acceptance.Members
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "CaptureTransportClientEvidence");
            Assert.True(captureMethod.DescendantNodes().OfType<IfStatementSyntax>().Any(ifStmt =>
                SyntaxFactory.AreEquivalent(ifStmt.Condition, SyntaxFactory.ParseExpression("_transportClientMarkerState.IsOverflowed"))));
            Assert.True(captureMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                string.Equals(v.Identifier.ValueText, "now", StringComparison.Ordinal)
                && v.Initializer != null
                && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("Time.unscaledTime"))));
            var throttleGuard = captureMethod.DescendantNodes().OfType<IfStatementSyntax>().FirstOrDefault(ifStmt =>
                SyntaxFactory.AreEquivalent(ifStmt.Condition, SyntaxFactory.ParseExpression("now < _nextTransportClientSampleAt")));
            Assert.NotNull(throttleGuard);
            Assert.True(captureMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("_nextTransportClientSampleAt"))
                && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("now + TransportClientSampleIntervalSeconds"))));
            Assert.True(captureMethod.DescendantNodes().OfType<IfStatementSyntax>().Any(ifStmt =>
                SyntaxFactory.AreEquivalent(ifStmt.Condition, SyntaxFactory.ParseExpression("stats == null || !stats.Supported"))));
            Assert.True(captureMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("_transportClientMarkerState.ResetPending()"))));
            Assert.True(captureMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("_transportClientMarkerState.Observe(active, accepted)"))));
            Assert.True(captureMethod.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("decision.ActiveClientCount"))));
            Assert.True(captureMethod.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("decision.TotalAcceptedClients"))));
            var snapshotCall = captureMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().FirstOrDefault(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("_manager.GetTransportStatsSnapshot()")));
            Assert.True(
                snapshotCall != null && throttleGuard!.SpanStart < snapshotCall.SpanStart,
                "Sampling must be throttled before allocating a transport snapshot.");
            Assert.False(captureMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression is IdentifierNameSyntax id
                && (string.Equals(id.Identifier.ValueText, "Pass", StringComparison.Ordinal)
                    || string.Equals(id.Identifier.ValueText, "Fail", StringComparison.Ordinal))));

            var emitMethod = acceptance.Members
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "EmitTransportClientEvidence");
            var emitBinaries = emitMethod.DescendantNodes().OfType<BinaryExpressionSyntax>().ToArray();
            Assert.True(emitBinaries.Any(b => b.IsKind(SyntaxKind.AddExpression) && SyntaxFactory.AreEquivalent(b.Right, SyntaxFactory.ParseExpression("_selectedCase")))
                && emitMethod.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit => lit.IsKind(SyntaxKind.StringLiteralExpression) && string.Equals(lit.Token.ValueText, "case=", StringComparison.Ordinal)));
            Assert.True(emitMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("Phase184AcceptanceText.SafeMarker(_runToken)")))
                && emitMethod.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit => lit.IsKind(SyntaxKind.StringLiteralExpression) && string.Equals(lit.Token.ValueText, " token=", StringComparison.Ordinal)));
            Assert.True(emitMethod.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit => lit.IsKind(SyntaxKind.StringLiteralExpression) && string.Equals(lit.Token.ValueText, " active=", StringComparison.Ordinal))
                && emitMethod.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id => string.Equals(id.Identifier.ValueText, "active", StringComparison.Ordinal)));
            Assert.True(emitMethod.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit => lit.IsKind(SyntaxKind.StringLiteralExpression) && string.Equals(lit.Token.ValueText, " accepted=", StringComparison.Ordinal))
                && emitMethod.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id => string.Equals(id.Identifier.ValueText, "accepted", StringComparison.Ordinal)));

            var decision = syntaxRoot.DescendantNodes()
                .OfType<StructDeclarationSyntax>()
                .Single(type => type.Identifier.ValueText == "Phase184TransportClientMarkerDecision");
            Assert.True(decision.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.ReadOnlyKeyword)));
            Assert.True(acceptance.Members.OfType<FieldDeclarationSyntax>().Any(field =>
                field.Declaration.Variables.Any(variable => variable.Identifier.ValueText == "_transportClientMarkerState")
                && field.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.ReadOnlyKeyword))));
            Assert.False(acceptance.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id =>
                string.Equals(id.Identifier.ValueText, "_transportClientActiveCounts", StringComparison.Ordinal)));
            Assert.False(acceptance.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                string.Equals(v.Identifier.ValueText, "_transportClientActiveCounts", StringComparison.Ordinal)));

            foreach (var (typeName, fieldName) in new[]
                     {
                         ("Phase184FoxgloveProfileRoute", "_foxgloveProfile"),
                         ("Phase184MultiTargetRoute", "_multiTarget"),
                         ("Phase184DegradedTargetRoute", "_degradedTarget"),
                         ("Phase184QosContractRoute", "_qosContract"),
                         ("Phase184StreamRoute", "_stream"),
                     })
            {
                Assert.True(acceptance.Members.OfType<FieldDeclarationSyntax>().Any(f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.AttributeLists.SelectMany(l => l.Attributes).Any(a => string.Equals(a.Name.ToString(), "SerializeField", StringComparison.Ordinal))
                    && string.Equals(f.Declaration.Type.ToString(), typeName, StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, fieldName, StringComparison.Ordinal))),
                    "Missing serialized route field " + fieldName);
            }
        }

        [Fact]
        [Trait("Phase", "184-H")]
        public void TransportClientMarkerStateRejectsTornAndUnstablePairs()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/"
                + "Phase184TerunProfileAcceptance.cs");
            var probe = new Phase184TransportClientMarkerStateProbe(source, 8);

            Assert.True(probe.KindType.IsEnum);
            Assert.True(probe.DecisionType.IsValueType);
            Assert.All(
                probe.DecisionType.GetProperties(
                    BindingFlags.Instance
                    | BindingFlags.Public
                    | BindingFlags.NonPublic),
                property => Assert.False(property.CanWrite));

            Assert.Equal("None", probe.Observe(0, 0).Kind);
            Assert.Equal(("Normal", 0, 0L), probe.Observe(0, 0));

            probe.Reset();
            Assert.Equal("None", probe.Observe(-1, 0).Kind);
            Assert.Equal("None", probe.Observe(0, -1).Kind);
            Assert.Equal("None", probe.Observe(0, 0).Kind);
            Assert.Equal(("Normal", 0, 0L), probe.Observe(0, 0));

            probe.Reset();
            Assert.Equal("None", probe.Observe(1, 0).Kind);
            Assert.Equal("None", probe.Observe(0, 1).Kind);
            Assert.Equal("None", probe.Observe(1, 1).Kind);
            Assert.Equal(("Normal", 1, 1L), probe.Observe(1, 1));

            probe.Reset();
            Assert.Equal("None", probe.Observe(2, 1).Kind);
            Assert.Equal("None", probe.Observe(2, 2).Kind);
            Assert.Equal(("Normal", 2, 2L), probe.Observe(2, 2));

            probe.Reset();
            Assert.Equal("None", probe.Observe(3, 3).Kind);
            Assert.Equal("None", probe.Observe(4, 4).Kind);
            Assert.Equal("None", probe.Observe(3, 3).Kind);
            Assert.Equal(("Normal", 3, 3L), probe.Observe(3, 3));
            Assert.Equal("None", probe.Observe(3, 3).Kind);
            Assert.Equal("None", probe.Observe(3, 3).Kind);

            probe.Reset();
            Assert.Equal("None", probe.Observe(5, 5).Kind);
            probe.ResetPending();
            Assert.Equal("None", probe.Observe(5, 5).Kind);
            Assert.Equal(("Normal", 5, 5L), probe.Observe(5, 5));

            probe.Reset();
            for (var pair = 0; pair < 8; pair++)
            {
                Assert.Equal("None", probe.Observe(pair, pair).Kind);
                Assert.Equal(
                    ("Normal", pair, (long)pair),
                    probe.Observe(pair, pair));
            }

            Assert.Equal("None", probe.Observe(8, 8).Kind);
            Assert.Equal(("Overflow", 8, 8L), probe.Observe(8, 8));
            Assert.True(probe.IsOverflowed);
            Assert.Equal("None", probe.Observe(9, 9).Kind);
            Assert.Equal("None", probe.Observe(9, 9).Kind);

            probe.Reset();
            Assert.False(probe.IsOverflowed);
            Assert.Equal("None", probe.Observe(0, 0).Kind);
            Assert.Equal(("Normal", 0, 0L), probe.Observe(0, 0));
        }

        [Fact]
        [Trait("Phase", "181-F")]
        public void OriginProbeBindsNullablePayloadToCurrentRunToken()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/"
                + "Phase181TerunCustomRos2InterfaceAcceptance.cs");
            var root = CSharpSyntaxTree.ParseText(
                source,
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                    "TERUN_CUSTOM_ROS2_INTERFACES",
                    "UNITY_EDITOR_WIN")).GetRoot();

            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("CreateState(\"unity-bidirectional\", RunTokenProbeCount(_runToken), true)"))));
            Assert.True(root.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("state.Count == RunTokenProbeCount(_runToken)"))));
            Assert.True(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                string.Equals(m.Identifier.ValueText, "RunTokenProbeCount", StringComparison.Ordinal)
                && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                && SyntaxFactory.AreEquivalent(m.ReturnType, SyntaxFactory.ParseTypeName("int"))
                && m.ParameterList.Parameters.Count == 1
                && SyntaxFactory.AreEquivalent(m.ParameterList.Parameters[0].Type!, SyntaxFactory.ParseTypeName("string"))));
        }
    }
}
