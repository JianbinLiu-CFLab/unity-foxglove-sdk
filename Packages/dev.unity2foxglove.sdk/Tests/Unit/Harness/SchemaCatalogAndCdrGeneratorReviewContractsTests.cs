// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Python AST, Roslyn AST, and project wiring contracts for ROS2 schema catalog, evidence settings, and CDR generator regression coverage.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies Python AST and Roslyn AST structural contracts for the ROS2 message schema catalog
    /// generator, schema evidence settings, protobuf registry boundary, and ROS2 CDR serializer generator.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class SchemaCatalogAndCdrGeneratorReviewContractsTests
    {
        /// <summary>
        /// Verifies ROS2 message catalog generator templates, FoxRun schema guard policy-scoped blocking,
        /// ProtobufSchemaRegistry namespace/abstraction boundary, schema evidence settings save/validation,
        /// and runtime test project wiring.
        /// </summary>
        [Fact]
        public void SchemaCatalogIdentityAndEvidenceSettingsContractsHold()
        {
            const string msgCatProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])
tree = ast.parse((repo / 'Scripts/schema/generate_ros2_msg_schema_catalog.py').read_text(encoding='utf-8'))
strs = [n.value for n in ast.walk(tree) if isinstance(n, ast.Constant) and isinstance(n.value, str)]
joined = '\n'.join(strs)
for needle in [
    'Ros2StandardMsgSchemaCatalog.TryGet(schemaName, out entry)',
    'throw new ArgumentNullException(nameof(registry));',
    'Ros2StandardMsgSchemaCatalog.RegisterSchemas(registry);',
]:
    assert needle in joined, f'Missing template literal: {needle}'
print('OK')
";
            P48SchAssertPythonProbe(msgCatProbe, "generate_ros2_msg_schema_catalog.py AST contract");

            var guard = P48SchParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunSchemaMcapMetadata.cs");
            var evalMode = guard.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Evaluate" && m.ParameterList.Parameters.Count == 3);
            Assert.Contains(evalMode.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "isBlocking"
                     && v.Initializer?.Value.ToString() == "decision == FoxRunCompatibilityDecision.Block");

            var protoReg = P48SchParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Registry/ProtobufSchemaRegistry.cs");
            Assert.Contains(protoReg.DescendantNodes().OfType<NamespaceDeclarationSyntax>(),
                ns => ns.Name.ToString() == "Foxglove.Schemas");
            var protoRegCls = protoReg.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "ProtobufSchemaRegistry");
            Assert.Contains(protoRegCls.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "ISchemaRegistry");

            var evidenceSettings = P48SchParseSingle(
                "Packages/dev.unity2foxglove.sdk/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidenceSettings.cs");
            var drawSettings = evidenceSettings.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "DrawSettings");
            Assert.Contains(drawSettings.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "previousMode"
                     && v.Initializer?.Value.ToString() == "DefaultIdentityMode");
            Assert.Contains(drawSettings.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression)
                     && b.Left.ToString() == "mode"
                     && b.Right.ToString() == "previousMode");
            Assert.Contains(drawSettings.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "shouldSave" && a.Right.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Contains(drawSettings.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TryNormalizeAssetsRootCached"
                       && inv.ArgumentList.Arguments.Count == 3);
            Assert.Contains(drawSettings.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorGUILayout.HelpBox"
                       && inv.ArgumentList.Arguments.Count == 2
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "error"
                       && inv.ArgumentList.Arguments[1].Expression.ToString() == "MessageType.Error");
            Assert.Contains(evidenceSettings.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryNormalizeAssetsRootCached"
                     && m.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && m.Modifiers.Any(SyntaxKind.StaticKeyword)
                     && m.ReturnType.ToString() == "bool");

            var rtCsproj = XDocument.Load(P48SchResolveFile(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compileIncludes = rtCsproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => e.Attribute("Include")?.Value?.Replace('\\', '/'))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Phase163_12Validation.cs", compileIncludes);
        }

        /// <summary>
        /// Verifies the decomposed ROS2 CDR generator Python modules emit 16-bit/float32 primitives,
        /// repeated Vector3/Quaternion helpers, null-rejecting Quaternion writers, and positive fixed
        /// sample-length checks, and that schema_tests.py defines their regression test functions.
        /// </summary>
        [Fact]
        public void Ros2CdrGeneratorPrimitivesAndRegressionContractsHold()
        {
            const string cdrProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])
gen_dir = repo / 'Scripts/schema/generate_ros2_cdr_serializers'
strs = []
for p in sorted(gen_dir.glob('*.py')):
    tree = ast.parse(p.read_text(encoding='utf-8'))
    for n in ast.walk(tree):
        if isinstance(n, ast.Constant) and isinstance(n.value, str):
            strs.append(n.value)
joined = '\n'.join(strs)
for needle in [
    'int16',
    'writer.WriteInt16((short)',
    'reader.ReadInt16()',
    'writer.WriteFloat32',
    'WriteProtoVector3(writer, item);',
    'WriteProtoQuaternion(writer, item);',
    'ReadProtoQuaternion(reader)',
    'if (value == null)',
    'Fixed float64 sample field must declare a positive length',
]:
    assert needle in joined, f'Missing CDR generator literal: {needle}'

reg_tree = ast.parse((repo / 'Scripts/schema/regression_checks/test_schema_tooling/schema_tests.py').read_text(encoding='utf-8'))
funcs = {n.name for n in ast.walk(reg_tree) if isinstance(n, ast.FunctionDef)}
for fn in [
    'test_cdr_generator_supports_future_geometry_sequences',
    'test_cdr_generator_supports_future_scalar_primitives',
    'test_cdr_generator_rejects_zero_length_fixed_samples',
]:
    assert fn in funcs, f'Missing regression test function: {fn}'
print('OK')
";
            P48SchAssertPythonProbe(cdrProbe, "generate_ros2_cdr_serializers and schema_tests AST contract");

            var rtCsproj = XDocument.Load(P48SchResolveFile(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compileIncludes = rtCsproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => e.Attribute("Include")?.Value?.Replace('\\', '/'))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Phase163_19Validation.cs", compileIncludes);
        }

        private static CompilationUnitSyntax P48SchParseSingle(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P48SchResolveFile(relativePath))).GetCompilationUnitRoot();

        private static void P48SchAssertPythonProbe(string script, string label)
        {
            var repoRoot = Path.GetDirectoryName(P48SchResolveFile("README.md"));
            var python = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "python" : "python3";
            var psi = new ProcessStartInfo(python)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);
            using var proc = Process.Start(psi);
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            Assert.True(proc.ExitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"{label} failed (exit={proc.ExitCode}): stdout={stdout} stderr={stderr}");
        }

        private static string P48SchResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }
    }
}
