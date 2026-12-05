// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 161 validation for the R2FU Jazzy Win64 runtime refresh.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static partial class R2fuJazzyRuntimeRefreshValidation
    {
        private static string ReadLifecycleSource(string path)
        {
            if (!NativeBridgeLifecycleSourceCache.TryGetValue(path, out var source))
            {
                source = File.ReadAllText(path);
                NativeBridgeLifecycleSourceCache[path] = source;
            }

            return source;
        }

        private static bool BridgeUpdatePrewarmsRos2FromGuardedPlayMode(string source)
        {
            var options = Microsoft.CodeAnalysis.CSharp.CSharpParseOptions.Default
                .WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN");
            var syntax = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(source, options).GetRoot();
            var update = syntax.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Update" && m.ParameterList.Parameters.Count == 0);
            var bridge = (Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax)update.Parent;
            var rechecksWarmRuntime = bridge.Identifier.ValueText == "Ros2ForUnityImuNativeBridge";
            var scanGate = File.ReadAllText(RepoPath(AdapterPackage + "/Runtime/Ros2ForUnityNativeScanGate.cs"));
            var probe = @"using Unity2Foxglove.Ros2ForUnity.Native;
public sealed class NativeBridgePrewarmProbe
{
    private bool IsShuttingDown, _ros2RuntimeWasReady, healthy;
    private double _nextScanAt;
    private string calls = """";
    private sealed class OutputPolicy { public bool Enabled; }
    private readonly OutputPolicy Ros2NativeOutputPolicy = new OutputPolicy();
    private sealed class Clock { public double unscaledTimeAsDouble; }
    private readonly Clock Time = new Clock();
    private void ClearBindings() => calls += ""clear "";
    private void RefreshBindings() => calls += ""refresh "";
    private bool EnsureRos2UnityReady()
    {
        calls += ""ensure "";
        return _ros2RuntimeWasReady = healthy;
    }
    public static string Run(bool shutdown, bool enabled, bool ready, bool health, bool scanDue, double[] times)
    {
        var instance = new NativeBridgePrewarmProbe { IsShuttingDown = shutdown, _ros2RuntimeWasReady = ready,
            healthy = health, _nextScanAt = scanDue ? 0 : 2 };
        instance.Ros2NativeOutputPolicy.Enabled = enabled;
        var traces = new string[times.Length];
        for (int i = 0; i < times.Length; i++)
        {
            instance.Time.unscaledTimeAsDouble = times[i];
            instance.calls = """";
            instance.Update();
            traces[i] = instance.calls.TrimEnd();
        }
        return string.Join(""|"", traces);
    }
    private void Update() " + update.Body.ToFullString() + "}";

            var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("NativeBridgePrewarmProbe",
                new[] { Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(probe, options),
                        Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(scanGate, options) },
                new[] { Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
                new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emit = compilation.Emit(image);
            if (!emit.Success)
                throw new InvalidOperationException(string.Join(Environment.NewLine, emit.Diagnostics));
            var probeType = System.Reflection.Assembly.Load(image.ToArray()).GetType("NativeBridgePrewarmProbe", true);
            var run = (Func<bool, bool, bool, bool, bool, double[], string>)probeType.GetMethod("Run")
                .CreateDelegate(typeof(Func<bool, bool, bool, bool, bool, double[], string>));
            var once = new[] { 1.0 };
            var warmScan = rechecksWarmRuntime ? "ensure refresh" : "refresh";
            return run(true, true, false, true, true, once) == "clear"
                && run(true, true, true, true, true, once) == "clear"
                && run(true, true, true, true, false, once) == "clear"
                && run(false, false, false, true, true, once) == "clear"
                && run(false, false, true, true, true, once) == "clear"
                && run(false, false, true, true, false, once) == "clear"
                && run(false, true, false, false, true, once) == "ensure"
                && run(false, true, false, true, false, once) == "ensure"
                && run(false, true, false, true, true, once) == "ensure refresh"
                && run(false, true, true, false, false, once) == ""
                && run(false, true, true, false, true, once) == (rechecksWarmRuntime ? "ensure" : "refresh")
                && run(false, true, true, true, true, new[] { 1.0, 1.25, 1.5 }) == warmScan + "||" + warmScan;
        }

        private static bool BridgeCallbackGetterUsesReadyRuntimeOnly(string source)
        {
            var body = MethodBody(source, "private bool TryGetRos2Unity(out ROS2UnityComponent ros2Unity)");
            var shutdownGate = body.IndexOf("if (IsShuttingDown)", StringComparison.Ordinal);
            var readyGate = body.IndexOf("if (!_ros2RuntimeWasReady)", StringComparison.Ordinal);
            var existing = body.IndexOf("TryGetExistingRos2Unity", StringComparison.Ordinal);
            return shutdownGate >= 0
                   && readyGate > shutdownGate
                   && existing > readyGate
                   && !body.Contains("EnsureRos2UnityReady()", StringComparison.Ordinal);
        }

        private static string MethodBody(string source, string signature)
        {
            var start = source.IndexOf(signature, StringComparison.Ordinal);
            if (start < 0)
                return string.Empty;

            var bodyStart = source.IndexOf('{', start);
            if (bodyStart < 0)
                return string.Empty;

            var depth = 0;
            var bodyEnd = -1;
            for (var i = bodyStart; i < source.Length; i++)
            {
                var current = source[i];
                if (current == '/' && i + 1 < source.Length && source[i + 1] == '/')
                {
                    i = SkipLineComment(source, i + 2);
                    continue;
                }

                if (current == '/' && i + 1 < source.Length && source[i + 1] == '*')
                {
                    i = SkipBlockComment(source, i + 2);
                    continue;
                }

                if (current == '\'')
                {
                    i = SkipCharLiteral(source, i + 1);
                    continue;
                }

                if (current == '"')
                {
                    i = SkipRegularString(source, i + 1);
                    continue;
                }

                if ((current == '@' || current == '$') && i + 1 < source.Length)
                {
                    var next = source[i + 1];
                    if (current == '@' && next == '"')
                    {
                        i = SkipVerbatimString(source, i + 2);
                        continue;
                    }

                    if (current == '$' && next == '"')
                    {
                        i = SkipRegularString(source, i + 2);
                        continue;
                    }

                    if (i + 2 < source.Length
                        && ((current == '$' && next == '@') || (current == '@' && next == '$'))
                        && source[i + 2] == '"')
                    {
                        i = SkipVerbatimString(source, i + 3);
                        continue;
                    }
                }

                if (current == '{')
                    depth++;
                else if (current == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        bodyEnd = i;
                        break;
                    }
                }
            }

            if (bodyEnd <= bodyStart)
                return string.Empty;

            return source.Substring(bodyStart, bodyEnd - bodyStart + 1);
        }

        private static int SkipLineComment(string source, int start)
        {
            for (var i = start; i < source.Length; i++)
            {
                if (source[i] == '\n')
                    return i;
            }

            return source.Length - 1;
        }

        private static int SkipBlockComment(string source, int start)
        {
            for (var i = start; i + 1 < source.Length; i++)
            {
                if (source[i] == '*' && source[i + 1] == '/')
                    return i + 1;
            }

            return source.Length - 1;
        }

        private static int SkipCharLiteral(string source, int start)
        {
            var escaped = false;
            for (var i = start; i < source.Length; i++)
            {
                if (escaped)
                {
                    escaped = false;
                    continue;
                }

                if (source[i] == '\\')
                {
                    escaped = true;
                    continue;
                }

                if (source[i] == '\'')
                    return i;
            }

            return source.Length - 1;
        }

        private static int SkipRegularString(string source, int start)
        {
            var escaped = false;
            for (var i = start; i < source.Length; i++)
            {
                if (escaped)
                {
                    escaped = false;
                    continue;
                }

                if (source[i] == '\\')
                {
                    escaped = true;
                    continue;
                }

                if (source[i] == '"')
                    return i;
            }

            return source.Length - 1;
        }

        private static int SkipVerbatimString(string source, int start)
        {
            for (var i = start; i < source.Length; i++)
            {
                if (source[i] != '"')
                    continue;

                if (i + 1 < source.Length && source[i + 1] == '"')
                {
                    i++;
                    continue;
                }

                return i;
            }

            return source.Length - 1;
        }

        private static bool NativeDllExists(string fileName)
            => File.Exists(RepoPath(RuntimePackage + "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/" + fileName));

        private static bool RepoFileExists(string relativePath)
            => File.Exists(RepoPath(relativePath));

        private static string ReadRepoText(string relativePath)
        {
            var path = RepoPath(relativePath);
            Check(File.Exists(path), $"161-file: {relativePath} exists");
            if (FileTextCache.TryGetValue(path, out var cached))
                return cached;

            var text = path.EndsWith(".py", StringComparison.OrdinalIgnoreCase)
                ? PhaseValidationSourceHelpers.ReadSplitPythonSourcePath(path)
                : PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
            FileTextCache[path] = text;
            return text;
        }

        private static string RepoPath(string relativePath)
            => Path.Combine(Phase16Validation.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string[] RuntimePackageKeys(string json)
        {
            const string runtimePackagePrefix = "dev.unity2foxglove.ros2forunity.runtime.";
            var dependencies = JObject.Parse(json ?? string.Empty)["dependencies"] as JObject;
            return dependencies?.Properties()
                .Select(property => property.Name)
                .Where(name => name.StartsWith(runtimePackagePrefix, StringComparison.Ordinal))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray()
                ?? Array.Empty<string>();
        }

        private static string RuntimeId(string runtimeManifest)
        {
            var match = Regex.Match(
                runtimeManifest ?? string.Empty,
                "\"runtimeId\"\\s*:\\s*\"([^\"]+)\"",
                RegexOptions.CultureInvariant);
            return match.Success ? match.Groups[1].Value : string.Empty;
        }

        private static string ExpectedRuntimeId(string runtimePackage)
        {
            const string prefix = "dev.unity2foxglove.ros2forunity.runtime.";
            var suffix = runtimePackage.StartsWith(prefix, StringComparison.Ordinal)
                ? runtimePackage.Substring(prefix.Length)
                : runtimePackage;
            return "r2fu-" + suffix.Replace('.', '-');
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
            {
                Failures.Add(message);
                Console.WriteLine("[FAIL] " + message);
                return;
            }

            _passed++;
            Console.WriteLine("[PASS] " + message);
        }

        private static void ThrowIfFailures()
        {
            if (Failures.Count == 0)
                return;

            throw new Exception(
                "[FAIL] Phase 161 validation failed " + Failures.Count + " check(s): "
                + string.Join("; ", Failures));
        }
    }
}
