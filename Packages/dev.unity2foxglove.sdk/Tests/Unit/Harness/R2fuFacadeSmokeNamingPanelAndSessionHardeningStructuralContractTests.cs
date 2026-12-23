// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, JSON, XML, comment-trivia, and structured script contracts for R2FU define installation and facade docs, end-to-end smoke harness surface, validation naming guardrails, FoxRun Publish panel wire separation, and asset/session concurrency budgets.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for R2FU define reconciliation and facade documentation,
    /// end-to-end smoke script surface, validation naming guardrails, FoxRun Publish panel wire
    /// encoding separation, and asset/session concurrency and budget policies.
    /// </summary>
    public sealed class R2fuFacadeSmokeNamingPanelAndSessionHardeningStructuralContractTests
    {
        private const string RuntimeTestsCsprojRelPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";

        /// <summary>
        /// Verifies batch-mode guards and error logging in the R2FU define installer, manifest and
        /// lock-file package-selection wiring, autoReferenced asmdef policy, and facade XML docs.
        /// </summary>
        [Fact]
        public void R2fuDefineInstallerSelectionAndFacadeDocContractsHold()
        {
            var installer = ParseTree(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeDefineInstaller.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN");
            var batchMethod = FindMethod(installer, "ReconcileCompileSymbolForBatch");
            Assert.Contains(batchMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "!Application.isBatchMode");
            Assert.True(HasCall(batchMethod, "EditorApplication.Exit", "exitCode"));
            Assert.True(HasCall(batchMethod, "Debug.LogError", "FormatFailureMessage(\"batch reconciliation\", ex)"));

            var safeMethod = FindMethod(installer, "ReconcileCompileSymbolSafely");
            Assert.True(HasCall(safeMethod, "Debug.LogError", "FormatFailureMessage(\"editor delayCall reconciliation\", ex)"));
            var reconcileMethod = FindMethod(installer, "ReconcileCompileSymbol");
            Assert.True(HasCall(reconcileMethod, "Ros2ForUnityRuntimeSelection.GetStatus"));

            var selection = ParseTree(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN");
            Assert.True(HasCallAnyArgs(selection, "ReadManifestRuntimePackages"));
            var switchMethod = FindMethod(selection, "SwitchActiveRuntimePackage");
            Assert.True(HasCallAnyArgs(switchMethod, "Client.Resolve"));

            var manifest = ParseTree(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Decomposed/Ros2ForUnityRuntimeSelection/Manifest.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN");
            Assert.True(HasCall(manifest, "Path.Combine", "projectDirectory", "\"Packages\"", "\"manifest.json\""));
            Assert.NotNull(FindMethod(manifest, "RemoveRuntimePackageDependencies"));
            Assert.NotNull(FindMethod(manifest, "AddRuntimePackageDependency"));

            var discovery = ParseTree(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Decomposed/Ros2ForUnityRuntimeSelection/Discovery.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN");
            Assert.True(HasCall(discovery, "Path.Combine", "projectDirectory", "\"Packages\"", "\"packages-lock.json\""));

            foreach (var asmdefRel in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Unity2Foxglove.Ros2ForUnity.asmdef",
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Unity2Foxglove.Ros2ForUnity.Editor.asmdef",
            })
            {
                using (var doc = JsonDocument.Parse(File.ReadAllText(ResolveFile(asmdefRel))))
                {
                    Assert.True(doc.RootElement.GetProperty("autoReferenced").GetBoolean());
                }
            }

            var contextComments = GatherCommentTrivia(ParseTree("Packages/dev.unity2foxglove.ros2forunity/Runtime/IUnity2FoxgloveRos2Context.cs"));
            Assert.Contains(contextComments, c => c.IndexOf("Facade-only contexts return", StringComparison.Ordinal) >= 0);
            Assert.Contains(contextComments, c => c.IndexOf("after disposal; the shared unavailable singleton remains", StringComparison.Ordinal) >= 0);
            Assert.Contains(contextComments, c => c.IndexOf("Creates or returns a node boundary", StringComparison.Ordinal) >= 0);

            var nodeComments = GatherCommentTrivia(ParseTree("Packages/dev.unity2foxglove.ros2forunity/Runtime/IUnity2FoxgloveRos2Node.cs"));
            Assert.Contains(nodeComments, c => c.IndexOf("returned disposable intentionally remains", StringComparison.Ordinal) >= 0);

            var pubComments = GatherCommentTrivia(ParseTree("Packages/dev.unity2foxglove.ros2forunity/Runtime/IUnity2FoxgloveRos2Publisher.cs"));
            Assert.Contains(pubComments, c => c.IndexOf("return <c>false</c> with a concise", StringComparison.Ordinal) >= 0);

            var subComments = GatherCommentTrivia(ParseTree("Packages/dev.unity2foxglove.ros2forunity/Runtime/IUnity2FoxgloveRos2Subscription.cs"));
            Assert.Contains(subComments, c => c.IndexOf("Message type information is consumed", StringComparison.Ordinal) >= 0);

            var factoryComments = GatherCommentTrivia(ParseTree("Packages/dev.unity2foxglove.ros2forunity/Runtime/Unity2FoxgloveRos2ContextFactory.cs"));
            Assert.Contains(factoryComments, c => c.IndexOf("always returns the shared unavailable", StringComparison.Ordinal) >= 0);

            var unavailable = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Runtime/Unity2FoxgloveRos2UnavailableContext.cs");
            var unavailableComments = GatherCommentTrivia(unavailable);
            Assert.Contains(unavailableComments, c => c.IndexOf("intentionally keeps <see cref=\"Status\"/>", StringComparison.Ordinal) >= 0);
            Assert.True(HasCall(unavailable, "Unity2FoxgloveRos2UnavailableContext.NormalizeTopic", "topic"));
        }

        /// <summary>
        /// Verifies the split end-to-end smoke script exposes the Foxglove subprotocol, modes,
        /// scenarios, self-test flags, current sensor topics, Jazzy helper notes, and csproj entry.
        /// </summary>
        [Fact]
        public void EndToEndSmokeScriptSurfaceAndProjectWiringContractsHold()
        {
            var entryLines = File.ReadAllLines(ResolveFile("Scripts/smoke/replay/phase139_e2e_integration_smoke.py"));
            var splitDir = Path.Combine(
                Path.GetDirectoryName(ResolveFile("Scripts/smoke/replay/phase139_e2e_integration_smoke.py")),
                "phase139_e2e_integration_smoke");
            var allLines = entryLines
                .Concat(Directory.GetFiles(splitDir, "*.py")
                    .OrderBy(p => p, StringComparer.Ordinal)
                    .SelectMany(p => File.ReadAllLines(p)))
                .ToList();

            foreach (var needle in new[]
            {
                "foxglove.sdk.v1",
                "\"--mode\"",
                "\"websocket-core\"",
                "\"ros2-native\"",
                "\"--scenario\"",
                "maze-websocket-default",
                "\"--json-out\"",
                "\"--self-test\"",
                "/imu/data",
                "/unity/point_cloud2",
                "/unity/point_cloud2_deskewed",
                "/unity/sensor/camera/image",
                "_ros2_windows_env",
                "rclpy",
            })
            {
                Assert.Contains(allLines, l => l.IndexOf(needle, StringComparison.Ordinal) >= 0);
            }

            Assert.Contains(allLines, l =>
                l.IndexOf("not SLAM input", StringComparison.Ordinal) >= 0
                || l.IndexOf("not a SLAM input", StringComparison.Ordinal) >= 0);

            AssertRuntimeProjectIncludes("Phase139Validation.cs");
        }

        /// <summary>
        /// Verifies package validator filename-cutoff constants, enforcement call site in main(),
        /// regression test coverage, and runtime csproj inclusion for validation naming guards.
        /// </summary>
        [Fact]
        public void ValidationNamingGuardrailConstantsAndTestsContractsHold()
        {
            var foundationLines = File.ReadAllLines(ResolveFile("Scripts/package/validate_unity_package/foundation.py"));
            Assert.Contains(foundationLines, l => l.StartsWith("VALIDATION_PHASE_FILENAME_RE =", StringComparison.Ordinal));
            Assert.Contains(foundationLines, l => l.StartsWith("VALIDATION_PHASE_FILENAME_INDEX_RE =", StringComparison.Ordinal));
            Assert.Contains(foundationLines, l => l.Trim() == "LEGACY_VALIDATION_FILENAME_CUTOFF_PHASE = 164");
            Assert.Contains(foundationLines, l => l.Trim() == "LEGACY_VALIDATION_FILENAME_CUTOFF_INDEX = 58");

            var contentLines = File.ReadAllLines(ResolveFile("Scripts/package/validate_unity_package/content_contracts.py"));
            Assert.Contains(contentLines, l => l.Trim().StartsWith("def check_validation_naming(", StringComparison.Ordinal));
            Assert.Contains(contentLines, l => l.IndexOf("runtime validation source filenames are descriptive", StringComparison.Ordinal) >= 0);
            Assert.Contains(contentLines, l => l.IndexOf("index >= LEGACY_VALIDATION_FILENAME_CUTOFF_INDEX", StringComparison.Ordinal) >= 0);

            var cliLines = File.ReadAllLines(ResolveFile("Scripts/package/validate_unity_package/cli.py"));
            Assert.Contains(cliLines, l => l.Trim() == "package_files = [path for path in package_entries if path.is_file()]");
            Assert.Contains(cliLines, l => l.Trim() == "check_validation_naming(results, package_files)");

            var policyTestLines = File.ReadAllLines(ResolveFile("Scripts/package/regression_checks/test_validate_unity_package/content_policy_tests.py"));
            Assert.Contains(policyTestLines, l => l.Trim().StartsWith("def test_validation_naming_allows_legacy_phase_files(", StringComparison.Ordinal));
            Assert.Contains(policyTestLines, l => l.IndexOf("Phase164_57Validation.cs", StringComparison.Ordinal) >= 0);
            Assert.Contains(policyTestLines, l => l.Trim().StartsWith("def test_validation_naming_rejects_new_phase_files(", StringComparison.Ordinal));
            Assert.Contains(policyTestLines, l => l.IndexOf("Phase164_59Validation.cs", StringComparison.Ordinal) >= 0);
            Assert.Contains(policyTestLines, l => l.IndexOf("Phase164_59FooValidation.cs", StringComparison.Ordinal) >= 0);

            AssertRuntimeProjectIncludes("ValidationNamingGuardsValidation.cs");
        }

        /// <summary>
        /// Verifies FoxRun aggregate message and field attributes, JSON-bytes publish dispatch and
        /// Manager cadence accounting, and aggregate schema metadata propagation.
        /// </summary>
        [Fact]
        public void FoxRunAggregateAttributeAndSchemaInfoContractsHold()
        {
            var msgTree = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Components/Attributes/FoxRunMessageAttribute.cs");
            var msgClass = msgTree.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxRunMessageAttribute");
            Assert.Contains(msgClass.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Contains(msgClass.Modifiers, m => m.IsKind(SyntaxKind.SealedKeyword));
            Assert.Contains(msgClass.AttributeLists.SelectMany(a => a.Attributes),
                a => a.Name.ToString() == "AttributeUsage"
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Any(arg => arg.ToString() == "AttributeTargets.Class")
                    && a.ArgumentList.Arguments.Any(arg => arg.ToString().Replace(" ", string.Empty) == "AllowMultiple=false"));
            Assert.Contains(msgClass.Members.OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Type.ToString() == "string"
                    && p.Identifier.ValueText == "Topic");
            Assert.Contains(msgClass.Members.OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Type.ToString() == "FoxRunPolicy"
                    && p.Identifier.ValueText == "Policy");

            var fieldTree = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Components/Attributes/FoxRunFieldAttribute.cs");
            var fieldClass = fieldTree.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxRunFieldAttribute");
            Assert.Contains(fieldClass.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Contains(fieldClass.Modifiers, m => m.IsKind(SyntaxKind.SealedKeyword));
            Assert.Contains(fieldClass.AttributeLists.SelectMany(a => a.Attributes),
                a => a.Name.ToString() == "AttributeUsage"
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Any(arg =>
                        arg.Expression is BinaryExpressionSyntax bin
                        && bin.IsKind(SyntaxKind.BitwiseOrExpression)
                        && bin.Left.ToString() == "AttributeTargets.Field"
                        && bin.Right.ToString() == "AttributeTargets.Property"));
            Assert.Contains(fieldClass.Members.OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Type.ToString() == "string"
                    && p.Identifier.ValueText == "JsonName");

            var emitter = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/Decomposed/PublishDispatchEmitter/PublishDispatchEmitter.Dispatch.cs");
            Assert.Contains(emitter.DescendantTokens(), t =>
                (t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                && t.ValueText.IndexOf("PublishFoxRunJsonBytes", StringComparison.Ordinal) >= 0);

            var managerPub = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            var publishJsonBytes = FindMethod(managerPub, "PublishFoxRunJsonBytes");
            Assert.Contains(publishJsonBytes.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Equal("void", publishJsonBytes.ReturnType.ToString());
            Assert.True(HasCall(
                publishJsonBytes,
                "_runtime.Publish",
                "channelId",
                "payload ?? System.Array.Empty<byte>()",
                "logTimeNs"));
            Assert.True(HasCall(publishJsonBytes, "RecordPublishCadence", "topic", "JsonEncoding"));

            var schemaField = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunSchemaFieldInfo.cs");
            Assert.Contains(schemaField.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Type.ToString() == "bool"
                    && p.Identifier.ValueText == "Aggregate");

            var writer = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxRunSchemaInfoWriter.cs");
            Assert.Contains(writer.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "field.Aggregate");
        }

        /// <summary>
        /// Verifies bounded asset file reads, atomic graph dirty-flag claiming, single-lock
        /// service registration, client publish and subscription budget constants, and overflow
        /// warning emission.
        /// </summary>
        [Fact]
        public void AssetReadSessionConcurrencyAndBudgetPolicyContractsHold()
        {
            var assetRegistry = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Assets/FoxgloveAssetRegistry.cs");
            var tryReadResolved = FindMethod(assetRegistry, "TryReadResolvedFile");
            Assert.Contains(assetRegistry.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryOpenAssetRootHandle");
            Assert.Contains(tryReadResolved.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.BitwiseOrExpression)
                    && b.Left.ToString() == "FileShare.ReadWrite"
                    && b.Right.ToString() == "FileShare.Delete");

            var graphHandler = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionGraphHandler.cs");
            Assert.True(HasCall(graphHandler, "Interlocked.CompareExchange", "ref _dirty", "0", "1"));

            var serviceRegistry = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Services/FoxgloveServiceRegistry.cs");
            Assert.Contains(serviceRegistry.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_lock"
                    && l.Statement.DescendantNodes().OfType<IfStatementSyntax>().Any(
                        s => s.Condition.ToString() == "handler != null"));

            var clientPublish = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionClientPublishHandler.cs");
            foreach (var name in new[]
            {
                "MaxClientPublishedChannelsPerClient",
                "MaxTotalClientPublishedChannels",
                "MaxClientPublishedSchemaBytes",
            })
            {
                var field = FindFieldDeclarator(clientPublish, name);
                var decl = Assert.IsType<FieldDeclarationSyntax>(field.Parent.Parent);
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            }

            var subscriptions = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Registries/SubscriptionRegistry.cs");
            foreach (var name in new[] { "MaxSubscriptionsPerClient", "MaxTotalSubscriptions" })
            {
                var field = FindFieldDeclarator(subscriptions, name);
                var decl = Assert.IsType<FieldDeclarationSyntax>(field.Parent.Parent);
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            }

            var tryAddSubs = FindMethod(subscriptions, "TryAddSubscriptions");
            Assert.Contains(tryAddSubs.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Equal("bool", tryAddSubs.ReturnType.ToString());

            var sessionConnection = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.Connection.cs");
            Assert.True(HasCall(sessionConnection, "WarnSubscriptionBudgetRejected", "clientId", "error"));
        }

        private static void AssertRuntimeProjectIncludes(string fileName)
        {
            var doc = XDocument.Load(ResolveFile(RuntimeTestsCsprojRelPath));
            var includes = doc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToList();
            Assert.Contains(includes, inc => inc.Replace('\\', '/').EndsWith(fileName, StringComparison.Ordinal));
        }

        private static List<string> GatherCommentTrivia(SyntaxNode root)
        {
            return root.DescendantTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                .Select(t => t.ToFullString())
                .ToList();
        }

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && i.ArgumentList.Arguments.Count == expectedArgs.Length
                    && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok));
        }

        private static bool HasCallAnyArgs(SyntaxNode root, string expressionText)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText);
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
        }
    }
}
