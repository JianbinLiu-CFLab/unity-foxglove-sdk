// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class DataTransportInspectorAndReplayAdapterContractsTests
    {
        private static readonly string P41InspRepoRoot = P41InspFindRepoRoot();

        [Fact]
        public void DataTransportInspectorDrawerAndProviderContractsHold()
        {
            var registryRoot = P41InspParse(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/TerunTransportProviderDrawerRegistry.cs");
            var iface = registryRoot.DescendantNodes().OfType<InterfaceDeclarationSyntax>()
                .Single(i => i.Identifier.ValueText == "ITerunTransportProviderDrawer");
            foreach (var (name, typeName) in new[]
            {
                ("TransportId", "string"),
                ("DisplayName", "string"),
                ("Order", "int"),
                ("Capabilities", "TerunTransportCapabilities")
            })
            {
                var prop = iface.Members.OfType<PropertyDeclarationSyntax>()
                    .Single(p => p.Identifier.ValueText == name);
                Assert.Equal(typeName, prop.Type.ToString());
                var accessor = Assert.Single(prop.AccessorList?.Accessors ?? default);
                Assert.True(accessor.IsKind(SyntaxKind.GetAccessorDeclaration));
            }
            var drawersField = registryRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "Drawers")
                    && f.Declaration.Type.ToString().Contains("ITerunTransportProviderDrawer", StringComparison.Ordinal));
            Assert.StartsWith("TerunEditorDefinitionRegistry<", drawersField.Declaration.Type.ToString(), StringComparison.Ordinal);

            var transportIdRoot = P41InspParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Transport/TerunTransportId.cs");
            var wsConst = transportIdRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "Id"));
            Assert.True(P41InspHasExactMods(wsConst, SyntaxKind.PublicKeyword, SyntaxKind.ConstKeyword));
            Assert.Equal("string", wsConst.Declaration.Type.ToString());
            var wsLit = wsConst.Declaration.Variables.Single(v => v.Identifier.ValueText == "Id")
                .Initializer?.Value as LiteralExpressionSyntax;
            Assert.NotNull(wsLit);
            Assert.Equal("foxglove.websocket", wsLit.Token.ValueText);

            var r2fuDrawer = P41InspParse(
                "Packages/ros2/dev.terun.ros2.native/Editor/Native/TerunR2fuProviderDrawer.cs");
            Assert.Equal(
                "TerunRos2TransportProvider.IdValue",
                P41InspSingleProperty(r2fuDrawer, "TransportId").ExpressionBody?.Expression.ToString());
            var displayLit = P41InspSingleProperty(r2fuDrawer, "DisplayName").ExpressionBody?.Expression as LiteralExpressionSyntax;
            Assert.NotNull(displayLit);
            Assert.Equal("ROS 2 Native (R2FU)", displayLit.Token.ValueText);
            var capExpr = P41InspSingleProperty(r2fuDrawer, "Capabilities").ExpressionBody?.Expression.ToString();
            Assert.NotNull(capExpr);
            Assert.Contains("TerunTransportCapabilities.Publish", capExpr, StringComparison.Ordinal);
            Assert.Contains("TerunTransportCapabilities.Subscribe", capExpr, StringComparison.Ordinal);

            var publishDataRoot = P41InspParse(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var shouldEnsure = P41InspSingleMethod(publishDataRoot, "ShouldEnsureProvider");
            Assert.True(P41InspHasExactMods(shouldEnsure, SyntaxKind.PrivateKeyword));
            Assert.Equal("bool", shouldEnsure.ReturnType.ToString());
            Assert.Equal(
                new[] { "ITerunTransportProviderDrawer", "SerializedProperty", "SerializedProperty" },
                shouldEnsure.ParameterList.Parameters.Select(p => p.Type?.ToString()));
            var guardIf = shouldEnsure.DescendantNodes().OfType<IfStatementSyntax>().First();
            Assert.Contains("serializedObject.isEditingMultipleObjects", guardIf.Condition.ToString(), StringComparison.Ordinal);
            Assert.Contains(
                guardIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(),
                r => r.Expression is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.FalseLiteralExpression));
            var shouldEnsureText = shouldEnsure.Body?.ToString() ?? string.Empty;
            Assert.Contains("publishTransportIds != null", shouldEnsureText, StringComparison.Ordinal);
            Assert.Contains("subscribeTransportId != null", shouldEnsureText, StringComparison.Ordinal);
            var finalReturn = shouldEnsure.DescendantNodes().OfType<ReturnStatementSyntax>().Last();
            Assert.Equal("publishSelected || subscribeSelected", finalReturn.Expression?.ToString());

            var editorRoot = P41InspParse(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            foreach (var (fieldName, keyLiteral) in new[]
            {
                ("_dataTransportExpanded", "DataTransport"),
                ("_dataTransportPublishExpanded", "DataTransportPublish"),
                ("_dataTransportSubscribeExpanded", "DataTransportSubscribe")
            })
            {
                Assert.Contains(
                    editorRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == fieldName
                        && a.Right.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                            inv.Expression.ToString() == "InspectorFoldoutKey"
                            && inv.ArgumentList.Arguments.Count == 1
                            && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                            && lit.Token.ValueText == keyLiteral));
            }
        }

        /// <summary>
        /// Runs the Inspector's own rule: a drawer creates its Provider only for a direction that it supports,
        /// that selects its transport ID, and that has one value for all edited objects.
        /// </summary>
        [Fact]
        public void ProviderIsCreatedOnlyForASupportedAndSelectedDirection()
        {
            const string id = "demo.provider";
            const int publish = (int)TerunTransportCapabilities.Publish;
            const int subscribe = (int)TerunTransportCapabilities.Subscribe;
            var selected = new[] { "other.provider", id };
            var other = new[] { "other.provider", "Demo.Provider" };
            var rule = P41InspCompileProviderRule();

            Assert.True(rule(publish, selected, false, "", false, false));
            Assert.True(rule(subscribe, other, false, id, false, false));
            Assert.True(rule(publish | subscribe, selected, true, id, false, false));
            Assert.True(rule(publish | subscribe, selected, false, id, true, false));

            Assert.False(rule(publish, other, false, id, false, false));
            Assert.False(rule(subscribe, selected, false, "Demo.Provider", false, false));
            Assert.False(rule(publish | subscribe, other, false, "other.provider", false, false));
            Assert.False(rule(publish | subscribe, selected, true, id, true, false));
            Assert.False(rule(publish | subscribe, null, false, null, false, false));
            Assert.False(rule(publish | subscribe, selected, false, id, false, true));
        }

        [Fact]
        public void DataTransportInspectorNeutralSerializationAndMigrationContractsHold()
        {
            var providersRoot = P41InspParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            var publishField = providersRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_terunPublishTransportIds"));
            Assert.True(P41InspHasExactMods(publishField, SyntaxKind.PrivateKeyword));
            Assert.Equal("string[]", publishField.Declaration.Type.ToString());
            Assert.Contains(publishField.AttributeLists.SelectMany(al => al.Attributes), a => a.Name.ToString() == "SerializeField");

            var subscribeField = providersRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_terunSubscribeTransportId"));
            Assert.True(P41InspHasExactMods(subscribeField, SyntaxKind.PrivateKeyword));
            Assert.Equal("string", subscribeField.Declaration.Type.ToString());
            Assert.Contains(subscribeField.AttributeLists.SelectMany(al => al.Attributes), a => a.Name.ToString() == "SerializeField");

            var publishProp = P41InspSingleProperty(providersRoot, "ConfiguredTerunPublishTransportIds");
            var publishConditional = publishProp.DescendantNodes().OfType<ConditionalExpressionSyntax>().Single();
            Assert.Contains(
                publishConditional.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TerunTransportSelection.TryCreate");
            Assert.Equal("Array.Empty<TerunTransportId>()", publishConditional.WhenFalse.ToString());

            var subscribeProp = P41InspSingleProperty(providersRoot, "ConfiguredTerunSubscribeTransportId");
            var subscribeConditional = subscribeProp.DescendantNodes().OfType<ConditionalExpressionSyntax>().Single();
            Assert.Contains(
                subscribeConditional.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TerunTransportId.TryCreate");
            Assert.Equal("default", subscribeConditional.WhenFalse.ToString());

            Assert.Contains(
                providersRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TryCreateCapturedTransportSelection");
            Assert.Contains(
                providersRoot.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText == "Configured transport selection is invalid: ");

            var migrationRoot = P41InspParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunPolicyMigration.cs");
            Assert.Contains(
                migrationRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CoordinateTransportPolicy.Migrate");
        }

        [Fact]
        public void ReplayBatchFallbackLifetimeAndValidatorContractsHold()
        {
            var forwardersRoot = P41InspParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ReplayForwarders.cs");
            var batchEvent = forwardersRoot.DescendantNodes().OfType<EventDeclarationSyntax>()
                .Single(e => e.Identifier.ValueText == "OnReplayBatchCompleted");
            Assert.True(P41InspHasExactMods(batchEvent, SyntaxKind.PublicKeyword));
            Assert.Equal("Action<ReplayBatchContext>", batchEvent.Type.ToString());

            var serverRoot = P41InspParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            Assert.Contains(
                serverRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "_runtime.OnReplayBatchCompleted"
                    && a.Right.ToString() == "_replayBatchForwarder");

            var adapterRoot = P41InspParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            var onBatch = P41InspSingleMethod(adapterRoot, "OnReplayBatchCompleted");
            Assert.Single(onBatch.ParameterList.Parameters);
            Assert.Equal("ReplayBatchContext", onBatch.ParameterList.Parameters[0].Type?.ToString());
            Assert.Contains(
                onBatch.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FlushDeferredScenePoses"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "context");

            var fallbackHelper = P41InspSingleMethod(adapterRoot, "IsTopicFallbackBehavior");
            Assert.True(P41InspHasExactMods(fallbackHelper, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("bool", fallbackHelper.ReturnType.ToString());
            Assert.Contains(
                adapterRoot.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_channelBehaviorOverrides"));
            Assert.Contains(
                adapterRoot.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression)
                    && b.Right.ToString() == "ReplayChannelBehavior.NonPose");

            var tryGetLive = P41InspSingleMethod(adapterRoot, "TryGetLivePoseTarget");
            var liveIf = tryGetLive.DescendantNodes().OfType<IfStatementSyntax>().Single();
            Assert.Contains("_transformByPoseKey.TryGetValue(transformKey, out target)", liveIf.Condition.ToString(), StringComparison.Ordinal);
            Assert.Contains("target != null", liveIf.Condition.ToString(), StringComparison.Ordinal);
            Assert.Contains(
                tryGetLive.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RemoveStalePoseTarget"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "transformKey");
            var removeStale = P41InspSingleMethod(adapterRoot, "RemoveStalePoseTarget");
            Assert.Contains(
                removeStale.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_transformByPoseKey.Remove"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "transformKey");

            var classifierRoot = P41InspParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ReplayChannelBehavior.cs");
            var defaultCompat = P41InspSingleMethod(classifierRoot, "IsDefaultProtobufCompatible");
            Assert.True(P41InspHasExactMods(defaultCompat, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("bool", defaultCompat.ReturnType.ToString());
            Assert.Contains(
                classifierRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "IsDefaultProtobufCompatible");

            var validatorRules = P41InspParse(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/Decomposed/TerunGenerationModelValidator/ValidationRules.cs");
            Assert.Contains(
                validatorRules.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "AddError"
                    && inv.ArgumentList.Arguments.Count == 4
                    && inv.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText == "TERUN006");

            var diagRoot = P41InspParse(
                "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Diagnostics.cs");
            var unsupportedField = diagRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "UnsupportedCanonicalType"));
            var creation = unsupportedField.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Single();
            Assert.Equal("DiagnosticDescriptor", creation.Type.ToString());
            Assert.Equal("\"TERUN006\"", creation.ArgumentList.Arguments[0].Expression.ToString());
            Assert.Equal("DiagnosticSeverity.Error", creation.ArgumentList.Arguments[4].Expression.ToString());

            var codeGen = P41InspParse(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            Assert.Contains(
                codeGen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TerunGenerationModelValidator.Validate");
        }

        private delegate bool P41InspProviderRule(
            int capabilities, string[] publishIds, bool publishMixed, string subscribeId, bool subscribeMixed, bool multiEdit);

        /// <summary>Compiles the product methods with small stand-ins for the Unity Editor types they use.</summary>
        private static P41InspProviderRule P41InspCompileProviderRule()
        {
            var product = P41InspParse("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var source = @"
                public enum TerunTransportCapabilities { Publish = 1, Subscribe = 2 }
                public interface ITerunTransportProviderDrawer
                {
                    string TransportId { get; }
                    TerunTransportCapabilities Capabilities { get; }
                }
                public sealed class SerializedObject { public bool isEditingMultipleObjects; }
                public sealed class SerializedProperty
                {
                    public string[] items;
                    public string stringValue;
                    public bool hasMultipleDifferentValues;
                    public bool isArray => items != null;
                    public int arraySize => items.Length;
                    public SerializedProperty GetArrayElementAtIndex(int index)
                        => new SerializedProperty { stringValue = items[index] };
                }
                public sealed class Inspector : ITerunTransportProviderDrawer
                {
                    private readonly SerializedObject serializedObject = new SerializedObject();
                    public string TransportId => ""demo.provider"";
                    public TerunTransportCapabilities Capabilities { get; private set; }
                    public static bool Run(
                        int capabilities, string[] publishIds, bool publishMixed,
                        string subscribeId, bool subscribeMixed, bool multiEdit)
                    {
                        var inspector = new Inspector { Capabilities = (TerunTransportCapabilities)capabilities };
                        inspector.serializedObject.isEditingMultipleObjects = multiEdit;
                        return inspector.ShouldEnsureProvider(
                            inspector,
                            publishIds == null ? null : new SerializedProperty
                                { items = publishIds, hasMultipleDifferentValues = publishMixed },
                            subscribeId == null ? null : new SerializedProperty
                                { stringValue = subscribeId, hasMultipleDifferentValues = subscribeMixed });
                    }"
                + P41InspSingleMethod(product, "ShouldEnsureProvider")
                + P41InspSingleMethod(product, "SerializedStringArrayContains")
                + "}";
            var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator);
            var compilation = CSharpCompilation.Create(
                "ProviderRule",
                new[] { CSharpSyntaxTree.ParseText(source) },
                platform.Select(path => MetadataReference.CreateFromFile(path)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emitted = compilation.Emit(image);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            return Assembly.Load(image.ToArray()).GetType("Inspector", true)
                .GetMethod("Run").CreateDelegate<P41InspProviderRule>();
        }

        private static CompilationUnitSyntax P41InspParse(string relativePath)
        {
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(P41InspPath(relativePath)));
            Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
            return tree.GetCompilationUnitRoot();
        }

        private static MethodDeclarationSyntax P41InspSingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name);

        private static PropertyDeclarationSyntax P41InspSingleProperty(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<PropertyDeclarationSyntax>().Single(p => p.Identifier.ValueText == name);

        private static bool P41InspHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
            => member.Modifiers.Select(m => m.Kind()).OrderBy(k => k)
                .SequenceEqual(expected.OrderBy(k => k));

        private static string P41InspPath(string relativePath)
            => Path.Combine(P41InspRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string P41InspFindRepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir.FullName;
            }

            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
