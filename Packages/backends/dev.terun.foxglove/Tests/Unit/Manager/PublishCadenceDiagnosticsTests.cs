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

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    public sealed class PublishCadenceDiagnosticsTests
    {
        [Fact]
        public void BuildAndResetSummaryReportsBurstStatsAndClearsState()
        {
            var diagnostics = new PublishCadenceDiagnostics();
            Assert.Equal(string.Empty, diagnostics.BuildAndResetSummary());

            diagnostics.Record("/cam", "protobuf", 1.000, frameCount: 10);
            diagnostics.Record("/cam", "protobuf", 1.010, frameCount: 10);
            diagnostics.Record("/cam", "protobuf", 1.110, frameCount: 11);
            diagnostics.Record("   ", null, 1.200, frameCount: 12);

            var summary = diagnostics.BuildAndResetSummary();
            Assert.Contains("topic=/cam encoding=protobuf messages=3", summary, StringComparison.Ordinal);
            Assert.Contains("maxPerFrame=2 burstFrames=1", summary, StringComparison.Ordinal);
            Assert.Contains("topic=(empty) encoding=(empty) messages=1", summary, StringComparison.Ordinal);
            Assert.Equal(string.Empty, diagnostics.BuildAndResetSummary());
        }

        [Fact]
        public void ProviderIsCreatedOnlyForASupportedAndSelectedDirection()
        {
            const string id = "demo.provider";
            const int publish = (int)TerunTransportCapabilities.Publish;
            const int subscribe = (int)TerunTransportCapabilities.Subscribe;
            var selected = new[] { "other.provider", id };
            var other = new[] { "other.provider", "Demo.Provider" };
            var rule = CompileProviderRule();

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

        private delegate bool ProviderRule(
            int capabilities, string[] publishIds, bool publishMixed, string subscribeId, bool subscribeMixed, bool multiEdit);

        private static ProviderRule CompileProviderRule()
        {
            var repoRoot = FindRepoRoot();
            var path = Path.Combine(
                repoRoot,
                "Packages", "backends", "dev.terun.foxglove", "Editor", "Manager", "FoxgloveManagerEditor.PublishData.cs");
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path));
            Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
            var product = tree.GetCompilationUnitRoot();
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
                + SingleMethod(product, "ShouldEnsureProvider")
                + SingleMethod(product, "SerializedStringArrayContains")
                + "}";
            var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator);
            var compilation = CSharpCompilation.Create(
                "ProviderRule",
                new[] { CSharpSyntaxTree.ParseText(source) },
                platform.Select(p => MetadataReference.CreateFromFile(p)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emitted = compilation.Emit(image);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            return Assembly.Load(image.ToArray()).GetType("Inspector", true)
                .GetMethod("Run").CreateDelegate<ProviderRule>();
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name);

        private static string FindRepoRoot()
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
