// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Phase186A R2FU Provider identity, ownership, lifecycle, and Roslyn AST contracts.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity2Foxglove.Ros2ForUnity.Native;
using UnityEngine;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Ros2ForUnity
{
    public sealed partial class TerunR2fuTransportProviderTests
    {
        [Fact]
        public void ProviderExposesTheLockedIdAndDuplexCapabilities()
        {
            var provider = new TerunRos2TransportProvider();

            Assert.Equal("unity2foxglove.r2fu", TerunRos2TransportProvider.IdValue);
            Assert.Equal(new TerunTransportId("unity2foxglove.r2fu"), provider.Id);
            Assert.Equal(
                TerunTransportCapabilities.Publish | TerunTransportCapabilities.Subscribe,
                provider.Capabilities);
        }

        [Fact]
        public void ProviderIsHiddenSerializedAndCannotBeDuplicated()
        {
            var type = typeof(TerunRos2TransportProvider);

            Assert.True(type.IsSealed);
            Assert.NotNull(type.GetCustomAttribute<DisallowMultipleComponentAttribute>());
            var menu = type.GetCustomAttribute<AddComponentMenuAttribute>();
            Assert.NotNull(menu);
        }

        [Fact]
        public void ProviderOwnsManagerLocalHubsWithoutGlobalBootstrapObjects()
        {
            var root = FindRepositoryRoot();
            var parseOptions = new CSharpParseOptions(preprocessorSymbols: new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY" });
            var providerRoot = CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(
                    root,
                    "Packages",
                    "ros2",
                    "dev.terun.ros2.native",
                    "Runtime",
                    "Native",
                    "Terun",
                    "TerunRos2TransportProvider.cs")),
                parseOptions).GetRoot();
            var publisherHubRoot = CSharpSyntaxTree.ParseText(
                PhaseValidationSourceHelpers.ReadTerunRos2CustomPublisherHubSources(root),
                parseOptions).GetRoot();
            var subscriptionHubRoot = CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(
                    root,
                    "Packages",
                    "ros2",
                    "dev.terun.ros2.native",
                    "Runtime",
                    "Native",
                    "Terun",
                    "TerunRos2SubscriptionHub.cs")),
                parseOptions).GetRoot();

            var providerInvocations = providerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            Assert.True(providerInvocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("GetComponent<FoxgloveManager>()"))));
            Assert.True(providerInvocations.Any(inv =>
                inv.Expression is MemberAccessExpressionSyntax ma
                && string.Equals(ma.Name.Identifier.ValueText, "RegisterTerunTransportProvider", StringComparison.Ordinal)
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.ThisExpression)));
            Assert.True(providerInvocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("GetOrAddOwnedHub<TerunRos2CustomPublisherHub>()"))));
            Assert.True(providerInvocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("GetOrAddOwnedHub<TerunRos2SubscriptionHub>()"))));

            foreach (var hubRoot in new[] { publisherHubRoot, subscriptionHubRoot })
            {
                Assert.False(hubRoot.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id =>
                    string.Equals(id.Identifier.ValueText, "RuntimeInitializeOnLoadMethod", StringComparison.Ordinal)
                    || string.Equals(id.Identifier.ValueText, "HideAndDontSave", StringComparison.Ordinal)));
                Assert.False(hubRoot.DescendantNodes().OfType<AttributeSyntax>().Any(attr =>
                    Regex.IsMatch(attr.Name.ToString(), "RuntimeInitializeOnLoadMethod", RegexOptions.CultureInvariant)));
            }
        }

        [Fact]
        public void ProviderSerializesGenerationActivationAndStaleSessionTeardown()
        {
            var root = FindRepositoryRoot();
            var parseOptions = new CSharpParseOptions(preprocessorSymbols: new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY" });
            var syntaxRoot = CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(
                    root,
                    "Packages",
                    "ros2",
                    "dev.terun.ros2.native",
                    "Runtime",
                    "Native",
                    "Terun",
                    "TerunRos2TransportProvider.cs")),
                parseOptions).GetRoot();

            var methods = syntaxRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
            var activate = methods.Single(m => string.Equals(m.Identifier.ValueText, "Activate", StringComparison.Ordinal));
            var release = methods.Single(m => string.Equals(m.Identifier.ValueText, "Release", StringComparison.Ordinal));
            var detach = methods.Single(m => string.Equals(m.Identifier.ValueText, "Detach", StringComparison.Ordinal));
            var ensure = methods.Single(m => string.Equals(m.Identifier.ValueText, "EnsureAttached", StringComparison.Ordinal));

            Assert.True(syntaxRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("object"))
                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_lifecycleGate", StringComparison.Ordinal))));

            foreach (var lockedMethod in new[] { activate, release, detach, ensure })
            {
                Assert.True(lockedMethod.DescendantNodes().OfType<LockStatementSyntax>().Any(l =>
                    SyntaxFactory.AreEquivalent(l.Expression, SyntaxFactory.ParseExpression("_lifecycleGate"))),
                    "Missing _lifecycleGate lock in " + lockedMethod.Identifier.ValueText);
            }

            Assert.True(ensure.DescendantNodes().OfType<IfStatementSyntax>().Any(i =>
                SyntaxFactory.AreEquivalent(i.Condition, SyntaxFactory.ParseExpression("!DetachUnderLifecycleLock()"))));
            Assert.True(ensure.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("_manager = manager"))));
            Assert.True(methods.Any(m =>
                string.Equals(m.Identifier.ValueText, "DetachUnderLifecycleLock", StringComparison.Ordinal)
                && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                && SyntaxFactory.AreEquivalent(m.ReturnType, SyntaxFactory.ParseTypeName("bool"))));

            Assert.True(activate.DescendantNodes().OfType<IfStatementSyntax>().Any(i =>
                SyntaxFactory.AreEquivalent(i.Condition, SyntaxFactory.ParseExpression("_manager == null || !isActiveAndEnabled"))));
            Assert.True(activate.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                lit.IsKind(SyntaxKind.StringLiteralExpression)
                && string.Equals(lit.Token.ValueText, "The R2FU Provider is detached or disabled.", StringComparison.Ordinal)));

            var activationTry = activate.DescendantNodes().OfType<TryStatementSyntax>().First();
            var generationSwitch = activate.DescendantNodes().OfType<IfStatementSyntax>().First(i =>
                i.Condition.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>().Any(b =>
                    SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("Volatile.Read(ref _activeGeneration) >= 0"))));
            Assert.True(generationSwitch.SpanStart > activationTry.SpanStart);

            var publisherActivation = activate.DescendantNodes().OfType<InvocationExpressionSyntax>().First(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("_publisherHub.SetProviderSessionActive(true)")));
            var subscriptionActivation = activate.DescendantNodes().OfType<InvocationExpressionSyntax>().First(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("_subscriptionHub.SetProviderSessionActive(true)")));
            var generationPublication = activate.DescendantNodes().OfType<InvocationExpressionSyntax>().First(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("Volatile.Write(ref _activeGeneration, expected)")));
            Assert.True(subscriptionActivation.SpanStart > publisherActivation.SpanStart);
            Assert.True(generationPublication.SpanStart > subscriptionActivation.SpanStart);

            Assert.True(release.DescendantNodes().OfType<IfStatementSyntax>().Any(i =>
                SyntaxFactory.AreEquivalent(i.Condition, SyntaxFactory.ParseExpression("Volatile.Read(ref _activeGeneration) != expected"))));
            Assert.True(release.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("Volatile.Write(ref _activeGeneration, -1)"))));
            Assert.True(syntaxRoot.DescendantNodes().OfType<IfStatementSyntax>().Any(i =>
                SyntaxFactory.AreEquivalent(i.Condition, SyntaxFactory.ParseExpression("owner != null && owner.Release(Generation)"))));
        }

        [Fact]
        public void R2fuPackageDoesNotReferenceTheBridgePackage()
        {
            var root = FindRepositoryRoot();
            var asmdefs = Directory.GetFiles(
                Path.Combine(
                    root,
                    "Packages",
                    "ros2",
                    "dev.terun.ros2.native"),
                "*.asmdef",
                SearchOption.AllDirectories);

            Assert.NotEmpty(asmdefs);
            Assert.All(asmdefs, path =>
            {
                using var assembly = StructuredConfigContract.LoadJsonDocument(Path.GetRelativePath(root, path));
                if (!assembly.RootElement.TryGetProperty("references", out var references))
                    return;
                Assert.All(references.EnumerateArray(), reference => Assert.False(
                    reference.GetString().IndexOf("Ros2Bridge", StringComparison.OrdinalIgnoreCase) >= 0,
                    path + ": " + reference.GetString()));
            });
        }

        [Fact]
        public void R2fuOwnsAnIndependentControlledAnalyzer()
        {
            const string generatorRoot = "Packages/ros2/dev.terun.ros2.native/Editor/SourceGenerators/";
            var project = StructuredConfigContract.LoadXmlDocument(generatorRoot + "TerunR2fuSourceGenerator.csproj");
            var constants = project.Descendants("DefineConstants").SelectMany(item => item.Value.Split(';')).ToArray();
            var compiled = StructuredConfigContract.ExtractMsBuildCompileItems(project)
                .SelectMany(item => item.Include.Split(';')).Select(path => path.Trim().Replace('\\', '/')).ToArray();
            var analyzer = Path.Combine(FindRepositoryRoot(), generatorRoot, "analyzers", "dotnet", "cs",
                "Unity2Foxglove.Ros2ForUnity.TerunSourceGenerator.dll");

            Assert.Equal(
                Path.GetFileNameWithoutExtension(analyzer),
                Assert.Single(project.Descendants("AssemblyName")).Value);
            Assert.Equal(2, constants.Intersect(new[] { "TERUN_R2FU_ANALYZER", "TERUN_PROVIDER_ANALYZER" }).Count());
            Assert.Equal(2, compiled.Intersect(new[]
            {
                "src/Shared/FoxgloveLogSourceGenerator.cs",
                "src/TerunR2fuAnalyzerPipeline.cs"
            }).Count());
            Assert.All(compiled, path => Assert.False(
                path.IndexOf("Ros2Bridge", StringComparison.OrdinalIgnoreCase) >= 0
                || path.StartsWith("src/Legacy", StringComparison.OrdinalIgnoreCase),
                path));
            Assert.DoesNotContain(
                StructuredConfigContract.ExtractMsBuildPackageReferences(project),
                package => package.Key == "Google.Protobuf");
            Assert.True(File.Exists(analyzer), analyzer);
            Assert.True(File.Exists(analyzer + ".meta"), analyzer + ".meta");

            var declared = Assembly.LoadFrom(analyzer).GetTypes()
                .SelectMany(type => type.GetFields(
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                .Where(field => field.FieldType == typeof(DiagnosticDescriptor))
                .Select(field => ((DiagnosticDescriptor)field.GetValue(null)).Id)
                .Where(id => id.StartsWith("FOXR2F", StringComparison.Ordinal))
                .Distinct().OrderBy(id => id, StringComparer.Ordinal).ToArray();
            var released = File.ReadLines(Path.Combine(
                    FindRepositoryRoot(), generatorRoot, "AnalyzerReleases.Unshipped.md"))
                .Select(line => line.Split('|')).Where(cells => cells.Length == 4)
                .Select(cells => cells[0].Trim()).Skip(2)
                .OrderBy(id => id, StringComparer.Ordinal).ToArray();
            Assert.NotEmpty(declared);
            Assert.Equal(declared, released);
        }

        [Fact]
        public void CoreAndR2fuAnalyzersEmitDistinctNonOverlappingPartials()
        {
            var parseOptions = new CSharpParseOptions(
                LanguageVersion.CSharp9,
                preprocessorSymbols:
                    new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY" });
            var source = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace vendor_msgs.msg
{
    public sealed class Command : ROS2.Message
    {
        public Command() { }
        public int Value;
    }
}
namespace Demo
{
    public sealed class State
    {
        public int Value { get; set; }
    }

    public partial class Receiver
    {
        [Terun(""/phase186/r2fu"",
            Mode = TerunFlow.Subscribe,
            SubscribeTransportId = ""unity2foxglove.r2fu"",
            SchemaName = ""vendor_msgs/msg/Command"")]
        private vendor_msgs.msg.Command _incoming;

        [Terun(""/phase186/r2fu/custom"",
            Mode = TerunFlow.PublishAndSubscribe,
            PublishTransportIds = new[] { ""unity2foxglove.r2fu"" },
            SubscribeTransportId = ""unity2foxglove.r2fu"")]
        private State _state;
    }
}";
            var references = ((string)AppContext.GetData(
                    "TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Concat(new[]
                {
                    typeof(TerunAttribute).Assembly.Location,
                    typeof(TerunRos2TransportProvider).Assembly.Location
                })
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path))
                .ToArray();
            var compilation = CSharpCompilation.Create(
                "phase186_r2fu_analyzer_composition",
                new[] { CSharpSyntaxTree.ParseText(source, parseOptions) },
                references,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));
            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                Unity.FoxgloveSDK.UnitTests.Harness
                    .TerunAnalyzerTestComposition.CoreAndR2fu(),
                parseOptions: parseOptions);
            var run = driver.RunGenerators(compilation).GetRunResult();
            var generated = run.Results
                .SelectMany(result => result.GeneratedSources)
                .ToDictionary(
                    item => item.HintName,
                    item => item.SourceText.ToString(),
                    StringComparer.Ordinal);

            Assert.Empty(run.Diagnostics.Where(
                diagnostic =>
                    diagnostic.Severity == DiagnosticSeverity.Error));
            Assert.True(generated.ContainsKey("Demo_Receiver_Terun.g.cs"));
            Assert.True(generated.ContainsKey("Demo_Receiver_unity2foxglove_r2fu_typed_ros2_Terun.g.cs"));
            Assert.False(Regex.IsMatch(generated["Demo_Receiver_Terun.g.cs"], Regex.Escape("ITerunRos2SubscriptionSource"), RegexOptions.CultureInvariant));
            Assert.True(Regex.IsMatch(generated["Demo_Receiver_unity2foxglove_r2fu_typed_ros2_Terun.g.cs"], Regex.Escape("ITerunRos2SubscriptionSource"), RegexOptions.CultureInvariant));
            Assert.True(Regex.IsMatch(generated["Demo_Receiver_unity2foxglove_r2fu_typed_ros2_Terun.g.cs"], Regex.Escape("ITerunRos2CustomSubscriptionSource"), RegexOptions.CultureInvariant));
            Assert.True(Regex.IsMatch(generated["Demo_Receiver_unity2foxglove_r2fu_typed_ros2_Terun.g.cs"], Regex.Escape("ITerunRos2CustomPublisherSource"), RegexOptions.CultureInvariant));
            Assert.False(Regex.IsMatch(generated["Demo_Receiver_Terun.g.cs"], Regex.Escape("ITerunRos2CustomSubscriptionSource"), RegexOptions.CultureInvariant));
            Assert.Equal(
                generated.Count,
                run.Results
                    .SelectMany(result => result.GeneratedSources)
                    .Select(item => item.HintName)
                    .Distinct(StringComparer.Ordinal)
                    .Count());
        }
    }
}
#endif
