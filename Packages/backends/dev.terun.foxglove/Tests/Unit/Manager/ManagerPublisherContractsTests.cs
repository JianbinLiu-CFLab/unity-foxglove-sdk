// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Manager
// Purpose: Consolidated Manager contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    [Trait("Domain", "Manager")]
    public sealed class ManagerPublisherContractsTests
    {
        /// <summary>
        /// Verifies manager duplicate prevention, origin defaults, teardown ordering, replay scoping,
        /// publisher multi-manager disambiguation, and single-call stacktrace suppression.
        /// </summary>
        [Fact]
        public void RuntimeManagerLifecycleAndPublisherResolutionHold()
        {
            var managerRoot = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.cs");
            var managerClass = managerRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxgloveManager");
            Assert.Contains(managerClass.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Contains(managerClass.Modifiers, m => m.IsKind(SyntaxKind.PartialKeyword));
            Assert.Contains(managerClass.AttributeLists.SelectMany(l => l.Attributes),
                a => a.Name.ToString() == "DisallowMultipleComponent");
            var originsField = managerClass.Members.OfType<FieldDeclarationSyntax>()
                .First(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_allowedBrowserOrigins"));
            Assert.Contains(originsField.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("System.Collections.Generic.List<string>", originsField.Declaration.Type.ToString());
            Assert.Equal("new()", originsField.Declaration.Variables.Single().Initializer.Value.ToString());

            foreach (var callbackName in new[] { "OnDisable", "OnDestroy" })
            {
                var callback = FindMethod(managerClass, callbackName);
                Assert.Contains(callback.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => i.Expression.ToString() == "StopServer"
                        && i.ArgumentList.Arguments.Count == 1
                        && i.ArgumentList.Arguments[0].NameColon?.Name.Identifier.ValueText == "restoreLivePublishers"
                        && i.ArgumentList.Arguments[0].Expression.ToString() == "true");
            }

            var serverRoot = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var stopServer = serverRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "StopServer" && m.ParameterList.Parameters.Count == 1);
            var teardownCall = stopServer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "FoxgloveManagerTeardownState.RunStopServer");
            Assert.True(teardownCall.ArgumentList.Arguments.Count >= 2);
            Assert.Equal("_runtime.Stop", teardownCall.ArgumentList.Arguments[0].Expression.ToString());
            Assert.Equal("_sharedSensorClock.Reset", teardownCall.ArgumentList.Arguments[1].Expression.ToString());

            var setupRoot = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            var disablePubs = FindMethod(setupRoot, "DisableLivePublishers");
            Assert.Contains(disablePubs.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FindObjectsByType<FoxgloveManager>");
            Assert.Contains(disablePubs.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ShouldDisableLivePublisherForReplay");
            var shouldDisable = FindMethod(setupRoot, "ShouldDisableLivePublisherForReplay");
            Assert.Contains(shouldDisable.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "publisher.ConfiguredManager");
            Assert.Contains(shouldDisable.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "publisher.gameObject.scene.handle"
                    && b.Right.ToString() == "gameObject.scene.handle");

            var pubBase = ParseTree(CoreRoot + "/Runtime/Components/Publishing/FoxglovePublisherBase.Configuration.cs");
            var resolveMgr = FindMethod(pubBase, "ResolveManager");
            Assert.Contains(resolveMgr.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ResolveManagerFromCandidates"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "managers");
            Assert.Contains(CollectInterpolatedAndStringText(resolveMgr),
                text => text.Contains("Multiple FoxgloveManager instances found; assign Manager explicitly.", StringComparison.Ordinal));
            var fromCandidates = FindMethod(pubBase, "ResolveManagerFromCandidates");
            Assert.Contains(fromCandidates.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax b
                    && b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "sameSceneCount"
                    && b.Right.ToString() == "1"
                    && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                        .Any(r => r.Expression?.ToString() == "sameSceneManager"));

            var diagRoot = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs");
            var logNoStack = FindMethod(diagRoot, "LogDiagnosticsWithoutStackTrace");
            Assert.Contains(logNoStack.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogFormat"
                    && i.ArgumentList.Arguments.Count == 5
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "LogType.Log"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "LogOption.NoStacktrace");
        }

        [Fact]
        public void PublisherAndChannelLifecycleContracts()
        {
            var publisher = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs", UnityEditorSymbols);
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

            var configuration = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.Configuration.cs", UnityEditorSymbols);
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

            var sysInfo = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxgloveSystemInfoPublisher.cs", UnityEditorSymbols);
            Assert.Contains(sysInfo.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                    && f.Declaration.Type.ToString() == "float"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "MaxPublishRateHz"
                        && v.Initializer?.Value.ToString() == "5f"));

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

            var managerPublishing = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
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

            var managerProviders = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            var managerPublishOrdinary = GetMethod(managerProviders, "PublishOrdinaryTransport");
            Assert.Contains(managerPublishOrdinary.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "TerunTransportPublishRoute"
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "contribution.MessageEncoding")
                    && oc.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "contribution.SchemaEncoding"));

            var managerServer = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var clearSession = GetMethod(managerServer, "ClearPublishingSessionState");
            Assert.Contains(clearSession.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_channelCache.Clear" && inv.ArgumentList.Arguments.Count == 0);

            var managerLifecycle = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            foreach (var lifecycleName in new[] { "OnDisable", "OnDestroy" })
            {
                var lifecycle = GetMethod(managerLifecycle, lifecycleName);
                Assert.Contains(lifecycle.DescendantNodes().OfType<IdentifierNameSyntax>(),
                    id => id.Identifier.ValueText == "EndTerunTransportSession");
            }
        }

        /// <summary>
        /// Verifies Terun publish panel catalog field checks, Manager subscription catalog snapshot
        /// handling, Manager boundary ClientEvent/interface parity, RemoteGateway Publish shape, and
        /// FoxglovePublisherBase.IsReplaySuppressed.
        /// </summary>
        [Fact]
        public void TerunCatalogManagerBoundaryGatewayAndPublisherReplayContractsHold()
        {
            TerunCatalogBoundaryHelper.EnforceTerunPublishPanelCatalogFieldTypes();
            TerunCatalogBoundaryHelper.EnforceTerunManagerSubscriptionCatalogSnapshot();

            var prodEvents = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs");
            var stubEvents = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Fixtures/ManagerProductionBoundaryCompileStubs.cs",
                "MANAGER_PRODUCTION_BOUNDARY");
            var expectedClientEventFields = new HashSet<string>(StringComparer.Ordinal)
            {
                "public readonly ulong Generation",
                "public readonly uint ClientId",
                "public readonly uint ChannelId",
                "public readonly string Topic",
                "public readonly string Encoding",
                "public readonly byte[] Payload",
                "public readonly bool IsConnect",
                "public readonly bool IsMessage",
            };
            var expectedClientEventCtor =
                "private ClientEvent(ulong generation, uint clientId, uint channelId, string topic, string encoding, byte[] payload, bool isConnect, bool isMessage)";
            var expectedClientEventFactories = new HashSet<string>(StringComparer.Ordinal)
            {
                "public static ClientEvent Connect(uint clientId)",
                "public static ClientEvent Connect(ulong generation, uint clientId)",
                "public static ClientEvent Disconnect(uint clientId)",
                "public static ClientEvent Disconnect(ulong generation, uint clientId)",
                "public static ClientEvent Message(uint clientId, uint channelId, string topic, string encoding, byte[] payload)",
                "public static ClientEvent Message(ulong generation, uint clientId, uint channelId, string topic, string encoding, byte[] payload)",
            };
            foreach (var root in new[] { prodEvents, stubEvents })
            {
                var st = root.DescendantNodes().OfType<StructDeclarationSyntax>()
                    .Single(s => s.Identifier.ValueText == "ClientEvent");
                Assert.Equal(
                    new[] { "internal", "readonly" },
                    st.Modifiers.Select(m => m.Text).ToArray());

                var actualFields = st.Members.OfType<FieldDeclarationSyntax>()
                    .SelectMany(f => f.Declaration.Variables.Select(v =>
                        string.Join(" ", f.Modifiers.Select(m => m.Text))
                        + " " + f.Declaration.Type.ToString()
                        + " " + v.Identifier.ValueText))
                    .ToHashSet(StringComparer.Ordinal);
                Assert.Equal(expectedClientEventFields, actualFields);

                var ctors = st.Members.OfType<ConstructorDeclarationSyntax>()
                    .Select(c =>
                        string.Join(" ", c.Modifiers.Select(m => m.Text))
                        + " " + c.Identifier.ValueText
                        + "(" + string.Join(", ", c.ParameterList.Parameters.Select(p =>
                            (p.Modifiers.Count > 0 ? string.Join(" ", p.Modifiers.Select(m => m.Text)) + " " : string.Empty)
                            + p.Type?.ToString() + " " + p.Identifier.ValueText)) + ")")
                    .ToList();
                Assert.Equal(new[] { expectedClientEventCtor }, ctors);

                var actualFactories = st.Members.OfType<MethodDeclarationSyntax>()
                    .Select(m =>
                        string.Join(" ", m.Modifiers.Select(mod => mod.Text))
                        + " " + m.ReturnType.ToString()
                        + " " + m.Identifier.ValueText
                        + "(" + string.Join(", ", m.ParameterList.Parameters.Select(p =>
                            (p.Modifiers.Count > 0 ? string.Join(" ", p.Modifiers.Select(mod => mod.Text)) + " " : string.Empty)
                            + p.Type?.ToString() + " " + p.Identifier.ValueText)) + ")")
                    .ToHashSet(StringComparer.Ordinal);
                Assert.Equal(expectedClientEventFactories, actualFactories);
            }

            var gatewayReg = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/RemoteGatewayChannelRegistry.cs");
            var gatewayPublish = gatewayReg.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Publish");
            Assert.DoesNotContain(gatewayPublish.DescendantNodes().OfType<ImplicitArrayCreationExpressionSyntax>(),
                arr => arr.Initializer.Expressions.Count == 1
                       && arr.Initializer.Expressions[0].ToString() == "logTimeNs");

            var pubBase = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var replayProp = pubBase.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "IsReplaySuppressed");
            Assert.True(replayProp.Modifiers.Any(SyntaxKind.ProtectedKeyword));
            Assert.Equal("bool", replayProp.Type.ToString());
            Assert.Contains(replayProp.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "_replaySuppressed");
            Assert.Contains(replayProp.DescendantNodes().OfType<MemberBindingExpressionSyntax>(),
                m => m.Name.Identifier.ValueText == "SuppressLivePublishersForReplay");
        }

        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        private static string RepoRoot
        {
            get
            {
                var dir = AppContext.BaseDirectory;
                while (!string.IsNullOrEmpty(dir))
                {
                    if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                        return dir;
                    dir = Path.GetDirectoryName(dir);
                }
                throw new DirectoryNotFoundException("Could not locate repository root.");
            }
        }

        private static SyntaxNode ParseTree(string relativePath)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var text = File.ReadAllText(fullPath, Encoding.UTF8);
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols(
                "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN");
            return CSharpSyntaxTree.ParseText(text, options).GetRoot();
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);

        private static List<string> CollectInterpolatedAndStringText(SyntaxNode scope)
        {
            var results = new List<string>();
            foreach (var node in scope.DescendantNodes())
            {
                if (node is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
                    results.Add(lit.Token.ValueText);
                else if (node is InterpolatedStringExpressionSyntax interp)
                    results.Add(string.Concat(interp.Contents.OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText)));
            }
            return results;
        }

        private static readonly string[] UnityEditorSymbols = { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" };

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method!;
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

        private static CompilationUnitSyntax P49CmpParseSingle(string relativePath, params string[] symbols)
        {
            var options = symbols != null && symbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(File.ReadAllText(P49CmpResolveFile(relativePath)), options)
                .GetCompilationUnitRoot();
        }

        private static string P49CmpResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }
    }
}
