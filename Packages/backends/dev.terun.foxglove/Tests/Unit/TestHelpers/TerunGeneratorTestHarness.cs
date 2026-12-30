// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Terun;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.TestHelpers
{
    internal static partial class TerunGeneratorTestHarness
    {
        internal static GeneratorDriverRunResult RunGenerator(params string[] sources)
        {
            var compilation = CreateCompilation(sources);

            return RunGenerator(compilation);
        }

        internal static GeneratorDriverRunResult RunGenerator(
            CSharpParseOptions parseOptions,
            params string[] sources)
        {
            var compilation = CreateCompilation(parseOptions, sources);

            return RunGenerator(compilation);
        }

        internal static GeneratorDriverRunResult RunGenerator(
            CSharpCompilation compilation)
        {
            GeneratorDriver driver = CreateGeneratorDriver(
                compilation.SyntaxTrees.FirstOrDefault()?.Options
                    as CSharpParseOptions);
            driver = driver.RunGenerators(compilation);
            return driver.GetRunResult();
        }

        internal static GeneratorDriver CreateGeneratorDriver(
            CSharpParseOptions parseOptions)
        {
            var sourceGenerator =
                new FoxgloveLogSourceGenerator().AsSourceGenerator();
            return CSharpGeneratorDriver.Create(
                new[] { sourceGenerator },
                additionalTexts: null,
                parseOptions: parseOptions,
                optionsProvider: null,
                driverOptions: default);
        }

        internal static void AssertGeneratedSourcesParse(
            GeneratorDriverRunResult result,
            CSharpParseOptions parseOptions)
        {
            var generated = result.Results
                .SelectMany(run => run.GeneratedSources)
                .ToArray();
            Assert.NotEmpty(generated);
            foreach (var source in generated)
            {
                var tree = CSharpSyntaxTree.ParseText(
                    source.SourceText.ToString(),
                    parseOptions ?? CSharpParseOptions.Default);
                Assert.DoesNotContain(
                    tree.GetDiagnostics(),
                    diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            }
        }

        internal static GeneratorDriverRunResult RunGeneratorWithR2fu(
            params string[] sources)
        {
            var compilation = CreateCompilation(sources);
            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                Unity.FoxgloveSDK.UnitTests.Harness
                    .TerunAnalyzerTestComposition.CoreAndR2fu());
            driver = driver.RunGenerators(compilation);
            return driver.GetRunResult();
        }

        internal static string GeneratedDescriptor(GeneratorDriverRunResult result)
            => result.Results
                .Single()
                .GeneratedSources
                .Single(source => source.HintName == "TerunGeneratedDescriptorInfo.g.cs")
                .SourceText
                .ToString();

        internal static string GeneratedDescriptorJson(GeneratorDriverRunResult result)
        {
            var descriptorSource = CSharpSyntaxTree.ParseText(GeneratedDescriptor(result));
            var descriptorVariable = descriptorSource
                .GetRoot()
                .DescendantNodes()
                .OfType<VariableDeclaratorSyntax>()
                .Single(variable => variable.Identifier.ValueText == "DescriptorJson");
            var literal = Assert.IsType<LiteralExpressionSyntax>(
                descriptorVariable.Initializer?.Value);
            return literal.Token.ValueText;
        }

        internal static Unity.FoxgloveSDK.SourceGenerators.MemberData ExtractRoslynMemberData(
            string source,
            string memberName = null)
        {
            var compilation = CreateCompilation(source);
            var fields = compilation.SyntaxTrees
                .SelectMany(tree => tree.GetRoot().DescendantNodes())
                .OfType<FieldDeclarationSyntax>()
                .ToArray();
            var field = string.IsNullOrEmpty(memberName)
                ? fields.Single()
                : fields.Single(candidate =>
                    candidate.Declaration.Variables.Any(variable =>
                        variable.Identifier.ValueText == memberName));
            var constructor = typeof(GeneratorSyntaxContext).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                new[] { typeof(SyntaxNode), typeof(SemanticModel) },
                modifiers: null);
            Assert.NotNull(constructor);
            var context = (GeneratorSyntaxContext)constructor.Invoke(
                new object[] { field, compilation.GetSemanticModel(field.SyntaxTree) });
            var extract = typeof(FoxgloveLogSourceGenerator).GetMethod(
                "ExtractMember",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(extract);
            return Assert.IsType<Unity.FoxgloveSDK.SourceGenerators.MemberData>(
                extract.Invoke(
                    null,
                    new object[] { context, System.Threading.CancellationToken.None }));
        }

        internal static Compilation RunGeneratorAndUpdateCompilation(string source)
        {
            return RunGeneratorAndUpdateCompilation(
                CSharpParseOptions.Default,
                source);
        }

        internal static Compilation RunGeneratorAndUpdateCompilation(
            CSharpParseOptions parseOptions,
            string source)
        {
            var compilation = CreateCompilation(parseOptions, source);
            GeneratorDriver driver = CreateGeneratorDriver(parseOptions);
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out _);
            return outputCompilation;
        }

        internal static Compilation RunGeneratorAndUpdateCompilationWithR2fu(
            string source)
        {
            var compilation = CreateCompilation(source);
            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                Unity.FoxgloveSDK.UnitTests.Harness
                    .TerunAnalyzerTestComposition.CoreAndR2fu());
            driver = driver.RunGeneratorsAndUpdateCompilation(
                compilation,
                out var outputCompilation,
                out _);
            return outputCompilation;
        }

        internal static CSharpCompilation CreateCompilation(params string[] sources)
        {
            return CreateCompilation(CSharpParseOptions.Default, sources);
        }

        internal static CSharpCompilation CreateCompilation(
            CSharpParseOptions parseOptions,
            params string[] sources)
        {
            return CSharpCompilation.Create(
                "Phase157GeneratorProbe",
                sources.Select(source => CSharpSyntaxTree.ParseText(source, parseOptions)),
                BasicReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        }

        internal static string NormalizeGeneratedSource(string source)
            => (source ?? string.Empty)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n');

        internal static TerunGenerationModel ModelWithMode(TerunFlow mode)
        {
            return TerunGenerationModel.FromMembers(new[]
            {
                new TerunGenerationMember(
                    "Demo", "CommandInput", "_incomingVelocity", "field", "UnityEngine.Vector3",
                    true, false, "", "/phase157/cmd_vel", 10f, "",
                    1, 0f, "UnitTest", 0, "",
                    mode: (int)mode)
            });
        }

        internal static void AssertGeneratedBooleanMethod(
            IEnumerable<MethodDeclarationSyntax> methods,
            string methodName)
        {
            var method = Assert.Single(
                methods,
                candidate => candidate.Identifier.ValueText == methodName);

            Assert.True(method.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PublicKeyword)));
            Assert.Equal("bool", method.ReturnType.ToString());
            Assert.Empty(method.ParameterList.Parameters);
        }

        internal static object ReadReflectionAttributeSnapshot(FieldInfo field)
        {
            Assert.NotNull(field);
            var reader = typeof(TerunCodeGenerator).GetMethod(
                "ReadTerunAttributeSnapshots",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(reader);
            var snapshots = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
                reader.Invoke(null, new object[] { field }));
            return Assert.Single(snapshots.Cast<object>());
        }

        internal static object ReadReflectionMessageAttributeSnapshot(Type type)
        {
            var reader = typeof(TerunCodeGenerator).GetMethod(
                "ReadTerunMessageAttributeSnapshot",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(reader);
            var snapshot = reader.Invoke(null, new object[] { type });
            Assert.NotNull(snapshot);
            return snapshot;
        }

        internal static IReadOnlyDictionary<string, TerunConditionMemberKind> ScanReflectionConditionKinds(
            Type type)
        {
            const BindingFlags flags = BindingFlags.Public
                                       | BindingFlags.NonPublic
                                       | BindingFlags.Instance
                                       | BindingFlags.DeclaredOnly;
            return type.GetFields(flags)
                .Where(field => field.GetCustomAttribute<TerunAttribute>() != null)
                .ToDictionary(
                    field => field.Name,
                    field =>
                    {
                        var snapshot = ReadReflectionAttributeSnapshot(field);
                        return TerunReflectionConditionMemberResolver.Resolve(
                            type,
                            ReadField<string>(snapshot, "OnlyIf"),
                            (TerunNamedArgumentPresence)ReadInt64Field(
                                snapshot,
                                "NamedArgumentPresence"));
                    },
                    StringComparer.Ordinal);
        }

        internal static T ReadField<T>(object value, string name)
        {
            var field = value.GetType().GetField(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(field);
            return Assert.IsType<T>(field.GetValue(value));
        }

        internal static long ReadInt64Field(object value, string name)
        {
            var field = value.GetType().GetField(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(field);
            return Convert.ToInt64(field.GetValue(value));
        }

        internal static TerunManifestMember ManifestMember(TerunFlow mode)
        {
            return new TerunManifestMember(
                "Demo",
                "CommandInput",
                "_incomingVelocity",
                "field",
                "UnityEngine.Vector3",
                true,
                false,
                "",
                "/phase157/cmd_vel",
                10f,
                "",
                1,
                0f,
                flow: (int)mode);
        }

        internal static TerunManifestMember ManifestMember(string memberName, string topic, string jsonFieldName)
        {
            return new TerunManifestMember(
                "Demo",
                "CommandInput",
                memberName,
                "field",
                "System.Single",
                true,
                false,
                "",
                topic,
                10f,
                "",
                1,
                0f,
                jsonFieldName: jsonFieldName);
        }

        internal static MetadataReference[] BasicReferences()
        {
            var trustedAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? string.Empty;
            var trusted = trustedAssemblies
                .Split(Path.PathSeparator)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => MetadataReference.CreateFromFile(path));

            return trusted
                .Concat(new[]
                {
                    MetadataReference.CreateFromFile(typeof(UnityEngine.Vector3).Assembly.Location),
                    MetadataReference.CreateFromFile(typeof(TerunAttribute).Assembly.Location)
                })
                .GroupBy(reference => reference.Display, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToArray();
        }
    }
}
