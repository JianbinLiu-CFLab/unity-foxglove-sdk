// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Consolidated Sensors contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class SensorTransformContractsTests
    {
        [Fact]
        public void RuntimeHardeningContracts()
        {
            var shellRoot = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeRuntimeShell.cs");
            var tryStart = Assert.Single(shellRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryStart");
            var disabledGuard = Assert.Single(
                tryStart.DescendantNodes().OfType<IfStatementSyntax>(),
                s => SyntaxFactory.AreEquivalent(s.Condition, SyntaxFactory.ParseExpression("!enabled || !autoConnect")));
            Assert.Contains(
                disabledGuard.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_lifecycleState"
                     && a.Right.ToString() == "Ros2BridgeRuntimeLifecycleState.Stopped");
            Assert.Contains(
                disabledGuard.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.TrueLiteralExpression));
            var unavailable = Assert.Single(shellRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "GetUnavailableReason");
            Assert.Contains(
                unavailable.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression is LiteralExpressionSyntax lit
                     && lit.IsKind(SyntaxKind.StringLiteralExpression)
                     && lit.Token.ValueText == "ROS2 Bridge runtime is not ready.");

            var stateRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudPublishState.cs");
            var stateClass = Assert.Single(stateRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "PointCloudPublishState");
            AssertField(stateClass, "_hasPreparedPublishDemand", "bool", isPrivate: true, isStatic: false, isReadOnly: false);
            var setPrepared = Assert.Single(stateClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "SetPreparedDemand");
            Assert.Contains(
                setPrepared.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_hasPreparedPublishDemand"
                     && a.Right is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.TrueLiteralExpression));
            var clearPrepared = Assert.Single(stateClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ClearPreparedDemand");
            Assert.Contains(
                clearPrepared.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_hasPreparedPublishDemand"
                     && a.Right is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.FalseLiteralExpression));

            var camRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var camOnDisable = Assert.Single(camRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDisable");
            var camOnDestroy = Assert.Single(camRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDestroy");
            Assert.Contains(
                camOnDisable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "StopVideoSidecar" && i.ArgumentList.Arguments.Count == 0);
            Assert.Contains(
                camOnDestroy.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "StopVideoSidecar" && i.ArgumentList.Arguments.Count == 0);

            var camVideoRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");
            var stopVideo = Assert.Single(camVideoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "StopVideoSidecar");
            Assert.Contains(
                stopVideo.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                c => c.Expression.ToString() == "_videoPublishPipeline"
                     && c.WhenNotNull is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == ".StopVideoSidecar"
                     && inv.ArgumentList.Arguments.Count == 1
                     && inv.ArgumentList.Arguments[0].ToString() == "DrainEncodedAccessUnits");

            var hubRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.cs");
            var hubClass = Assert.Single(hubRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "FoxgloveLogHub");
            AssertConstFloatField(hubClass, "ManagerSearchIntervalSeconds");
            AssertConstFloatField(hubClass, "ScanIntervalSeconds");

            var frameRoot = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeFrame.cs");
            var frameClass = Assert.Single(frameRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Ros2BridgeFrame");
            AssertField(frameClass, "_payload", "byte[]", isPrivate: true, isStatic: false, isReadOnly: true);
            AssertField(frameClass, "_payloadOffset", "int", isPrivate: true, isStatic: false, isReadOnly: true);
            AssertField(frameClass, "_payloadLength", "int", isPrivate: true, isStatic: false, isReadOnly: true);
            Assert.Contains(
                frameClass.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_payload"
                     && a.Right is ConditionalExpressionSyntax cond
                     && cond.Condition.ToString() == "clonePayload"
                     && cond.WhenTrue.ToString() == "(byte[])payload.Clone()"
                     && cond.WhenFalse.ToString() == "payload");
            var createOwned = Assert.Single(frameClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CreateOwned");
            Assert.True(HasModifier(createOwned.Modifiers, SyntaxKind.InternalKeyword));
            Assert.True(HasModifier(createOwned.Modifiers, SyntaxKind.StaticKeyword));
            Assert.Equal("Ros2BridgeFrame", createOwned.ReturnType.ToString());
            Assert.Contains(
                createOwned.DescendantNodes().OfType<ArgumentSyntax>(),
                arg => arg.NameColon?.Name.Identifier.ValueText == "clonePayload"
                       && arg.Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.FalseLiteralExpression));
            var payloadMemory = Assert.Single(frameClass.Members.OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "PayloadMemory");
            Assert.True(HasModifier(payloadMemory.Modifiers, SyntaxKind.PublicKeyword));
            Assert.Equal("ReadOnlyMemory<byte>", payloadMemory.Type.ToString());
            var payloadProp = Assert.Single(frameClass.Members.OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "Payload");
            Assert.True(HasModifier(payloadProp.Modifiers, SyntaxKind.PublicKeyword));
            Assert.Equal("byte[]", payloadProp.Type.ToString());
            Assert.Equal("PayloadMemory.ToArray()", payloadProp.ExpressionBody?.Expression.ToString());

            var writerRoot = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeFrameWriter.cs");
            var measure = Assert.Single(writerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Measure");
            Assert.Contains(
                measure.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "frame" && ma.Name.Identifier.ValueText == "PayloadLength");
            var writeStream = Assert.Single(
                writerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Write" && m.ParameterList.Parameters.Count == 3);
            Assert.Contains(
                writeStream.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "frame.WritePayloadTo"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "destination");
        }

        private static SyntaxNode ParseCSharp(string relativePath)
        {
            var fullPath = Path.Combine(LocateRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetRoot();
        }

        private static void AssertField(ClassDeclarationSyntax cls, string name, string type, bool isPrivate, bool isStatic, bool isReadOnly)
        {
            var field = Assert.Single(
                cls.Members.OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));
            Assert.Equal(type, field.Declaration.Type.ToString());
            Assert.Equal(isPrivate, HasModifier(field.Modifiers, SyntaxKind.PrivateKeyword));
            Assert.Equal(isStatic, HasModifier(field.Modifiers, SyntaxKind.StaticKeyword));
            Assert.Equal(isReadOnly, HasModifier(field.Modifiers, SyntaxKind.ReadOnlyKeyword));
        }

        private static void AssertConstFloatField(ClassDeclarationSyntax cls, string name)
        {
            var field = Assert.Single(
                cls.Members.OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));
            Assert.Equal("float", field.Declaration.Type.ToString());
            Assert.True(HasModifier(field.Modifiers, SyntaxKind.PrivateKeyword));
            Assert.True(HasModifier(field.Modifiers, SyntaxKind.ConstKeyword));
        }

        private static bool HasModifier(SyntaxTokenList modifiers, SyntaxKind kind)
            => modifiers.Any(m => m.IsKind(kind));

        private static string LocateRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Scripts", "architecture", "structure_guards.py"))
                    && Directory.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove")))
                {
                    return dir;
                }
                var parent = Directory.GetParent(dir);
                if (parent == null)
                    break;
                dir = parent.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
