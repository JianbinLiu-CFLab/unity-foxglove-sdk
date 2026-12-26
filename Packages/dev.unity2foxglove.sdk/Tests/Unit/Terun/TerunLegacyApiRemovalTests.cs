// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Negative compilation evidence that the pre-Phase183 declaration API is absent.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed class TerunLegacyApiRemovalTests
    {
        [Fact]
        public void LegacyEndpointEncodingTypesAndAliasesAreAbsent()
        {
            var assembly = typeof(TerunAttribute).Assembly;

            Assert.Null(assembly.GetType(
                "Unity.FoxgloveSDK.Components.TerunSubscriptionProvider",
                throwOnError: false));
            Assert.Null(assembly.GetType(
                "Unity.FoxgloveSDK.Components.TerunWireEncoding",
                throwOnError: false));

            Assert.Null(typeof(TerunInputRouter).GetProperty(
                "DefaultWireEncoding",
                BindingFlags.Instance | BindingFlags.Public));
            var managerSource = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            Assert.DoesNotContain("public TerunEncoding DefaultTerunEncoding", managerSource, StringComparison.Ordinal);
            Assert.DoesNotContain("public TerunEncoding ActiveTerunDefaultWireEncoding", managerSource, StringComparison.Ordinal);
            Assert.DoesNotContain(
                "public TerunEncoding ResolveTerunEncoding(TerunEncoding declaredEncoding)",
                managerSource,
                StringComparison.Ordinal);
        }

        [Fact]
        public void LegacyRos2QosTypesAreAbsent()
        {
            var assembly = typeof(TerunAttribute).Assembly;
            foreach (var typeName in new[]
                     {
                         "Unity.FoxgloveSDK.Components.TerunRos2QosPreset",
                         "Unity.FoxgloveSDK.Components.TerunRos2QosDiagnosticCode",
                         "Unity.FoxgloveSDK.Components.TerunRos2QosResolution",
                         "Unity.FoxgloveSDK.Components.TerunRos2QosResolver",
                         "Unity2Foxglove.Ros2Bridge.Ros2BridgeQosProfile",
                     })
            {
                Assert.Null(assembly.GetType(typeName, throwOnError: false));
            }
        }

        [Fact]
        public void LegacyPolicyMigrationCompilesWithoutObsoleteSelfUseWarning()
        {
            var inboundRoot = CSharpSyntaxTree.ParseText(TestSources.Text(
                    "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Inbound.cs"))
                .GetRoot();
            var legacyField = ExtractField(inboundRoot, "_defaultTerunEncoding")
                .NormalizeWhitespace()
                .ToFullString();
            var migrationTree = CSharpSyntaxTree.ParseText(TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.TerunPolicyMigration.cs"));
            var supportTree = CSharpSyntaxTree.ParseText(@"
using System;
using UnityEngine;
using UnityEngine.Serialization;

namespace UnityEngine
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeField : Attribute { }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class HideInInspector : Attribute { }

    public interface ISerializationCallbackReceiver
    {
        void OnBeforeSerialize();
        void OnAfterDeserialize();
    }
}

namespace UnityEngine.Serialization
{
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = true)]
    public sealed class FormerlySerializedAsAttribute : Attribute
    {
        public FormerlySerializedAsAttribute(string oldName) { }
    }
}

namespace Unity.FoxgloveSDK.Components
{
    public enum TerunEncoding
    {
        Protobuf = 1,
    }

    internal static class TerunEncodingPolicyMigration
    {
        internal const int CurrentSerializationVersion = 1;

        internal static void Migrate(
            ref int version,
            TerunEncoding legacy,
            ref TerunEncoding publish,
            ref TerunEncoding subscribe) { }
    }

    internal static class CoordinateTransportPolicy
    {
        internal const int CurrentSerializationVersion = 1;

        internal static void Migrate(
            ref int version,
            int legacy,
            ref int output,
            ref int input) { }
    }

    public partial class FoxgloveManager
    {
" + legacyField + @"
        private TerunEncoding _defaultTerunPublishEncoding;
        private TerunEncoding _defaultTerunSubscriptionEncoding;
        private int _coordinateMode;
        private int _outputCoordinateMode;
        private int _inputCoordinateMode;
    }
}");
            var compilation = CSharpCompilation.Create(
                "TerunPolicyMigrationWarningContract",
                new[] { migrationTree, supportTree },
                CompilationReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var diagnostics = compilation.GetDiagnostics();

            Assert.DoesNotContain(
                diagnostics,
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == "CS0618");
        }



        public static IEnumerable<object[]> RemovedSpellings()
        {
            yield return Case("TerunMode", "Mode = TerunMode.SubscribeOnly");
            yield return Case("TerunPublishMode", "Policy = TerunPublishMode.OnChange");
            yield return Case("PublishOnly", "Mode = PublishOnly",
                "using static Terun.TerunFlow;");
            yield return Case("SubscribeOnly", "Mode = SubscribeOnly",
                "using static Terun.TerunFlow;");
            yield return Case("PublishMode", "PublishMode = TerunPolicy.Change");
            yield return Case("OnChange", "Policy = OnChange",
                "using static Terun.TerunPolicy;");
            yield return Case("OnTrigger", "Policy = OnTrigger",
                "using static Terun.TerunPolicy;");
            yield return Case("RateHz", "RateHz = 10f");
            yield return Case("ChangeEpsilon", "ChangeEpsilon = 0.01f");
            yield return Case("ForceIntervalSeconds", "ForceIntervalSeconds = 1f");
            yield return Case("When", "When = nameof(Enabled)");
            yield return Case("Unless", "Unless = nameof(Enabled)");
            yield return Case("ChangeOrInterval", "Policy = ChangeOrInterval",
                "using static Terun.TerunPolicy;");
        }

        [Fact]
        public void LegacyGeneratedTriggerMethodNameIsUnresolved()
        {
            var compilation = CSharpCompilation.Create(
                "Phase184LegacyTriggerRemoval",
                new[]
                {
                    CSharpSyntaxTree.ParseText(@"
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunPolicy;

namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}

namespace Demo
{
    public partial class RemovedTrigger
    {
        [Terun(""/phase184/removed-trigger"", Policy = Trigger)]
        private float _value;

        public bool InvokeLegacyName() => Terun_Trigger_value();
    }
}")
                },
                CompilationReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            driver = driver.RunGenerators(compilation);

            var runResult = driver.GetRunResult();
            Assert.DoesNotContain(
                runResult.Diagnostics,
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            Assert.Contains(
                runResult.GeneratedTrees,
                tree => tree.ToString().Contains(
                    "partial class RemovedTrigger",
                    StringComparison.Ordinal));

            var generatedPublicMethods = runResult.GeneratedTrees
                .SelectMany(tree => tree.GetRoot()
                    .DescendantNodes()
                    .OfType<MethodDeclarationSyntax>())
                .Where(method =>
                    method.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PublicKeyword))
                    && method.ReturnType.ToString() == "bool"
                    && method.ParameterList.Parameters.Count == 0)
                .Select(method => method.Identifier.ValueText)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(methodName => methodName, StringComparer.Ordinal)
                .ToArray();
            Assert.Contains("Terun_Publish_value", generatedPublicMethods);
            var generatedApiStub = @"
namespace Demo
{
    public partial class RemovedTrigger
    {
" + string.Join(
                    Environment.NewLine,
                    generatedPublicMethods.Select(methodName =>
                        "        public bool " + methodName + "() => false;")) + @"
    }
}";
            var consumerCompilation = compilation.AddSyntaxTrees(
                CSharpSyntaxTree.ParseText(generatedApiStub));
            var errors = consumerCompilation.GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToArray();

            Assert.DoesNotContain(errors, diagnostic =>
                diagnostic.Id != "CS0103");
            var unresolved = Assert.Single(errors);
            Assert.Equal("CS0103", unresolved.Id);
            Assert.Contains("Terun_Trigger_value", unresolved.GetMessage(), StringComparison.Ordinal);
        }

        [Theory]
        [MemberData(nameof(RemovedSpellings))]
        public void RemovedDeclarationSpellingFailsAsOrdinaryCSharp(
            string spelling,
            string declaration)
        {
            var compilation = CSharpCompilation.Create(
                "Phase183LegacyRemoval_" + spelling,
                new[] { CSharpSyntaxTree.ParseText(declaration) },
                CompilationReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            var errors = compilation.GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToArray();

            Assert.NotEmpty(errors);
            Assert.All(errors, diagnostic => Assert.StartsWith("CS", diagnostic.Id));
            Assert.Contains(errors, diagnostic =>
                diagnostic.GetMessage().Contains(spelling, StringComparison.Ordinal));
        }

        private static object[] Case(string spelling, string attributeArguments, string extraUsing = "")
            => new object[]
            {
                spelling,
                @"using Terun;
using Unity.FoxgloveSDK.Components;
" + extraUsing + @"
namespace Demo
{
    public sealed class RemovedDeclaration
    {
        private bool Enabled => true;

        [Terun(""/phase183/removed"", " + attributeArguments + @")]
        private float _value;
    }
}"
            };

        private static FieldDeclarationSyntax ExtractField(SyntaxNode root, string fieldName)
            => root.DescendantNodes()
                .OfType<FieldDeclarationSyntax>()
                .Single(field => field.Declaration.Variables.Any(variable =>
                    string.Equals(variable.Identifier.ValueText, fieldName, StringComparison.Ordinal)));

        private static string[] LegacySerializedNames(FieldInfo field)
            => field.GetCustomAttributesData()
                .Where(attribute =>
                    string.Equals(
                        attribute.AttributeType.Name,
                        "FormerlySerializedAsAttribute",
                        StringComparison.Ordinal))
                .Select(attribute => Assert.IsType<string>(attribute.ConstructorArguments.Single().Value))
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();

        private static IEnumerable<MetadataReference> CompilationReferences()
        {
            var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                ?.Split(Path.PathSeparator)
                ?? Array.Empty<string>();
            return trusted
                .Append(typeof(TerunAttribute).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path));
        }
    }
}
