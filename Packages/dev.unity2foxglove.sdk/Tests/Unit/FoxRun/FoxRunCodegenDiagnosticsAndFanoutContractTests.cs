// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/FoxRun
// Purpose: Behavioral, reflection, and Roslyn generator contract tests absorbing Phase142 retirement
// and covering Phase154, Phase141A, Phase115E, Phase115F, Phase115G, and Phase175C manual acceptance (Plan 229B WS-3).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.FoxRun
{
    /// <summary>
    /// Verifies FoxRunChangeHelper parity, shared helper emission, FOXRUN001..017 diagnostic descriptors,
    /// aggregate message lowering, Roslyn/reflection model equivalence, single-pass model emission,
    /// unsupported custom type rejection, and Phase175 manual acceptance generator contracts.
    /// </summary>
    [Trait("Domain", "FoxRun")]
    public sealed class FoxRunCodegenDiagnosticsAndFanoutContractTests
    {
        [Fact]
        public void FoxRunManagerSearchResetsCooldownFromNamedInterval()
        {
            var path = Path.Combine(LocateFoxRunRepoRoot(), "Packages", "dev.unity2foxglove.sdk",
                "Runtime", "Components", "FoxRun", "Decomposed", "FoxgloveLogHub", "LifecycleAndRegistration.cs");
            var root = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
            var resolve = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "ResolveManager");
            var reset = resolve.Body.Statements.OfType<ExpressionStatementSyntax>()
                .Select(statement => statement.Expression).OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left is IdentifierNameSyntax field && field.Identifier.ValueText == "_managerSearchCooldown");
            Assert.Equal("ManagerSearchIntervalSeconds", Assert.IsType<IdentifierNameSyntax>(reset.Right).Identifier.ValueText);
        }

        [Fact]
        public void FoxRunChangeHelperHandlesNaNFiniteEpsilonSignedZeroAndExtremes()
        {
            Assert.False(FoxRunChangeHelper.FloatChanged(float.NaN, float.NaN, 0f));
            Assert.False(FoxRunChangeHelper.DoubleChanged(double.NaN, double.NaN, 0f));

            Assert.True(FoxRunChangeHelper.FloatChanged(float.NaN, 1f, 0f));
            Assert.True(FoxRunChangeHelper.DoubleChanged(double.NaN, 1.0, 0f));

            Assert.False(FoxRunChangeHelper.FloatChanged(5f, 5f, 0f));
            Assert.False(FoxRunChangeHelper.DoubleChanged(5.0, 5.0, 0f));

            Assert.False(FoxRunChangeHelper.FloatChanged(5f, 5.0001f, 0.001f));
            Assert.False(FoxRunChangeHelper.DoubleChanged(5.0, 5.0001, 0.001));

            Assert.True(FoxRunChangeHelper.FloatChanged(5f, 5.002f, 0.001f));
            Assert.True(FoxRunChangeHelper.DoubleChanged(5.0, 5.002, 0.001));

            Assert.False(FoxRunChangeHelper.FloatChanged(0f, -0f, 0f));
            Assert.False(FoxRunChangeHelper.DoubleChanged(0.0, -0.0, 0f));

            Assert.True(FoxRunChangeHelper.FloatChanged(1f, 1.0001f, 0f));
            Assert.True(FoxRunChangeHelper.DoubleChanged(1.0, 1.0001, 0f));

            Assert.False(FoxRunChangeHelper.FloatChanged(float.MaxValue, float.MaxValue, 0f));
            Assert.True(FoxRunChangeHelper.FloatChanged(float.MaxValue, float.MinValue, 0f));
        }

        [Fact]
        public void FoxgloveSourceEmitterUsesSharedFoxRunChangeHelperWithoutInlineCopiesAndPreservesFallback()
        {
            var floatOutput = FoxgloveSourceEmitter.EmitClass("Test", "FloatRef",
                new List<FoxgloveSourceEmitter.TopicMember> { BuildChangeTopicMember("_val", "System.Single", "/test/f") });
            Assert.DoesNotContain("__foxrun_float_changed", floatOutput, StringComparison.Ordinal);
            Assert.DoesNotContain("__foxrun_double_changed", floatOutput, StringComparison.Ordinal);
            Assert.Contains("global::Unity.FoxgloveSDK.Components.FoxRunChangeHelper.FloatChanged", floatOutput, StringComparison.Ordinal);

            var doubleOutput = FoxgloveSourceEmitter.EmitClass("Test", "DoubleRef",
                new List<FoxgloveSourceEmitter.TopicMember> { BuildChangeTopicMember("_val", "System.Double", "/test/d") });
            Assert.Contains("global::Unity.FoxgloveSDK.Components.FoxRunChangeHelper.DoubleChanged", doubleOutput, StringComparison.Ordinal);

            foreach (var (memberName, typeName, topic) in new[]
            {
                ("_pos3", "UnityEngine.Vector3", "/test/v3"),
                ("_pos2", "UnityEngine.Vector2", "/test/v2"),
                ("_rot", "UnityEngine.Quaternion", "/test/q"),
                ("_col", "UnityEngine.Color", "/test/c"),
            })
            {
                var emitted = FoxgloveSourceEmitter.EmitClass("Test", "VecRef",
                    new List<FoxgloveSourceEmitter.TopicMember> { BuildChangeTopicMember(memberName, typeName, topic) });
                Assert.Contains("global::Unity.FoxgloveSDK.Components.FoxRunChangeHelper.FloatChanged", emitted, StringComparison.Ordinal);
            }

            var fallbackExpr = FoxgloveSourceEmitter.ChangeExpr("_val", "SomeCustomType", "__last", 0f);
            Assert.Contains("EqualityComparer<SomeCustomType>", fallbackExpr, StringComparison.Ordinal);
        }

        [Fact]
        public void FoxRunValidatorClassifiesNativeContainersDistinctlyFromGenericUnsupportedTypesAndPreservesFoxRun001Through017Inventory()
        {
            const string nonCanonical = "unity.container.native";
            foreach (var (name, rawType) in new[]
            {
                ("_data", "Unity.Collections.NativeArray<float>"),
                ("_list", "NativeList<int>"),
                ("_map", "NativeHashMap<int,float>"),
            })
            {
                var diag = FirstFoxRun006Diagnostic(BuildValidationMember(name, rawType, nonCanonical));
                Assert.NotNull(diag);
                Assert.Equal("Error", diag.Severity);
                Assert.Contains("Unity native container", diag.Message, StringComparison.Ordinal);
            }

            var genericDiag = FirstFoxRun006Diagnostic(BuildValidationMember("_x", "SomeRandom.UnsupportedType", "unknown"));
            Assert.NotNull(genericDiag);
            Assert.Equal("Error", genericDiag.Severity);
            Assert.Contains("is not a canonical built-in contract type", genericDiag.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("Unity native container", genericDiag.Message, StringComparison.Ordinal);

            var descriptors = typeof(Diags)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(DiagnosticDescriptor))
                .Select(f => (DiagnosticDescriptor)f.GetValue(null))
                .Where(d => d.Id.StartsWith("FOXRUN0", StringComparison.Ordinal))
                .ToDictionary(d => d.Id, StringComparer.Ordinal);

            var expectedInventory = new Dictionary<string, (string title, DiagnosticSeverity severity)>
            {
                ["FOXRUN001"] = ("Class not partial", DiagnosticSeverity.Error),
                ["FOXRUN002"] = ("Topic schema conflict", DiagnosticSeverity.Error),
                ["FOXRUN003"] = ("Field name collision", DiagnosticSeverity.Warning),
                ["FOXRUN004"] = ("Multi-variable field declaration", DiagnosticSeverity.Error),
                ["FOXRUN005"] = ("Mixed same-topic Policy policy", DiagnosticSeverity.Warning),
                ["FOXRUN006"] = ("Unsupported FoxRun type", DiagnosticSeverity.Error),
                ["FOXRUN007"] = ("Generic FoxRun type", DiagnosticSeverity.Warning),
                ["FOXRUN008"] = ("FoxRun topic must be absolute", DiagnosticSeverity.Error),
                ["FOXRUN009"] = ("FoxRun scheduled publishing disabled", DiagnosticSeverity.Warning),
                ["FOXRUN010"] = ("Binary FoxRun values unsupported", DiagnosticSeverity.Warning),
                ["FOXRUN011"] = ("FoxRun declaring class name required", DiagnosticSeverity.Error),
                ["FOXRUN012"] = ("FoxRun member name required", DiagnosticSeverity.Error),
                ["FOXRUN013"] = ("FoxRun policy out of range", DiagnosticSeverity.Error),
                ["FOXRUN014"] = ("FoxRun member kind invalid", DiagnosticSeverity.Error),
                ["FOXRUN015"] = ("FoxRun condition member missing", DiagnosticSeverity.Error),
                ["FOXRUN016"] = ("FoxRun condition member must be bool", DiagnosticSeverity.Error),
                ["FOXRUN017"] = ("Mixed same-topic conditional gates", DiagnosticSeverity.Error),
            };

            foreach (var pair in expectedInventory)
            {
                Assert.True(descriptors.TryGetValue(pair.Key, out var descriptor), $"Missing descriptor {pair.Key}.");
                Assert.Equal(pair.Value.title, descriptor.Title.ToString());
                Assert.Equal(pair.Value.severity, descriptor.DefaultSeverity);
            }
        }

        [Fact]
        public void RoslynGeneratorActivelyEmitsFoxRun015FoxRun016AndFoxRun017ForConditionalGates()
        {
            const string source = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.Plan229B.Cond
{
    public partial class MissingCondHost
    {
        [FoxRun(""/p229b/missing"", OnlyIf = ""NoSuchMember"")]
        public float Value;
    }

    public partial class NonBoolCondHost
    {
        private int _gate = 1;
        [FoxRun(""/p229b/nonbool"", OnlyIf = nameof(_gate))]
        public float Value;
    }

    public partial class MixedCondHost
    {
        private bool _gateA = true;
        private bool _gateB = false;

        [FoxRun(""/p229b/mixed"", OnlyIf = nameof(_gateA))]
        public float First;

        [FoxRun(""/p229b/mixed"", OnlyIf = nameof(_gateB))]
        public float Second;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var run = RunGeneratorOnSource(source, "Plan229BConditions.cs");
            Assert.Contains(run.Diagnostics, d => d.Id == "FOXRUN015" && d.Severity == DiagnosticSeverity.Error);
            Assert.Contains(run.Diagnostics, d => d.Id == "FOXRUN016" && d.Severity == DiagnosticSeverity.Error);
            Assert.Contains(run.Diagnostics, d => d.Id == "FOXRUN017" && d.Severity == DiagnosticSeverity.Error);
        }

        [Fact]
        public void RoslynGeneratorLowersFoxRunMessageAndFoxRunFieldAsAggregateMembers()
        {
            const string source = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.Plan229B.Aggregate
{
    [FoxRunMessage(""/p229b/robot/status"", Hz = 10f)]
    public partial class RobotStatusMessage
    {
        [FoxRunField]
        public float BatteryPercent;

        [FoxRunField(""drive_rpm"")]
        public int DriveRpm;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var run = RunGeneratorOnSource(source, "Plan229BAggregate.cs");
            Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

            var descriptor = ParseDescriptorJsonFromRun(run);
            var members = descriptor["types"]
                .SelectMany(t => t["members"])
                .ToArray();
            Assert.Equal(2, members.Length);
            Assert.All(members, m => Assert.True(m.Value<bool>("isAggregateMember")));
            Assert.Contains(members, m => m.Value<string>("memberName") == "BatteryPercent");
            Assert.Contains(members, m => m.Value<string>("memberName") == "DriveRpm"
                                          && m.Value<string>("jsonFieldName") == "drive_rpm");

            var generatedCode = run.GeneratedTrees
                .Single(t => t.FilePath.EndsWith("Demo_Plan229B_Aggregate_RobotStatusMessage_FoxRun.g.cs", StringComparison.Ordinal))
                .GetText()
                .ToString();
            Assert.Contains("/p229b/robot/status", generatedCode, StringComparison.Ordinal);
            Assert.Contains("drive_rpm", generatedCode, StringComparison.Ordinal);
        }

        [Fact]
        public void ReflectionAndRoslynLowerersProduceEquivalentGenerationModelsAndFailFastOnUnsupportedPayloads()
        {
            const string source = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.Plan229B.Equiv
{
    public partial class TelemetryProbe
    {
        [FoxRun(""/p229b/equiv/speed"", Hz = 20f)]
        public float Speed;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var roslynRun = RunGeneratorOnSource(source, "Plan229BEquiv.cs");
            Assert.DoesNotContain(roslynRun.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            var roslynDescriptor = ParseDescriptorJsonFromRun(roslynRun);
            var roslynMember = roslynDescriptor["types"].Single()["members"].Single();

            var reflectionModel = FoxRunReflectionGenerationModelLowerer.Lower(new[]
            {
                new FoxRunReflectionGenerationMember(
                    ns: "Demo.Plan229B.Equiv",
                    className: "TelemetryProbe",
                    memberName: "Speed",
                    memberKind: "field",
                    rawTypeName: "System.Single",
                    isValueType: true,
                    isArray: false,
                    elementTypeName: "",
                    topic: "/p229b/equiv/speed",
                    schemaName: "",
                    hz: 20f,
                    policy: (int)FoxRunPolicy.FixedRate,
                    tolerance: 0f,
                    rawMemberOrder: 0,
                    conditionalSymbols: "",
                    namedArgumentPresence: FoxRunNamedArgumentPresence.Hz)
            });

            var reflectionMember = reflectionModel.Types.Single().Members.Single();
            Assert.Equal(roslynMember.Value<string>("topic"), reflectionMember.Topic);
            Assert.Equal(roslynMember.Value<string>("memberName"), reflectionMember.MemberName);
            Assert.Equal(roslynMember.Value<string>("canonicalType"), reflectionMember.CanonicalType);
            Assert.Equal(roslynMember.Value<float>("hz"), reflectionMember.Hz);
            Assert.Empty(FoxRunGenerationModelValidator.Validate(reflectionModel));

            // Verify both Roslyn and reflection/validator hosts fail fast with Error on unsupported custom payload.
            const string unsupportedSource = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.Plan229B.Unsupported
{
    public sealed class CyclicNode { public CyclicNode Next; }
    public partial class UnsupportedHost
    {
        [FoxRun(""/p229b/bad"")]
        public CyclicNode Payload;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var unsupportedRun = RunGeneratorOnSource(unsupportedSource, "Plan229BUnsupported.cs");
            Assert.Contains(unsupportedRun.Diagnostics, d => d.Id == "FOXRUN006" && d.Severity == DiagnosticSeverity.Error);

            var badModel = BuildValidationModel(BuildValidationMember("Payload", "Demo.Plan229B.Unsupported.CyclicNode", "unknown"));
            Assert.Contains(FoxRunGenerationModelValidator.Validate(badModel), d => d.Id == "FOXRUN006" && d.Severity == "Error");

            // 115F-D2: confirm FoxgloveLogSourceGenerator has no legacy EmitClass(spc, grp.ToArray()) invocation in Roslyn AST.
            var repoRoot = LocateFoxRunRepoRoot();
            var genDir = Path.Combine(repoRoot, "Packages", "dev.unity2foxglove.sdk", "Editor", "SourceGenerators", "src");
            foreach (var csFile in Directory.GetFiles(genDir, "FoxgloveLogSourceGenerator*.cs", SearchOption.TopDirectoryOnly))
            {
                var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(csFile));
                var legacyEmitCalls = tree.GetRoot()
                    .DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(inv => inv.Expression.ToString().EndsWith("EmitClass", StringComparison.Ordinal)
                                  && inv.ArgumentList.Arguments.Count == 2
                                  && inv.ArgumentList.Arguments[1].ToString().Contains("ToArray", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(legacyEmitCalls);
            }
        }

        [Fact]
        public void Phase175ManualAcceptanceScriptsCompileThroughFoxRunGeneratorWithExplicitProtobufAndJsonContracts()
        {
            var repoRoot = LocateFoxRunRepoRoot();
            var protoPath = Path.Combine(repoRoot, "Unity2Foxglove", "Assets", "Scripts", "ManualAcceptance", "Phase175ProtobufManualAcceptance.cs");
            var jsonPath = Path.Combine(repoRoot, "Unity2Foxglove", "Assets", "Scripts", "ManualAcceptance", "Phase175JsonManualAcceptance.cs");

            var protoSource = File.ReadAllText(protoPath);
            var jsonSource = File.ReadAllText(jsonPath);

            // AST & trivia check: neither manual acceptance script uses legacy (FoxRunEncoding)0 cast,
            // Protobuf script documents bidirectional authority without FOXRUN400 pragma suppression,
            // and JSON script retains its explicit legacy-state applied log/status literal.
            var protoTreeRoot = CSharpSyntaxTree.ParseText(protoSource).GetRoot();
            var jsonTreeRoot = CSharpSyntaxTree.ParseText(jsonSource).GetRoot();
            foreach (var root in new[] { protoTreeRoot, jsonTreeRoot })
            {
                var zeroCasts = root.DescendantNodes()
                    .OfType<CastExpressionSyntax>()
                    .Where(c => c.Type.ToString().EndsWith("FoxRunEncoding", StringComparison.Ordinal)
                                && c.Expression.ToString() == "0")
                    .ToArray();
                Assert.Empty(zeroCasts);
            }

            var protoTriviaAndLiterals = protoTreeRoot.DescendantTrivia().Select(t => t.ToFullString())
                .Concat(protoTreeRoot.DescendantNodes().OfType<LiteralExpressionSyntax>().Select(l => l.Token.ValueText))
                .ToArray();
            Assert.Contains(
                protoTriviaAndLiterals,
                text => text.IndexOf("remote-authoritative shared observation", StringComparison.Ordinal) >= 0);
            Assert.DoesNotContain(
                protoTriviaAndLiterals,
                text => text.IndexOf("FOXRUN400", StringComparison.Ordinal) >= 0);

            var jsonLiterals = jsonTreeRoot.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Select(l => l.Token.ValueText)
                .ToArray();
            Assert.Contains(
                jsonLiterals,
                text => text.IndexOf("Applied JSON legacy state", StringComparison.Ordinal) >= 0);

            var run = RunGeneratorOnSources(new[]
            {
                ("Phase175ProtobufManualAcceptance.cs", protoSource),
                ("Phase175JsonManualAcceptance.cs", jsonSource),
                ("ManualAcceptanceUnityStubs.cs", ManualAcceptanceUnityStubs),
            });

            Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            Assert.DoesNotContain(run.Diagnostics, d => d.Id == "FOXRUN400");

            var descriptor = ParseDescriptorJsonFromRun(run);
            var allMembers = descriptor["types"].SelectMany(t => t["members"]).ToArray();

            var targetMember = Assert.Single(allMembers, m => m.Value<string>("topic") == "/phase175/protobuf/target-value");
            Assert.Equal("Subscribe", targetMember.Value<string>("mode"));
            Assert.Equal("protobuf", targetMember.Value<string>("encoding"));
            Assert.Equal(1, targetMember["protobuf"].Value<int>("fieldNumber"));

            var sharedMember = Assert.Single(allMembers, m => m.Value<string>("topic") == "/phase175/protobuf/shared-state");
            Assert.Equal("PublishAndSubscribe", sharedMember.Value<string>("mode"));
            Assert.Equal("protobuf", sharedMember.Value<string>("encoding"));
            Assert.Equal(1, sharedMember["protobuf"].Value<int>("fieldNumber"));

            var legacyJsonMember = Assert.Single(allMembers, m => m.Value<string>("topic") == "/phase175/json/legacy-state");
            Assert.Equal("Subscribe", legacyJsonMember.Value<string>("mode"));
            Assert.Equal("json", legacyJsonMember.Value<string>("encoding"));
            Assert.Equal("requestedLegacyJsonState", legacyJsonMember.Value<string>("memberName"));
        }

        private const string ManualAcceptanceUnityStubs = @"
using System;
namespace UnityEngine
{
    public class Object { public static T FindFirstObjectByType<T>() where T : Object => null; }
    public class Component : Object { }
    public class Behaviour : Component { }
    public class MonoBehaviour : Behaviour { }
    public sealed class DisallowMultipleComponentAttribute : Attribute { }
    public sealed class AddComponentMenuAttribute : Attribute { public AddComponentMenuAttribute(string menu) { } }
    public sealed class HeaderAttribute : Attribute { public HeaderAttribute(string header) { } }
    public sealed class SerializeField : Attribute { }
    public sealed class ContextMenu : Attribute { public ContextMenu(string name) { } }
    public static class Time { public static double realtimeSinceStartupAsDouble => 0d; }
    public static class Mathf { public static bool Approximately(float a, float b) => Math.Abs(a - b) < 1e-6f; }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : Attribute { } }
namespace Unity.FoxgloveSDK.Components
{
    public class FoxgloveManager : UnityEngine.MonoBehaviour
    {
        public event Action<uint, uint, string, string, byte[]> OnClientMessageWithEncoding;
    }
}";

        private static FoxgloveSourceEmitter.TopicMember BuildChangeTopicMember(string name, string type, string topic)
        {
            FoxRunTypeShape typeShape = type switch
            {
                "UnityEngine.Vector2" => FoxRunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector2)),
                "UnityEngine.Vector3" => FoxRunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector3)),
                "UnityEngine.Quaternion" => FoxRunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Quaternion)),
                "UnityEngine.Color" => FoxRunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Color)),
                _ => null,
            };

            return new FoxgloveSourceEmitter.TopicMember(
                name,
                type,
                topic,
                10f,
                "",
                policy: (int)FoxRunPolicy.Change,
                tolerance: 0.001f,
                typeShape: typeShape);
        }

        private static FoxRunGenerationModel BuildValidationModel(params FoxRunGenerationMember[] members)
            => new FoxRunGenerationModel(new[] { new FoxRunGenerationType("TestNs", "TestClass", members.ToList()) });

        private static FoxRunGenerationMember BuildValidationMember(string memberName, string rawType, string canonicalType)
            => new FoxRunGenerationMember(
                "TestNs", "TestClass", memberName, "field",
                rawType, rawType, canonicalType,
                true, false, "",
                "/test/" + memberName, 10f, "",
                (int)FoxRunPolicy.FixedRate, 0f, "Reflection", 0, "");

        private static FoxRunGenerationDiagnostic FirstFoxRun006Diagnostic(FoxRunGenerationMember member)
            => FoxRunGenerationModelValidator.Validate(BuildValidationModel(member))
                .FirstOrDefault(d => d.Id == "FOXRUN006");

        private static GeneratorDriverRunResult RunGeneratorOnSource(string source, string filePath)
            => RunGeneratorOnSources(new[] { (filePath, source) });

        private static GeneratorDriverRunResult RunGeneratorOnSources((string filePath, string source)[] files)
        {
            var trees = files
                .Select(f => CSharpSyntaxTree.ParseText(f.source, path: f.filePath))
                .ToArray();
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Append(typeof(FoxRunAttribute).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path));

            var compilation = CSharpCompilation.Create(
                "Plan229BGeneratorProbe",
                trees,
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            var generator = new FoxgloveLogSourceGenerator();
            GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);
            driver = driver.RunGenerators(compilation);
            return driver.GetRunResult();
        }

        private static JObject ParseDescriptorJsonFromRun(GeneratorDriverRunResult run)
        {
            var descriptorTree = run.GeneratedTrees.Single(
                t => t.FilePath.EndsWith("FoxRunGeneratedDescriptorInfo.g.cs", StringComparison.Ordinal));
            var root = descriptorTree.GetRoot();
            var jsonLiteral = root.DescendantNodes()
                .OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == "DescriptorJson")
                .Initializer
                ?.Value as LiteralExpressionSyntax;
            Assert.NotNull(jsonLiteral);
            return JObject.Parse(jsonLiteral.Token.ValueText);
        }

        private static string LocateFoxRunRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
