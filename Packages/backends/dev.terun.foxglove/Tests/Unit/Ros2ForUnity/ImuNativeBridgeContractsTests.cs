// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Domain", "Ros2ForUnity")]
    public sealed class ImuNativeBridgeContractsTests
    {
        [Fact]
        public void ImuNativeBridgeDiscoveryAndBindingContracts()
        {
            var bridgeRoot = ParseSensorContractCSharp("Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityImuNativeBridge.cs");
            var refresh = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "RefreshBindings");
            Assert.Contains(refresh.DescendantNodes().OfType<GenericNameSyntax>(),
                g => g.Identifier.ValueText == "FindObjectsByType" && g.TypeArgumentList.Arguments.Any(a => a.ToString() == "VirtualImu"));
            Assert.Contains(refresh.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "binding.Subscribe");

            // Subscribe attaches handler with +=; Dispose detaches with -=.
            var subscribe = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Subscribe");
            Assert.Contains(subscribe.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                     && a.Left.ToString() == "_source.ImuNativeFrameReady"
                     && a.Right.ToString() == "OnFrameReady");
            var dispose = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Dispose");
            Assert.Contains(dispose.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                     && a.Left.ToString() == "_source.ImuNativeFrameReady"
                     && a.Right.ToString() == "OnFrameReady");

            // TryEnsurePublisher creates IPublisher<sensor_msgs.msg.Imu> on Topic and assigns _publisher.
            var tryEnsure = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryEnsurePublisher");
            Assert.Contains(tryEnsure.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                     && a.Left.ToString() == "_publisher"
                     && a.Right is InvocationExpressionSyntax inv
                     && inv.Expression is MemberAccessExpressionSyntax ma
                     && ma.Expression.ToString() == "_node"
                     && ma.Name is GenericNameSyntax gn
                     && gn.Identifier.ValueText == "CreatePublisher"
                     && gn.TypeArgumentList.Arguments.Count == 1
                     && gn.TypeArgumentList.Arguments[0].ToString() == "sensor_msgs.msg.Imu"
                     && inv.ArgumentList.Arguments.Count == 1
                     && inv.ArgumentList.Arguments[0].ToString() == "Topic");

            // Update and OnFrameReady both exit early when !Ros2NativeOutputPolicy.Enabled.
            var update = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Update");
            var updatePolicyIf = update.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(ifs => HasNegatedRos2OutputPolicyCheck(ifs.Condition));
            Assert.NotNull(updatePolicyIf);
            Assert.Contains(updatePolicyIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => SensorContractInvokedName(i) == "ClearBindings");
            Assert.Contains(updatePolicyIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(), _ => true);

            var onFrameReady = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnFrameReady");
            var framePolicyIf = onFrameReady.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(ifs => HasNegatedRos2OutputPolicyCheck(ifs.Condition));
            Assert.NotNull(framePolicyIf);
            Assert.Contains(framePolicyIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(), _ => true);
            var publishCall = Assert.Single(onFrameReady.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_publisher.Publish");
            Assert.True(framePolicyIf.Span.End <= publishCall.SpanStart, "OnFrameReady must gate publishing on Ros2NativeOutputPolicy.Enabled.");

            var asmdefJson = JObject.Parse(ReadSensorContractRepoFile("Packages/ros2/dev.terun.ros2.native/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef"));
            var references = Assert.IsType<JArray>(asmdefJson["references"]).Select(token => token.Value<string>()).ToArray();
            Assert.Single(references, item => string.Equals(item, "Unity.FoxgloveSDK.Sensors", StringComparison.Ordinal));
        }

        private static CompilationUnitSyntax ParseSensorContractCSharp(string relativePath)
        {
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN"
            });
            return CSharpSyntaxTree.ParseText(ReadSensorContractRepoFile(relativePath), options).GetCompilationUnitRoot();
        }

        private static string ReadSensorContractRepoFile(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            return File.ReadAllText(fullPath);
        }

        private static string[] SensorContractStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();

        private static string SensorContractInvokedName(InvocationExpressionSyntax call)
        {
            return call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
        }

        private static bool HasNegatedRos2OutputPolicyCheck(ExpressionSyntax condition)
            => condition.DescendantNodesAndSelf().OfType<PrefixUnaryExpressionSyntax>()
                .Any(u => u.IsKind(SyntaxKind.LogicalNotExpression)
                          && u.Operand.ToString() == "Ros2NativeOutputPolicy.Enabled");
    }
}
