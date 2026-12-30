// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;
using static Unity.FoxgloveSDK.UnitTests.TestHelpers.TerunGeneratorTestHarness;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunGeneratorDiagnosticsTests
    {
        [Fact]
        public void TerunValidatorClassifiesNativeContainersDistinctlyFromGenericUnsupportedTypesAndPreservesTerun001Through017Inventory()
        {
            const string nonCanonical = "unity.container.native";
            foreach (var (name, rawType) in new[]
            {
                ("_data", "Unity.Collections.NativeArray<float>"),
                ("_list", "NativeList<int>"),
                ("_map", "NativeHashMap<int,float>"),
            })
            {
                var diag = FirstTerun006Diagnostic(BuildValidationMember(name, rawType, nonCanonical));
                Assert.NotNull(diag);
                Assert.Equal("Error", diag.Severity);
                Assert.Contains("Unity native container", diag.Message, StringComparison.Ordinal);
            }

            var genericDiag = FirstTerun006Diagnostic(BuildValidationMember("_x", "SomeRandom.UnsupportedType", "unknown"));
            Assert.NotNull(genericDiag);
            Assert.Equal("Error", genericDiag.Severity);
            Assert.Contains("is not a canonical built-in contract type", genericDiag.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("Unity native container", genericDiag.Message, StringComparison.Ordinal);

            var descriptors = typeof(Diags)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(DiagnosticDescriptor))
                .Select(f => (DiagnosticDescriptor)f.GetValue(null))
                .Where(d => d.Id.StartsWith("TERUN0", StringComparison.Ordinal))
                .ToDictionary(d => d.Id, StringComparer.Ordinal);

            var expectedInventory = new Dictionary<string, (string title, DiagnosticSeverity severity)>
            {
                ["TERUN001"] = ("Class not partial", DiagnosticSeverity.Error),
                ["TERUN002"] = ("Topic schema conflict", DiagnosticSeverity.Error),
                ["TERUN003"] = ("Field name collision", DiagnosticSeverity.Warning),
                ["TERUN004"] = ("Multi-variable field declaration", DiagnosticSeverity.Error),
                ["TERUN005"] = ("Mixed same-topic Policy policy", DiagnosticSeverity.Warning),
                ["TERUN006"] = ("Unsupported Terun type", DiagnosticSeverity.Error),
                ["TERUN007"] = ("Generic Terun type", DiagnosticSeverity.Warning),
                ["TERUN008"] = ("Terun topic must be absolute", DiagnosticSeverity.Error),
                ["TERUN009"] = ("Terun scheduled publishing disabled", DiagnosticSeverity.Warning),
                ["TERUN010"] = ("Binary Terun values unsupported", DiagnosticSeverity.Warning),
                ["TERUN011"] = ("Terun declaring class name required", DiagnosticSeverity.Error),
                ["TERUN012"] = ("Terun member name required", DiagnosticSeverity.Error),
                ["TERUN013"] = ("Terun policy out of range", DiagnosticSeverity.Error),
                ["TERUN014"] = ("Terun member kind invalid", DiagnosticSeverity.Error),
                ["TERUN015"] = ("Terun condition member missing", DiagnosticSeverity.Error),
                ["TERUN016"] = ("Terun condition member must be bool", DiagnosticSeverity.Error),
                ["TERUN017"] = ("Mixed same-topic conditional gates", DiagnosticSeverity.Error),
            };

            foreach (var pair in expectedInventory)
            {
                Assert.True(descriptors.TryGetValue(pair.Key, out var descriptor), $"Missing descriptor {pair.Key}.");
                Assert.Equal(pair.Value.title, descriptor.Title.ToString());
                Assert.Equal(pair.Value.severity, descriptor.DefaultSeverity);
            }
        }

        [Fact]
        public void RoslynGeneratorActivelyEmitsTerun015Terun016AndTerun017ForConditionalGates()
        {
            const string source = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.Plan229B.Cond
{
    public partial class MissingCondHost
    {
        [Terun(""/p229b/missing"", OnlyIf = ""NoSuchMember"")]
        public float Value;
    }

    public partial class NonBoolCondHost
    {
        private int _gate = 1;
        [Terun(""/p229b/nonbool"", OnlyIf = nameof(_gate))]
        public float Value;
    }

    public partial class MixedCondHost
    {
        private bool _gateA = true;
        private bool _gateB = false;

        [Terun(""/p229b/mixed"", OnlyIf = nameof(_gateA))]
        public float First;

        [Terun(""/p229b/mixed"", OnlyIf = nameof(_gateB))]
        public float Second;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var run = RunGeneratorOnSource(source, "Plan229BConditions.cs");
            Assert.Contains(run.Diagnostics, d => d.Id == "TERUN015" && d.Severity == DiagnosticSeverity.Error);
            Assert.Contains(run.Diagnostics, d => d.Id == "TERUN016" && d.Severity == DiagnosticSeverity.Error);
            Assert.Contains(run.Diagnostics, d => d.Id == "TERUN017" && d.Severity == DiagnosticSeverity.Error);
        }

        [Fact]
        public void ManualAcceptanceScriptsCompileThroughTerunGeneratorWithExplicitProtobufAndJsonContracts()
        {
            var repoRoot = LocateTerunRepoRoot();
            var protoPath = Path.Combine(repoRoot, "Unity2Foxglove", "Assets", "Scripts", "ManualAcceptance", "Phase175ProtobufManualAcceptance.cs");
            var jsonPath = Path.Combine(repoRoot, "Unity2Foxglove", "Assets", "Scripts", "ManualAcceptance", "Phase175JsonManualAcceptance.cs");

            var protoSource = File.ReadAllText(protoPath);
            var jsonSource = File.ReadAllText(jsonPath);

            // AST & trivia check: neither manual acceptance script uses legacy (TerunEncoding)0 cast,
            // Protobuf script documents bidirectional authority without TERUN400 pragma suppression,
            // and JSON script retains its explicit legacy-state applied log/status literal.
            var protoTreeRoot = CSharpSyntaxTree.ParseText(protoSource).GetRoot();
            var jsonTreeRoot = CSharpSyntaxTree.ParseText(jsonSource).GetRoot();
            foreach (var root in new[] { protoTreeRoot, jsonTreeRoot })
            {
                var zeroCasts = root.DescendantNodes()
                    .OfType<CastExpressionSyntax>()
                    .Where(c => c.Type.ToString().EndsWith("TerunEncoding", StringComparison.Ordinal)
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
                text => text.IndexOf("TERUN400", StringComparison.Ordinal) >= 0);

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
            Assert.DoesNotContain(run.Diagnostics, d => d.Id == "TERUN400");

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

        [Fact]
        public void RoslynGeneratorValidatesOnlyIfConditionMemberAndRequiresBool()
        {
            const string validSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.OnlyIfValid
{
    public partial class ValidOnlyIfHost
    {
        private bool _activeField;
        private bool ActiveProp => _activeField;
        private bool CheckActive() => _activeField;

        [Terun(""/plan228/onlyif/field"", OnlyIf = nameof(_activeField))]
        public float FromField;

        [Terun(""/plan228/onlyif/prop"", OnlyIf = nameof(ActiveProp))]
        public float FromProp;

        [Terun(""/plan228/onlyif/method"", OnlyIf = nameof(CheckActive))]
        public float FromMethod;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var validRun = RunTerunRoslynGenerator(validSource, "ValidOnlyIfHost.cs", verifyOutputCompiles: true);
            Assert.DoesNotContain(validRun.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            Assert.Contains(validRun.GeneratedTrees, t => t.FilePath.EndsWith("Demo_OnlyIfValid_ValidOnlyIfHost_Terun.g.cs", StringComparison.Ordinal));

            const string missingMemberSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.OnlyIfInvalid
{
    public partial class MissingOnlyIfHost
    {
        [Terun(""/plan228/onlyif/missing"", OnlyIf = ""DoesNotExist"")]
        public float Speed;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var missingRun = RunTerunRoslynGenerator(missingMemberSource, "MissingOnlyIfHost.cs", verifyOutputCompiles: false);
            var missingDiag = Assert.Single(missingRun.Diagnostics, d => d.Id == "TERUN015");
            Assert.Equal(DiagnosticSeverity.Error, missingDiag.Severity);

            const string nonBoolSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.OnlyIfInvalid
{
    public partial class NonBoolOnlyIfHost
    {
        private int _notBool = 1;

        [Terun(""/plan228/onlyif/nonbool"", OnlyIf = nameof(_notBool))]
        public float Speed;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var nonBoolRun = RunTerunRoslynGenerator(nonBoolSource, "NonBoolOnlyIfHost.cs", verifyOutputCompiles: false);
            var nonBoolDiag = Assert.Single(nonBoolRun.Diagnostics, d => d.Id == "TERUN016");
            Assert.Equal(DiagnosticSeverity.Error, nonBoolDiag.Severity);
        }

        [Fact]
        public void SharedDiagnosticMapCoversValidatorErrorIdsAndFallsBackWithoutThrowingOnUnknownIds()
        {
            Assert.Equal("TERUN008", Diags.Shared("TERUN008").Id);
            Assert.Equal(DiagnosticSeverity.Error, Diags.Shared("TERUN008").DefaultSeverity);
            Assert.Equal("TERUN011", Diags.Shared("TERUN011").Id);
            Assert.Equal("TERUN012", Diags.Shared("TERUN012").Id);
            Assert.Equal("TERUN013", Diags.Shared("TERUN013").Id);
            Assert.Equal("TERUN014", Diags.Shared("TERUN014").Id);
            Assert.Equal(DiagnosticSeverity.Error, Diags.Shared("TERUN014").DefaultSeverity);

            var unknownShared = Diags.Shared("TERUN999");
            Assert.Equal("TERUN000", unknownShared.Id);
            Assert.Equal(DiagnosticSeverity.Error, unknownShared.DefaultSeverity);
            Assert.Contains("TERUN999", unknownShared.MessageFormat.ToString(), StringComparison.Ordinal);

            var unknownMember = Diags.Member("TERUN998");
            Assert.Equal("TERUN000", unknownMember.Id);
            Assert.Equal(DiagnosticSeverity.Error, unknownMember.DefaultSeverity);

            var unknownService = Diags.Service("TERUNSERVICE999");
            Assert.Equal("TERUNSERVICE000", unknownService.Id);
            Assert.Equal(DiagnosticSeverity.Error, unknownService.DefaultSeverity);
            Assert.Contains("TERUNSERVICE999", unknownService.MessageFormat.ToString(), StringComparison.Ordinal);
        }

        [Fact]
        public void RoslynGeneratorPreservesNamespaceNamesHzToleranceMixedPolicyAndUnsupportedNestedTypeErrors()
        {
            const string multiNamespaceSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Alpha.Sim
{
    public partial class Telemetry
    {
        [Terun(""/plan228/omitted_hz"")]
        public float OmittedHz;

        [Terun(""/plan228/explicit_hz"", Hz = 25f, Policy = TerunPolicy.Change, Tolerance = 2)]
        public float ExplicitHzIntTolerance;

        [Terun(""/plan228/mixed_policy"", Policy = TerunPolicy.FixedRate, Hz = 10f)]
        public int FirstMixed;

        [Terun(""/plan228/mixed_policy"", Policy = TerunPolicy.Change, Hz = 5f)]
        public int SecondMixed;
    }
}
namespace Beta.Sim
{
    public partial class Telemetry
    {
        [Terun(""/plan228/beta"")]
        public int BetaValue;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var run = RunTerunRoslynGenerator(multiNamespaceSource, "MultiNs.cs", verifyOutputCompiles: true);
            Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            Assert.Contains(run.Diagnostics, d => d.Id == "TERUN005" && d.Severity == DiagnosticSeverity.Warning);

            var generatedFiles = run.GeneratedTrees.Select(t => Path.GetFileName(t.FilePath)).ToArray();
            Assert.Contains("Alpha_Sim_Telemetry_Terun.g.cs", generatedFiles);
            Assert.Contains("Beta_Sim_Telemetry_Terun.g.cs", generatedFiles);

            var descriptor = ParseGeneratedDescriptorJson(run);
            var alphaType = descriptor["types"].Single(t => t.Value<string>("namespace") == "Alpha.Sim");
            var omittedMember = alphaType["members"].Single(m => m.Value<string>("memberName") == "OmittedHz");
            var explicitMember = alphaType["members"].Single(m => m.Value<string>("memberName") == "ExplicitHzIntTolerance");
            Assert.Equal("Roslyn", omittedMember.Value<string>("hostKind"));
            Assert.False(omittedMember["normalizedSchedule"].Value<bool>("hasExplicitHz"));
            Assert.True(explicitMember["normalizedSchedule"].Value<bool>("hasExplicitHz"));
            Assert.Equal(25f, explicitMember.Value<float>("hz"));
            Assert.Equal(2f, explicitMember.Value<float>("tolerance"));

            const string supportedNestedSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.NestedShape
{
    public sealed class SupportedNestedPayload
    {
        public int Count;
    }

    public partial class SupportedNestedHost
    {
        [Terun(""/plan228/nested_supported"")]
        public SupportedNestedPayload Supported;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var supportedNestedRun = RunTerunRoslynGenerator(supportedNestedSource, "SupportedNestedShape.cs", verifyOutputCompiles: true);
            Assert.DoesNotContain(supportedNestedRun.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            var nestedDescriptor = ParseGeneratedDescriptorJson(supportedNestedRun);
            var supportedMember = nestedDescriptor["types"]
                .SelectMany(t => t["members"])
                .Single(m => m.Value<string>("memberName") == "Supported");
            Assert.Equal("Object", supportedMember["typeShape"].Value<string>("kind"));

            const string unsupportedCyclicSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.NestedShapeInvalid
{
    public sealed class UnsupportedCyclicPayload
    {
        public UnsupportedCyclicPayload Self;
    }

    public partial class UnsupportedNestedHost
    {
        [Terun(""/plan228/nested_unsupported"")]
        public UnsupportedCyclicPayload Unsupported;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var unsupportedNestedRun = RunTerunRoslynGenerator(unsupportedCyclicSource, "UnsupportedNestedShape.cs", verifyOutputCompiles: false);
            Assert.Contains(unsupportedNestedRun.Diagnostics, d => d.Id == "TERUN006" && d.Severity == DiagnosticSeverity.Error);
        }
    }
}
