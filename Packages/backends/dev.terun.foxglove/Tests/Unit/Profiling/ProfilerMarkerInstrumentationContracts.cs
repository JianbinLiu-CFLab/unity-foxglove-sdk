// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Profiling
// Purpose: Phase151B Roslyn AST contracts for profiler marker instrumentation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace FoxgloveSdk.UnitTests.Profiling
{
    public sealed partial class ProfilerMarkerInstrumentationTests
    {
        private static readonly (string Marker, string RelativePath)[] RequiredMarkers =
        {
            ("FoxglovePublisher.Tick", "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs"),
            ("FoxgloveManager.PublishJson", "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs"),
            ("FoxgloveManager.PublishProto", "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs"),
            ("VirtualLidar.Update", "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs"),
            ("VirtualLidar.ScheduleScan", "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs"),
            ("VirtualLidar.BuildPoints.Schedule", "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs"),
            ("VirtualLidar.Publish", "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanFramePublisher.cs"),
            ("VirtualImu.Publish", "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs"),
            ("PointCloudWorker.EncodeDraco", "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudWorkerEncoders.cs"),
            ("PointCloudWorker.EncodePackedPointCloud", "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudWorkerEncoders.cs"),
            ("WsSendQueue.Enqueue", "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsSendQueue.cs"),
            ("WsSendQueue.Flush", "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsSendQueue.cs"),
            ("WsFrameCodec.Encode", "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsFrameCodec.cs"),
        };

        private static void VerifyPhase151BMarkersUseBoundedLiteralNames()
        {
            var parseOptions = CSharpParseOptions.Default.WithPreprocessorSymbols(
                "UNITY_2020_3_OR_NEWER",
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR");
            foreach (var (marker, relativePath) in RequiredMarkers)
            {
                var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
                var root = CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), parseOptions).GetRoot();
                var hasLiteral = root.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                    lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && string.Equals(lit.Token.ValueText, marker, StringComparison.Ordinal));
                Assert.True(hasLiteral, "Missing profiler marker literal " + marker + " in " + relativePath);
            }
        }

        private static void VerifyProfilerMarkersDoNotUseDynamicNames()
        {
            var runtimeRoot = Path.Combine(RepoRoot, "Packages", "backends", "dev.terun.foxglove", "Runtime");
            var parseOptions = CSharpParseOptions.Default.WithPreprocessorSymbols(
                "UNITY_2020_3_OR_NEWER",
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR");
            var violations = new List<string>();

            foreach (var file in Directory.GetFiles(runtimeRoot, "*.cs", SearchOption.AllDirectories))
            {
                var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file), parseOptions).GetRoot();
                var hasDynamicMarker = root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Any(obj =>
                    string.Equals(obj.Type.ToString(), "ProfilerMarker", StringComparison.Ordinal)
                    && obj.ArgumentList != null
                    && obj.ArgumentList.Arguments.Count > 0
                    && IsDynamicNameExpression(obj.ArgumentList.Arguments[0].Expression));
                var hasDynamicSample = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    IsSampleCall(inv)
                    && inv.ArgumentList.Arguments.Count > 0
                    && IsDynamicNameExpression(inv.ArgumentList.Arguments[0].Expression));

                if (hasDynamicMarker || hasDynamicSample)
                    violations.Add(Path.GetRelativePath(RepoRoot, file));
            }

            Assert.Empty(violations);
        }

        private static bool IsSampleCall(InvocationExpressionSyntax invocation)
        {
            var name = invocation.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                _ => string.Empty,
            };
            return string.Equals(name, "BeginSample", StringComparison.Ordinal)
                || string.Equals(name, "Sample", StringComparison.Ordinal);
        }

        private static bool IsDynamicNameExpression(ExpressionSyntax expression)
        {
            if (expression is InterpolatedStringExpressionSyntax)
                return true;
            if (expression is BinaryExpressionSyntax binary && binary.IsKind(SyntaxKind.AddExpression))
                return true;
            if (expression is InvocationExpressionSyntax inv
                && inv.Expression is MemberAccessExpressionSyntax ma
                && (string.Equals(ma.Expression.ToString(), "string", StringComparison.Ordinal)
                    || string.Equals(ma.Expression.ToString(), "String", StringComparison.Ordinal)))
                return true;
            return false;
        }

        private static string RepoRoot
        {
            get
            {
                var dir = new DirectoryInfo(AppContext.BaseDirectory);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                        return dir.FullName;

                    dir = dir.Parent;
                }

                throw new DirectoryNotFoundException("Could not find repository root.");
            }
        }
    }
}
