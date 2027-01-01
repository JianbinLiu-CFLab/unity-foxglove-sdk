// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST structural contracts for Phase 134-23 sample script import boundaries.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    public sealed class SampleImportIsolationTests
    {
        private const string ScriptContractTestPath = "Scripts/smoke/ros2/regression_checks/test_sample_script_contracts.py";
        private const string ScriptContractTestModule = "Scripts.smoke.ros2.regression_checks.test_sample_script_contracts";
        private const string ScriptContractTestSha256 = "510bbacb82f057896e47e557722578fd62e1c68be51e2cb23b63329d4408ace8";
        private const string ScriptContractAstHelperPath = "Scripts/smoke/ros2/regression_checks/_script_contract_ast.py";
        private const string ScriptContractAstHelperSha256 = "31a812e38993a07225b3092eab174b052badea9bc07fa5fccd2bb8943676d9ab";
        private const string FullDemoScripts = "Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/Scripts";
        private const string BridgeSampleScripts = "Packages/ros2/dev.terun.ros2.bridge/Samples~/Ros2BridgeSample/Scripts";

        [Fact]
        public void SampleScriptBoundaryContracts()
        {
            var demoRoot = ParseCSharp(FullDemoScripts + "/FoxgloveDemoSetup.cs");
            var demoClass = Assert.Single(demoRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "FoxgloveDemoSetup");
            Assert.True(demoClass.Modifiers.Any(SyntaxKind.PartialKeyword));

            Assert.NotNull(GetMethod(demoClass, "OnDestroy"));
            AssertInvokedMethod(GetMethod(demoClass, "OnDestroy"), "ClearRuntimeWiring");
            AssertInvokedMethod(GetMethod(demoClass, "OnDisable"), "ClearRuntimeWiring");

            var initMethod = GetMethod(demoClass, "TryInitializeDemo");
            AssertFieldExists(demoClass, "_initialized");
            Assert.Contains(demoClass.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is PrefixUnaryExpressionSyntax u
                     && u.IsKind(SyntaxKind.LogicalNotExpression)
                     && u.Operand is InvocationExpressionSyntax inv
                     && IsInvokedMethodName(inv.Expression, "TryInitializeDemo"));
            Assert.Contains(initMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "ownership" && v.Initializer?.Value is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "DemoWiringOwnership");
            Assert.Contains(initMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "committed" && v.Initializer?.Value.IsKind(SyntaxKind.FalseLiteralExpression) == true);
            Assert.Contains(initMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ownership.Add"
                     && i.ArgumentList.Arguments.Single().Expression is InvocationExpressionSyntax inner
                     && inner.Expression.ToString() == "rt.Parameters.RegisterOwned");
            Assert.Contains(initMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                     && a.Left.ToString() == "manager.OnClientMessage"
                     && a.Right.ToString() == "OnClientMessageReceived");
            AssertOwnedEventUnsubscribe(initMethod, "manager.OnClientMessage", "OnClientMessageReceived");
            AssertOwnedEventUnsubscribe(initMethod, "rt.Parameters.OnParameterChanged", "parameterChangedHandler");

            var clearMethod = GetMethod(demoClass, "ClearRuntimeWiring");
            Assert.Contains(clearMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "ownership" && v.Initializer?.Value.ToString() == "_wiringOwnership");
            Assert.Contains(clearMethod.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                c => c.Expression.ToString() == "ownership" && c.WhenNotNull.ToString() == ".Dispose()");

            var paramChanged = GetMethod(demoClass, "OnParameterChangedForRuntime");
            Assert.Contains(GetMethod(demoClass, "Start").DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.ToString() == "SynchronizationContext.Current");
            Assert.Contains(paramChanged.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_unityContext.Post");

            var syncScale = GetMethod(demoClass, "SyncScaleToParameter");
            Assert.Contains(syncScale.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Mathf.Clamp"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "s"
                     && i.ArgumentList.Arguments[1].ToString() == "ScaleMinimum"
                     && i.ArgumentList.Arguments[2].ToString() == "ScaleMaximum");
            Assert.Contains(syncScale.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "float.IsNaN");
            Assert.Contains(syncScale.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "float.IsInfinity");

            AssertFieldExists(demoClass, "ClientPayloadPreviewBytes");
            Assert.NotNull(GetMethod(demoClass, "FormatPayloadPreview"));
            var onClientMsg = GetMethod(demoClass, "OnClientMessageReceived");
            Assert.Contains(onClientMsg.DescendantNodes().OfType<InterpolationSyntax>(),
                interp => interp.ToString() == "{payload.Length}");
            Assert.Contains(onClientMsg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "FormatPayloadPreview")
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression.ToString() == "payload");
            Assert.DoesNotContain(demoClass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression is MemberAccessExpressionSyntax ma
                     && ma.Name.Identifier.ValueText == "GetString"
                     && ma.Expression is MemberAccessExpressionSyntax inner
                     && inner.Name.Identifier.ValueText == "UTF8");
            var strictUtf8 = GetField(demoClass, "StrictUtf8");
            Assert.True(strictUtf8.Modifiers.Any(SyntaxKind.PrivateKeyword)
                        && strictUtf8.Modifiers.Any(SyntaxKind.StaticKeyword)
                        && strictUtf8.Modifiers.Any(SyntaxKind.ReadOnlyKeyword));
            Assert.Equal("new UTF8Encoding(false, true)", strictUtf8.Declaration.Variables.Single().Initializer?.Value.ToString());

            var resetPose = GetMethod(demoClass, "ResetPose");
            Assert.Equal("ResetPoseResponse", resetPose.ReturnType.ToString());
            Assert.Equal("ResetPoseRequest", resetPose.ParameterList.Parameters.Single().Type?.ToString());
            Assert.Contains(resetPose.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "ResetPoseResponse"
                      && oc.Initializer != null
                      && oc.Initializer.Expressions.OfType<AssignmentExpressionSyntax>().Any(a => a.Left.ToString() == "status" && a.Right.ToString() == "\"error\"")
                      && oc.Initializer.Expressions.OfType<AssignmentExpressionSyntax>().Any(a => a.Left.ToString() == "reason" && a.Right.ToString() == "\"cube not found\""));

            var warnScale = GetMethod(demoClass, "WarnInvalidScaleOnce");
            Assert.Contains(warnScale.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogWarning"
                     && i.ArgumentList.Arguments.Single().DescendantNodes().OfType<LiteralExpressionSyntax>().Any(
                         l => l.IsKind(SyntaxKind.StringLiteralExpression)
                              && l.Token.ValueText.StartsWith("[FoxgloveDemo] Ignoring invalid /cube/scale parameter", StringComparison.Ordinal)));
            AssertFieldExists(demoClass, "_cube");

            var pcRoot = ParseCSharp(BridgeSampleScripts + "/Ros2BridgeSamplePointCloud.cs");
            var pcClass = Assert.Single(pcRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Ros2BridgeSamplePointCloud");
            var countField = GetField(pcClass, "_pointCount");
            Assert.Equal("96", countField.Declaration.Variables.Single().Initializer?.Value.ToString());
            Assert.Contains(countField.AttributeLists.SelectMany(l => l.Attributes), a => a.Name.ToString() == "Min" && a.ArgumentList?.Arguments.Single().ToString() == "8");
            Assert.Contains(GetMethod(pcClass, "Awake").DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_points" && a.Right.ToString() == "new Transform[_pointCount]");
            Assert.DoesNotContain(GetMethod(pcClass, "Update").DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "GameObject"
                      || oc.Type.ToString().EndsWith(".GameObject", StringComparison.Ordinal));

            var mouseInputSys = ParseCSharp(FullDemoScripts + "/MouseDragCube.cs", "ENABLE_INPUT_SYSTEM");
            var mouseLegacy = ParseCSharp(FullDemoScripts + "/MouseDragCube.cs", "ENABLE_LEGACY_INPUT_MANAGER");
            Assert.Contains(mouseInputSys.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "Mouse");
            Assert.Contains(mouseLegacy.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "Input");
            var mouseClass = Assert.Single(mouseInputSys.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "MouseDragCube");
            Assert.NotNull(GetMethod(mouseClass, "TryReadMouse"));
            AssertFieldExists(mouseClass, "_camera");
            Assert.Contains(GetMethod(mouseClass, "Awake").DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_camera" && a.Right.ToString() == "Camera.main");
            Assert.Contains(GetMethod(mouseClass, "Update").DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "cam" && v.Initializer?.Value.ToString() == "_camera");

            var mgrServices = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Services.cs");
            var handlerMethod = Assert.Single(mgrServices.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "RegisterService"
                     && m.ParameterList.Parameters.Any(p => p.Identifier.ValueText == "handler"
                                                            && p.Type?.ToString() == "System.Func<Newtonsoft.Json.Linq.JToken, Newtonsoft.Json.Linq.JToken>"));
            Assert.Contains(handlerMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression is MemberBindingExpressionSyntax mb && mb.Name.Identifier.ValueText == "RegisterService"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "descriptor"
                     && i.ArgumentList.Arguments[1].ToString() == "handler");

            var testLogRoot = ParseCSharp(FullDemoScripts + "/TestLog.cs");
            var testLogClass = Assert.Single(testLogRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "TestLog");
            Assert.Contains(GetMethod(testLogClass, "Update").DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_health" && a.Right.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma => ma.ToString() == "Mathf.Sin"));
            var pos2 = GetField(testLogClass, "_position2");
            Assert.True(pos2.Modifiers.Any(SyntaxKind.PrivateKeyword) && pos2.Declaration.Type.ToString() == "Vector3");

            var triggerRoot = ParseCSharp(FullDemoScripts + "/TerunTriggerTelemetrySmoke.cs");
            var triggerClass = Assert.Single(triggerRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "TerunTriggerTelemetrySmoke");
            var fixedCounter = GetField(triggerClass, "fixedCounter");
            Assert.True(fixedCounter.Modifiers.Any(SyntaxKind.PublicKeyword) && fixedCounter.Declaration.Type.ToString() == "long");
            var logTrigger = GetMethod(triggerClass, "LogTriggerResult");
            Assert.True(logTrigger.Modifiers.Any(SyntaxKind.PrivateKeyword) && logTrigger.Modifiers.Any(SyntaxKind.StaticKeyword));
            var condArgs = logTrigger.AttributeLists.SelectMany(l => l.Attributes)
                .Where(a => a.Name.ToString() == "System.Diagnostics.Conditional")
                .Select(a => Assert.IsType<LiteralExpressionSyntax>(a.ArgumentList?.Arguments.Single().Expression).Token.ValueText)
                .ToArray();
            Assert.Contains("UNITY_EDITOR", condArgs);
            Assert.Contains("DEVELOPMENT_BUILD", condArgs);
            Assert.DoesNotContain(
                triggerClass.Members.OfType<MethodDeclarationSyntax>()
                    .Where(m => m.Identifier.ValueText != "LogTriggerResult")
                    .SelectMany(m => m.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                i => i.Expression.ToString() == "Debug.Log"
                     || i.Expression.ToString() == "UnityEngine.Debug.Log");

            AssertPythonRegressionPinnedAndRegistered(ScriptContractTestPath, ScriptContractTestModule, ScriptContractTestSha256);
            AssertPythonRegressionPinnedAndRegistered(ScriptContractAstHelperPath, null, ScriptContractAstHelperSha256);
        }

        private static void AssertPythonRegressionPinnedAndRegistered(string relativePath, string moduleName, string expectedLfSha256)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing pinned Python regression test: " + relativePath);
            var raw = File.ReadAllBytes(fullPath);
            var normalized = new List<byte>(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n')
                    continue;
                normalized.Add(raw[i]);
            }
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized.ToArray())).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(expectedLfSha256, actual);

            if (moduleName == null)
                return;

            var invPath = Path.Combine(TestSources.RepoRoot, "Scripts", "release", "regression_inventory.py");
            Assert.True(File.Exists(invPath), "Missing regression inventory file.");
            var inPortableLane = false;
            var registered = false;
            var expectedEntry = "\"" + moduleName + "\",";
            foreach (var rawLine in File.ReadAllLines(invPath))
            {
                var trimmed = rawLine.Trim();
                if (trimmed == "\"portable-regression-tooling\": (")
                {
                    inPortableLane = true;
                    continue;
                }
                if (!inPortableLane)
                    continue;
                if (trimmed == "),")
                    break;
                if (trimmed == expectedEntry)
                    registered = true;
            }
            Assert.True(registered, $"Module {moduleName} must remain registered in portable-regression-tooling lane.");
        }

        private static CompilationUnitSyntax ParseCSharp(string relativePath, params string[] symbols)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected C# file: " + relativePath);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), new CSharpParseOptions(preprocessorSymbols: symbols)).GetCompilationUnitRoot();
        }

        private static MethodDeclarationSyntax GetMethod(ClassDeclarationSyntax cls, string name)
            => Assert.Single(cls.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static FieldDeclarationSyntax GetField(ClassDeclarationSyntax cls, string name)
            => Assert.Single(cls.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

        private static void AssertFieldExists(ClassDeclarationSyntax cls, string name)
            => _ = GetField(cls, name);

        private static void AssertOwnedEventUnsubscribe(MethodDeclarationSyntax method, string eventMember, string handler)
            => Assert.Contains(method.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ownership.Add"
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression is ParenthesizedLambdaExpressionSyntax lambda
                       && lambda.ParameterList.Parameters.Count == 0
                       && lambda.ExpressionBody is AssignmentExpressionSyntax assign
                       && assign.IsKind(SyntaxKind.SubtractAssignmentExpression)
                       && assign.Left.ToString() == eventMember
                       && assign.Right.ToString() == handler);

        private static void AssertInvokedMethod(SyntaxNode root, string methodName)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, methodName));

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };
    }
}
