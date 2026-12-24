// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-092 review regression guards.

using System;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using Unity.FoxgloveSDK.UnitTests.Harness;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Phase", "173")]
    public sealed class Phase173092ReviewTests
    {
        [Fact]
        public void JazzyScalableTimeSourceUsesLockedSnapshotAndClockState()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2ScalableTimeSource.cs");

            Assert.DoesNotContain("Thread mainThread", source, StringComparison.Ordinal);
        }

        [Fact]
        public void RuntimeScalableTimeSourcesKeepSharedLockingContract()
        {
            foreach (var path in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2ScalableTimeSource.cs",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2ScalableTimeSource.cs",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2ScalableTimeSource.cs"
            })
            {
                var root = CSharpSyntaxTree.ParseText(TestSources.Text(path)).GetRoot();
                var fields = root.DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
                var locks = root.DescendantNodes().OfType<LockStatementSyntax>().ToArray();

                Assert.True(fields.Any(f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && f.Declaration.Type.ToString() == "object"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "mutex"
                        && v.Initializer != null
                        && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("new object()")))));
                Assert.True(fields.Any(f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && f.Declaration.Type.ToString() == "object"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "clockMutex"
                        && v.Initializer != null
                        && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("new object()")))));
                Assert.True(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Any(m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("Thread.CurrentThread.ManagedThreadId"))));
                Assert.False(fields.Any(f =>
                    f.Declaration.Type.ToString() == "Thread"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "mainThread")));
                Assert.True(locks.Any(l => SyntaxFactory.AreEquivalent(l.Expression, SyntaxFactory.ParseExpression("mutex"))));
                Assert.True(locks.Any(l => SyntaxFactory.AreEquivalent(l.Expression, SyntaxFactory.ParseExpression("clockMutex"))));
            }
        }

        [Fact]
        public void LyricalRos2csMetadataDescriptionsStayOnLyricalDistro()
        {
            foreach (var path in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/metadata_ros2cs.xml",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Plugins/metadata_ros2cs.xml",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/metadata_ros2cs.xml"
            })
            {
                var doc = XDocument.Parse(TestSources.Text(path));
                Assert.True(doc.Descendants("ros2").Any(e => string.Equals(e.Value.Trim(), "lyrical", StringComparison.Ordinal)));
                foreach (var text in doc.Descendants().Select(e => e.Value).Concat(doc.Descendants().Attributes().Select(a => a.Value)))
                {
                    Assert.False(HasDistroTokenIgnoreCase(text, "jazzy"), $"Unexpected jazzy reference in {path}");
                    Assert.False(HasDistroTokenIgnoreCase(text, "humble"), $"Unexpected humble reference in {path}");
                }
            }
        }

        private static bool HasDistroTokenIgnoreCase(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(needle) || haystack.Length < needle.Length)
                return false;
            for (var i = 0; i <= haystack.Length - needle.Length; i++)
            {
                if (string.Compare(haystack, i, needle, 0, needle.Length, StringComparison.OrdinalIgnoreCase) == 0)
                    return true;
            }
            return false;
        }

        [Fact]
        public void PointCloudNativeWorkerDiagnosticsReuseArgumentScratchArray()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Diagnostics.cs");
            var method = TestSources.Slice(source, "private void LogPackedPointCloudWorkerTiming", "private static double ElapsedPackedPointCloudMilliseconds");

            Assert.DoesNotContain("new object[]", method, StringComparison.Ordinal);
        }

        [Fact]
        public void DirectionalEmitterAcceptsReadOnlyCollections()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/TriggerEmitter.cs");
            var signature = TestSources.Slice(
                source,
                "internal static void EmitApplyMethods",
                "for (var inputIndex = 0;");

            Assert.DoesNotContain("Dictionary<", signature, StringComparison.Ordinal);
        }
    }
}
