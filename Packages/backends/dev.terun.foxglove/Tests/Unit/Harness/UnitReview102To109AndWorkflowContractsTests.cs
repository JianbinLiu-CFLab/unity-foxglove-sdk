// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-U3 structured workflow, config, doc, and Roslyn contracts for Phase 173-102 through 173-109.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Structured workflow, JSON, Markdown, Python AST, and Roslyn AST contracts replacing
    /// raw source-text assertions in Phase 173-102 through Phase 173-109 unit review suites.
    /// </summary>
    [Trait("Phase", "233-U3")]
    [Trait("Domain", "Harness")]
    public sealed class UnitReview102To109AndWorkflowContractsTests
    {
        private const string CliValidationAstScript =
            "import ast, json, pathlib, sys\n"
            + "tree = ast.parse(pathlib.Path(sys.argv[1]).read_text(encoding='utf-8'), filename=sys.argv[1])\n"
            + "has_script = False\n"
            + "has_result_assign = False\n"
            + "for n in ast.walk(tree):\n"
            + "    if isinstance(n, ast.Constant) and n.value == 'Scripts/package/validate_local_entrypoints.py':\n"
            + "        has_script = True\n"
            + "    if isinstance(n, ast.Assign):\n"
            + "        for t in n.targets:\n"
            + "            if isinstance(t, ast.Subscript) and isinstance(t.value, ast.Name) and t.value.id == 'results':\n"
            + "                sl = t.slice\n"
            + "                if isinstance(sl, ast.Constant) and sl.value == 'validate-entrypoints':\n"
            + "                    has_result_assign = True\n"
            + "print(json.dumps({'has_script': has_script, 'has_result_assign': has_result_assign}))\n";

        /// <summary>
        /// Verifies the dotnet workflow package lane, MCAP upload warning mode, analyzer long-path
        /// ordering, Win64 typesupport validation, and performance threshold Gen2 ceilings.
        /// </summary>
        [Fact]
        public void Phase173102WorkflowAndPerformanceThresholdContractsHold()
        {
            var workflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/dotnet-tests.yml");

            var allSteps = workflow.Jobs.Values.SelectMany(job => job.Steps).ToArray();
            Assert.True(
                allSteps.Any(step => U3WfHasRunLine(step.Run, "python3 -B Scripts/release/run_ci.py --only packages")),
                "dotnet-tests.yml must run Scripts/release/run_ci.py --only packages.");

            using (var cliCheck = U3WfRunPythonJsonQuery(CliValidationAstScript, "Scripts/release/run_ci/cli.py"))
            {
                Assert.True(cliCheck.RootElement.GetProperty("has_script").GetBoolean(),
                    "run_ci/cli.py must invoke Scripts/package/validate_local_entrypoints.py.");
                Assert.True(cliCheck.RootElement.GetProperty("has_result_assign").GetBoolean(),
                    "run_ci/cli.py must assign results['validate-entrypoints'].");
            }

            var uploadStep = Assert.Single(
                allSteps.Where(step => string.Equals(step.Name, "Upload MCAP differential report", StringComparison.Ordinal)));
            Assert.NotNull(uploadStep.With);
            Assert.Equal("warn", uploadStep.With.GetScalar("if-no-files-found"));
            Assert.NotEqual("error", uploadStep.With.GetScalar("if-no-files-found"));

            Assert.True(workflow.Jobs.TryGetValue("analyzer-freshness", out var analyzerJob),
                "dotnet-tests.yml must define the analyzer-freshness job.");
            var longPathIndex = U3WfFindStepIndex(
                analyzerJob.Steps,
                step => string.Equals(step.Name, "Enable Git long-path support", StringComparison.Ordinal));
            var checkoutIndex = U3WfFindStepIndex(
                analyzerJob.Steps,
                step => step.Uses.StartsWith("actions/checkout@", StringComparison.Ordinal));
            Assert.True(longPathIndex >= 0, "analyzer-freshness must include Enable Git long-path support.");
            Assert.True(checkoutIndex >= 0, "analyzer-freshness must include actions/checkout.");
            Assert.True(longPathIndex < checkoutIndex, "Git long-path support must be enabled before checkout.");
            Assert.True(
                U3WfHasRunLine(analyzerJob.Steps[longPathIndex].Run, "git config --global core.longpaths true"),
                "Enable Git long-path support step must set core.longpaths true.");

            var win64Step = Assert.Single(
                analyzerJob.Steps.Where(step =>
                    string.Equals(step.Name, "Validate Phase181 Win64 custom ROS2 typesupport identities", StringComparison.Ordinal)));
            Assert.True(
                U3WfHasRunSegment(
                    win64Step.Run,
                    "validate_terun_custom_typesupport_addon.py --distro lyrical --require-rmw rmw_zenoh_cpp"),
                "Win64 typesupport validation step must validate lyrical rmw_zenoh_cpp.");

            using (var thresholds = StructuredConfigContract.LoadJsonDocument(
                "Packages/backends/dev.terun.foxglove/Tests/Performance/performance-thresholds.json"))
            {
                U3WfAssertNoJsonIntPropertyEquals(thresholds.RootElement, "maxGen2Collections", 1000);
            }
        }

        /// <summary>
        /// Verifies Phase 173-103, 173-104, 173-105, 173-106, and 173-107 negative C#, JSON,
        /// and structured Markdown contracts.
        /// </summary>
        [Fact]
        public void Phase173103To107ReviewContractsHold()
        {
            var mirrorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/RemoteGatewayMirrorSink.cs");
            foreach (var root in mirrorRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(field =>
                        string.Equals(field.Declaration.Type.ToString(), "bool", StringComparison.Ordinal)
                        && field.Declaration.Variables.Any(v =>
                            string.Equals(v.Identifier.ValueText, "_disposed", StringComparison.Ordinal))),
                    "RemoteGatewayMirrorSink must use atomic int dispose state rather than a bool _disposed field.");
            }

            var timingRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraReadbackTiming.cs");
            foreach (var root in timingRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(binary =>
                        binary.IsKind(SyntaxKind.ModuloExpression)
                        && binary.Left is PostfixUnaryExpressionSyntax post
                        && post.IsKind(SyntaxKind.PostIncrementExpression)
                        && string.Equals(post.Operand.ToString(), "_nextSlot", StringComparison.Ordinal)),
                    "CameraReadbackTiming must not use unbounded _nextSlot++ % length arithmetic.");
            }

            var basicVizDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/en/05_Verifying_Basic_Visualization.md");
            Assert.True(basicVizDoc.HasInlineCodeToken("ws://127.0.0.1:<configured port>"),
                "Basic visualization docs must document ws://127.0.0.1:<configured port>.");
            Assert.True(basicVizDoc.HasInlineCodeToken("8765"),
                "Basic visualization docs must document default port 8765.");
            Assert.True(
                basicVizDoc.ProseLines.Any(line =>
                    line.IndexOf("The default port is `8765`.", StringComparison.Ordinal) >= 0),
                "Basic visualization docs must state 'The default port is `8765`.'.");

            var cameraBindingRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityCameraBindingBase.cs");
            foreach (var root in cameraBindingRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<CatchClauseSyntax>().Any(clause =>
                        clause.Block.Statements.Count == 0),
                    "Ros2ForUnityCameraBindingBase must not swallow exceptions in empty catch blocks.");
            }

            var zhWssDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/zh/15_Secure_WSS.md");
            var tokenSection = zhWssDoc.GetSectionLines("6. Shared Token 限制");
            Assert.NotEmpty(tokenSection);
            foreach (var surface in new[] { "浏览器历史", "代理日志", "客户端诊断信息" })
            {
                Assert.True(
                    tokenSection.Any(line => line.IndexOf(surface, StringComparison.Ordinal) >= 0),
                    "zh/15_Secure_WSS.md must list token leak surface: " + surface);
            }

            var replayAdapterTestRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Replay/ReplayObjectAdapterProtobufTests.cs");
            RoslynNegativeContractAssert.AssertNoTypeReference(replayAdapterTestRoots, "DirectoryNotFoundException");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                replayAdapterTestRoots,
                "BaseDirectory",
                node => node is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "AppContext", StringComparison.Ordinal));

            var sharedClockRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveSharedSensorClock.cs");
            foreach (var root in sharedClockRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<CheckedExpressionSyntax>().Any(checkedExpr =>
                        checkedExpr.DescendantNodes().OfType<IdentifierNameSyntax>()
                            .Any(id => string.Equals(id.Identifier.ValueText, "_epochUnixNs", StringComparison.Ordinal))
                        && checkedExpr.DescendantNodes().OfType<InvocationExpressionSyntax>()
                            .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                                && string.Equals(ma.Name.Identifier.ValueText, "Round", StringComparison.Ordinal))),
                    "FoxgloveSharedSensorClock must guard double-to-ulong overflow instead of checked(_epochUnixNs + (ulong)Math.Round(...)).");
            }

            var transportProviderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2TransportProvider.cs");
            foreach (var root in transportProviderRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(field =>
                        field.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                        && string.Equals(field.Declaration.Type.ToString(), "FoxgloveManager", StringComparison.Ordinal)),
                    "TerunRos2TransportProvider must not declare a static FoxgloveManager field.");
                Assert.False(
                    root.DescendantNodes().OfType<PropertyDeclarationSyntax>().Any(prop =>
                        prop.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                        && string.Equals(prop.Type.ToString(), "FoxgloveManager", StringComparison.Ordinal)),
                    "TerunRos2TransportProvider must not declare a static FoxgloveManager property.");
            }

            using (var gatewayArtifact = StructuredConfigContract.LoadJsonDocument(
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/Plugins/Windows/x86_64/foxglove-gateway-native-artifact.json"))
            {
                U3WfAssertNoJsonStringMatches(
                    gatewayArtifact.RootElement,
                    val => val.IndexOf("u2fg171target", StringComparison.OrdinalIgnoreCase) >= 0,
                    "Remote gateway artifact metadata must not commit local Cargo target paths.");
            }

            var samplePointCloudRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Samples~/Ros2BridgeSample/Scripts/Ros2BridgeSamplePointCloud.cs");
            foreach (var root in samplePointCloudRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(binary =>
                        binary.IsKind(SyntaxKind.EqualsExpression)
                        && ((string.Equals(binary.Left.ToString(), "_points", StringComparison.Ordinal)
                                && binary.Right.IsKind(SyntaxKind.NullLiteralExpression))
                            || (binary.Left.IsKind(SyntaxKind.NullLiteralExpression)
                                && string.Equals(binary.Right.ToString(), "_points", StringComparison.Ordinal)))),
                    "Ros2BridgeSamplePointCloud must not branch on _points == null.");
            }
        }

        /// <summary>
        /// Verifies Phase 173-109 third-party notices, backfill query defaults, logger formatting,
        /// secret source priority docs, trailer field visibility, and native backend placeholder contracts.
        /// </summary>
        [Fact]
        public void Phase173109NoticesDocsAndRuntimeContractsHold()
        {
            var noticeDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove.gateway.win64/THIRD_PARTY_NOTICES.md");
            Assert.True(
                noticeDoc.ProseLines.Any(line =>
                    line.IndexOf("Preview redistribution boundary", StringComparison.Ordinal) >= 0),
                "THIRD_PARTY_NOTICES.md must declare the Preview redistribution boundary.");
            Assert.False(
                noticeDoc.ProseLines.Any(line =>
                    line.IndexOf("Before publishing this package", StringComparison.Ordinal) >= 0),
                "THIRD_PARTY_NOTICES.md must not retain obsolete 'Before publishing this package' phrasing.");

            var dataLoaderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            foreach (var root in dataLoaderRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(assign =>
                        string.Equals(assign.Left.ToString(), "query", StringComparison.Ordinal)
                        && assign.Right is BinaryExpressionSyntax coalesce
                        && coalesce.IsKind(SyntaxKind.CoalesceExpression)
                        && coalesce.Right is ObjectCreationExpressionSyntax creation
                        && string.Equals(creation.Type.ToString(), "McapDataLoaderBackfillQuery", StringComparison.Ordinal)),
                    "McapDataLoader must not allocate a fresh McapDataLoaderBackfillQuery via null-coalescing assignment.");
            }

            foreach (var loggerPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Components/Logging/FoxgloveLogger.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Core/Abstractions/IFoxgloveLogger.cs",
                     })
            {
                var loggerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(loggerPath);
                foreach (var root in loggerRoots)
                {
                    Assert.False(
                        root.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>().Any(interp =>
                            interp.Contents.Count > 0
                            && interp.Contents[0] is InterpolatedStringTextSyntax text
                            && text.TextToken.ValueText.StartsWith("[Foxglove]", StringComparison.Ordinal)),
                        loggerPath + " must not use interpolated $\"[Foxglove]...\" strings.");
                }
            }

            var expectedSecrets = new[]
            {
                "FOXGLOVE_SHARED_TOKEN",
                "FOXGLOVE_CERTIFICATE_PASSWORD",
                "FOXGLOVE_REPLAY_CURSOR_TOKEN",
                "FOXGLOVE_REMOTE_MCAP_TOKEN",
            };
            foreach (var docPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/README.md",
                         "Packages/backends/dev.terun.foxglove/Documentation~/en/12_Inspector_Reference.md",
                     })
            {
                var doc = MarkdownContractDocument.LoadRepositoryFile(docPath);
                Assert.True(
                    doc.ProseLines.Any(line =>
                        line.IndexOf("environment variables take priority", StringComparison.OrdinalIgnoreCase) >= 0),
                    docPath + " must document that environment variables take priority.");
                foreach (var secret in expectedSecrets)
                {
                    Assert.True(
                        doc.HasInlineCodeToken(secret),
                        docPath + " must document inline code token `" + secret + "`.");
                }
            }

            var trailerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapTrailerInfo.cs");
            foreach (var root in trailerRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(field =>
                        field.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                        && field.Declaration.Variables.Any(v =>
                            string.Equals(v.Identifier.ValueText, "FooterOffset", StringComparison.Ordinal))),
                    "McapTrailerInfo must not expose FooterOffset as a public field.");
                Assert.False(
                    root.DescendantNodes().OfType<PropertyDeclarationSyntax>().Any(prop =>
                        prop.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                        && string.Equals(prop.Identifier.ValueText, "FooterOffset", StringComparison.Ordinal)),
                    "McapTrailerInfo must not expose FooterOffset as a public property.");
            }

            var nativeBackendRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Transport/Native/NativeFoxgloveBackend.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(nativeBackendRoots, "RequiresNativePlugin");
            RoslynNegativeContractAssert.AssertNoMemberAccess(nativeBackendRoots, "RequiresNativePlugin");
        }

        /// <summary>
        /// Self-verifies that forbidden member declarations (property, field, method) on placeholder
        /// types are caught even when never referenced elsewhere in the file.
        /// </summary>
        [Fact]
        public void MemberDeclarationNegativeGuardRejectsUnreferencedDeclarations()
        {
            var propDecl = CSharpSyntaxTree.ParseText(
                "internal class NativeFoxgloveBackend { public bool RequiresNativePlugin => true; }")
                .GetCompilationUnitRoot();
            Assert.ThrowsAny<Exception>(() =>
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(new[] { propDecl }, "RequiresNativePlugin"));

            var methodDecl = CSharpSyntaxTree.ParseText(
                "internal static class Policy { internal static bool CadenceAllowed() => true; }")
                .GetCompilationUnitRoot();
            Assert.ThrowsAny<Exception>(() =>
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(new[] { methodDecl }, "CadenceAllowed"));
        }

        private static bool U3WfHasRunLine(string runScript, string exactCommandLine)
        {
            if (string.IsNullOrEmpty(runScript))
                return false;
            var lines = runScript.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            return lines.Any(line => string.Equals(line.Trim(), exactCommandLine, StringComparison.Ordinal));
        }

        private static bool U3WfHasRunSegment(string runScript, string requiredSegment)
        {
            if (string.IsNullOrEmpty(runScript))
                return false;
            var lines = runScript.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            return lines.Any(line => line.IndexOf(requiredSegment, StringComparison.Ordinal) >= 0);
        }

        private static int U3WfFindStepIndex(IReadOnlyList<GitHubWorkflowStep> steps, Func<GitHubWorkflowStep, bool> predicate)
        {
            for (var i = 0; i < steps.Count; i++)
            {
                if (predicate(steps[i]))
                    return i;
            }
            return -1;
        }

        private static void U3WfAssertNoJsonIntPropertyEquals(JsonElement element, string propertyName, int forbiddenValue)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in element.EnumerateObject())
                {
                    if (string.Equals(prop.Name, propertyName, StringComparison.Ordinal)
                        && prop.Value.ValueKind == JsonValueKind.Number
                        && prop.Value.TryGetInt32(out var intVal))
                    {
                        Assert.NotEqual(forbiddenValue, intVal);
                    }
                    U3WfAssertNoJsonIntPropertyEquals(prop.Value, propertyName, forbiddenValue);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                    U3WfAssertNoJsonIntPropertyEquals(item, propertyName, forbiddenValue);
            }
        }

        private static void U3WfAssertNoJsonStringMatches(
            JsonElement element,
            Func<string, bool> forbiddenPredicate,
            string failureMessage)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    Assert.False(forbiddenPredicate(element.GetString() ?? string.Empty), failureMessage);
                    break;
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.False(forbiddenPredicate(prop.Name), failureMessage);
                        U3WfAssertNoJsonStringMatches(prop.Value, forbiddenPredicate, failureMessage);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        U3WfAssertNoJsonStringMatches(item, forbiddenPredicate, failureMessage);
                    break;
            }
        }

        private static JsonDocument U3WfRunPythonJsonQuery(string pythonScript, string relativeTargetPath)
        {
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativeTargetPath);
            var pythonExe = U3WfLocatePython();
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(pythonScript);
            psi.ArgumentList.Add(fullPath);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEndAsync();
                var stderr = proc.StandardError.ReadToEndAsync();
                Assert.True(proc.WaitForExit(30000), "Python AST query timed out for " + relativeTargetPath);
                var outputText = stdout.GetAwaiter().GetResult();
                var errorText = stderr.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "Python AST query failed: " + errorText);
                return JsonDocument.Parse(outputText);
            }
        }

        private static string U3WfLocatePython()
        {
            foreach (var candidate in new[] { "python3", "python" })
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("--version");
                    using (var proc = Process.Start(psi))
                    {
                        if (proc != null && proc.WaitForExit(5000) && proc.ExitCode == 0)
                            return candidate;
                    }
                }
                catch
                {
                }
            }
            throw new InvalidOperationException("Neither python3 nor python was found on PATH.");
        }
    }
}
