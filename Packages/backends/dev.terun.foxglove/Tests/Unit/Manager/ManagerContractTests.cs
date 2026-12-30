// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Manager
// Purpose: Structural and compilation contracts for Unity FoxgloveManager security tooltips, services surface, runtime state, and Terun policy migration.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Terun;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    public sealed class ManagerContractTests
    {
        [Fact]
        public void ManagerTooltipsServicesAndRuntimeStateSerializationContractsHold()
        {
            var mgrRoot = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            var mgrTooltips = mgrRoot.DescendantNodes().OfType<AttributeSyntax>()
                .Where(a => a.Name.ToString() == "Tooltip" && a.ArgumentList != null)
                .Select(a => a.ArgumentList.Arguments.ToString())
                .ToArray();
            foreach (var phrase in new[]
                     {
                         "Avoid committing machine-local or private certificate paths",
                         "Prefer FOXGLOVE_CERTIFICATE_PASSWORD",
                         "Prefer FOXGLOVE_SHARED_TOKEN",
                         "Prefer FOXGLOVE_REPLAY_CURSOR_TOKEN",
                         "Prefer FOXGLOVE_REMOTE_MCAP_TOKEN"
                     })
            {
                Assert.True(mgrTooltips.Any(t => t.Contains(phrase, StringComparison.Ordinal)), "Missing tooltip: " + phrase);
            }

            var svcRoot = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Services.cs");
            var svcCls = svcRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "FoxgloveManager");
            foreach (var (ret, name) in new[]
                     {
                         ("void", "RegisterParameter"),
                         ("bool", "UnregisterParameter"),
                         ("uint", "RegisterService"),
                         ("bool", "UnregisterService")
                     })
            {
                Assert.True(svcCls.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                              && m.ReturnType.ToString() == ret
                              && m.Identifier.ValueText == name), name);
            }

            foreach (var statePath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/RecordingRuntimeState.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/ReplayRuntimeState.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/StatisticsRuntimeState.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(statePath);
                foreach (var root in roots)
                {
                    Assert.DoesNotContain(root.DescendantNodes().OfType<AttributeSyntax>(), attr =>
                        string.Equals(attr.Name.ToString(), "SerializeField", StringComparison.Ordinal)
                        || string.Equals(attr.Name.ToString(), "SerializeFieldAttribute", StringComparison.Ordinal)
                        || string.Equals(attr.Name.ToString(), "UnityEngine.SerializeField", StringComparison.Ordinal));
                }
            }
        }

        [Fact]
        public void ManagerLegacyTerunApiRemovalAndPolicyMigrationCompileCleanly()
        {
            var inboundRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            foreach (var root in inboundRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<PropertyDeclarationSyntax>(), p =>
                    p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && string.Equals(p.Type.ToString(), "TerunEncoding", StringComparison.Ordinal)
                    && (string.Equals(p.Identifier.ValueText, "DefaultTerunEncoding", StringComparison.Ordinal)
                        || string.Equals(p.Identifier.ValueText, "ActiveTerunDefaultWireEncoding", StringComparison.Ordinal)));
                Assert.DoesNotContain(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m =>
                    m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && string.Equals(m.Identifier.ValueText, "ResolveTerunEncoding", StringComparison.Ordinal)
                    && m.ParameterList.Parameters.Count == 1
                    && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "TerunEncoding", StringComparison.Ordinal));
            }

            var legacyField = inboundRoots[0].DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_defaultTerunEncoding", StringComparison.Ordinal)))
                .NormalizeWhitespace()
                .ToFullString();
            var migrationPath = RoslynNegativeContractAssert.ResolveRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunPolicyMigration.cs");
            var migrationTree = CSharpSyntaxTree.ParseText(
                File.ReadAllText(migrationPath),
                CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            var supportTree = CSharpSyntaxTree.ParseText(@"
using System;
using UnityEngine;
using UnityEngine.Serialization;
namespace UnityEngine
{
    [AttributeUsage(AttributeTargets.Field)] public sealed class SerializeField : Attribute { }
    [AttributeUsage(AttributeTargets.Field)] public sealed class HideInInspector : Attribute { }
    public interface ISerializationCallbackReceiver { void OnBeforeSerialize(); void OnAfterDeserialize(); }
}
namespace UnityEngine.Serialization
{
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = true)]
    public sealed class FormerlySerializedAsAttribute : Attribute { public FormerlySerializedAsAttribute(string oldName) { } }
}
namespace Unity.FoxgloveSDK.Components
{
    public enum TerunEncoding { Protobuf = 1 }
    internal static class TerunEncodingPolicyMigration
    {
        internal const int CurrentSerializationVersion = 1;
        internal static void Migrate(ref int version, TerunEncoding legacy, ref TerunEncoding publish, ref TerunEncoding subscribe) { }
    }
    internal static class CoordinateTransportPolicy
    {
        internal const int CurrentSerializationVersion = 1;
        internal static void Migrate(ref int version, int legacy, ref int output, ref int input) { }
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
}", CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));

            var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                ?.Split(Path.PathSeparator) ?? Array.Empty<string>();
            var refs = trusted
                .Append(typeof(TerunAttribute).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(p => MetadataReference.CreateFromFile(p));
            var compilation = CSharpCompilation.Create(
                "PolicyMigrationContract_" + Guid.NewGuid().ToString("N"),
                new[] { migrationTree, supportTree },
                refs,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var diagnostics = compilation.GetDiagnostics();
            Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
            Assert.Empty(diagnostics.Where(d => string.Equals(d.Id, "CS0618", StringComparison.Ordinal)));
        }

        private static CompilationUnitSyntax ParseSingle(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath)))
                .GetCompilationUnitRoot();
    }
}
