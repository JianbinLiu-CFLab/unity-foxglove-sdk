// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Manifest grouping, reflection lowerer helpers, and Roslyn AST preview-scene contracts.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed partial class TerunDeclarationModelTests
    {
        [Fact]
        public void ManifestGroupsIdenticalContractsWithOrdinalKeys()
        {
            var manifest = TerunManifestBuilder.Build(new[]
            {
                ManifestMember("_speed", "/phase157/state", "speed"),
                ManifestMember("_state", "/phase157/state", "state"),
                ManifestMember("_speedUpper", "/phase157/State", "speedUpper")
            });

            var contracts = manifest.Sections.Terun.Types[0].Contracts;

            Assert.Equal(2, contracts.Count);
            Assert.True(contracts.Any(contract => contract.Topic == "/phase157/state" && contract.Fields.Count == 2));
            Assert.True(contracts.Any(contract => contract.Topic == "/phase157/State" && contract.Fields.Count == 1));
        }

        [Fact]
        public void ManifestPolicyHashInputCanonicalizesNonFiniteFloats()
        {
            var hashInput = TerunManifestJsonWriter.WritePolicyHashInput(new TerunManifestPolicy(
                "Change",
                float.NaN,
                float.PositiveInfinity));

            Assert.True(Regex.IsMatch(hashInput, Regex.Escape("\"hz\":0"), RegexOptions.CultureInvariant));
            Assert.True(Regex.IsMatch(hashInput, Regex.Escape("\"tolerance\":0"), RegexOptions.CultureInvariant));
            Assert.False(Regex.IsMatch(hashInput, Regex.Escape("\"rateHz\""), RegexOptions.CultureInvariant));
            Assert.False(Regex.IsMatch(hashInput, Regex.Escape("\"changeEpsilon\""), RegexOptions.CultureInvariant));
            Assert.False(Regex.IsMatch(hashInput, Regex.Escape("\"forceIntervalSeconds\""), RegexOptions.CultureInvariant));
        }

        [Fact]
        public void InboundValidationRejectsJsonArraysWithoutLegacyIgnoredOptionWarning()
        {
            var model = TerunGenerationModel.FromMembers(new[]
            {
                new TerunGenerationMember(
                    "Demo", "CommandInput", "_incomingSamples", "field", "System.Single[]",
                    false, true, "System.Single", "/phase157/samples", 10f, "",
                    1, 0.1f, "UnitTest", 0, "",
                    mode: (int)TerunFlow.Subscribe)
            });

            var diagnostics = TerunGenerationModelValidator.Validate(model);

            Assert.True(diagnostics.Any(diagnostic => diagnostic.Id == "TERUN200" && diagnostic.Severity == "Error"));
            Assert.False(diagnostics.Any(diagnostic => diagnostic.Id == "TERUN201"));
        }

        [Fact]
        public void InboundValidationAllowsExplicitProtobufArrays()
        {
            var model = TerunGenerationModel.FromMembers(new[]
            {
                new TerunGenerationMember(
                    "Demo", "CommandInput", "_incomingSamples", "field", "System.Single[]",
                    false, true, "System.Single", "/phase175/samples", 10f, "",
                    1, 0.1f, "UnitTest", 0, "",
                    mode: (int)TerunFlow.Subscribe,
                    encoding: "protobuf",
                    typeShape: TerunTypeShape.Canonical("float32"))
            });

            var diagnostics = TerunGenerationModelValidator.Validate(model);

            Assert.False(diagnostics.Any(diagnostic => diagnostic.Id == "TERUN200" && diagnostic.Severity == "Error"));
            Assert.False(diagnostics.Any(diagnostic => diagnostic.Id == "TERUN201"));
        }

        [Fact]
        public void RoslynGeneratorDoesNotEmitNullableProtobufWriterSyntaxOrConversionErrors()
        {
            var output = RunGeneratorAndUpdateCompilation(@"
using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}

namespace Demo
{
    public sealed class OptionalPayload
    {
        public int? OptionalCount;
        public List<int?> Samples = new List<int?>();
    }

    public partial class NullablePublisher
    {
        [Terun(""/phase175/optional-root"", Encoding = TerunEncoding.Protobuf)]
        public int? OptionalRoot;

        [Terun(""/phase175/optional-payload"", Encoding = TerunEncoding.Protobuf)]
        public OptionalPayload Payload = new OptionalPayload();
    }
}");

            Assert.False(output.GetDiagnostics().Any(diagnostic => diagnostic.Id == "CS1001" || diagnostic.Id == "CS1503"));
        }

        [Fact]
        public void RoslynGeneratorRejectsReadOnlyInboundProperty()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class CommandInput
    {
        [Terun(""/phase157/cmd"", Mode = TerunFlow.Subscribe)]
        private float IncomingCommand => 0;
    }
}");

            Assert.True(result.Diagnostics.Any(diagnostic => diagnostic.Id == "TERUN203"));
        }

        [Fact]
        public void SourceEmitterRejectsMalformedInboundMembers()
        {
            var type = new TerunGenerationType(
                "Demo",
                "CommandInput",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo", "CommandInput", "", "field", "System.Single",
                        false, false, "", "/phase173/input", 10f, "",
                        0, 0f, "UnitTest", 0, "",
                        mode: (int)TerunFlow.Subscribe)
                });

            var ex = Assert.Throws<ArgumentException>(() => FoxgloveSourceEmitter.EmitClass(type));

            Assert.True(Regex.IsMatch(ex.Message, Regex.Escape("TopicMember has empty MemberName"), RegexOptions.CultureInvariant));
        }

        private static TerunGenerationModel ModelWithMode(TerunFlow mode)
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

        private static void AssertGeneratedBooleanMethod(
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

        private static object ReadReflectionAttributeSnapshot(FieldInfo field)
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

        private static object ReadReflectionMessageAttributeSnapshot(Type type)
        {
            var reader = typeof(TerunCodeGenerator).GetMethod(
                "ReadTerunMessageAttributeSnapshot",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(reader);
            var snapshot = reader.Invoke(null, new object[] { type });
            Assert.NotNull(snapshot);
            return snapshot;
        }

        private static IReadOnlyDictionary<string, TerunConditionMemberKind> ScanReflectionConditionKinds(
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

        private static T ReadField<T>(object value, string name)
        {
            var field = value.GetType().GetField(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(field);
            return Assert.IsType<T>(field.GetValue(value));
        }

        private static long ReadInt64Field(object value, string name)
        {
            var field = value.GetType().GetField(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(field);
            return Convert.ToInt64(field.GetValue(value));
        }

        private static TerunManifestMember ManifestMember(TerunFlow mode)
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

        private static TerunManifestMember ManifestMember(string memberName, string topic, string jsonFieldName)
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

        private static MetadataReference[] BasicReferences()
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

        [Fact]
        [Trait("Phase", "184-E")]
        public void RoslynCompilesTwoInitializedSubscribeStreamsInOneType()
        {
            const string source = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}
namespace Demo
{
    public partial class Streams
    {
        [Terun(""/imu"", Mode = TerunFlow.Subscribe)]
        private TerunStream<int> _imu = new TerunStream<int>();

        [Terun(""/lidar"", Mode = TerunFlow.Subscribe)]
        private TerunStream<float> _lidar = new TerunStream<float>();
    }
}";

            var output = RunGeneratorAndUpdateCompilation(source);

            Assert.False(output.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        }

        [Fact]
        [Trait("Phase", "184-H")]
        public void Phase184ManualContextDiagnosticsPreserveReasonAndConstrainPlayAuthorization()
        {
            var acceptanceSource = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/"
                + "Phase184TerunProfileAcceptance.cs");
            var diagnostic = new Phase184ContextDiagnosticProbe(acceptanceSource);

            foreach (var reason in new[]
                     {
                         "No valid Phase184 manual-active pointer is present.",
                         "The Phase184 helper process is no longer alive.",
                     })
            {
                var formatted = diagnostic.Format(reason, isManual: true);
                Assert.True(Regex.IsMatch(formatted, Regex.Escape(reason), RegexOptions.CultureInvariant));
                Assert.True(Regex.IsMatch(formatted, Regex.Escape("Start a fresh Phase184 helper"), RegexOptions.CultureInvariant));
                Assert.True(Regex.IsMatch(formatted, Regex.Escape("exactly one Play"), RegexOptions.CultureInvariant));
            }

            const string batchReason =
                "The Phase184 run config is missing, empty, or oversized.";
            Assert.Equal(batchReason, diagnostic.Format(batchReason, isManual: false));
            const string blankBatchReason =
                "The Batch Phase184 run config argument is missing or blank.";
            Assert.Equal(
                blankBatchReason,
                diagnostic.Format(blankBatchReason, isManual: false));

            var acceptanceRoot = CSharpSyntaxTree.ParseText(acceptanceSource).GetRoot();
            var acceptanceInvocations = acceptanceRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            var formatCalls = acceptanceInvocations.Where(inv =>
                SyntaxFactory.AreEquivalent(inv.Expression, SyntaxFactory.ParseExpression("Phase184ContextDiagnostic.Format"))).ToArray();
            Assert.NotEmpty(formatCalls);
            Assert.True(formatCalls.Any(inv => inv.ArgumentList.Arguments.Any(arg =>
                arg.NameColon != null
                && string.Equals(arg.NameColon.Name.Identifier.ValueText, "isManual", StringComparison.Ordinal)
                && SyntaxFactory.AreEquivalent(arg.Expression, SyntaxFactory.ParseExpression("!isBatchContext")))));
            Assert.True(formatCalls.Any(inv => inv.ArgumentList.Arguments.Any(arg =>
                arg.NameColon != null
                && string.Equals(arg.NameColon.Name.Identifier.ValueText, "isManual", StringComparison.Ordinal)
                && arg.Expression.IsKind(SyntaxKind.FalseLiteralExpression))));
            Assert.True(acceptanceRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("Application.isBatchMode"))));
            Assert.True(acceptanceRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                string.Equals(m.Identifier.ValueText, "TryReadCommandLineValue", StringComparison.Ordinal))
                || acceptanceInvocations.Any(inv =>
                    inv.Expression is IdentifierNameSyntax id && string.Equals(id.Identifier.ValueText, "TryReadCommandLineValue", StringComparison.Ordinal)));
            Assert.True(acceptanceRoot.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                lit.IsKind(SyntaxKind.StringLiteralExpression)
                && string.Equals(lit.Token.ValueText, blankBatchReason, StringComparison.Ordinal)));

            var builderSource = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Unity2Foxglove/Assets/Editor/ManualAcceptance/"
                + "Phase184TerunProfileAcceptanceBuilder.cs");
            var builderRoot = CSharpSyntaxTree.ParseText(
                builderSource,
                new CSharpParseOptions(preprocessorSymbols: new[] { "UNITY_EDITOR" }))
                .GetRoot();
            foreach (var methodName in new[]
                     {
                         "CreateFreshRouteSet",
                         "NormalizeHelperOwnedRoute",
                         "ValidateFreshRouteSetInMemory",
                         "RequireHelperOwnedRoute",
                     })
            {
                Assert.True(builderRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal)),
                    "Missing builder method " + methodName);
            }
            Assert.True(builderRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("HideFlags.NotEditable"))));

            var previewValidation = builderRoot.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "ValidateFreshRouteSetInMemory");
            var newObject = builderRoot.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "NewObject");
            Assert.True(newObject.DescendantNodes().OfType<TryStatementSyntax>().Any());
            var moveCall = newObject.DescendantNodes().OfType<InvocationExpressionSyntax>().FirstOrDefault(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("SceneManager.MoveGameObjectToScene(value, scene)")));
            var destroyCall = newObject.DescendantNodes().OfType<InvocationExpressionSyntax>().FirstOrDefault(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("UnityEngine.Object.DestroyImmediate(value)")));
            Assert.NotNull(moveCall);
            Assert.NotNull(destroyCall);
            Assert.True(destroyCall!.SpanStart > moveCall!.SpanStart);

            Assert.True(previewValidation.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("EditorSceneManager.NewPreviewScene()"))));
            Assert.True(previewValidation.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("ClosePreviewSceneWithFallback(scene)"))));
            Assert.True(previewValidation.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id =>
                string.Equals(id.Identifier.ValueText, "AggregateException", StringComparison.Ordinal)));
            Assert.True(previewValidation.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("ExceptionDispatchInfo.Capture"))));
            Assert.True(previewValidation.DescendantNodes().OfType<CatchClauseSyntax>().Any(c =>
                c.Declaration != null && string.Equals(c.Declaration.Type.ToString(), "Exception", StringComparison.Ordinal)));
            Assert.False(previewValidation.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression is MemberAccessExpressionSyntax ma && string.Equals(ma.Name.Identifier.ValueText, "NewScene", StringComparison.Ordinal)
                || inv.Expression is IdentifierNameSyntax id && string.Equals(id.Identifier.ValueText, "NewScene", StringComparison.Ordinal)));

            var previewCleanup = builderRoot.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "ClosePreviewSceneWithFallback");
            Assert.True(previewCleanup.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("scene.GetRootGameObjects()"))));
            Assert.True(previewCleanup.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("UnityEngine.Object.DestroyImmediate(root)"))));
            Assert.True(previewCleanup.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id =>
                string.Equals(id.Identifier.ValueText, "AggregateException", StringComparison.Ordinal)));
            Assert.True(
                previewCleanup.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(inv =>
                    SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("EditorSceneManager.ClosePreviewScene(scene)"))) >= 2,
                "Preview cleanup must make one initial close attempt and one bounded retry.");

            var sceneExistsIf = builderRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifStmt => SyntaxFactory.AreEquivalent(ifStmt.Condition, SyntaxFactory.ParseExpression("sceneExists"))
                    && ifStmt.Else != null);
            Assert.False(sceneExistsIf.Statement.DescendantNodes().OfType<ArgumentSyntax>().Any(arg =>
                arg.NameColon != null
                && string.Equals(arg.NameColon.Name.Identifier.ValueText, "requireInactive", StringComparison.Ordinal)
                && arg.Expression.IsKind(SyntaxKind.TrueLiteralExpression)));
            var normalizeProfileCalls = builderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(inv =>
                inv.Expression is IdentifierNameSyntax id
                && string.Equals(id.Identifier.ValueText, "NormalizeHelperOwnedRoute", StringComparison.Ordinal)
                && inv.ArgumentList.Arguments.Count >= 1
                && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("profile"))).ToArray();
            Assert.True(normalizeProfileCalls.Any(inv => inv.SpanStart > sceneExistsIf.Else!.SpanStart));
        }
    }
}
