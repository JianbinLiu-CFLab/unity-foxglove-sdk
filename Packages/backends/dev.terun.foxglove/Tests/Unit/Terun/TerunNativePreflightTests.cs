// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Roslyn AST contracts for Terun native preflight ordering, evidence windows, and observed profile status.

using System;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

using static Unity.FoxgloveSDK.UnitTests.TestHelpers.TerunGeneratorTestHarness;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunNativePreflightTests
    {
        [Fact]
        [Trait("Phase", "187")]
        public void NativePreflightPrecedesManagerMutation()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Editor/ManualAcceptance/"
                + "Phase184TerunProfileAcceptanceBuilder.cs");
            var root = CSharpSyntaxTree.ParseText(
                    source,
                    new CSharpParseOptions(preprocessorSymbols: new[] { "UNITY_EDITOR" }))
                .GetRoot();
            var configure = root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "ConfigureManager");
            var nativeGuard = configure.DescendantNodes()
                .OfType<IfStatementSyntax>()
                .Single(statement =>
                    statement.Condition.ToString() == "native"
                    && statement.Statement.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                        lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && Regex.IsMatch(lit.Token.ValueText, Regex.Escape("require an active ROS2 For Unity runtime package"), RegexOptions.CultureInvariant)));
            var firstManagerMutation = configure.DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>()
                .First(expression => expression.Type.ToString() == "SerializedObject");

            Assert.True(
                nativeGuard.SpanStart < firstManagerMutation.SpanStart,
                "Unavailable native cases must fail before serialized Manager state is changed.");
        }

        [Fact]
        [Trait("Phase", "187")]
        public void ContextFailureStopsRemainingUpdateWork()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/"
                + "Phase184TerunProfileAcceptance.cs");
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var acceptance = root.DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .Single(type => type.Identifier.ValueText == "Phase184TerunProfileAcceptance");
            var update = acceptance.Members
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "Update");
            var statements = update.Body!.Statements.ToArray();
            var profileIndex = Array.FindIndex(statements, statement =>
                statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("CaptureRuntimeProfileEvidence()"))));
            var transportIndex = Array.FindIndex(statements, statement =>
                statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("CaptureTransportClientEvidence()"))));

            Assert.True(profileIndex >= 0 && transportIndex > profileIndex);
            Assert.True(
                statements.Skip(profileIndex + 1).Take(transportIndex - profileIndex - 1).Any(
                    statement => statement is IfStatementSyntax guard
                        && guard.Condition.DescendantNodesAndSelf().OfType<PrefixUnaryExpressionSyntax>()
                            .Any(u => SyntaxFactory.AreEquivalent(u, SyntaxFactory.ParseExpression("!_contextValidated")))
                        && guard.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any()));
        }

        [Fact]
        [Trait("Phase", "187")]
        public void PlayerCompletionRequiresImuEvidence()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/"
                + "Phase179TerunRos2NativeSubscribeAcceptance.cs");
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var evaluate = root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "EvaluatePlayerAutoQuit");
            var success = evaluate.DescendantNodes()
                .OfType<IfStatementSyntax>()
                .Single(statement => statement.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("CompletePlayer(0, \"success\")"))));

            Assert.True(success.Condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                .Any(id => string.Equals(id.Identifier.ValueText, "_playerImuMatched", StringComparison.Ordinal)));
        }

        [Fact]
        [Trait("Phase", "184-G")]
        public void RuntimeAcceptanceRoutesUseBoundedNonRacingEvidenceWindows()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/"
                + "Phase184TerunProfileAcceptance.cs");
            var syntaxRoot = CSharpSyntaxTree.ParseText(source).GetRoot();

            ClassDeclarationSyntax FindRouteClass(string routeName)
                => syntaxRoot.DescendantNodes()
                    .OfType<ClassDeclarationSyntax>()
                    .Single(type => type.Identifier.ValueText == routeName);

            var foxgloveRoute = FindRouteClass("Phase184FoxgloveProfileRoute");
            var foxgloveUpdate = foxgloveRoute.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "Update");
            Assert.True(HasIdentifierOrDeclarator(foxgloveRoute, "ProfileResponseTimeoutSeconds"));
            Assert.True(HasIdentifierOrDeclarator(foxgloveUpdate, "_profileResponseDeadline"));
            Assert.True(foxgloveUpdate.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                lit.IsKind(SyntaxKind.StringLiteralExpression)
                && string.Equals(lit.Token.ValueText, "Foxglove profile response was not observed.", StringComparison.Ordinal)));
            Assert.False(HasIdentifierOrDeclarator(foxgloveUpdate, "_nextBootstrapPulseAt"));
            Assert.False(HasIdentifierOrDeclarator(foxgloveRoute, "MaximumBootstrapPulses"));

            var multiTargetRoute = FindRouteClass("Phase184MultiTargetRoute");
            Assert.True(HasIdentifierOrDeclarator(multiTargetRoute, "WarmupTimeoutSeconds"));
            Assert.True(HasIdentifierOrDeclarator(multiTargetRoute, "_warmupDeadline"));
            Assert.True(multiTargetRoute.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                lit.IsKind(SyntaxKind.StringLiteralExpression)
                && string.Equals(lit.Token.ValueText, "Multi-target readiness was not observed.", StringComparison.Ordinal)));

            var streamRoute = FindRouteClass("Phase184StreamRoute");
            Assert.True(streamRoute.Members.OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword))
                && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("float"))
                && f.Declaration.Variables.Any(v =>
                    string.Equals(v.Identifier.ValueText, "StreamTransportSettleSeconds", StringComparison.Ordinal)
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("0.5f")))));
            Assert.True(streamRoute.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("_received > _inputStream.Options.Capacity"))));
            Assert.True(streamRoute.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("Mathf.Max(_producerCompletionObservedAt, _lastStreamActivityAt)"))));
            Assert.True(streamRoute.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                b.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                && SyntaxFactory.AreEquivalent(b.Right, SyntaxFactory.ParseExpression("StreamTransportSettleSeconds"))));
            Assert.False(HasIdentifierOrDeclarator(streamRoute, "MinimumStreamSamples"));
        }

        [Fact]
        [Trait("Phase", "184-G")]
        public void RuntimeAcceptanceEmitsObservedProfileAndTargetEvidence()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/"
                + "Phase184TerunProfileAcceptance.cs");
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();

            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv.Expression, SyntaxFactory.ParseExpression("field.GetCustomAttributes"))));
            Assert.True(root.DescendantNodes().OfType<TypeOfExpressionSyntax>().Any(t =>
                SyntaxFactory.AreEquivalent(t, SyntaxFactory.ParseExpression("typeof(TerunAttribute)"))));
            Assert.True(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("_manager.ConfiguredTerunPublishTransportIds"))));
            Assert.True(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("_manager.ConfiguredTerunSubscribeTransportId"))));
            Assert.True(root.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>().Any(ca =>
                SyntaxFactory.AreEquivalent(ca, SyntaxFactory.ParseExpression("manager?.ActiveTerunTransportSession"))));
            Assert.True(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("_manager.ActiveTerunPublishEncoding"))));
            Assert.True(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("_manager.ActiveTerunSubscriptionEncoding"))));

            var stringLiterals = root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(lit => lit.Token.ValueText)
                .ToArray();
            var interpolatedTexts = root.DescendantNodes().OfType<InterpolatedStringTextSyntax>()
                .Select(t => t.TextToken.ValueText)
                .ToArray();
            var allTextFragments = stringLiterals.Concat(interpolatedTexts).ToArray();

            foreach (var marker in new[]
                     {
                         "PHASE184G_PROFILE_EVIDENCE",
                         "PHASE184G_FOXGLOVE_TARGET_STATUS",
                         "PHASE184G_MULTI_TARGET_STATUS",
                         "PHASE184G_QOS_TARGET_STATUS",
                         "PHASE184G_STREAM_SUBSCRIPTION_STATUS",
                     })
            {
                Assert.True(allTextFragments.Any(t => Regex.IsMatch(t, Regex.Escape(marker), RegexOptions.CultureInvariant)), marker);
            }
            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv.Expression, SyntaxFactory.ParseExpression("Phase184AcceptanceText.FormatTransportIds"))));
            foreach (var key in new[]
                     {
                         "bridgeRuntimeFailures=",
                         "copyFailed=",
                         "staleCallbacks=",
                         "rejectedAfterStop=",
                     })
            {
                Assert.True(allTextFragments.Any(t => Regex.IsMatch(t, Regex.Escape(key), RegexOptions.CultureInvariant)), key);
            }
        }

        private static bool HasIdentifierOrDeclarator(SyntaxNode node, string name)
            => node.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id => string.Equals(id.Identifier.ValueText, name, StringComparison.Ordinal))
               || node.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v => string.Equals(v.Identifier.ValueText, name, StringComparison.Ordinal));
    }
}
