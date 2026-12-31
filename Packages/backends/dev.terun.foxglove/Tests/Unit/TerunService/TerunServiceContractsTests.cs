// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/TerunService
// Purpose: Consolidated TerunService contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.TerunService
{
    [Trait("Domain", "TerunService")]
    public sealed class TerunServiceContractsTests
    {
        [Fact]
        public void DeclarativeTerunServiceRegistrationFallbackAndDemoContractsHold()
        {
            var managerServices = P41RpcParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Services.cs");
            var registerWithHandler = managerServices.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "RegisterService"
                    && m.ParameterList.Parameters.Count == 2);
            Assert.True(P41RpcHasExactMods(registerWithHandler, SyntaxKind.PublicKeyword));
            Assert.Equal("uint", registerWithHandler.ReturnType.ToString());
            Assert.Equal(
                "Unity.FoxgloveSDK.Protocol.ServiceDescriptor",
                registerWithHandler.ParameterList.Parameters[0].Type?.ToString());
            Assert.Equal(
                "System.Func<Newtonsoft.Json.Linq.JToken,Newtonsoft.Json.Linq.JToken>",
                registerWithHandler.ParameterList.Parameters[1].Type?.ToString().Replace(" ", string.Empty));
            Assert.Contains(
                registerWithHandler.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "_runtime?.RegisterService(descriptor, handler) ?? 0");

            var serviceValidator = P41RpcParse(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunServiceValidator.cs");
            var scanMethod = P41RpcSingleMethod(serviceValidator, "ScanTerunServiceMethods");
            Assert.True(P41RpcHasExactMods(scanMethod, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("TerunServiceScanResult", scanMethod.ReturnType.ToString());
            Assert.Single(scanMethod.ParameterList.Parameters);
            Assert.Equal("bool", scanMethod.ParameterList.Parameters[0].Type?.ToString());

            Assert.Contains(
                serviceValidator.DescendantNodes().OfType<LocalDeclarationStatementSyntax>(),
                ld => ld.Declaration.Variables.Any(v => v.Identifier.ValueText == "duplicateNames"
                    && (v.Initializer?.Value.ToString().Contains("HashSet<string>", StringComparison.Ordinal) ?? false)));
            var logErrorCall = serviceValidator.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "Debug.LogError"
                    && inv.ArgumentList.Arguments.Any(a => a.ToString().Contains("TERUNSERVICE005", StringComparison.Ordinal)));
            var logErrorText = logErrorCall.ArgumentList.Arguments[0].ToString();
            Assert.Contains("duplicate service name", logErrorText, StringComparison.Ordinal);
            Assert.Contains("skipping duplicate generated service wrappers", logErrorText, StringComparison.Ordinal);
            Assert.Contains(
                serviceValidator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString().EndsWith(".Where", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a => a.ToString().Contains("!duplicateNames.Contains(", StringComparison.Ordinal)));

            var codeGenerator = P41RpcParse(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            Assert.Contains(
                codeGenerator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TerunServiceSourceEmitter.GeneratedSourceName");

            var reconciler = P41RpcParse(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGeneratedSourceReconciler.cs");
            var patternField = reconciler.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "GeneratedServiceSourcePattern"));
            Assert.True(P41RpcHasExactMods(patternField, SyntaxKind.PublicKeyword, SyntaxKind.ConstKeyword));
            Assert.Equal("string", patternField.Declaration.Type.ToString());
            var patternInit = patternField.Declaration.Variables
                .Single(v => v.Identifier.ValueText == "GeneratedServiceSourcePattern").Initializer?.Value as LiteralExpressionSyntax;
            Assert.NotNull(patternInit);
            Assert.Equal("*_TerunService.g.cs", patternInit.Token.ValueText);
            Assert.Contains(
                reconciler.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Directory.GetFiles"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[1].ToString() == "GeneratedServiceSourcePattern");

            foreach (var demoPath in new[]
            {
                "Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs",
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs"
            })
            {
                var demoRoot = P41RpcParse(demoPath);
                var demoClass = demoRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                    .Single(c => c.Identifier.ValueText == "FoxgloveDemoSetup");
                Assert.True(P41RpcHasExactMods(demoClass, SyntaxKind.PublicKeyword, SyntaxKind.PartialKeyword), demoPath);
                var resetPose = demoClass.Members.OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == "ResetPose");
                Assert.True(P41RpcHasExactMods(resetPose, SyntaxKind.PrivateKeyword), demoPath);
                Assert.Equal("ResetPoseResponse", resetPose.ReturnType.ToString());
                Assert.Single(resetPose.ParameterList.Parameters);
                Assert.Equal("ResetPoseRequest", resetPose.ParameterList.Parameters[0].Type?.ToString());
                Assert.Equal("request", resetPose.ParameterList.Parameters[0].Identifier.ValueText);
                Assert.Contains(
                    resetPose.AttributeLists.SelectMany(al => al.Attributes),
                    attr => attr.Name.ToString() == "TerunService");
            }
        }

        [Fact]
        public void ReflectionSchemaPreservesInterfaceCollectionShape()
        {
            AssertArray(TerunServiceSchemaReflectionBuilder.Build(
                typeof(IList<int>), TerunServiceDtoRules.RequestSide));
            AssertArray(TerunServiceSchemaReflectionBuilder.Build(
                typeof(IReadOnlyList<int>), TerunServiceDtoRules.ResponseSide));
            AssertDictionary(TerunServiceSchemaReflectionBuilder.Build(
                typeof(IDictionary<string, int>), TerunServiceDtoRules.RequestSide));
            AssertDictionary(TerunServiceSchemaReflectionBuilder.Build(
                typeof(IReadOnlyDictionary<string, int>), TerunServiceDtoRules.ResponseSide));
        }

        [Fact]
        public void RoslynSchemaPreservesInterfaceCollectionShape()
        {
            const string source = @"
namespace Probe
{
    public sealed class Dto
    {
        public System.Collections.Generic.IList<int> MutableList;
        public System.Collections.Generic.IReadOnlyList<int> ReadOnlyList;
        public System.Collections.Generic.IDictionary<string, int> MutableMap;
        public System.Collections.Generic.IReadOnlyDictionary<string, int> ReadOnlyMap;
    }
}";
            var compilation = CSharpCompilation.Create(
                "SchemaProbe",
                new[] { CSharpSyntaxTree.ParseText(source) },
                TrustedPlatformReferences());
            var dto = compilation.GetTypeByMetadataName("Probe.Dto");
            Assert.NotNull(dto);

            AssertArray(BuildRoslyn(dto, "MutableList", TerunServiceDtoRules.RequestSide));
            AssertArray(BuildRoslyn(dto, "ReadOnlyList", TerunServiceDtoRules.ResponseSide));
            AssertDictionary(BuildRoslyn(dto, "MutableMap", TerunServiceDtoRules.RequestSide));
            AssertDictionary(BuildRoslyn(dto, "ReadOnlyMap", TerunServiceDtoRules.ResponseSide));
        }

        /// <summary>
        /// Verifies Phase 164-50..53 reflection, DataLoader, smoke wait, and validation helper optimization contracts.
        /// </summary>
        [Fact]
        public void o16453ReflectionDataLoaderSmokeAndValidationContractsHold()
        {
            var svcValRoots = B1dSsParseAcrossProfiles(ServiceValidatorPath);
            var byRefMethods = B1dSsFindMethods(svcValRoots, "IsByRefLike");
            Assert.NotEmpty(byRefMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(byRefMethods, "GetProperty",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && ma.Expression is TypeOfExpressionSyntax);

            var dtoMemRoots = B1dSsParseAcrossProfiles(DtoReflectionMembersPath);
            B1dSsAssertNoNamespaceUsing(dtoMemRoots, "System.Linq");
            var serMethods = B1dSsFindMethods(dtoMemRoots, "SerializableMembers");
            var ignMethods = B1dSsFindMethods(dtoMemRoots, "IsIgnored");
            Assert.NotEmpty(serMethods);
            Assert.NotEmpty(ignMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(serMethods, "OrderBy");
            RoslynNegativeContractAssert.AssertNoInvocation(ignMethods, "Any");

            var schemaBuilderRoots = B1dSsParseAcrossProfiles(ServiceSchemaBuilderPath);
            var buildMethods = B1dSsFindMethods(schemaBuilderRoots, "Build");
            Assert.NotEmpty(buildMethods);
            foreach (var m in buildMethods)
            {
                Assert.Empty(m.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, "AssemblyQualifiedName", StringComparison.Ordinal)));
            }

            var loaderRoots = B1dSsParseAcrossProfiles(McapDataLoaderPath);
            var initMethods = B1dSsFindMethods(loaderRoots, "Initialize");
            var backfillMethods = B1dSsFindMethods(loaderRoots, "GetBackfill");
            var decIterMethods = B1dSsFindMethods(loaderRoots, "CreateDecodedIterator");
            Assert.NotEmpty(initMethods);
            Assert.NotEmpty(backfillMethods);
            Assert.NotEmpty(decIterMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(initMethods, "BuildChannelMap");
            RoslynNegativeContractAssert.AssertNoInvocation(initMethods, "BuildQueryMaps");
            Assert.Empty(B1dSsFindMethods(loaderRoots, "BuildChannelMap"));
            Assert.Empty(B1dSsFindMethods(loaderRoots, "BuildQueryMaps"));
            foreach (var m in backfillMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.CoalesceExpression)
                                && b.Right is ObjectCreationExpressionSyntax o
                                && string.Equals(o.Type.ToString(), "McapDataLoaderBackfillQuery", StringComparison.Ordinal)));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(decIterMethods, "CreateDecodeRegistry",
                call => call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "options", StringComparison.Ordinal));

            var selRoots = B1dSsParseAcrossProfiles(R2fuSelectionPath);
            RoslynNegativeContractAssert.AssertNoInvocation(selRoots, "Matches",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Regex", StringComparison.Ordinal));

            var pyReport = PythonAstProbeHelpers.B1dRunPythonReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + PythonAstProbeHelpers.B1dBuildPythonFacadeAstHelpers()
                + "p127 = [root / 'Scripts/smoke/ros2/phase127_r2fu_real_project_acceptance.py']\n"
                + "fn_wait = find_unique_func(p127, 'wait_for_subscription')\n"
                + "fn_echo = find_unique_func(p127, 'echo_unity_tick')\n"
                + "def has_sleep2(fn):\n"
                + "    return any(isinstance(n, ast.Call) and qname(n.func) == 'time.sleep' and len(n.args) == 1 and isinstance(n.args[0], ast.Constant) and n.args[0].value in (2, 2.0) for n in ast.walk(fn))\n"
                + "adapter_files = resolve_facade_files(root / 'Scripts/ros2forunity/windows/humble/validate_ros2forunity_package.py')\n"
                + "fn_text = find_unique_func(adapter_files, 'check_text_boundaries', require_exported_in_all=True)\n"
                + "no_combined = not any(isinstance(n, ast.Assign) and any(isinstance(t, ast.Name) and t.id == 'combined' for t in n.targets) for n in ast.walk(fn_text))\n"
                + "no_manifest_read = not any(isinstance(n, ast.Call) and qname(n.func) == 'MANIFEST.read_text' for n in ast.walk(fn_text))\n"
                + "print(json.dumps({\n"
                + "    'wait_clean': not has_sleep2(fn_wait),\n"
                + "    'echo_clean': not has_sleep2(fn_echo),\n"
                + "    'text_clean': no_combined and no_manifest_read,\n"
                + "}))\n");
            Assert.Contains("\"wait_clean\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"echo_clean\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"text_clean\": true", pyReport, StringComparison.Ordinal);

            var smokeRoots = B1dSsParseAcrossProfiles(Phase127SmokePath);
            var ensureExecMethods = B1dSsFindMethods(smokeRoots, "EnsureExecutorStarted");
            Assert.NotEmpty(ensureExecMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(ensureExecMethods, "GetMethod",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && ma.Expression is TypeOfExpressionSyntax toe
                        && string.Equals(toe.Type.ToString(), "ROS2UnityComponent", StringComparison.Ordinal));
        }

        private static readonly string P41RpcRepoRoot = P41RpcFindRepoRoot();

        private static CompilationUnitSyntax P41RpcParse(string relativePath)
        {
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(P41RpcPath(relativePath)));
            Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
            return tree.GetCompilationUnitRoot();
        }

        private static MethodDeclarationSyntax P41RpcSingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name);

        private static bool P41RpcHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
            => member.Modifiers.Select(m => m.Kind()).OrderBy(k => k)
                .SequenceEqual(expected.OrderBy(k => k));

        private static string P41RpcPath(string relativePath)
            => Path.Combine(P41RpcRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string P41RpcFindRepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir.FullName;
            }

            throw new DirectoryNotFoundException("Could not locate repository root.");
        }

        private static TerunServiceSchemaModel BuildRoslyn(
            INamedTypeSymbol dto,
            string fieldName,
            string side)
        {
            var field = dto.GetMembers(fieldName).OfType<IFieldSymbol>().Single();
            return TerunServiceRoslynSchemaBuilder.Build(field.Type, side, 0);
        }

        private static void AssertArray(TerunServiceSchemaModel model)
        {
            Assert.Equal("array", model.JsonType);
            Assert.NotNull(model.Element);
            Assert.Equal("integer", model.Element.JsonType);
        }

        private static void AssertDictionary(TerunServiceSchemaModel model)
        {
            Assert.Equal("object", model.JsonType);
            Assert.NotNull(model.AdditionalProperties);
            Assert.Equal("integer", model.AdditionalProperties.JsonType);
        }

        private static IEnumerable<MetadataReference> TrustedPlatformReferences()
        {
            var trusted = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
            Assert.False(string.IsNullOrEmpty(trusted));
            return trusted.Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path));
        }

        private const string ServiceValidatorPath = "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunServiceValidator.cs";

        private const string DtoReflectionMembersPath = "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunServiceDtoValidation/TerunServiceDtoReflectionMembers.cs";

        private const string ServiceSchemaBuilderPath = "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunServiceSchema/TerunServiceSchemaReflectionBuilder.cs";

        private const string McapDataLoaderPath = "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs";

        private const string R2fuSelectionPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs";

        private const string Phase127SmokePath = "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs";

        private static void B1dSsAssertNoNamespaceUsing(IEnumerable<CompilationUnitSyntax> roots, string ns)
        {
            foreach (var root in roots)
            {
                Assert.Empty(root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                    .Where(u => u.Alias == null && string.Equals(u.Name?.ToString(), ns, StringComparison.Ordinal)));
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1dSsParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var files = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var decomposedDir = Path.Combine(Path.GetDirectoryName(fullPath), "Decomposed", Path.GetFileNameWithoutExtension(fullPath));
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }

            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static MethodDeclarationSyntax[] B1dSsFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }
    }
}
