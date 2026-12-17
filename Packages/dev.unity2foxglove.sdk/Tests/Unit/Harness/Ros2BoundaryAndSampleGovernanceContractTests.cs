// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Structural and behavioral boundary tests for ROS2 isolation, Bridge samples/docs, and R2FU validator flags.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class Ros2BoundaryAndSampleGovernanceContractTests
    {
        private static readonly HashSet<string> NonCSharpTextExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".asmdef", ".json", ".md", ".txt", ".yml", ".yaml", ".xml", ".props", ".csproj", ".uxml", ".uss"
        };

        [Fact]
        public void CoreSdkNonCSharpAssetsHaveNoHardR2fuDependency()
        {
            var sdkRoot = Path.Combine(TestSources.RepoRoot, "Packages/dev.unity2foxglove.sdk");
            var scanTargets = new[]
            {
                Path.Combine(sdkRoot, "Runtime"),
                Path.Combine(sdkRoot, "Editor"),
                Path.Combine(sdkRoot, "Samples~"),
                Path.Combine(sdkRoot, "package.json")
            };
            var forbidden = new Regex(
                @"(?:using\s+ROS2;|namespace\s+ROS2\b|\bROS2UnityComponent\b|\bROS2Node\b|\bstd_msgs\.msg\b|\bRos2ForUnity\b)",
                RegexOptions.CultureInvariant);

            var files = new List<string>();
            foreach (var target in scanTargets)
            {
                if (File.Exists(target))
                    files.Add(target);
                else if (Directory.Exists(target))
                    files.AddRange(Directory.GetFiles(target, "*.*", SearchOption.AllDirectories)
                        .Where(path => NonCSharpTextExtensions.Contains(Path.GetExtension(path))));
            }

            Assert.NotEmpty(files);
            foreach (var file in files)
            {
                var match = forbidden.Match(File.ReadAllText(file));
                Assert.False(match.Success,
                    $"Unexpected hard R2FU reference '{match.Value}' in {Path.GetRelativePath(TestSources.RepoRoot, file)}");
            }
        }

        [Fact]
        public void OptionalRos2RuntimeIsolatesUnityAndUpstreamRos2References()
        {
            var optionalRuntime = Path.Combine(TestSources.RepoRoot,
                "Packages/dev.unity2foxglove.ros2forunity/Runtime");
            var nativePrefix = Path.Combine(optionalRuntime, "Native") + Path.DirectorySeparatorChar;
            var forbiddenIdentifiers = new HashSet<string>(StringComparer.Ordinal)
            {
                "GameObject", "ROS2", "ROS2UnityComponent", "ROS2Node", "std_msgs", "ros2cs"
            };
            var csFiles = Directory.GetFiles(optionalRuntime, "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.StartsWith(nativePrefix, StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            Assert.NotEmpty(csFiles);

            var emptySymbols = CSharpParseOptions.Default.WithPreprocessorSymbols(Array.Empty<string>());
            var unitySymbols = CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_5_3_OR_NEWER");

            foreach (var file in csFiles)
            {
                var rel = Path.GetRelativePath(TestSources.RepoRoot, file).Replace('\\', '/');
                var text = File.ReadAllText(file);
                var withoutUnity = CSharpSyntaxTree.ParseText(text, emptySymbols, file).GetRoot();
                var withUnity = CSharpSyntaxTree.ParseText(text, unitySymbols, file).GetRoot();

                foreach (var root in new[] { withoutUnity, withUnity })
                {
                    Assert.DoesNotContain(root.DescendantTokens(),
                        token => forbiddenIdentifiers.Contains(token.ValueText));
                }

                // UnityEngine is forbidden everywhere outside Runtime/Native, except FoxRunRos2Qos.cs
                // where it must be strictly guarded behind #if UNITY_5_3_OR_NEWER.
                Assert.DoesNotContain(withoutUnity.DescendantTokens(),
                    token => token.ValueText == "UnityEngine");

                if (string.Equals(rel, "Packages/dev.unity2foxglove.ros2forunity/Runtime/FoxRunRos2Qos.cs", StringComparison.Ordinal))
                {
                    var directives = withUnity.DescendantTrivia()
                        .Where(t => t.IsKind(SyntaxKind.IfDirectiveTrivia))
                        .Select(t => t.GetStructure())
                        .OfType<IfDirectiveTriviaSyntax>()
                        .ToArray();
                    Assert.Contains(directives, directive =>
                        SyntaxFactory.AreEquivalent(directive.Condition, SyntaxFactory.ParseExpression("UNITY_5_3_OR_NEWER")));
                }
                else
                {
                    Assert.DoesNotContain(withUnity.DescendantTokens(),
                        token => token.ValueText == "UnityEngine");
                }
            }

            var jsonFiles = Directory.GetFiles(optionalRuntime, "*.asmdef", SearchOption.AllDirectories)
                .Where(path => !path.StartsWith(nativePrefix, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            foreach (var jsonFile in jsonFiles)
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(jsonFile));
                if (doc.RootElement.TryGetProperty("references", out var refs) && refs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in refs.EnumerateArray())
                    {
                        var val = item.GetString() ?? string.Empty;
                        Assert.DoesNotMatch(@"(?:UnityEngine|\bROS2\b|ros2cs)", val);
                    }
                }
            }
        }

        [Fact]
        public void BridgeSampleScriptsDoNotLaunchExternalTools()
        {
            var sampleDir = Path.Combine(TestSources.RepoRoot,
                "Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample");
            var scripts = Directory.GetFiles(sampleDir, "*.cs", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            Assert.NotEmpty(scripts);

            var forbiddenCommandPattern = new Regex(
                @"(?:ros2\s+launch|ros2\s+run|colcon\s+build|cmd\.exe|powershell\.exe)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var parseOptions = CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_5_3_OR_NEWER", "UNITY_EDITOR");

            foreach (var script in scripts)
            {
                var root = CSharpSyntaxTree.ParseText(File.ReadAllText(script), parseOptions, script).GetRoot();
                Assert.DoesNotContain(root.DescendantNodes().OfType<IdentifierNameSyntax>(),
                    id => id.Identifier.ValueText is "Process" or "ProcessStartInfo");
                foreach (var literal in root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                             .Where(node => node.IsKind(SyntaxKind.StringLiteralExpression)))
                {
                    Assert.DoesNotMatch(forbiddenCommandPattern, literal.Token.ValueText);
                }
            }
        }

        [Fact]
        public void BridgePublicDocsDoNotClaimUnsupportedNativeVisualizationOrAutoLaunch()
        {
            var visDocs = new[]
            {
                "Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/README.md",
                "Packages/dev.unity2foxglove.ros2bridge/Documentation~/en/16_ROS2_Bridge_Sample.md"
            };
            var visTokenRegex = new Regex(@"\b(?:sensor_msgs|tf2_msgs|visualization_msgs)\b", RegexOptions.CultureInvariant);
            var deferralRegex = new Regex(@"(?:outside|defer)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            foreach (var rel in visDocs)
            {
                var text = File.ReadAllText(Path.Combine(TestSources.RepoRoot, rel));
                foreach (Match match in visTokenRegex.Matches(text))
                {
                    var windowStart = Math.Max(0, match.Index - 80);
                    var windowLength = Math.Min(text.Length - windowStart, 180);
                    var window = text.Substring(windowStart, windowLength);
                    Assert.Matches(deferralRegex, window);
                }
            }

            var publicDocs = new[]
            {
                "README.md",
                "Packages/dev.unity2foxglove.sdk/README.md",
                "Packages/dev.unity2foxglove.sdk/Documentation~/README.md",
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/03_Samples_and_Demo_Project.md",
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/13_Schema_Coverage.md",
                "Packages/dev.unity2foxglove.ros2bridge/Documentation~/en/16_ROS2_Bridge_Sample.md",
                "Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/README.md",
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/README.md"
            };
            var autoLaunchRegex = new Regex(
                @"(?:Unity\s+auto-launches|automatically\s+launches\s+the\s+sidecar)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (var rel in publicDocs)
            {
                var text = File.ReadAllText(Path.Combine(TestSources.RepoRoot, rel));
                Assert.DoesNotMatch(autoLaunchRegex, text);
            }
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("lyrical")]
        public void R2fuRuntimeValidatorsHonorFastAndReleaseGateDllHashFlags(string distro)
        {
            var scriptPath = Path.Combine(TestSources.RepoRoot,
                $"Scripts/ros2forunity/windows/{distro}/validate_r2fu_runtime_package.py");
            Assert.True(File.Exists(scriptPath), "Missing validator script: " + scriptPath);

            const string probeCode = @"
import hashlib, importlib.util, inspect, json, pathlib, sys, tempfile
script = pathlib.Path(sys.argv[1])
sys.path.insert(0, str(script.parent))
spec = importlib.util.spec_from_file_location('r2fu_validator_probe', script)
mod = importlib.util.module_from_spec(spec)
sys.modules['r2fu_validator_probe'] = mod
spec.loader.exec_module(mod)
fast_args = mod.parse_args(['--fast'])
assert fast_args.fast is True and fast_args.release_gate is False, f'fast_args={fast_args}'
skip_args = mod.parse_args(['--skip-dll-hash'])
assert skip_args.skip_dll_hash is True and skip_args.release_gate is False, f'skip_args={skip_args}'
gate_args = mod.parse_args(['--fast', '--release-gate'])
assert gate_args.fast is True and gate_args.release_gate is True, f'gate_args={gate_args}'
assert callable(mod.core_runtime_has_forbidden_tokens)
assert mod.core_runtime_has_forbidden_tokens() is False, 'core runtime has forbidden R2FU tokens'
seen = []
orig_run_checks = mod.run_checks
orig_print_results = mod.print_results
def fake_run_checks(*, release_gate=False, skip_dll_hash=False):
    seen.append((release_gate, skip_dll_hash))
    return []
mod.run_checks = fake_run_checks
mod.print_results = lambda results: None
try:
    assert mod.main(['--fast']) == 0
    assert mod.main(['--skip-dll-hash']) == 0
    assert mod.main(['--fast', '--release-gate']) == 0
    assert mod.main(['--skip-dll-hash', '--release-gate']) == 0
finally:
    mod.run_checks = orig_run_checks
    mod.print_results = orig_print_results
assert seen == [(False, True), (False, True), (True, False), (True, False)], f'seen={seen}'

# Behaviorally verify should_hash_dlls = release_gate or not skip_dll_hash on a synthetic DLL.
with tempfile.TemporaryDirectory() as tmp:
    tmp_path = pathlib.Path(tmp)
    dll_path = tmp_path / 'sample.dll'
    dll_path.write_bytes(b'synthetic-dll')
    inv_path = tmp_path / 'inventory.json'
    inv_path.write_text(json.dumps({
        'categoryCounts': {'native_library': 1},
        'files': [{'path': 'Ros2ForUnity/sample.dll', 'category': 'native_library', 'sha256': '0' * 64}]
    }), encoding='utf-8')
    orig_runtime_root = mod.RUNTIME_ROOT
    orig_inventory = mod.INVENTORY
    orig_file_sha256 = mod.file_sha256
    hash_calls = []
    def spy_sha256(p):
        hash_calls.append(str(p))
        return hashlib.sha256(pathlib.Path(p).read_bytes()).hexdigest()
    mod.RUNTIME_ROOT = tmp_path
    mod.INVENTORY = inv_path
    mod.file_sha256 = spy_sha256
    sig = inspect.signature(mod.check_inventory)
    def call_inv(res, release_gate, skip_dll_hash):
        if 'manifest' in sig.parameters:
            mod.check_inventory(res, {}, release_gate=release_gate, skip_dll_hash=skip_dll_hash)
        else:
            mod.check_inventory(res, release_gate=release_gate, skip_dll_hash=skip_dll_hash)
    try:
        fast_results = []
        call_inv(fast_results, False, True)
        fast_hash_check = [r for r in fast_results if r.name == 'runtime inventory DLL hashes match disk'][-1]
        assert len(hash_calls) == 0, f'expected 0 hash calls in fast mode, got {hash_calls}'
        assert 'skipped by fast validation' in fast_hash_check.detail, fast_hash_check.detail

        gate_results = []
        call_inv(gate_results, True, True)
        gate_hash_check = [r for r in gate_results if r.name == 'runtime inventory DLL hashes match disk'][-1]
        assert len(hash_calls) == 1, f'expected 1 hash call under release_gate, got {hash_calls}'
        assert 'Ros2ForUnity/sample.dll' in gate_hash_check.detail, gate_hash_check.detail
        assert gate_hash_check.ok is False
    finally:
        mod.RUNTIME_ROOT = orig_runtime_root
        mod.INVENTORY = orig_inventory
        mod.file_sha256 = orig_file_sha256
print('OK')
";

            var (exitCode, stdout, stderr) = RunPythonProbe(probeCode, scriptPath);
            Assert.True(exitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"Python probe failed for {distro} (exit={exitCode}): stdout={stdout} stderr={stderr}");
        }

        private static (int ExitCode, string Stdout, string Stderr) RunPythonProbe(string code, string scriptPath)
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            (int ExitCode, string Stdout, string Stderr)? lastResult = null;
            Exception lastError = null;
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        WorkingDirectory = TestSources.RepoRoot,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add(code);
                    psi.ArgumentList.Add(scriptPath);
                    using var proc = Process.Start(psi);
                    if (proc == null)
                        continue;
                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(30000))
                    {
                        try { proc.Kill(entireProcessTree: true); } catch { }
                        Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                        var timedOutStdout = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty;
                        return (-1, timedOutStdout, "Timed out waiting for " + candidate);
                    }
                    Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                    var stdout = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty;
                    var stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
                    if (proc.ExitCode == 9009)
                    {
                        lastResult = (proc.ExitCode, stdout, stderr);
                        continue;
                    }
                    return (proc.ExitCode, stdout, stderr);
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            if (lastResult.HasValue)
                return lastResult.Value;
            throw new InvalidOperationException("Could not launch python3/python for validator contract probe.", lastError);
        }
    }
}
