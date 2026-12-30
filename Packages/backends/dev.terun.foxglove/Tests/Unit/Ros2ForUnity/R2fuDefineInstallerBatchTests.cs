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
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class R2fuDefineInstallerBatchTests
    {
        [Fact]
        public void ReconcileCompileSymbolForBatchLogsErrorAndExitsNonZeroOnFailure()
        {
            var probeType = CompileBatchReconciler();
            var reset = probeType.GetMethod("Reset", BindingFlags.Public | BindingFlags.Static);
            var invoke = probeType.GetMethod("Invoke", BindingFlags.Public | BindingFlags.Static);
            var exitCodesProp = probeType.GetProperty("ExitCodes", BindingFlags.Public | BindingFlags.Static);
            var errorsProp = probeType.GetProperty("Errors", BindingFlags.Public | BindingFlags.Static);

            reset.Invoke(null, new object[] { false, false });
            var ex = Assert.Throws<TargetInvocationException>(() => invoke.Invoke(null, Array.Empty<object>()));
            Assert.IsType<InvalidOperationException>(ex.InnerException);
            Assert.Empty((List<int>)exitCodesProp.GetValue(null));

            reset.Invoke(null, new object[] { true, true });
            invoke.Invoke(null, Array.Empty<object>());
            Assert.Equal(new[] { 1 }, (List<int>)exitCodesProp.GetValue(null));
            var error = Assert.Single((List<string>)errorsProp.GetValue(null));
            Assert.Contains("batch reconciliation", error, StringComparison.Ordinal);
            Assert.Contains("simulated reconcile failure", error, StringComparison.Ordinal);

            reset.Invoke(null, new object[] { true, false });
            invoke.Invoke(null, Array.Empty<object>());
            Assert.Equal(new[] { 0 }, (List<int>)exitCodesProp.GetValue(null));
            Assert.Empty((List<string>)errorsProp.GetValue(null));
        }

        private static Type CompileBatchReconciler()
        {
            var repoRoot = FindRepoRoot();
            var path = Path.Combine(
                repoRoot,
                "Packages", "ros2", "dev.terun.ros2.native", "Editor", "Ros2ForUnityRuntimeDefineInstaller.cs");
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR");
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path), options);
            Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
            var root = tree.GetCompilationUnitRoot();
            var batchMethod = SingleMethod(root, "ReconcileCompileSymbolForBatch");
            var formatMethod = SingleMethod(root, "FormatFailureMessage");
            var source = @"
                using System;
                using System.Collections.Generic;
                public static class Application { public static bool isBatchMode; }
                public static class AssetDatabase { public static void SaveAssets() { } }
                public static class EditorApplication
                {
                    public static readonly List<int> ExitCodes = new List<int>();
                    public static void Exit(int code) => ExitCodes.Add(code);
                }
                public static class Debug
                {
                    public static readonly List<string> Errors = new List<string>();
                    public static void LogError(string message) => Errors.Add(message);
                }
                public static class Ros2ForUnityRuntimeSelection
                {
                    public const string BaseCompileSymbol = ""UNITY2FOXGLOVE_ROS2_FOR_UNITY"";
                }
                public static class DefineInstallerBatchProbe
                {
                    private static bool _throwOnReconcile;
                    public static List<int> ExitCodes => EditorApplication.ExitCodes;
                    public static List<string> Errors => Debug.Errors;
                    public static void Reset(bool batchMode, bool throwOnReconcile)
                    {
                        Application.isBatchMode = batchMode;
                        _throwOnReconcile = throwOnReconcile;
                        EditorApplication.ExitCodes.Clear();
                        Debug.Errors.Clear();
                    }
                    public static void Invoke() => ReconcileCompileSymbolForBatch();
                    private static void ReconcileCompileSymbol()
                    {
                        if (_throwOnReconcile)
                            throw new InvalidOperationException(""simulated reconcile failure"");
                    }"
                + batchMethod.ToFullString()
                + formatMethod.ToFullString()
                + "}";
            var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator);
            var compilation = CSharpCompilation.Create(
                "DefineInstallerBatchProbe",
                new[] { CSharpSyntaxTree.ParseText(source) },
                platform.Select(p => MetadataReference.CreateFromFile(p)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emitted = compilation.Emit(image);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            return Assembly.Load(image.ToArray()).GetType("DefineInstallerBatchProbe", throwOnError: true);
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name);

        private static string FindRepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir.FullName;
            }

            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
