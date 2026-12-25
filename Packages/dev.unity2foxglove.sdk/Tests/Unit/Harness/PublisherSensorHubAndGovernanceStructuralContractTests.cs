// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, XML, and script-binding structural contracts for Phase 163-14, 164-18, 164-21, 163-49, and 126.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class PublisherSensorHubAndGovernanceStructuralContractTests
    {
        private const string ScriptContractTestPath = "Scripts/smoke/ros2/regression_checks/test_gateway_and_governance_script_contracts.py";
        private const string ScriptContractTestModule = "Scripts.smoke.ros2.regression_checks.test_gateway_and_governance_script_contracts";
        private const string ScriptContractTestSha256 = "9d607e35ae86b6d36eb1ca5f70101c4723133ea63ded021dafbdbd3745cdad35";

        private static readonly string[] UnityEditorSymbols = { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" };
        private static readonly string[] UnityPlayerSymbols = { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE_WIN" };

        [Fact]
        public void Phase163_14PublisherAndChannelLifecycleContracts()
        {
            var publisher = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs", UnityEditorSymbols);
            Assert.Contains(publisher.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_publishRateSource"
                    && v.Initializer?.Value.ToString() == "PublisherRateSource.UseManagerDefault"));
            Assert.Contains(publisher.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_publishOnEnable")
                    && f.AttributeLists.SelectMany(al => al.Attributes).Any(a =>
                        a.Name.ToString() == "Tooltip"
                        && a.ArgumentList != null
                        && a.ArgumentList.Arguments.Any(arg =>
                            arg.Expression is LiteralExpressionSyntax lit
                            && lit.IsKind(SyntaxKind.StringLiteralExpression)
                            && lit.Token.ValueText.Contains("When true, this publisher sends data on each scheduled tick", StringComparison.Ordinal))));

            var resolveEncoding = GetMethod(publisher, "ResolvePublisherEncodingFromConfiguration");
            Assert.Contains(resolveEncoding.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "managerDefault"
                    && v.Initializer?.Value is ConditionalExpressionSyntax c
                    && c.Condition.ToString() == "_manager != null"
                    && c.WhenTrue.ToString() == "_manager.DefaultPublisherEncoding"
                    && c.WhenFalse.ToString() == "GlobalEncoding.Json");

            var configuration = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.Configuration.cs", UnityEditorSymbols);
            foreach (var rateMethodName in new[] { "ResolvePublishRateHz", "ResolveCachedPublishRateHz" })
            {
                var rateMethod = GetMethod(configuration, rateMethodName);
                Assert.Contains(rateMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression is GenericNameSyntax g
                        && g.Identifier.ValueText == "FindAnyObjectByType"
                        && g.TypeArgumentList.Arguments.Count == 1
                        && g.TypeArgumentList.Arguments[0].ToString() == "FoxgloveManager"
                        && inv.ArgumentList.Arguments.Count == 0);
                Assert.DoesNotContain(rateMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression is GenericNameSyntax g
                        && g.Identifier.ValueText == "FindFirstObjectByType");
            }

            var publisherFields = new HashSet<string>(
                publisher.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .SelectMany(f => f.Declaration.Variables)
                    .Select(v => v.Identifier.ValueText),
                StringComparer.Ordinal);
            foreach (var warningField in new[]
            {
                "_lastEncodingFallbackWarningKey",
                "_lastEncodingMismatchWarningKey",
                "_lastPublishTopicWarningKey",
                "_lastOrdinaryTransportWarningKey"
            })
            {
                Assert.Contains(warningField, publisherFields);
            }

            var onEnable = GetMethod(publisher, "OnEnable");
            Assert.Contains(onEnable.DescendantTrivia(),
                t => t.ToString().Contains("fresh cadence window", StringComparison.Ordinal));

            var publishOrdinary = publisher.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == "PublishOrdinaryTransport");
            Assert.NotNull(publishOrdinary);
            Assert.Contains(publishOrdinary!.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "_lastOrdinaryTransportWarningKey");
            Assert.Contains(publishOrdinary.DescendantNodes().OfType<InterpolatedStringTextSyntax>(),
                t => t.TextToken.ValueText.Contains("Provider fanout rejected", StringComparison.Ordinal));

            var onDisable = GetMethod(publisher, "OnDisable");
            Assert.True(onDisable.Modifiers.Any(SyntaxKind.ProtectedKeyword));
            Assert.True(onDisable.Modifiers.Any(SyntaxKind.VirtualKeyword));
            Assert.NotNull(onDisable.Body);
            Assert.Empty(onDisable.Body!.Statements);

            var sysInfo = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxgloveSystemInfoPublisher.cs", UnityEditorSymbols);
            Assert.Contains(sysInfo.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                    && f.Declaration.Type.ToString() == "float"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "MaxPublishRateHz"
                        && v.Initializer?.Value.ToString() == "5f"));
            Assert.Contains(sysInfo.DescendantTrivia(),
                t => t.ToString().Contains("dedicated cadence state", StringComparison.Ordinal));

            var sysUpdate = GetMethod(sysInfo, "Update");
            Assert.Contains(sysUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Mathf.Min"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "EffectivePublishRateHz"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "MaxPublishRateHz");

            foreach (var runtimeMethodName in new[] { "Awake", "OnEnable" })
            {
                var method = GetMethod(sysInfo, runtimeMethodName);
                Assert.Contains(method.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "ApplySystemInfoDefaults"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].NameColon?.Name.Identifier.ValueText == "clampSerializedRate"
                        && inv.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            }

            var sysValidate = GetMethod(sysInfo, "OnValidate");
            Assert.Contains(sysValidate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ApplySystemInfoDefaults"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].NameColon?.Name.Identifier.ValueText == "clampSerializedRate"
                    && inv.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.TrueLiteralExpression));

            var applyDefaults = GetMethod(sysInfo, "ApplySystemInfoDefaults");
            Assert.Contains(applyDefaults.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is IdentifierNameSyntax id
                    && id.Identifier.ValueText == "clampSerializedRate"
                    && s.Statement.DescendantNodesAndSelf().OfType<AssignmentExpressionSyntax>().Any(a =>
                        a.Left.ToString() == "_publishRateHz"
                        && a.Right is InvocationExpressionSyntax inv
                        && inv.Expression.ToString() == "Mathf.Min"
                        && inv.ArgumentList.Arguments.Count == 2
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "_publishRateHz"
                        && inv.ArgumentList.Arguments[1].Expression.ToString() == "MaxPublishRateHz"));

            var managerPublishing = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            Assert.Contains(managerPublishing.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "key"
                    && v.Initializer?.Value is TupleExpressionSyntax tuple
                    && tuple.Arguments.Count == 4
                    && tuple.Arguments[0].Expression.ToString() == "topic"
                    && tuple.Arguments[1].Expression.ToString() == "schemaName"
                    && tuple.Arguments[2].Expression.ToString() == "encoding"
                    && IsStringLiteral(tuple.Arguments[3].Expression, string.Empty));
            Assert.Contains(managerPublishing.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left is ElementAccessExpressionSyntax ea
                    && ea.Expression.ToString() == "_channelCache"
                    && ea.ArgumentList.Arguments.Count == 1
                    && ea.ArgumentList.Arguments[0].Expression.ToString() == "key"
                    && a.Right.ToString() == "id");

            var managerProviders = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            var managerPublishOrdinary = GetMethod(managerProviders, "PublishOrdinaryTransport");
            Assert.Contains(managerPublishOrdinary.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "FoxRunTransportPublishRoute"
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "contribution.MessageEncoding")
                    && oc.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "contribution.SchemaEncoding"));

            var managerServer = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var clearSession = GetMethod(managerServer, "ClearPublishingSessionState");
            Assert.Contains(clearSession.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_channelCache.Clear" && inv.ArgumentList.Arguments.Count == 0);

            var managerLifecycle = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            foreach (var lifecycleName in new[] { "OnDisable", "OnDestroy" })
            {
                var lifecycle = GetMethod(managerLifecycle, lifecycleName);
                Assert.Contains(lifecycle.DescendantNodes().OfType<IdentifierNameSyntax>(),
                    id => id.Identifier.ValueText == "EndFoxRunTransportSession");
            }

            AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase163_14Validation.cs");
        }

        [Fact]
        public void Phase164_18SensorOptimizationContracts()
        {
            foreach (var symbols in new[] { UnityEditorSymbols, UnityPlayerSymbols })
            {
                var converter = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/CoordinateConverterFloat3.cs", symbols);
                var rigid = converter.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .FirstOrDefault(m => m.Identifier.ValueText == "RigidWorldToLocal"
                        && m.ParameterList.Parameters.Count == 2
                        && m.ParameterList.Parameters[0].Type?.ToString() == "Vector3"
                        && m.ParameterList.Parameters[1].Type?.ToString() == "Quaternion");
                Assert.NotNull(rigid);
                Assert.True(rigid!.Modifiers.Any(SyntaxKind.PublicKeyword));
                Assert.True(rigid.Modifiers.Any(SyntaxKind.StaticKeyword));
                Assert.Equal("float4x4", rigid.ReturnType.ToString());
                Assert.Contains(rigid.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => v.Identifier.ValueText == "inverseRotation"
                        && v.Initializer?.Value.ToString() == "UnityEngine.Quaternion.Inverse(rotation)");
                Assert.Contains(rigid.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => v.Identifier.ValueText == "inversePosition"
                        && v.Initializer?.Value.ToString() == "inverseRotation * -position");
                Assert.Contains(rigid.DescendantNodes().OfType<ReturnStatementSyntax>(),
                    r => r.Expression is InvocationExpressionSyntax inv
                        && inv.Expression.ToString() == "float4x4.TRS");
                Assert.DoesNotContain(converter.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "math.inverse");

                var buildJob = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarBuildPointsJob.cs", symbols);
                var execute = GetMethod(buildJob, "Execute");
                Assert.Contains(execute.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "output.TimeOffsetSeconds" && a.Right.ToString() == "RayTimeOffsets[index]");
                Assert.Contains(execute.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "output.Ring" && a.Right.ToString() == "RayRings[index]");
            }

            var scheduler = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            var schedulerUsings = new HashSet<string>(
                scheduler.DescendantNodes().OfType<UsingDirectiveSyntax>().Select(u => u.Name?.ToString() ?? string.Empty),
                StringComparer.Ordinal);
            Assert.DoesNotContain("System.Collections.Generic", schedulerUsings);
            Assert.DoesNotContain(scheduler.DescendantNodes().OfType<GenericNameSyntax>(),
                g => g.Identifier.ValueText == "List");
            Assert.DoesNotContain(scheduler.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Expression.ToString() == "_scanCrossings"
                    && ma.Name.Identifier.ValueText == "Clear");
            var schedulePending = GetMethod(scheduler, "SchedulePendingScan");
            Assert.Contains(schedulePending.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CoordinateConverterFloat3.RigidWorldToLocal"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "worldPos"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "worldRot");
            Assert.Contains(scheduler.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "int[]"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_scanCrossings"
                        && v.Initializer?.Value.ToString() == "new int[4]"));
            Assert.Contains(scheduler.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "int"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_scanCrossingCount"));
            Assert.Contains(schedulePending.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_scanCrossingCount" && a.Right.ToString() == "0");
            var ensureCap = schedulePending.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "EnsureScanCrossingCapacity"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "_scanCrossingCount + 1");
            var storeCrossing = schedulePending.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .FirstOrDefault(a => a.Left.ToString() == "_scanCrossings[_scanCrossingCount++]"
                    && a.Right.ToString() == "batchCount");
            Assert.NotNull(ensureCap);
            Assert.NotNull(storeCrossing);
            Assert.True(ensureCap!.Span.End < storeCrossing!.SpanStart,
                "EnsureScanCrossingCapacity must execute before writing _scanCrossings.");

            var lidar = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");
            var startNewScan = GetMethod(lidar, "StartNewScan");
            Assert.Contains(startNewScan.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CoordinateConverterFloat3.RigidWorldToLocal"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "transform.position"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "transform.rotation");

            var pattern = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/SpinningScanPattern.cs");
            var patternFields = new HashSet<string>(
                pattern.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Where(f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                        && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                        && f.Declaration.Type.ToString() == "double[]")
                    .SelectMany(f => f.Declaration.Variables)
                    .Select(v => v.Identifier.ValueText),
                StringComparer.Ordinal);
            foreach (var table in new[] { "_sinAlt", "_cosAlt", "_sinColumnAzm", "_cosColumnAzm" })
                Assert.Contains(table, patternFields);

            var ctor = pattern.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .FirstOrDefault(c => c.Identifier.ValueText == "SpinningScanPattern");
            Assert.NotNull(ctor);
            Assert.Contains(ctor!.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_sinAlt[i]" && a.Right.ToString() == "Math.Sin(_altRad[i])");
            Assert.Contains(ctor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_cosAlt[i]" && a.Right.ToString() == "Math.Cos(_altRad[i])");
            Assert.Contains(ctor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_sinColumnAzm[i]" && a.Right.ToString() == "Math.Sin(columnAzm)");

            var tryGetRay = GetMethod(pattern, "TryGetRay");
            Assert.DoesNotContain(tryGetRay.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && (ma.Expression.ToString() == "Math" || ma.Expression.ToString() == "System.Math")
                    && (ma.Name.Identifier.ValueText == "Sin" || ma.Name.Identifier.ValueText == "Cos"));
            Assert.Contains(tryGetRay.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "sinTotalAzm");
            Assert.Contains(tryGetRay.DescendantNodes().OfType<ElementAccessExpressionSyntax>(),
                e => e.Expression.ToString() == "_cosAlt"
                    && e.ArgumentList.Arguments.Count == 1
                    && e.ArgumentList.Arguments[0].Expression.ToString() == "ring");

            var imu = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            var imuUpdate = GetMethod(imu, "Update");
            var snapshot = imuUpdate.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .FirstOrDefault(v => v.Identifier.ValueText == "nativeFrameHandler"
                    && v.Initializer?.Value.ToString() == "ImuNativeFrameReady");
            var dequeueLoop = imuUpdate.DescendantNodes().OfType<WhileStatementSyntax>()
                .FirstOrDefault(w => w.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "_queue.TryDequeue"));
            Assert.NotNull(snapshot);
            Assert.NotNull(dequeueLoop);
            Assert.True(snapshot!.Span.End < dequeueLoop!.SpanStart,
                "VirtualImu.Update must snapshot ImuNativeFrameReady before the dequeue loop.");

            AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase164_18Validation.cs");
        }

        [Fact]
        public void Phase164_21FoxRunHubOptimizationContracts()
        {
            var trees = ParseCSharpWithDecomposed("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveLogHub.cs");

            var fields = trees.SelectMany(t => t.DescendantNodes().OfType<FieldDeclarationSyntax>()).ToList();
            Assert.Contains(fields, f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                && f.Modifiers.Any(SyntaxKind.StaticKeyword)
                && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                && f.Declaration.Type.ToString() == "object"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "PendingGate"));
            Assert.Contains(fields, f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                && f.Modifiers.Any(SyntaxKind.StaticKeyword)
                && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                && f.Declaration.Type.ToString() == "List<IFoxgloveLogSource>"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "Pending"));
            Assert.Contains(fields, f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                && f.Modifiers.Any(SyntaxKind.StaticKeyword)
                && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                && f.Declaration.Type.ToString() == "HashSet<IFoxgloveLogSource>"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "PendingSet"));

            var register = FindMethod(trees, "RegisterSource");
            Assert.Contains(register.DescendantNodes().OfType<LockStatementSyntax>(),
                lk => lk.Expression.ToString() == "PendingGate"
                    && lk.Statement.DescendantNodes().OfType<IfStatementSyntax>().Any(s =>
                        s.Condition.ToString() == "PendingSet.Add(source)"
                        && s.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                            .Any(inv => inv.Expression.ToString() == "Pending.Add"
                                && inv.ArgumentList.Arguments.Count == 1
                                && inv.ArgumentList.Arguments[0].Expression.ToString() == "source")));

            var unregister = FindMethod(trees, "UnregisterSource");
            Assert.Contains(unregister.DescendantNodes().OfType<LockStatementSyntax>(),
                lk => lk.Expression.ToString() == "PendingGate"
                    && HasInvocation(lk.Statement, "PendingSet.Remove", "source")
                    && HasInvocation(lk.Statement, "Pending.Remove", "source"));

            var reset = FindMethod(trees, "ResetStaticState");
            Assert.Contains(reset.DescendantNodes().OfType<LockStatementSyntax>(),
                lk => lk.Expression.ToString() == "PendingGate"
                    && HasZeroArgInvocation(lk.Statement, "PendingSet.Clear")
                    && HasZeroArgInvocation(lk.Statement, "Pending.Clear"));

            var drain = FindMethod(trees, "DrainPending");
            var drainLock = drain.DescendantNodes().OfType<LockStatementSyntax>()
                .FirstOrDefault(lk => lk.Expression.ToString() == "PendingGate");
            Assert.NotNull(drainLock);
            Assert.Contains(drainLock!.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "copy" && a.Right.ToString() == "Pending.ToArray()");
            Assert.True(HasZeroArgInvocation(drainLock.Statement, "Pending.Clear"));
            Assert.True(HasZeroArgInvocation(drainLock.Statement, "PendingSet.Clear"));
            var drainLoop = drain.DescendantNodes().OfType<ForEachStatementSyntax>()
                .FirstOrDefault(fe => fe.Identifier.ValueText == "source"
                    && fe.Expression.ToString() == "copy"
                    && HasInvocation(fe.Statement, "QueueAdd", "source"));
            Assert.NotNull(drainLoop);
            Assert.True(drainLock.Span.End < drainLoop!.SpanStart,
                "DrainPending must release PendingGate before calling QueueAdd.");

            var sourceStateProps = trees.SelectMany(t => t.DescendantNodes().OfType<PropertyDeclarationSyntax>()).ToList();
            Assert.Contains(sourceStateProps, p => p.Identifier.ValueText == "Topics"
                && p.Type.ToString() == "FoxgloveLogTopicInfo[]"
                && p.AccessorList != null
                && p.AccessorList.Accessors.Count == 1
                && p.AccessorList.Accessors[0].IsKind(SyntaxKind.GetAccessorDeclaration));
            Assert.Contains(sourceStateProps, p => p.Identifier.ValueText == "Timers"
                && p.Type.ToString() == "FixedRatePublishState[]"
                && p.AccessorList != null
                && p.AccessorList.Accessors.Count == 1
                && p.AccessorList.Accessors[0].IsKind(SyntaxKind.GetAccessorDeclaration));

            var addSource = FindMethod(trees, "AddSourceNow");
            Assert.Contains(addSource.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "topics[index]" && a.Right.ToString() == "info");

            var hubUpdate = FindMethod(trees, "Update");
            Assert.Contains(hubUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TryPublishScheduled"
                    && inv.ArgumentList.Arguments.Count == 4
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "state.Topics[index]"
                    && inv.ArgumentList.Arguments[3].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                    && inv.ArgumentList.Arguments[3].Expression.ToString() == "state.Timers[index]");

            var tryPublish = FindMethod(trees, "TryPublishScheduled");
            Assert.DoesNotContain(tryPublish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => (inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "FoxgloveLog_GetTopic")
                    || (inv.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "FoxgloveLog_GetTopic"));
            Assert.Contains(tryPublish.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FoxRunPolicy.Change");
            Assert.Contains(tryPublish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Expression.ToString() == "FixedRatePublishScheduler"
                    && ma.Name.Identifier.ValueText == "ShouldPublish");
            Assert.Contains(tryPublish.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "timer" && a.Right.ToString() == "default");
            Assert.Contains(tryPublish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TryPublish");

            AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase164_21Validation.cs");
        }

        [Fact]
        public void Phase163_49ValidationHardeningContracts()
        {
            var p81 = ParseCSharpWithDecomposed("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase81Validation.cs");
            var p81Invocations = p81.SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>()).ToList();
            Assert.Contains(p81Invocations, inv => inv.Expression.ToString() == "ErrorContains"
                && inv.ArgumentList.Arguments.Count == 3
                && inv.ArgumentList.Arguments[0].Expression.ToString() == "args"
                && inv.ArgumentList.Arguments[1].Expression.ToString() == "5"
                && IsStringLiteral(inv.ArgumentList.Arguments[2].Expression, "even"));
            Assert.Contains(p81Invocations, inv => inv.Expression.ToString() == "ComputeU"
                && inv.ArgumentList.Arguments.Count == 3
                && inv.ArgumentList.Arguments[0].Expression.ToString() == "127"
                && inv.ArgumentList.Arguments[1].Expression.ToString() == "127"
                && inv.ArgumentList.Arguments[2].Expression.ToString() == "127");
            Assert.Contains(p81Invocations, inv => inv.Expression.ToString() == "ComputeV"
                && inv.ArgumentList.Arguments.Count == 3
                && inv.ArgumentList.Arguments[0].Expression.ToString() == "127"
                && inv.ArgumentList.Arguments[1].Expression.ToString() == "127"
                && inv.ArgumentList.Arguments[2].Expression.ToString() == "127");

            var p82 = ParseCSharpWithDecomposed("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase82Validation.cs");
            var p82Literals = p82.SelectMany(t => GetStringLiterals(t)).ToList();
            Assert.Contains(p82Literals, s => s == "Native H.264 produced only ");
            var p82Adds = p82.SelectMany(t => t.DescendantNodes().OfType<BinaryExpressionSyntax>()).ToList();
            Assert.Contains(p82Adds, b => b.IsKind(SyntaxKind.AddExpression)
                && IsStringLiteral(b.Left, "82C-31-")
                && b.Right is InvocationExpressionSyntax inv
                && inv.Expression.ToString() == "count.ToString"
                && inv.ArgumentList.Arguments.Count == 1
                && IsStringLiteral(inv.ArgumentList.Arguments[0].Expression, "D2"));
            Assert.Contains(p82.SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "OrderBy"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression is SimpleLambdaExpressionSyntax lam
                    && lam.Body.ToString() == "field.Name");

            foreach (var phaseFile in new[] { "Phase83Validation.cs", "Phase84Validation.cs" })
            {
                var trees = ParseCSharpWithDecomposed("Packages/dev.unity2foxglove.sdk/Tests/Runtime/" + phaseFile);
                var returns = trees.SelectMany(t => t.DescendantNodes().OfType<ReturnStatementSyntax>()).ToList();
                Assert.DoesNotContain(returns,
                    r => r.Expression != null
                        && (r.Expression.ToString() == "string.Empty"
                            || r.Expression.ToString() == "String.Empty"
                            || IsStringLiteral(r.Expression, string.Empty)));
                var hasSourceHelper = trees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                    .Any(m => m.Identifier.ValueText == "Slice" || m.Identifier.ValueText == "ReadRepoText");
                if (hasSourceHelper)
                {
                    Assert.Contains(trees.SelectMany(t => t.DescendantNodes().OfType<ThrowStatementSyntax>()),
                        th => th.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(l =>
                            l.IsKind(SyntaxKind.StringLiteralExpression)
                            && l.Token.ValueText.Contains("missing source marker", StringComparison.Ordinal)));
                }
            }

            var p86 = ParseCSharpWithDecomposed("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase86Validation.cs");
            var p86Validate = FindMethod(p86, "Validate");
            Assert.True(HasZeroArgInvocation(p86Validate, "VerifyAssetRegistryPathGuard"));
            var p86Guard = FindMethod(p86, "VerifyAssetRegistryPathGuard");
            Assert.Contains(GetStringLiterals(p86Guard), s => s == "FileSystemPathComparison");

            var p91 = ParseCSharpWithDecomposed("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase91Validation.cs");
            Assert.Contains(p91.SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                inv => inv.Expression.ToString() == "PointCloudQoS.ComputePackedStride"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "frame");
            var p91Adds = p91.SelectMany(t => t.DescendantNodes().OfType<BinaryExpressionSyntax>())
                .Where(b => b.IsKind(SyntaxKind.AddExpression))
                .Select(b => FlattenAddOperands(b))
                .ToList();
            Assert.Contains(p91Adds, ops =>
            {
                for (var i = 0; i + 3 < ops.Count; i++)
                {
                    if (ops[i] is LiteralExpressionSyntax expLit
                        && expLit.IsKind(SyntaxKind.StringLiteralExpression)
                        && expLit.Token.ValueText.Contains("expected stride ", StringComparison.Ordinal)
                        && ops[i + 1].ToString() == "expectedStride"
                        && IsStringLiteral(ops[i + 2], ", got ")
                        && ops[i + 3].ToString() == "actualStride")
                    {
                        return true;
                    }
                }
                return false;
            });

            var p94 = ParseCSharpWithDecomposed("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase94Validation.cs");
            var p94Literals = p94.SelectMany(t => GetStringLiterals(t)).ToList();
            Assert.Contains(p94Literals, s => s == "94B-6a: oversized-payload validation stays within a safe allocation threshold");
            Assert.Contains(p94Literals, s => s == "94B-6b: frame writer rejects oversized payloads");

            var p98 = ParseCSharpWithDecomposed("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase98Validation.cs");
            var p98TopicArgs = new HashSet<string>(
                p98.SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>())
                    .Where(inv => inv.Expression.ToString() == "ToSampleTopic"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax l
                        && l.IsKind(SyntaxKind.StringLiteralExpression))
                    .Select(inv => ((LiteralExpressionSyntax)inv.ArgumentList.Arguments[0].Expression).Token.ValueText),
                StringComparer.Ordinal);
            foreach (var schema in new[]
            {
                "foxglove_msgs/msg/IMU",
                "sensor_msgs/msg/PointCloud2",
                "foxglove_msgs/msg/CompressedPointCloud",
                "foxglove_msgs/msg/CameraCalibration"
            })
            {
                Assert.Contains(schema, p98TopicArgs);
            }

            var p99 = ParseCSharpWithDecomposed("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase99Validation.cs");
            var drainMethods = p99.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => m.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "process.WaitForExit"))
                .ToList();
            Assert.Single(drainMethods);
            var drainMethod = drainMethods[0];
            var stdoutVar = drainMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .FirstOrDefault(v => v.Identifier.ValueText == "stdoutTask"
                    && v.Initializer?.Value.ToString() == "process.StandardOutput.ReadToEndAsync()");
            var stderrVar = drainMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .FirstOrDefault(v => v.Identifier.ValueText == "stderrTask"
                    && v.Initializer?.Value.ToString() == "process.StandardError.ReadToEndAsync()");
            var waitCall = drainMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "process.WaitForExit"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "3000");
            Assert.NotNull(stdoutVar);
            Assert.NotNull(stderrVar);
            Assert.NotNull(waitCall);
            Assert.True(stdoutVar!.Span.End < waitCall!.SpanStart);
            Assert.True(stderrVar!.Span.End < waitCall.SpanStart);

            AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase163_49Validation.cs");
        }

        [Fact]
        public void Phase126GovernanceAndRegistryContracts()
        {
            AssertPythonRegressionPinnedAndRegistered(ScriptContractTestPath, ScriptContractTestModule, ScriptContractTestSha256);

            var programTrees = ParseCSharpWithDecomposed("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Program.cs");
            var tryRun = FindMethod(programTrees, "TryRunRegisteredValidation");
            Assert.Contains(tryRun.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "PhaseValidationRegistry.FindAll"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "argList");

            var mainCore = FindMethod(programTrees, "MainCore");
            Assert.Contains(mainCore.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RunTests"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax inner
                    && inner.Expression.ToString() == "argSet.Contains"
                    && inner.ArgumentList.Arguments.Count == 1
                    && IsStringLiteral(inner.ArgumentList.Arguments[0].Expression, "--local-evidence"));
            Assert.Contains(mainCore.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is InvocationExpressionSyntax cond
                    && cond.Expression.ToString() == "argSet.Contains"
                    && cond.ArgumentList.Arguments.Count == 1
                    && IsStringLiteral(cond.ArgumentList.Arguments[0].Expression, "--all-ci-safe")
                    && HasZeroArgInvocation(s.Statement, "RunAllCiSafeValidations"));

            var runAllCiSafe = FindMethod(programTrees, "RunAllCiSafeValidations");
            Assert.Contains(runAllCiSafe.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "PhaseValidationRegistry.CiSafeValidations");

            foreach (var include in new[]
            {
                "Phase126Validation.cs",
                "PhaseValidationRegistry.cs",
                "ValidationEvidence.cs",
                "Phase138BValidation.cs"
            })
            {
                AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", include);
            }

            var p80 = ParseCSharpWithDecomposed("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase80Validation.cs");
            Assert.Contains(p80.SelectMany(t => GetStringLiterals(t)),
                s => s.Contains("Unity2Foxglove/Assets/Experimental/OpenH264", StringComparison.Ordinal));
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

            var invPath = Path.Combine(TestSources.RepoRoot, "Scripts", "release", "regression_inventory.py");
            var invText = File.ReadAllText(invPath, Encoding.UTF8);
            var marker = "\"portable-regression-tooling\": (";
            var start = invText.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(start >= 0);
            var end = invText.IndexOf("),", start, StringComparison.Ordinal);
            Assert.True(end > start);
            Assert.Contains("\"" + moduleName + "\"", invText.Substring(start, end - start), StringComparison.Ordinal);

            var regTestPath = Path.Combine(TestSources.RepoRoot, "Scripts", "release", "regression_checks", "test_regression_inventory.py");
            var regTestText = File.ReadAllText(regTestPath, Encoding.UTF8);
            Assert.Contains("\"" + moduleName + "\"", regTestText, StringComparison.Ordinal);
        }

        private static bool HasInvocation(SyntaxNode root, string target, string singleArg)
            => root.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == target
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == singleArg);

        private static bool HasZeroArgInvocation(SyntaxNode root, string target)
            => root.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == target && inv.ArgumentList.Arguments.Count == 0);

        private static void AssertXmlCompileInclude(string relativePath, string expectedInclude)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var doc = XDocument.Load(fullPath);
            Assert.Contains(doc.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), expectedInclude, StringComparison.Ordinal));
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method!;
        }

        private static MethodDeclarationSyntax FindMethod(IReadOnlyList<SyntaxNode> roots, string name)
        {
            var method = roots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method!;
        }

        private static IEnumerable<string> GetStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText);

        private static List<ExpressionSyntax> FlattenAddOperands(ExpressionSyntax expr)
        {
            var operands = new List<ExpressionSyntax>();
            CollectAddOperands(expr, operands);
            return operands;
        }

        private static void CollectAddOperands(ExpressionSyntax expr, List<ExpressionSyntax> operands)
        {
            if (expr is BinaryExpressionSyntax add && add.IsKind(SyntaxKind.AddExpression))
            {
                CollectAddOperands(add.Left, operands);
                CollectAddOperands(add.Right, operands);
                return;
            }
            operands.Add(expr);
        }

        private static bool IsStringLiteral(ExpressionSyntax expression, string expected)
            => expression is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static SyntaxNode ParseCSharp(string relativePath, string[] preprocessorSymbols = null)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }

        private static List<SyntaxNode> ParseCSharpWithDecomposed(string relativePath, string[] preprocessorSymbols = null)
        {
            var result = new List<SyntaxNode> { ParseCSharp(relativePath, preprocessorSymbols) };
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            if (dir != null)
            {
                var decomposed = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposed))
                {
                    var options = preprocessorSymbols == null
                        ? CSharpParseOptions.Default
                        : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
                    foreach (var file in Directory.GetFiles(decomposed, "*.cs").OrderBy(p => p, StringComparer.Ordinal))
                        result.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(file), options, path: file).GetRoot());
                }
            }
            return result;
        }
    }
}
