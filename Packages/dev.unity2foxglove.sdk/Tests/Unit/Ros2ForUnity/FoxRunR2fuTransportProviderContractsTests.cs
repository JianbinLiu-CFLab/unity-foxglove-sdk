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
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Tests;
using Unity2Foxglove.Ros2ForUnity.Native;
using UnityEngine;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Ros2ForUnity
{
    public sealed partial class FoxRunR2fuTransportProviderTests
    {
        [Fact]
        public void ProviderExposesTheLockedIdAndDuplexCapabilities()
        {
            var provider = new FoxRunRos2TransportProvider();

            Assert.Equal("unity2foxglove.r2fu", FoxRunRos2TransportProvider.IdValue);
            Assert.Equal(new FoxRunTransportId("unity2foxglove.r2fu"), provider.Id);
            Assert.Equal(
                FoxRunTransportCapabilities.Publish | FoxRunTransportCapabilities.Subscribe,
                provider.Capabilities);
        }

        [Fact]
        public void ProviderIsHiddenSerializedAndCannotBeDuplicated()
        {
            var type = typeof(FoxRunRos2TransportProvider);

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
                    "dev.unity2foxglove.ros2forunity",
                    "Runtime",
                    "Native",
                    "FoxRun",
                    "FoxRunRos2TransportProvider.cs")),
                parseOptions).GetRoot();
            var publisherHubRoot = CSharpSyntaxTree.ParseText(
                PhaseValidationSourceHelpers.ReadFoxRunRos2CustomPublisherHubSources(root),
                parseOptions).GetRoot();
            var subscriptionHubRoot = CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(
                    root,
                    "Packages",
                    "dev.unity2foxglove.ros2forunity",
                    "Runtime",
                    "Native",
                    "FoxRun",
                    "FoxRunRos2SubscriptionHub.cs")),
                parseOptions).GetRoot();

            var providerInvocations = providerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            Assert.True(providerInvocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("GetComponent<FoxgloveManager>()"))));
            Assert.True(providerInvocations.Any(inv =>
                inv.Expression is MemberAccessExpressionSyntax ma
                && string.Equals(ma.Name.Identifier.ValueText, "RegisterFoxRunTransportProvider", StringComparison.Ordinal)
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.ThisExpression)));
            Assert.True(providerInvocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("GetOrAddOwnedHub<FoxRunRos2CustomPublisherHub>()"))));
            Assert.True(providerInvocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("GetOrAddOwnedHub<FoxRunRos2SubscriptionHub>()"))));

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
                    "dev.unity2foxglove.ros2forunity",
                    "Runtime",
                    "Native",
                    "FoxRun",
                    "FoxRunRos2TransportProvider.cs")),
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
                    "dev.unity2foxglove.ros2forunity"),
                "*.asmdef",
                SearchOption.AllDirectories);

            Assert.NotEmpty(asmdefs);
            Assert.All(
                asmdefs,
                path => Assert.False(
                    Regex.IsMatch(File.ReadAllText(path), "Ros2Bridge", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
                    path));
        }

        [Fact]
        public void R2fuOwnsAnIndependentControlledAnalyzerAndPhysicalContribution()
        {
            var root = FindRepositoryRoot();
            var generatorRoot = Path.Combine(
                root,
                "Packages",
                "dev.unity2foxglove.ros2forunity",
                "Editor",
                "SourceGenerators");
            var projectText = File.ReadAllText(Path.Combine(generatorRoot, "FoxRunR2fuSourceGenerator.csproj"));
            var projectDoc = XDocument.Parse(projectText);
            var sharedScanner = File.ReadAllText(Path.Combine(generatorRoot, "src", "Shared", "FoxgloveLogSourceGenerator.cs"));
            var providerPipeline = File.ReadAllText(Path.Combine(generatorRoot, "src", "FoxRunR2fuAnalyzerPipeline.cs"));
            var releaseLedger = File.ReadAllText(Path.Combine(generatorRoot, "AnalyzerReleases.Unshipped.md"));
            var contribution = File.ReadAllText(Path.Combine(
                root,
                "Packages",
                "dev.unity2foxglove.ros2forunity",
                "Editor",
                "Native",
                "FoxRunR2fuEmitterContribution.cs"));
            var analyzer = Path.Combine(
                generatorRoot,
                "analyzers",
                "dotnet",
                "cs",
                "Unity2Foxglove.Ros2ForUnity.FoxRunSourceGenerator.dll");

            Assert.True(Regex.IsMatch(projectText, Regex.Escape("FOXRUN_R2FU_ANALYZER"), RegexOptions.CultureInvariant));
            Assert.True(Regex.IsMatch(projectText, Regex.Escape("FOXRUN_PROVIDER_ANALYZER"), RegexOptions.CultureInvariant));
            Assert.True(projectDoc.Descendants().Any(e =>
                string.Equals(e.Name.LocalName, "AssemblyName", StringComparison.Ordinal)
                && string.Equals(e.Value, "Unity2Foxglove.Ros2ForUnity.FoxRunSourceGenerator", StringComparison.Ordinal)));
            Assert.False(Regex.IsMatch(projectText, "Ros2Bridge", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
            Assert.False(Regex.IsMatch(projectText, Regex.Escape("Google.Protobuf"), RegexOptions.CultureInvariant));
            Assert.False(Regex.IsMatch(projectText, Regex.Escape("src\\Legacy"), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
            Assert.True(Regex.IsMatch(projectText, Regex.Escape("src\\Shared\\FoxgloveLogSourceGenerator.cs"), RegexOptions.CultureInvariant));
            Assert.True(Regex.IsMatch(projectText, Regex.Escape("src\\FoxRunR2fuAnalyzerPipeline.cs"), RegexOptions.CultureInvariant));
            Assert.True(File.Exists(analyzer), analyzer);
            Assert.True(File.Exists(analyzer + ".meta"), analyzer + ".meta");
            Assert.True(Regex.IsMatch(sharedScanner, Regex.Escape("#if FOXRUN_PROVIDER_ANALYZER"), RegexOptions.CultureInvariant));
            var scannerRoot = CSharpSyntaxTree.ParseText(
                sharedScanner,
                new CSharpParseOptions(preprocessorSymbols: new[] { "FOXRUN_PROVIDER_ANALYZER" })).GetRoot();
            Assert.True(scannerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("FoxRunProviderAnalyzer.Register(context, members)"))));
            var pipelineRoot = CSharpSyntaxTree.ParseText(providerPipeline).GetRoot();
            Assert.True(pipelineRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("FoxRunR2fuAnalyzerEmitter.Emit"))));
            Assert.True(pipelineRoot.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                lit.IsKind(SyntaxKind.StringLiteralExpression)
                && Regex.IsMatch(lit.Token.ValueText, Regex.Escape("_unity2foxglove_r2fu_typed_ros2_FoxRun.g.cs"), RegexOptions.CultureInvariant)));
            Assert.All(
                Enumerable.Range(1, 16),
                number => Assert.True(
                    Regex.IsMatch(releaseLedger, Regex.Escape("FOXR2F" + number.ToString("000")), RegexOptions.CultureInvariant),
                    "Missing FOXR2F" + number.ToString("000")));
            Assert.False(Regex.IsMatch(releaseLedger, Regex.Escape("FOXRUN"), RegexOptions.CultureInvariant));
            var contributionRoot = CSharpSyntaxTree.ParseText(
                contribution,
                new CSharpParseOptions(preprocessorSymbols: new[] { "UNITY_EDITOR", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" })).GetRoot();
            Assert.True(contributionRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("FoxRunR2fuSourceEmitter.Emit"))));
            Assert.True(contributionRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>().Any(p =>
                string.Equals(p.Identifier.ValueText, "HintNameSuffix", StringComparison.Ordinal)
                && p.ExpressionBody != null
                && p.ExpressionBody.Expression is LiteralExpressionSyntax lit
                && string.Equals(lit.Token.ValueText, "typed-ros2", StringComparison.Ordinal)));
        }

        [Fact]
        public void CoreAndR2fuAnalyzersEmitDistinctNonOverlappingPartials()
        {
            var parseOptions = new CSharpParseOptions(
                LanguageVersion.CSharp9,
                preprocessorSymbols:
                    new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY" });
            var source = @"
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
        [FoxRun(""/phase186/r2fu"",
            Mode = FoxRunFlow.Subscribe,
            SubscribeTransportId = ""unity2foxglove.r2fu"",
            SchemaName = ""vendor_msgs/msg/Command"")]
        private vendor_msgs.msg.Command _incoming;

        [FoxRun(""/phase186/r2fu/custom"",
            Mode = FoxRunFlow.PublishAndSubscribe,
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
                    typeof(FoxRunAttribute).Assembly.Location,
                    typeof(FoxRunRos2TransportProvider).Assembly.Location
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
                    .FoxRunAnalyzerTestComposition.CoreAndR2fu(),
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
            Assert.True(generated.ContainsKey("Demo_Receiver_FoxRun.g.cs"));
            Assert.True(generated.ContainsKey("Demo_Receiver_unity2foxglove_r2fu_typed_ros2_FoxRun.g.cs"));
            Assert.False(Regex.IsMatch(generated["Demo_Receiver_FoxRun.g.cs"], Regex.Escape("IFoxRunRos2SubscriptionSource"), RegexOptions.CultureInvariant));
            Assert.True(Regex.IsMatch(generated["Demo_Receiver_unity2foxglove_r2fu_typed_ros2_FoxRun.g.cs"], Regex.Escape("IFoxRunRos2SubscriptionSource"), RegexOptions.CultureInvariant));
            Assert.True(Regex.IsMatch(generated["Demo_Receiver_unity2foxglove_r2fu_typed_ros2_FoxRun.g.cs"], Regex.Escape("IFoxRunRos2CustomSubscriptionSource"), RegexOptions.CultureInvariant));
            Assert.True(Regex.IsMatch(generated["Demo_Receiver_unity2foxglove_r2fu_typed_ros2_FoxRun.g.cs"], Regex.Escape("IFoxRunRos2CustomPublisherSource"), RegexOptions.CultureInvariant));
            Assert.False(Regex.IsMatch(generated["Demo_Receiver_FoxRun.g.cs"], Regex.Escape("IFoxRunRos2CustomSubscriptionSource"), RegexOptions.CultureInvariant));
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
