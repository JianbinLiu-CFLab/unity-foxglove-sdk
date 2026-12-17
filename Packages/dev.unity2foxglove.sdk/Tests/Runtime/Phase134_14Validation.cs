// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-14 regression coverage for native Draco point-cloud input bounds.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Foxglove.Schemas;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Regression checks for Phase 134-14 Draco input budget and point-cloud publisher
    /// behavior.
    /// </summary>
    public static class Phase134_14Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-14: PointCloud LaserScan Draco Path ===");
            _passed = 0;

            NativeDracoInputBudgetMatchesPackedDataBoundary();
            NativeDracoBudgetRejectsOversizedScratchBeforeAllocation();
            NativeDracoTryEncodeChecksBudgetBeforeScratchAllocation();
            PointCloudBuildersAvoidUnnecessaryDualPayloads();
            LaserScanBuildersRejectMissingRangesAndAcceptFlexibleAngles();
            PointCloudProfilesFallbackForUnknownModes();
            LegacyCompressedPointCloudPublisherIsMarkedObsolete();
            DracoSidecarDiagnosticsUseVolatileAndTotalDeadline();
            NativeDracoOutputBufferUsesArrayPool();
            PointCloudPublisherQueuesDracoEncodingOffMainThread();
            LaserScanPublisherExposesProgrammaticPublishPath();

            Console.WriteLine($"Phase 134-14: {_passed} checks passed.");
        }

        private static void NativeDracoInputBudgetMatchesPackedDataBoundary()
        {
            Check(DracoPointCloudNativeEncoder.MaxInputBytes == PointCloudPackedDataBuilder.MaxPackedDataBytes,
                "134-14A-1: native Draco input budget matches packed point-cloud data budget");
            Check(DracoPointCloudNativeEncoder.XyzBytesPerPoint == 12,
                "134-14A-2: native Draco XYZ scratch budget uses 12 bytes per point");
            Check(DracoPointCloudNativeEncoder.MaxInputPoints
                  == PointCloudPackedDataBuilder.MaxPackedDataBytes / DracoPointCloudNativeEncoder.XyzBytesPerPoint,
                "134-14A-3: native Draco max point count derives from byte budget");
        }

        private static void NativeDracoBudgetRejectsOversizedScratchBeforeAllocation()
        {
            Check(DracoPointCloudNativeEncoder.ValidateInputBudget(1, out var smallError)
                  && string.IsNullOrEmpty(smallError),
                "134-14B-1: native Draco accepts small input budgets");

            var oversizedPointCount = DracoPointCloudNativeEncoder.MaxInputPoints + 1;
            Check(!DracoPointCloudNativeEncoder.ValidateInputBudget(oversizedPointCount, out var error)
                  && HasExactFragment(error, PointCloudPackedDataBuilder.MaxPackedDataBytes.ToString())
                  && HasExactFragment(error, ((long)oversizedPointCount * DracoPointCloudNativeEncoder.XyzBytesPerPoint).ToString()),
                "134-14B-2: native Draco rejects oversized input budgets with byte details");
        }

        private static void NativeDracoTryEncodeChecksBudgetBeforeScratchAllocation()
        {
            var source = File.ReadAllText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/PointCloud/DracoPointCloudNativeEncoder.cs");
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var tryEncode = root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m =>
                    string.Equals(m.Identifier.ValueText, "TryEncode", StringComparison.Ordinal)
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword)));
            var tryEncodeIndex = tryEncode != null ? tryEncode.SpanStart : -1;
            var validateIndex = -1;
            var buildIndex = int.MaxValue;
            if (tryEncodeIndex >= 0)
            {
                var invocations = tryEncode.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
                var validateCalls = invocations
                    .Where(inv => IsCallNamed(inv, "ValidateInputBudget") && inv.ArgumentList.Arguments.Count > 0)
                    .Select(inv => inv.SpanStart)
                    .ToArray();
                var buildCalls = invocations
                    .Where(inv =>
                        SyntaxFactory.AreEquivalent(inv.Expression, SyntaxFactory.ParseExpression("ArrayPool<float>.Shared.Rent"))
                        || IsCallNamed(inv, "FillXyzArray"))
                    .Select(inv => inv.SpanStart)
                    .ToArray();
                validateIndex = validateCalls.Length > 0 ? validateCalls.Max() : -1;
                buildIndex = buildCalls.Length > 0 ? buildCalls.Min() : int.MaxValue;
            }

            Check(tryEncodeIndex >= 0 && validateIndex >= 0 && buildIndex != int.MaxValue && buildIndex > validateIndex,
                "134-14C-1: TryEncode validates input budget before allocating XYZ scratch");
            Check(HasEquivalentExpression(root, "PointCloudPackedDataBuilder.MaxPackedDataBytes"),
                "134-14C-2: native Draco source reuses packed point-cloud byte boundary");
        }

        private static void PointCloudBuildersAvoidUnnecessaryDualPayloads()
        {
            var source = File.ReadAllText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Builders/PointCloudMessageBuilder.cs");
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var invocations = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            var hasBuildPooled = invocations.Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("PointCloudPackedDataBuilder.BuildPooled(frame, layout)")));
            var hasCreateJson = invocations.Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("CreateJson(frame, packed)")));
            var hasCreateProtobuf = invocations.Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("CreateProtobuf(frame, packed)")));
            var hasRecycle = invocations.Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("packed.RecycleData()")));
            var hasBuildJson = HasEquivalentExpression(root, "Build(frame).Json");
            var hasBuildProtobuf = HasEquivalentExpression(root, "Build(frame).Protobuf");

            Check(hasBuildPooled && hasCreateJson && hasRecycle,
                "134-14D-1: CreateJson builds and recycles only the packed data needed for JSON output");
            Check(hasCreateProtobuf && hasRecycle,
                "134-14D-2: CreateProtobuf builds and recycles only the packed data needed for protobuf output");
            Check(!hasBuildJson,
                "134-14D-3: CreateJson no longer constructs the full point-cloud result");
            Check(!hasBuildProtobuf,
                "134-14D-4: CreateProtobuf no longer constructs the full point-cloud result");

            var packedSource = File.ReadAllText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");
            Check(HasExactFragment(packedSource, "owned by this value")
                && HasExactFragment(packedSource, "Treat as read-only")
                && HasExactFragment(packedSource, "clone it first"),
                "134-14D-5: packed point-cloud byte ownership is documented");
            Check(HasExactFragment(source, "already copied these bytes")
                && HasExactFragment(source, "not affected by later mutation"),
                "134-14D-6: point-cloud build result byte ownership is documented");
        }

        private static void LaserScanBuildersRejectMissingRangesAndAcceptFlexibleAngles()
        {
            CheckThrows<ArgumentNullException>(
                () => LaserScanMessageBuilder.CreateJson(1UL, "laser", 0.0, 1.0, null),
                "134-14E-1: protobuf LaserScan JSON builder rejects null ranges");
            CheckThrows<ArgumentNullException>(
                () => LaserScanMessageBuilder.SerializeProtobuf(1UL, "laser", 0.0, 1.0, null),
                "134-14E-2: protobuf LaserScan serializer rejects null ranges");
            CheckThrows<ArgumentNullException>(
                () => Ros2CdrLaserScanBuilder.Serialize(1UL, "laser", 0.0, 1.0, null),
                "134-14E-3: ROS2 CDR LaserScan builder rejects null ranges");

            CheckThrows<ArgumentOutOfRangeException>(
                () => LaserScanMessageBuilder.CreateJson(1UL, "laser", double.NaN, 1.0, new[] { 1.0 }),
                "134-14E-4: protobuf LaserScan builder rejects NaN start angles");
            CheckThrows<ArgumentOutOfRangeException>(
                () => Ros2CdrLaserScanBuilder.Serialize(1UL, "laser", 0.0, double.PositiveInfinity, new[] { 1.0 }),
                "134-14E-5: ROS2 CDR LaserScan builder rejects infinite end angles");

            var scan = LaserScanMessageBuilder.CreateJson(1UL, "laser", 0.0, 1.0, new[] { 1.0 }, null);
            Check(scan.Intensities.Count == 0,
                "134-14E-6: LaserScan null intensities remain a valid empty list");
            Check(LaserScanMessageBuilder.CreateJson(1UL, "laser", 0.0, 0.0, new[] { 1.0 }).Ranges.Count == 1,
                "134-14E-7: protobuf LaserScan builder accepts single-beam equal angles");
            Check(Ros2CdrLaserScanBuilder.Serialize(1UL, "laser", 1.0, -1.0, new[] { 1.0 }).Length > 0,
                "134-14E-8: ROS2 CDR LaserScan builder accepts reverse or wrapped angle ranges");
        }

        private static void PointCloudProfilesFallbackForUnknownModes()
        {
            CheckThrows<ArgumentOutOfRangeException>(
                () => PointCloudOutputProfile.ForMode((PointCloudOutputMode)999),
                "134-14F-1: unknown serialized point-cloud output modes fail closed instead of falling back to Raw");
        }

        private static void LegacyCompressedPointCloudPublisherIsMarkedObsolete()
        {
            var source = File.ReadAllText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedPointCloudPublisher.cs");
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var hasObsolete = root.DescendantNodes().OfType<AttributeSyntax>().Any(attr =>
                string.Equals(attr.Name.ToString(), "Obsolete", StringComparison.Ordinal)
                && attr.ArgumentList != null
                && attr.ArgumentList.Arguments.Count == 2
                && attr.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax msg
                && string.Equals(msg.Token.ValueText, "Use FoxglovePointCloudPublisher with PointCloudOutputMode.Draco.", StringComparison.Ordinal)
                && attr.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.FalseLiteralExpression));

            Check(hasObsolete,
                "134-14G-1: legacy compressed point-cloud publisher is explicitly obsolete");
            Check(HasExactFragment(source, "Prefer <see cref=\"FoxglovePointCloudPublisher\"/> with Point Cloud Output Mode set to Draco"),
                "134-14G-2: obsolete message points users to the unified Draco mode");
        }

        private static void DracoSidecarDiagnosticsUseVolatileAndTotalDeadline()
        {
            var source = File.ReadAllText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/PointCloud/DracoPointCloudEncoderSidecar.cs");
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var invocations = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();

            Check(invocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("Volatile.Read(ref _lastDiagnosticLine)")))
                  && invocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("Volatile.Read(ref _lastError)"))),
                "134-14H-1: Draco sidecar diagnostics use volatile reads");
            Check(invocations.Any(inv =>
                      SyntaxFactory.AreEquivalent(inv.Expression, SyntaxFactory.ParseExpression("Volatile.Write"))
                      && inv.ArgumentList.Arguments.Count >= 1
                      && inv.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                      && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("_lastDiagnosticLine")))
                  && invocations.Any(inv =>
                      SyntaxFactory.AreEquivalent(inv.Expression, SyntaxFactory.ParseExpression("Volatile.Write"))
                      && inv.ArgumentList.Arguments.Count >= 1
                      && inv.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                      && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("_lastError"))),
                "134-14H-2: Draco sidecar diagnostics use volatile writes");
            Check(root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                      string.Equals(v.Identifier.ValueText, "deadlineUtc", StringComparison.Ordinal)
                      && v.Initializer != null
                      && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("DateTime.UtcNow.AddMilliseconds(boundedTimeoutMs)"))),
                "134-14H-3: Draco sidecar encode uses a total deadline");
            Check(invocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("RemainingMilliseconds(deadlineUtc)"))),
                "134-14H-4: Draco sidecar IO waits consume the same total deadline");
        }

        private static void NativeDracoOutputBufferUsesArrayPool()
        {
            var source = File.ReadAllText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/PointCloud/DracoPointCloudNativeEncoder.cs");
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var invocations = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();

            Check(invocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("ArrayPool<byte>.Shared.Rent(capacity)"))),
                "134-14I-1: native Draco retry buffer rents from ArrayPool");
            Check(invocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("ArrayPool<byte>.Shared.Return(output)"))),
                "134-14I-2: native Draco retry buffer is returned to ArrayPool");
        }

        private static void PointCloudPublisherQueuesDracoEncodingOffMainThread()
        {
            var source = ReadPointCloudPublisherSources();
            var pointCloudPipelineSource = File.ReadAllText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudEncodePipeline.cs");
            var pipelineSource = File.ReadAllText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Utilities/BackgroundEncodePipeline.cs");
            var publisherRoot = CSharpSyntaxTree.ParseText(source).GetRoot();
            var pcPipelineRoot = CSharpSyntaxTree.ParseText(pointCloudPipelineSource).GetRoot();
            var pipelineRoot = CSharpSyntaxTree.ParseText(pipelineSource).GetRoot();

            var hasDracoPipelineField = publisherRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("PointCloudEncodePipeline<DracoEncodeRequest, DracoEncodeResult>"))
                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_dracoEncodePipeline", StringComparison.Ordinal)));
            var hasBackgroundField = pcPipelineRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("BackgroundEncodePipeline<TRequest, TResult>"))
                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_pipeline", StringComparison.Ordinal)));
            var hasWorkerThread = pipelineRoot.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Any(obj =>
                string.Equals(obj.Type.ToString(), "Thread", StringComparison.Ordinal)
                && obj.ArgumentList != null
                && obj.ArgumentList.Arguments.Any(a => SyntaxFactory.AreEquivalent(a.Expression, SyntaxFactory.ParseExpression("() => RunWorker(workerGeneration)"))));
            var hasBelowNormal = pipelineRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("Priority"))
                && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("ThreadPriority.BelowNormal")));

            Check(hasDracoPipelineField && hasBackgroundField && hasWorkerThread && hasBelowNormal,
                "134-14J-1: Draco point-cloud encoding runs on a below-normal background worker");
            Check(!publisherRoot.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id =>
                      string.Equals(id.Identifier.ValueText, "CloneFrameForBackgroundEncode", StringComparison.Ordinal))
                  && !publisherRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                      string.Equals(m.Identifier.ValueText, "CloneFrameForBackgroundEncode", StringComparison.Ordinal)),
                "134-14J-2: Draco worker reads the fresh per-scan frame directly without a main-thread clone");
            Check(publisherRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                      SyntaxFactory.AreEquivalent(inv.Expression, SyntaxFactory.ParseExpression("_dracoEncodePipeline.Queue")))
                  && pcPipelineRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                      SyntaxFactory.AreEquivalent(inv.Expression, SyntaxFactory.ParseExpression("_pipeline.Enqueue"))
                      && inv.ArgumentList.Arguments.Count >= 1
                      && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("request")))
                  && pipelineRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                      SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("_pending"))
                      && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("request"))),
                "134-14J-3: Draco pending work is last-value-wins");
            Check(publisherRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                      SyntaxFactory.AreEquivalent(inv.Expression, SyntaxFactory.ParseExpression("_dracoEncodePipeline.Drain"))),
                "134-14J-4: completed Draco work is drained from Update");
            Check(publisherRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                      string.Equals(m.Identifier.ValueText, "PublishCompletedDracoPayload", StringComparison.Ordinal))
                  && publisherRoot.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Any(obj =>
                      SyntaxFactory.AreEquivalent(obj.Type, SyntaxFactory.ParseTypeName("PointCloudEncodePipeline<DracoEncodeRequest, DracoEncodeResult>"))
                      && obj.ArgumentList != null
                      && obj.ArgumentList.Arguments.Any(arg =>
                          arg.Expression is IdentifierNameSyntax id
                          && string.Equals(id.Identifier.ValueText, "PublishCompletedDracoPayload", StringComparison.Ordinal))),
                "134-14J-5: background encode result is published through a main-thread drain path");
            Check(HasIdentifierOrDeclarator(publisherRoot, "DracoFailureWarningIntervalFrames")
                  && HasIdentifierOrDeclarator(pcPipelineRoot, "_failureWarningIntervalFrames"),
                "134-14J-6: repeated Draco failures are throttled");
            Check(HasIdentifierOrDeclarator(publisherRoot, "MaxCompletedDracoEncodeResults")
                  && pipelineRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                      SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("Queue<TResult>"))
                      && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_completed", StringComparison.Ordinal)))
                  && pipelineRoot.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                      SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("_completed.Count >= _completedCapacity"))),
                "134-14J-7: completed Draco encode results use a bounded queue instead of a single overwrite slot");
            var lifecycleSource = File.ReadAllText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Utilities/BackgroundWorkerLifecycle.cs");
            var lifecycleRoot = CSharpSyntaxTree.ParseText(lifecycleSource).GetRoot();
            Check(HasEquivalentExpression(publisherRoot, "_dracoEncodePipeline?.Stop(clearCompleted: true)")
                  && HasEquivalentExpression(publisherRoot, "_dracoEncodePipeline?.Dispose()")
                  && HasEquivalentExpression(pcPipelineRoot, "_pipeline.Stop(clearCompleted, out var waitedForWorker)")
                  && HasEquivalentExpression(pcPipelineRoot, "_pipeline.Dispose()")
                  && HasEquivalentExpression(pipelineRoot, "_worker.Idle.Wait(_stopWaitMs)")
                  && HasEquivalentExpression(pipelineRoot, "_workerSignal.Dispose()")
                  && HasIdentifierOrDeclarator(lifecycleRoot, "ManualResetEventSlim"),
                "134-14J-8: Draco worker has an explicit disable/destroy shutdown and dispose path");
        }

        private static string ReadPointCloudPublisherSources()
        {
            const string publisherDirectory =
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers";
            return string.Join(
                Environment.NewLine,
                Directory.GetFiles(publisherDirectory, "FoxglovePointCloudPublisher*.cs")
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .Select(File.ReadAllText));
        }

        private static void LaserScanPublisherExposesProgrammaticPublishPath()
        {
            var source = File.ReadAllText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();

            Check(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                      string.Equals(m.Identifier.ValueText, "PublishFrame", StringComparison.Ordinal)
                      && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                      && m.ReturnType is PredefinedTypeSyntax rt
                      && rt.Keyword.IsKind(SyntaxKind.VoidKeyword)),
                "134-14K-1: LaserScan publisher exposes a programmatic PublishFrame API");
            Check(root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                      SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("_warnedIntensityMismatch = false"))),
                "134-14K-2: LaserScan intensity mismatch warning recovers after valid data");
            Check(root.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                      SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("_syntheticRangesMeters != _syntheticRangeMeters"))),
                "134-14K-3: synthetic range cache uses direct equality instead of double.Epsilon");
            Check(root.DescendantNodes().OfType<GenericNameSyntax>().Any(g =>
                      SyntaxFactory.AreEquivalent(g, SyntaxFactory.ParseTypeName("ConcurrentQueue<QueuedLaserScanFrame>")))
                  && root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                      SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("IsUnityMainThread()"))),
                "134-14K-4: LaserScan PublishFrame marshals worker-thread calls to Update");
            Check(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv => IsCallNamed(inv, "TryPublishScan"))
                  && (root.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                          lit.IsKind(SyntaxKind.StringLiteralExpression)
                          && HasExactFragment(lit.Token.ValueText, "LaserScan publish failed; skipping until valid data is provided"))
                      || root.DescendantNodes().OfType<InterpolatedStringTextSyntax>().Any(txt =>
                          HasExactFragment(txt.TextToken.ValueText, "LaserScan publish failed; skipping until valid data is provided"))),
                "134-14K-5: LaserScan publisher catches recoverable builder failures without per-frame exception spam");
        }

        private static bool HasExactFragment(string text, string fragment)
            => !string.IsNullOrEmpty(text)
               && Regex.IsMatch(text, Regex.Escape(fragment), RegexOptions.CultureInvariant);

        private static bool HasEquivalentExpression(SyntaxNode root, string expression)
        {
            var expected = SyntaxFactory.ParseExpression(expression);
            return root.DescendantNodes().OfType<ExpressionSyntax>().Any(node => SyntaxFactory.AreEquivalent(node, expected));
        }

        private static bool IsCallNamed(InvocationExpressionSyntax invocation, string methodName)
            => invocation.Expression switch
            {
                IdentifierNameSyntax id => string.Equals(id.Identifier.ValueText, methodName, StringComparison.Ordinal),
                MemberAccessExpressionSyntax access => string.Equals(access.Name.Identifier.ValueText, methodName, StringComparison.Ordinal),
                _ => false,
            };

        private static bool HasIdentifierOrDeclarator(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id => string.Equals(id.Identifier.ValueText, name, StringComparison.Ordinal))
               || root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v => string.Equals(v.Identifier.ValueText, name, StringComparison.Ordinal));

        private static void CheckThrows<TException>(Action action, string label)
            where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                Check(true, label);
                return;
            }

            throw new Exception("[FAIL] " + label + " (expected " + typeof(TException).Name + ")");
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
