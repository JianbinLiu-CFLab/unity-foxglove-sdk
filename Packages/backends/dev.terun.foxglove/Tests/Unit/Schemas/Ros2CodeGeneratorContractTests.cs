// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Schemas
// Purpose: Python AST contracts for the ROS2 message schema catalog and CDR serializer generators.

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    public sealed class Ros2CodeGeneratorContractTests
    {
        [Fact]
        public void Ros2MsgSchemaCatalogGeneratorTemplatesHold()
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
            RunPythonProbe(msgCatProbe, "generate_ros2_msg_schema_catalog.py AST contract");
        }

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
            RunPythonProbe(cdrProbe, "generate_ros2_cdr_serializers and schema_tests AST contract");
        }

        private static void RunPythonProbe(string script, string label)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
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
            Assert.NotNull(proc);
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            Assert.True(proc.ExitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"{label} failed (exit={proc.ExitCode}): stdout={stdout} stderr={stderr}");
        }
    }
}
