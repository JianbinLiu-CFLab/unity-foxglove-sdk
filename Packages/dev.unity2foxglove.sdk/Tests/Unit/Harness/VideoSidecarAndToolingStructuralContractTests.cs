// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, XML, and script-pin structural contracts for video sidecars, tooling, and remote timeline controls.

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
    public sealed class VideoSidecarAndToolingStructuralContractTests
    {
        private const string ScriptTestPath = "Scripts/smoke/ros2/regression_checks/test_schema_and_timeline_script_contracts.py";
        private const string ScriptTestModule = "Scripts.smoke.ros2.regression_checks.test_schema_and_timeline_script_contracts";
        private const string ScriptTestSha256 = "041a58d5f04ef57c707f1f290ad8e5c0c46c74ee1d8190bca5405ec35191134f";

        [Fact]
        public void ToolingBuildAndNativeHelperContracts()
        {
            VerifyScriptContractPin();

            var perfProgram = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Performance/Program.cs", null);
            Assert.Contains("GitCommitTimeoutMs", CollectIdentifiers(perfProgram));
            Assert.Contains(perfProgram.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "startedAtUtc"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString().IndexOf("DateTime.UtcNow.ToString", StringComparison.Ordinal) >= 0);

            var dracoNativeLines = File.ReadAllLines(RepoPath("Scripts/native/draco_native/Unity2FoxgloveDracoNative.cpp"));
            Assert.True(dracoNativeLines.Any(l => l.IndexOf("#ifndef _WIN32", StringComparison.Ordinal) >= 0));
            Assert.True(dracoNativeLines.Any(l => l.IndexOf("Windows-only Unity native plugin", StringComparison.Ordinal) >= 0));

            var dracoProbeLines = File.ReadAllLines(RepoPath("Scripts/native/draco_probe/draco_probe_encoder.cpp"));
            Assert.True(dracoProbeLines.Any(l => l.IndexOf("Draco POINT_CLOUD probe encoder helper", StringComparison.Ordinal) >= 0));
            Assert.True(dracoProbeLines.Any(l => l.IndexOf("if (point_count == 0)", StringComparison.Ordinal) >= 0));
            Assert.True(dracoProbeLines.Any(l => l.IndexOf("WriteUint32(0)", StringComparison.Ordinal) >= 0));

            var openH264ProbeLines = File.ReadAllLines(RepoPath("Scripts/native/openh264_probe/openh264_probe_encoder.cpp"));
            Assert.True(openH264ProbeLines.Any(l => l.IndexOf("enum class FrameReadStatus", StringComparison.Ordinal) >= 0));
            Assert.True(openH264ProbeLines.Any(l => l.IndexOf("PartialFrame", StringComparison.Ordinal) >= 0));
            Assert.True(openH264ProbeLines.Any(l => l.IndexOf("--openh264-dll is ignored on non-Windows builds", StringComparison.Ordinal) >= 0));

            var serializerRegistry = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2CdrSerializerRegistry.g.cs", null);
            RequireLiteralPresent(CollectStrings(serializerRegistry), "does not have a deterministic sample factory");

            var catalog = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/FoxgloveRos2MsgSchemaCatalog.cs", null);
            Assert.Contains(catalog.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "BySchemaName.TryGetValue"
                    && inv.ArgumentList.Arguments.Count == 2);

            var csproj = XDocument.Load(RepoPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var includes = csproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .ToList();
            Assert.Contains("Phase134_31Validation.cs", includes);
        }

        [Fact]
        public void VideoSidecarArchitectureContracts()
        {
            var mfMain = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs", null);
            var mfCom = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.ComInterop.cs", null);
            var mfLifecycle = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.Lifecycle.cs", null);
            var mfNative = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.NativeLifecycle.cs", null);
            var mfOutput = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.Output.cs", null);
            var mfTrees = new[] { mfMain, mfCom, mfLifecycle, mfNative, mfOutput };
            var createSample = RequireMethod(mfNative, "CreateSample");
            Assert.Contains(createSample.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "sampleReturned"
                    && v.Initializer != null
                    && v.Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(createSample.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "sampleReturned"
                    && a.Right.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Contains(createSample.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is PrefixUnaryExpressionSyntax u
                    && u.IsKind(SyntaxKind.LogicalNotExpression)
                    && u.Operand.ToString() == "sampleReturned"
                    && s.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                        .Any(i => i.Expression.ToString().EndsWith("ReleaseComObject", StringComparison.Ordinal)
                            && i.ArgumentList.Arguments.Count == 1
                            && i.ArgumentList.Arguments[0].Expression.ToString() == "sample"));

            var mfIds = new HashSet<string>(mfTrees.SelectMany(t => CollectIdentifiers(t)), StringComparer.Ordinal);
            foreach (var token in new[]
            {
                "MaxConsecutiveOutputStreamChanges",
                "HandleOutputStreamChange",
                "GetOutputAvailableType",
                "SetOutputType",
                "TrySubmitFrameCore",
                "EncoderWorkerMain",
                "ReleaseEncoderResources",
            })
            {
                Assert.Contains(token, mfIds);
            }
            Assert.Contains(mfLifecycle.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_workerInitialized.Wait"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "StartupTimeoutMs");
            Assert.Contains(mfNative.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LogicalAndExpression)
                    && b.Left.ToString() == "worker != null"
                    && b.Right.ToString() == "worker.IsAlive");

            var pipeline = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs", null);
            var submit = RequireMethod(pipeline, "SubmitVideoFrame");
            Assert.Contains(submit.ConstraintClauses,
                cc => cc.Name.Identifier.ValueText == "TFrameBytes"
                    && cc.Constraints.Any(c => c is ClassOrStructConstraintSyntax sc && sc.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword))
                    && cc.Constraints.Any(c => c is TypeConstraintSyntax tc && tc.Type.ToString() == "ICameraVideoFrameBytesSource"));
            Assert.Contains(submit.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "frameBytes.Length <= 0");
            Assert.Contains(submit.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "frameBytes.CopyTo"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "_rgbScratch");
            var pipelineIds = CollectIdentifiers(pipeline);
            foreach (var token in new[]
            {
                "_i420Scratch",
                "EnsureI420Scratch",
                "SupportsRgbFrameSource",
                "TrySubmitRgbFrame",
                "TrySubmitFrame",
            })
            {
                Assert.Contains(token, pipelineIds);
            }

            var openH264 = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/OpenH264EncoderSidecar.cs", null);
            var openWorker = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/Decomposed/OpenH264EncoderSidecar/WorkerLifecycle.cs", null);
            var openIds = CollectIdentifiers(openH264);
            Assert.Contains("ICameraVideoRgbFrameSourceSidecar", openIds);
            Assert.Contains("TrySubmitRgbFrame", openIds);
            Assert.Contains(openWorker.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "frame" && ma.Name.Identifier.ValueText == "IsRgb24");
            Assert.Contains(openWorker.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "Rgb24ToI420Converter"
                    && ma.Name.Identifier.ValueText == "TryConvertRgb24ToI420");
            Assert.Contains(openH264.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Buffer.BlockCopy"
                    && inv.ArgumentList.Arguments.Count == 5
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "frame"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "0"
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "copy"
                    && inv.ArgumentList.Arguments[3].Expression.ToString() == "0"
                    && inv.ArgumentList.Arguments[4].Expression.ToString() == "frame.Length");
            var openReader = RequireMethod(openWorker, "RunStdoutReaderForSession");
            Assert.Contains(openReader.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "header"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "new byte[4]");
            Assert.Contains(openReader.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ReadLittleEndianLength"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "header");
            var openProtocol = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/Decomposed/OpenH264EncoderSidecar/ProtocolAndOutput.cs", null);
            var readLength = RequireMethod(openProtocol, "ReadLittleEndianLength");
            Assert.Empty(readLength.DescendantNodes().OfType<ArrayCreationExpressionSyntax>());
            Assert.Empty(readLength.DescendantNodes().OfType<ImplicitArrayCreationExpressionSyntax>());
            Assert.Empty(readLength.DescendantNodes().OfType<StackAllocArrayCreationExpressionSyntax>());

            var normalizer = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/H264AccessUnitNormalizer.cs", null);
            var tryNorm = RequireMethod(normalizer, "TryNormalizeSample");
            var buildAnnexB = RequireMethod(normalizer, "BuildAnnexB");
            Assert.Contains(tryNorm.DescendantNodes().OfType<ForEachStatementSyntax>(),
                fe => fe.Identifier.ValueText == "nal" && fe.Expression.ToString() == "nals");
            Assert.Contains(buildAnnexB.DescendantNodes().OfType<ForEachStatementSyntax>(),
                fe => fe.Identifier.ValueText == "nal" && fe.Expression.ToString() == "nals");

            var h264 = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/FfmpegH264EncoderSidecar.cs", null);
            var h265 = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/FfmpegH265EncoderSidecar.cs", null);
            Assert.Contains(h264.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryEnqueueFrame" && m.TypeParameterList != null);
            Assert.Contains(h265.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryEnqueueFrame" && m.TypeParameterList != null);

            var session = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/CameraVideoSidecarSession.cs", null);
            Assert.Contains("ICameraVideoSidecarDeferredCleanup", CollectIdentifiers(session));
            Assert.Contains(session.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CameraVideoSidecarRetirementRegistry.Retire");
            Assert.Contains(session.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CameraVideoSidecarRetirementRegistry.Poll");
        }

        [Fact]
        public void RemoteTimelineAndManagerControlsContracts()
        {
            VerifyScriptContractPin();

            var manager = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs", null);
            Assert.Contains(manager.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "_enableRemoteMcapFileServer");
            Assert.Contains(manager.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "_remoteMcapFileServerPort"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "8891");
            Assert.Contains(manager.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "_disableLivePublishers"
                    && (v.Initializer == null || v.Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression)));

            var editor = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs", null);
            var editorStrings = CollectStrings(editor);
            foreach (var label in new[]
            {
                "Foxglove Timeline Replay",
                "Foxglove as Replay Timeline",
                "Unity Replay Sync",
                "Copy Foxglove URL",
                "Open in Foxglove",
                "/v1/files/",
                "Foxglove as Replay Timeline is on",
                "Replay Auto Play is unavailable",
                "_enableRemoteMcapFileServer",
            })
            {
                RequireLiteralPresent(editorStrings, label);
            }
            Assert.True(editorStrings.Any(s => s.IndexOf("Foxglove can load it and control replay time", StringComparison.OrdinalIgnoreCase) >= 0));
            Assert.True(editorStrings.Any(s => s.IndexOf("Replay Auto Play is disabled", StringComparison.OrdinalIgnoreCase) >= 0));
            Assert.True(editorStrings.Any(s => s.IndexOf("foxglove", StringComparison.OrdinalIgnoreCase) >= 0));
            foreach (var forbidden in new[] { "Open Local MCAP", "Copy Manifest URL", "Use Foxglove as Replay Timeline", "FindFoxgloveCliExecutable" })
            {
                Assert.DoesNotContain(editorStrings, s => s.IndexOf(forbidden, StringComparison.Ordinal) >= 0);
            }
            Assert.DoesNotContain("FindFoxgloveCliExecutable", CollectIdentifiers(editor));
            Assert.Contains(editor.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "remoteFileServerEnabled"
                    && v.Initializer != null
                    && v.Initializer.Value is InvocationExpressionSyntax call
                    && call.Expression.ToString() == "GetBool"
                    && call.ArgumentList.Arguments.Count == 1
                    && IsStringLiteral(call.ArgumentList.Arguments[0].Expression, "_enableRemoteMcapFileServer"));
            Assert.Contains(editor.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString().EndsWith("DisabledScope", StringComparison.Ordinal)
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.Count == 1
                    && oc.ArgumentList.Arguments[0].Expression.ToString() == "remoteFileServerEnabled");
            Assert.Contains(editor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FoxgloveAppUrl.BuildRemoteFileDesktopUrl"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "remoteUrl");
            Assert.Contains(editor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Application.OpenURL"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "foxgloveUrl");

            var setup = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Setup.cs", null);
            Assert.Contains(setup.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LogicalAndExpression)
                    && b.Left.ToString() == "_replayAutoPlay"
                    && b.Right.ToString() == "!_enableRemoteMcapFileServer");
            RequireLiteralPresent(CollectStrings(setup), "Replay Auto Play ignored");

            var csproj = XDocument.Load(RepoPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var includes = csproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .ToList();
            Assert.Contains("Phase139CValidation.cs", includes);
        }

        private static void VerifyScriptContractPin()
        {
            var fullPath = RepoPath(ScriptTestPath);
            var normalized = File.ReadAllText(fullPath, Encoding.UTF8).Replace("\r\n", "\n");
            using (var sha = SHA256.Create())
            {
                var digest = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(normalized)))
                    .Replace("-", string.Empty)
                    .ToLowerInvariant();
                Assert.Equal(ScriptTestSha256, digest);
            }

            var invLines = File.ReadAllLines(RepoPath("Scripts/release/regression_inventory.py"));
            var regLines = File.ReadAllLines(RepoPath("Scripts/release/regression_checks/test_regression_inventory.py"));
            Assert.True(invLines.Any(l => l.IndexOf("\"" + ScriptTestModule + "\"", StringComparison.Ordinal) >= 0));
            Assert.True(regLines.Any(l => l.IndexOf("\"" + ScriptTestModule + "\"", StringComparison.Ordinal) >= 0));
        }

        private static MethodDeclarationSyntax RequireMethod(SyntaxNode root, string methodName)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == methodName);
            Assert.NotNull(method);
            return method;
        }

        private static void RequireLiteralPresent(List<string> literals, string needle)
        {
            Assert.True(literals.Any(s => s.IndexOf(needle, StringComparison.Ordinal) >= 0), "Missing literal: " + needle);
        }

        private static bool IsStringLiteral(ExpressionSyntax expr, string expected)
            => expr is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static HashSet<string> CollectIdentifiers(SyntaxNode root)
            => new HashSet<string>(
                root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText),
                StringComparer.Ordinal);

        private static List<string> CollectStrings(SyntaxNode root)
            => root.DescendantTokens()
                .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                .Select(t => t.ValueText)
                .ToList();

        private static string RepoPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode ParseTree(string relativePath, string[] symbols)
        {
            var fullPath = RepoPath(relativePath);
            var options = symbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }
    }
}
