// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 70 validation for FoxgloveManager Inspector workflow UX.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates that the FoxgloveManager Inspector is organized around
    /// user-facing workflows without changing runtime behavior.
    /// </summary>
    public static class Phase70Validation
    {
        private static int _passed;

        /// <summary>
        /// Runs all Phase 70 validation checks.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 70: Manager Inspector Workflow UX ===");
            _passed = 0;

            VerifyWorkflowSections();
            VerifyPublishDataHeaders();
            VerifySerializedFieldCoverage();
            VerifyConnectionSecurityAdjacency();
            VerifyMcapWorkflowGrouping();
            VerifyPlaybackControlBoundsGuards();
            VerifyPreflightModuleBoundary();

            Console.WriteLine($"Phase 70: {_passed} checks passed.");
        }

        private static void VerifyWorkflowSections()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            // 70A-2b and 70A-5..70A-13 migrated to RuntimePhase138MTo163AndPhase54To70ContractsTests.
            CheckOrdered(source,
                "DrawSection(\"Connection & Security\"",
                "DrawSection(\"Data Transport\"",
                "70A-4b: main workflow order starts with Connection & Security before Data Transport");
            CheckOrdered(source,
                "DrawSection(\"Data Transport\"",
                "DrawSection(\"MCAP Record & Replay\"",
                "70A-4c: MCAP follows Data Transport");
            CheckOrdered(source,
                "DrawSection(\"MCAP Record & Replay\"",
                "DrawSection(\"FoxServices\"",
                "70A-4d: FoxServices follows MCAP Record & Replay");
            CheckOrdered(source,
                "DrawSection(\"FoxServices\"",
                "DrawSection(\"Diagnostics\"",
                "70A-4e: Diagnostics remains last after FoxServices");
        }

        private static void VerifyPublishDataHeaders()
        {
            var editorSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var managerSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            var section = PhaseValidationSourceHelpers.SourceMethod(
                editorSource,
                "private void DrawPublishDataSection");

            // 70A-16 migrated to RuntimePhase138MTo163AndPhase54To70ContractsTests.
            Check(IndexOf(section, "Subheader(\"Publish Destinations\")") < IndexOf(section, "_foxRunPublishTransportIds")
                  && IndexOf(section, "_foxRunPublishTransportIds") < IndexOf(section, "_defaultPublishRateHz")
                  && IndexOf(section, "_defaultPublishRateHz") < IndexOf(section, "Subheader(\"Component Publishers\")")
                  && IndexOf(section, "Subheader(\"Component Publishers\")") < IndexOf(section, "_defaultPublisherEncoding")
                  && IndexOf(section, "_defaultPublisherEncoding") < IndexOf(section, "_allowPublisherOverride"),
                "70A-17: Publish Data order is Publish Destinations -> rate -> Component Publishers");
            var publishRateHeader = IndexOf(managerSource, "[Header(\"Publish Rate\")]");
            var publishRateField = IndexOf(managerSource, "_defaultPublishRateHz");
            var publisherEncodingHeader = IndexOf(managerSource, "[Header(\"Publisher Encoding\")]");
            var publisherEncodingField = IndexOf(managerSource, "_defaultPublisherEncoding");
            Check(publishRateHeader >= 0
                  && publishRateField >= 0
                  && publisherEncodingHeader >= 0
                  && publisherEncodingField >= 0
                  && publishRateHeader < publishRateField
                  && publishRateField < publisherEncodingHeader
                  && publisherEncodingHeader < publisherEncodingField,
                "70A-18: serialized headers align with rate and encoding fields");
        }

        private static void VerifySerializedFieldCoverage()
        {
            var source = PhaseValidationSourceHelpers.ReadFoxgloveManagerEditorSources();
            var editorLiterals = new HashSet<string>(
                CSharpSyntaxTree.ParseText(source).GetRoot()
                    .DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                    .Select(l => l.Token.ValueText),
                StringComparer.Ordinal);
            var fields = new[]
            {
                "_serverName",
                "_transportMode",
                "_host",
                "_port",
                "_startOnEnable",
                "_runInBackground",
                "_defaultFoxRunPublishEncoding",
                "_defaultFoxRunSubscriptionEncoding",
                "_defaultPublisherEncoding",
                "_allowPublisherOverride",
                "_outputCoordinateMode",
                "_inputCoordinateMode",
                "_assetRoots",
                "_enablePlaybackControl",
                "_playbackStartOffsetSeconds",
                "_playbackDurationSeconds",
                "_enableRecording",
                "_recordingPrefix",
                "_recordingDirectory",
                "_recordingChunkSizeKB",
                "_recordingCompression",
                "_enableReplay",
                "_replayFilePath",
                "_replayAutoPlay",
                "_disableLivePublishers",
                "_allowHostedFoxgloveWeb",
                "_allowedBrowserOrigins",
                "_certificatePfxPath",
                "_certificatePassword",
                "_rootCaDistributorEnabled",
                "_rootCaDistributorHost",
                "_rootCaDistributorPort",
                "_rootCaFilePath",
                "_sharedToken"
            };

            for (var i = 0; i < fields.Length; i++)
                Check(editorLiterals.Any(s => string.Equals(s, fields[i], StringComparison.Ordinal)), $"70B-{i + 1}: Inspector still references {fields[i]}");
        }

        private static void VerifyConnectionSecurityAdjacency()
        {
            var editorSources = PhaseValidationSourceHelpers.ReadFoxgloveManagerEditorSources();
            // 70C-1b and 70C-1c migrated to RuntimePhase138MTo163AndPhase54To70ContractsTests.
            var secureFields = PhaseValidationSourceHelpers.SourceMethod(editorSources, "private void DrawSecureWebSocketFields");
            var secureFieldLiterals = new HashSet<string>(
                SyntaxFactory.ParseMemberDeclaration(secureFields)
                    .DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                    .Select(l => l.Token.ValueText),
                StringComparer.Ordinal);
            Check(secureFieldLiterals.Any(s => string.Equals(s, "_certificatePfxPath", StringComparison.Ordinal)),
                "70C-2: Connection & Security contains WSS certificate path");
            Check(secureFieldLiterals.Any(s => string.Equals(s, "_sharedToken", StringComparison.Ordinal)),
                "70C-3: Connection & Security contains shared token");
            var certificateButtons = PhaseValidationSourceHelpers.SourceMethod(editorSources, "private void DrawCertificateUtilityButtons");
            var horizontalScopeCount = SyntaxFactory.ParseMemberDeclaration(certificateButtons)
                .DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>()
                .Count(ctor => SyntaxFactory.AreEquivalent(ctor.Type, SyntaxFactory.ParseTypeName("EditorGUILayout.HorizontalScope")));
            Check(horizontalScopeCount >= 2,
                "70C-8: certificate utility actions are split into rows with at most two buttons");
        }

        private static void VerifyMcapWorkflowGrouping()
        {
            var mainSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var mcapSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            var section = PhaseValidationSourceHelpers.SourceMethod(mcapSource, "private void DrawMcapSection()");
            Check(SyntaxSpanStart(section, "_enablePlaybackControl") < SyntaxSpanStart(section, "_enableRecording")
                  && SyntaxSpanStart(section, "_enableRecording") < SyntaxSpanStart(section, "_enableReplay")
                  && SyntaxSpanStart(section, "_enableReplay") < SyntaxSpanStart(section, "_mcapReplayPreflight.Draw"),
                "70D-5: MCAP workflow order is Playback Control -> Recording -> Replay -> Preflight");
            var hasMcapExpanded = new[] { mainSource, mcapSource }
                .SelectMany(src => CSharpSyntaxTree.ParseText(src).GetRoot().DescendantTokens())
                .Any(token => token.IsKind(SyntaxKind.IdentifierToken)
                    && string.Equals(token.ValueText, "_mcapExpanded", StringComparison.Ordinal));
            Check(hasMcapExpanded,
                "70D-6: MCAP Record & Replay has a dedicated foldout state");
            Check(SyntaxSpanStart(section, "_enableReplay") < SyntaxSpanStart(section, "DrawReplayAutoPlayControl()")
                  && SyntaxSpanStart(section, "DrawReplayAutoPlayControl()") < SyntaxSpanStart(section, "_disableLivePublishers")
                  && SyntaxSpanStart(section, "_disableLivePublishers") < SyntaxSpanStart(section, "_replayFilePath")
                  && SyntaxSpanStart(section, "_replayFilePath") < SyntaxSpanStart(section, "_mcapReplayPreflight.Draw"),
                "70D-7: replay workflow order is Enable -> Auto Play -> Disable Live Publishers -> File Path -> Preflight");
        }

        private static void VerifyPlaybackControlBoundsGuards()
        {
            // 70D-14 migrated to RuntimePhase138MTo163AndPhase54To70ContractsTests.
        }

        private static void VerifyPreflightModuleBoundary()
        {
            // 70E-3 migrated to RuntimePhase138MTo163AndPhase54To70ContractsTests.
        }

        private static int IndexOf(string text, string pattern)
            => SyntaxSpanStart(text, pattern);

        private static int SyntaxSpanStart(string text, string pattern)
        {
            var root = CSharpSyntaxTree.ParseText(text).GetRoot();
            var matchedNode = root.DescendantNodes()
                .FirstOrDefault(node =>
                    (node is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && string.Equals(lit.Token.ValueText, pattern, StringComparison.Ordinal))
                    || (node is VariableDeclaratorSyntax v
                        && string.Equals(v.Identifier.ValueText, pattern, StringComparison.Ordinal))
                    || (node is AttributeListSyntax attrList
                        && string.Equals(attrList.ToString(), pattern, StringComparison.Ordinal))
                    || (node is InvocationExpressionSyntax inv
                        && (inv.ToString().StartsWith(pattern, StringComparison.Ordinal)
                            || inv.ToString().EndsWith(pattern, StringComparison.Ordinal)
                            || string.Equals(inv.Expression.ToString(), pattern, StringComparison.Ordinal))));
            return matchedNode != null ? matchedNode.SpanStart : -1;
        }

        private static void CheckOrdered(string text, string before, string after, string name)
        {
            var beforePos = SyntaxSpanStart(text, before);
            var afterPos = SyntaxSpanStart(text, after);
            Check(beforePos >= 0 && afterPos >= 0 && beforePos < afterPos, name);
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new Exception("[FAIL] " + name);

            _passed++;
            Console.WriteLine("[PASS] " + name);
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static string FindRepoRoot()
        {
            var dir = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }

            return null;
        }
    }
}
