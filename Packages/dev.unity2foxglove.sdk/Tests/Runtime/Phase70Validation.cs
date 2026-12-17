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
            VerifyLayoutHelperExists();

            Console.WriteLine($"Phase 70: {_passed} checks passed.");
        }

        private static void VerifyWorkflowSections()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            Check(source.Contains("DrawSection(\"Connection & Security\""),
                "70A-1: Inspector has Connection & Security workflow section");
            Check(source.Contains("DrawSection(\"Data Transport\""),
                "70A-2: Inspector has Data Transport workflow section");
            Check(!source.Contains("DrawSection(\"Publish Data\"")
                  && !source.Contains("DrawSection(\"Subscribe Data\""),
                "70A-2b: Publish Data and Subscribe Data remain nested under Data Transport");
            Check(source.Contains("DrawSection(\"MCAP Record & Replay\""),
                "70A-3: Inspector has MCAP Record & Replay workflow section");
            Check(source.Contains("DrawSection(\"Diagnostics\""),
                "70A-4: Inspector has Diagnostics workflow section");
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

            Check(!source.Contains("DrawSection(\"Server\""),
                "70A-5: Server is no longer a top-level section");
            Check(!source.Contains("DrawSection(\"Publisher Encoding\""),
                "70A-6: Publisher Encoding is no longer a top-level section");
            Check(!source.Contains("DrawSection(\"ROS2 Bridge\""),
                "70A-6b: ROS2 Bridge is no longer a top-level section");
            Check(!source.Contains("DrawSection(\"Coordinate System\""),
                "70A-7: Coordinate System is no longer a top-level section");
            Check(!source.Contains("Subheader(\"Coordinates\""),
                "70A-7b: Publish Data relies on the serialized Coordinate System header");
            Check(!source.Contains("DrawSection(\"Assets\""),
                "70A-8: Assets is no longer a top-level section");
            Check(!source.Contains("DrawSection(\"Playback Control\""),
                "70A-9: Playback Control is no longer a top-level section");
            Check(!source.Contains("Subheader(\"Recording\""),
                "70A-9b: MCAP section relies on the serialized MCAP Recording header");
            Check(!source.Contains("Subheader(\"Replay\""),
                "70A-9c: MCAP section relies on the serialized MCAP Replay header");
            Check(!source.Contains("Subheader(\"Replay Preflight\""),
                "70A-9d: MCAP preflight drawer owns its specific headings");
            Check(!source.Contains("DrawSection(\"MCAP Recording\""),
                "70A-10: MCAP Recording is no longer a top-level section");
            Check(!source.Contains("DrawSection(\"MCAP Replay\""),
                "70A-11: MCAP Replay is no longer a top-level section");
            Check(!source.Contains("DrawSection(\"Security\""),
                "70A-12: Security is no longer a top-level section");
            Check(!source.Contains("DrawSection(\"Transport Health\""),
                "70A-13: Transport Health is no longer a top-level section");
        }

        private static void VerifyPublishDataHeaders()
        {
            var editorSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var managerSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            var section = PhaseValidationSourceHelpers.SourceMethod(
                editorSource,
                "private void DrawPublishDataSection");

            Check(section.Contains("Subheader(\"Publish Destinations\")")
                  && section.Contains("\"Default Publish Rate Hz\""),
                "70A-14: Publish Data keeps the default publish rate inside Publish Destinations");
            Check(section.Contains("Subheader(\"Component Publishers\")")
                  && section.Contains("\"WebSocket Encoding\""),
                "70A-15: Publish Data labels component-publisher WebSocket encoding explicitly");
            Check(!section.Contains("Subheader(\"Rate\")") && !section.Contains("Subheader(\"Encoding\")"),
                "70A-16: Publish Data avoids ambiguous Rate and Encoding headings");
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
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var editorSources = PhaseValidationSourceHelpers.ReadFoxgloveManagerEditorSources();
            var section = PhaseValidationSourceHelpers.SourceMethod(source, "private void DrawConnectionSecuritySection");
            Check(section.Contains("DrawTransportModeProperty"),
                "70C-1: Connection & Security contains transport mode");
            Check(section.Contains("DisabledScope(!GetBool(\"_foxgloveOutputEnabled\"))")
                  && !section.Contains("DisabledScope(true))\r\n                DrawProperty(\"_transportMode\")")
                  && !section.Contains("DisabledScope(true))\n                DrawProperty(\"_transportMode\")"),
                "70C-1b: transport mode remains editable when Foxglove WebSocket output is enabled");
            var transportDrawer = PhaseValidationSourceHelpers.SourceMethod(source, "private void DrawTransportModeProperty");
            Check(transportDrawer.Contains("\"Web Socket\"")
                  && transportDrawer.Contains("\"Secure Web Socket\"")
                  && !transportDrawer.Contains("\"None\""),
                "70C-1c: transport mode Inspector hides the internal None sentinel");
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
            Check(section.Contains("_allowedBrowserOrigins"),
                "70C-4: Connection & Security contains browser Origin settings");
            Check(section.Contains("DrawSecureWebSocketSection"),
                "70C-5: Connection & Security owns WSS security rendering");
            Check(source.Contains("_connectionSecurityExpanded = true"),
                "70C-6: Connection & Security is expanded by default");
            var secureAutoExpand = PhaseValidationSourceHelpers.SourceMethod(source, "private void EnsureSecureSettingsVisible");
            var inspectorGui = PhaseValidationSourceHelpers.SourceMethod(source, "public override void OnInspectorGUI");
            Check(secureAutoExpand.Contains("_connectionSecurityExpanded = true")
                  && inspectorGui.Contains("EnsureSecureSettingsVisible();"),
                "70C-7: secure settings auto-expand Connection & Security");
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
            Check(section.Contains("_enablePlaybackControl"),
                "70D-1: MCAP section contains Playback Control");
            Check(section.Contains("_enableRecording"),
                "70D-2: MCAP section contains Recording");
            Check(section.Contains("_enableReplay"),
                "70D-3: MCAP section contains Replay");
            Check(section.Contains("_mcapReplayPreflight.Draw(serializedObject, target, replayPath)"),
                "70D-4: MCAP section contains indexed reader preflight");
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
            Check(section.Contains("DrawStackedPathBrowse(replayPath"),
                "70D-8: replay file path uses stacked two-control browse layout");
        }

        private static void VerifyPlaybackControlBoundsGuards()
        {
            var setupSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            var inspectorSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            var docsSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Documentation~/en/12_Inspector_Reference.md");

            Check(inspectorSource.Contains("[Min(0f)]")
                  && inspectorSource.Contains("[SerializeField] private float _playbackDurationSeconds"),
                "70D-9: Playback Duration Seconds has a non-negative Inspector guard");
            Check(setupSource.Contains("_playbackDurationSeconds <= 0f"),
                "70D-10: runtime rejects zero and negative playback duration values");
            Check(setupSource.Contains("float.IsNaN(_playbackDurationSeconds)")
                  && setupSource.Contains("float.IsInfinity(_playbackDurationSeconds)"),
                "70D-11: runtime rejects non-finite playback duration values");
            Check(setupSource.Contains("durationNsDouble > ulong.MaxValue - startNs"),
                "70D-12: runtime rejects playback duration windows that overflow nanoseconds");
            Check(setupSource.Contains("Playback control disabled because Playback Duration Seconds must be positive")
                  && setupSource.Contains("Playback control disabled because the computed playback window is too large"),
                "70D-13: invalid playback bounds are visible warnings, not silent fallbacks");
            Check(docsSource.Contains("Zero, negative, non-finite, or overflowing values disable playback control with a warning."),
                "70D-14: Inspector docs describe invalid playback duration fallback behavior");
        }

        private static void VerifyPreflightModuleBoundary()
        {
            var managerSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            var drawerSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/McapReplayPreflightDrawer.cs");
            Check(drawerSource.Contains("internal sealed class McapReplayPreflightDrawer"),
                "70E-1: MCAP preflight drawer remains separate");
            Check(!managerSource.Contains("private void AnalyzeReplayMcap")
                  && !managerSource.Contains("private static bool FindLatestReadableRecording"),
                "70E-3: manager Inspector does not own MCAP preflight IO");
        }

        private static void VerifyLayoutHelperExists()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerInspectorLayout.cs");
            Check(source.Contains("internal static class FoxgloveManagerInspectorLayout"),
                "70F-1: Manager Inspector layout helper exists");
            Check(source.Contains("WorkflowSection"),
                "70F-2: layout helper exposes workflow section helper");
            Check(source.Contains("Subheader"),
                "70F-3: layout helper exposes subheader helper");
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
