// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Architecture
// Purpose: Roslyn syntax-trivia contract tests for C# XML documentation and vendored copyright attribution governance.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    public sealed class CommentAndCopyrightGovernanceContractTests
    {
        private const string VendoredRuntimeScriptsRoot =
            "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts";

        [Fact]
        public void Phase105CSharpDiagnosticsProtocolDefaultsAndEditorTargetsCarryRequiredXmlSummariesAndGroupComments()
        {
            var repoRoot = LocateGovernanceRepoRoot();

            var xmlSummaryTargets = new (string path, string memberName, string[] terms)[]
            {
                // 105B-1..8
                ("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Diagnostics/IRos2BridgeCommandRunner.cs", "IRos2BridgeCommandRunner", new[] { "ROS2", "Process" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Diagnostics/IRos2BridgeCommandRunner.cs", "Ros2BridgeCommandResult", new[] { "timeout", "error" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Diagnostics/IRos2BridgeHealthProbe.cs", "IRos2BridgeHealthProbe", new[] { "U2R2", "sidecar" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeHealthReport.cs", "Ros2BridgeHealthReport", new[] { "diagnostic" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeHealthReport.cs", "CurrentSchemaVersion", new[] { "JSON" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeHealthRunner.cs", "Ros2BridgeHealthRunner", new[] { "offline", "live" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeU2R2HealthCodec.cs", "ProtocolVersion", new[] { "U2R2" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeU2R2HealthProbe.cs", "Ros2BridgeU2R2HealthProbe", new[] { "loopback", "Inspector" }),
                // 105C-1..4
                ("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeRuntimeShell.cs", "Ros2BridgeRuntime", new[] { "queue", "reconnect" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeTcpClient.cs", "Ros2BridgeTcpClient", new[] { "loopback" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeFrame.cs", "CdrEncoding", new[] { "CDR" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeFrameWriter.cs", "MaxHeaderBytes", new[] { "U2R2", "bytes" }),
                // 105D-1..6
                ("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryManifest.cs", "OpenH264OfficialBinaryManifest", new[] { "Cisco", "binary" }),
                ("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryManifest.cs", "DownloadUrl", new[] { "Cisco" }),
                ("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraOutputMode.cs", "JpegTopic", new[] { "Default" }),
                ("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudOutputMode.cs", "RawTopic", new[] { "Default" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Publishing/Ros2PublisherSchemaNames.cs", "FrameTransform", new[] { "foxglove_msgs" }),
                ("Packages/dev.unity2foxglove.sdk/Runtime/Utilities/PointCloudQoS.cs", "XyzPackedStrideBytes", new[] { "bytes" }),
                // 105E-1..5
                ("Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2Bridge/Ros2BridgeHealthDrawer.cs", "Ros2BridgeHealthDrawer", new[] { "Inspector" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2Bridge/Ros2BridgeEditorPrefs.cs", "Ros2BridgeEditorPrefs", new[] { "ros2", "path" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/Scripts/Ros2BridgeSampleController.cs", "Ros2BridgeSampleController", new[] { "sample" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/Scripts/Ros2BridgeSamplePointCloud.cs", "Ros2BridgeSamplePointCloud", new[] { "point" }),
                ("Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/Scripts/Ros2BridgeSampleLaserScan.cs", "Ros2BridgeSampleLaserScan", new[] { "laser" }),
            };

            foreach (var (relPath, memberName, terms) in xmlSummaryTargets)
                AssertMemberXmlSummaryDocumentsTerms(repoRoot, relPath, memberName, terms);

            // 105C-5, 105D-7, 105D-8: leading group comment or XML doc trivia on enum/field/class.
            AssertMemberCommentTriviaDocumentsTerms(
                repoRoot,
                new[] { "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/FoxRunRos2Qos.cs" },
                "FoxRunQosProfile",
                new[] { "ROS 2", "QoS" });
            AssertMemberCommentTriviaDocumentsTerms(
                repoRoot,
                new[] { "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Writer/McapWriter.cs" },
                "OpcodeHeader",
                new[] { "MCAP", "opcode" });

            var mfFiles = Directory.GetFiles(
                    Path.Combine(repoRoot, "Packages", "dev.unity2foxglove.sdk", "Runtime", "Schemas", "Proto", "Video"),
                    "MediaFoundationH264EncoderSidecar*.cs",
                    SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(repoRoot, p).Replace('\\', '/'))
                .ToArray();
            Assert.NotEmpty(mfFiles);
            AssertMemberCommentTriviaDocumentsTerms(repoRoot, mfFiles, "MfGuids", new[] { "Media Foundation", "CodecAPI" });
        }

        [Fact]
        public void Phase115HVendoredFilesAndSchemaReplayFacadeDeclarationsCarryRequiredCommentGovernance()
        {
            var repoRoot = LocateGovernanceRepoRoot();

            // 115H-C1: Patched vendored R2FU files carry local modification copyright in leading comment trivia.
            var patchedFiles = new[]
            {
                "ROS2ForUnity.cs",
                "ROS2Node.cs",
                "ROS2UnityComponent.cs",
                "ROS2UnityCore.cs",
                "Sensor.cs",
                "Transformations.cs",
                "Time/DotnetTimeSource.cs",
                "Time/ITimeSource.cs",
                "Time/ROS2Clock.cs",
                "Time/ROS2ScalableTimeSource.cs",
                "Time/ROS2TimeSource.cs",
                "Time/TimeUtils.cs",
                "Time/UnityTimeSource.cs",
            };

            var attributionPattern = new Regex(Regex.Escape("Modifications Copyright (c) 2026 Jianbin Liu"), RegexOptions.CultureInvariant);
            foreach (var rel in patchedFiles)
            {
                var fullPath = Path.Combine(repoRoot, (VendoredRuntimeScriptsRoot + "/" + rel).Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(fullPath), "Missing vendored file: " + rel);
                var root = CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetRoot();
                var commentBlob = string.Join(
                    "\n",
                    root.DescendantTrivia()
                        .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                        .Select(t => t.ToFullString()));
                Assert.True(attributionPattern.IsMatch(commentBlob), "Missing local copyright attribution in " + rel);
            }

            // 115H-D1..D7, 115H-E2..E4, 115H-F1..F3
            var xmlTargets = new (string path, string memberName, string[] terms)[]
            {
                ("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationModel.cs", "FoxRunGenerationModel", new[] { "semantic", "emission", "descriptor" }),
                ("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationModel.cs", "RawObservedTypeName", new[] { "provenance", "debug" }),
                ("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationModel.cs", "EmissionTypeName", new[] { "generated C#" }),
                ("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationModel.cs", "CanonicalType", new[] { "schema", "identity" }),
                ("Packages/dev.unity2foxglove.sdk/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidenceSettings.cs", "Unity2FoxgloveSchemaEvidenceSettings", new[] { "Project Settings", "Manager" }),
                ("Packages/dev.unity2foxglove.sdk/Runtime/Core/Recording/SchemaEvidenceSidecarWriter.cs", "StageSidecar", new[] { "staged", "recording startup" }),
                ("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunSchemaMcapMetadata.cs", "FoxRunSchemaMcapMetadata", new[] { "FoxRun", "contract", "not", "topic inventory" }),
                ("Packages/dev.unity2foxglove.sdk/Editor/Manager/McapReplayPreflightDrawer.cs", "McapReplayPreflightDrawer", new[] { "advisory", "Play Mode" }),
                ("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayPoseOwnershipArbiter.cs", "ReplayPoseOwnershipArbiter", new[] { "behavior", "Transform" }),
                ("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayPoseOwnershipArbiter.cs", "OfferPose", new[] { "behavior", "channel", "not topic" }),
                ("Packages/dev.unity2foxglove.ros2forunity/Runtime/IUnity2FoxgloveRos2Context.cs", "IUnity2FoxgloveRos2Context", new[] { "optional", "package" }),
                ("Packages/dev.unity2foxglove.ros2forunity/Runtime/Unity2FoxgloveRos2ContextFactory.cs", "Unity2FoxgloveRos2ContextFactory", new[] { "facade", "not bundle" }),
                ("Packages/dev.unity2foxglove.ros2forunity/Runtime/Unity2FoxgloveRos2UnavailableContext.cs", "Unity2FoxgloveRos2UnavailableContext", new[] { "not bundled", "facade" }),
            };

            foreach (var (relPath, memberName, terms) in xmlTargets)
                AssertMemberXmlSummaryDocumentsTerms(repoRoot, relPath, memberName, terms);

            // 115H-E1: ReplayController.Enable documents Strict, Warn, Off across ReplayController*.cs.
            var replayFiles = Directory.GetFiles(
                    Path.Combine(repoRoot, "Packages", "dev.unity2foxglove.sdk", "Runtime", "Core", "Replay"),
                    "ReplayController*.cs",
                    SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetRelativePath(repoRoot, p).Replace('\\', '/'))
                .ToArray();
            var replayEnableDocs = replayFiles
                .SelectMany(p => CollectMatchingMembers(repoRoot, p, "Enable"))
                .Select(m => ExtractXmlDocText(m))
                .Where(doc => !string.IsNullOrEmpty(doc))
                .ToList();
            Assert.Contains(
                replayEnableDocs,
                doc => AllTermsMatchIgnoreCase(doc, new[] { "Strict", "Warn", "Off" }));
        }

        private static void AssertMemberXmlSummaryDocumentsTerms(
            string repoRoot,
            string relativePath,
            string memberName,
            string[] requiredTerms)
        {
            var members = CollectMatchingMembers(repoRoot, relativePath, memberName);
            Assert.NotEmpty(members);
            var matched = members.Any(m =>
            {
                var xml = ExtractXmlDocText(m);
                return xml != null
                       && Regex.IsMatch(xml, "<summary>", RegexOptions.CultureInvariant)
                       && AllTermsMatchIgnoreCase(xml, requiredTerms);
            });
            Assert.True(matched, $"XML <summary> for '{memberName}' in '{relativePath}' did not document: {string.Join(", ", requiredTerms)}");
        }

        private static void AssertMemberCommentTriviaDocumentsTerms(
            string repoRoot,
            string[] relativePaths,
            string memberName,
            string[] requiredTerms)
        {
            var members = relativePaths.SelectMany(p => CollectMatchingMembers(repoRoot, p, memberName)).ToList();
            Assert.NotEmpty(members);
            var matched = members.Any(m =>
            {
                var tree = m.SyntaxTree;
                var memberLine = tree.GetLineSpan(m.Span).StartLinePosition.Line;
                var startLine = Math.Max(0, memberLine - 10);
                var commentTrivia = tree.GetRoot()
                    .DescendantTrivia()
                    .Where(t => (t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                                 || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
                                 || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                                 || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                                && tree.GetLineSpan(t.Span).StartLinePosition.Line >= startLine
                                && tree.GetLineSpan(t.Span).EndLinePosition.Line <= memberLine)
                    .Select(t => t.ToFullString());
                var leading = string.Join("\n", commentTrivia);
                return !string.IsNullOrWhiteSpace(leading) && AllTermsMatchIgnoreCase(leading, requiredTerms);
            });
            Assert.True(matched, $"Leading comment trivia for '{memberName}' did not document: {string.Join(", ", requiredTerms)}");
        }

        private static List<MemberDeclarationSyntax> CollectMatchingMembers(
            string repoRoot,
            string relativePath,
            string memberName)
        {
            var fullPath = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing source file: " + relativePath);

            var filesToScan = new List<string> { fullPath };
            var decomposedDir = Path.Combine(
                Path.GetDirectoryName(fullPath) ?? string.Empty,
                "Decomposed",
                Path.GetFileNameWithoutExtension(fullPath));
            if (Directory.Exists(decomposedDir))
                filesToScan.AddRange(Directory.GetFiles(decomposedDir, "*.cs", SearchOption.TopDirectoryOnly));

            var matches = new List<MemberDeclarationSyntax>();
            foreach (var file in filesToScan)
            {
                var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
                matches.AddRange(
                    root.DescendantNodes()
                        .OfType<MemberDeclarationSyntax>()
                        .Where(m => MemberMatchesIdentifier(m, memberName)));
            }
            return matches;
        }

        private static bool MemberMatchesIdentifier(MemberDeclarationSyntax member, string targetName)
        {
            switch (member)
            {
                case BaseTypeDeclarationSyntax typeDecl:
                    return string.Equals(typeDecl.Identifier.ValueText, targetName, StringComparison.Ordinal);
                case MethodDeclarationSyntax methodDecl:
                    return string.Equals(methodDecl.Identifier.ValueText, targetName, StringComparison.Ordinal);
                case PropertyDeclarationSyntax propDecl:
                    return string.Equals(propDecl.Identifier.ValueText, targetName, StringComparison.Ordinal);
                case FieldDeclarationSyntax fieldDecl:
                    return fieldDecl.Declaration.Variables.Any(
                        v => string.Equals(v.Identifier.ValueText, targetName, StringComparison.Ordinal));
                default:
                    return false;
            }
        }

        private static string ExtractXmlDocText(MemberDeclarationSyntax member)
        {
            var doc = member.GetLeadingTrivia()
                .Select(t => t.GetStructure())
                .OfType<DocumentationCommentTriviaSyntax>()
                .FirstOrDefault();
            return doc?.ToFullString();
        }

        private static bool AllTermsMatchIgnoreCase(string text, IEnumerable<string> terms)
            => terms.All(term => Regex.IsMatch(text, Regex.Escape(term), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

        private static string LocateGovernanceRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
