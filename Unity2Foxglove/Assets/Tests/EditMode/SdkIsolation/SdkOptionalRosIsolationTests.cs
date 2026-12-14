using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using ScriptAssembly = UnityEditor.Compilation.Assembly;

namespace Unity2Foxglove.Tests.EditMode
{
    [Category("DirectoryValidationMigration")]
    public sealed class SdkOptionalRosIsolationTests
    {
        private const string PackagePath = "Packages/dev.unity2foxglove.sdk/";
        private const string ReservedNamespace = "internal sealed class ROS2 { }";

        [Test]
        public void SdkRuntimeCompilesWithoutOptionalRosAssemblies()
        {
            var assemblies = CompilationPipeline.GetAssemblies(AssembliesType.Editor)
                .Where(assembly => assembly.name.StartsWith("Unity.FoxgloveSDK", StringComparison.Ordinal)
                    && assembly.sourceFiles.Any(path => path.Replace('\\', '/').Contains(PackagePath + "Runtime/")))
                .ToArray();
            Assert.That(assemblies.Select(assembly => assembly.name), Is.SupersetOf(new[]
            {
                "Unity.FoxgloveSDK",
                "Unity.FoxgloveSDK.Sensors",
                "Unity.FoxgloveSDK.Proto",
                "Unity.FoxgloveSDK.Proto.Generated"
            }));

            foreach (var assembly in assemblies)
            {
                var actualReferences = System.Reflection.Assembly.Load(assembly.name).GetReferencedAssemblies();
                Assert.That(actualReferences.Where(reference => IsOptionalRosDependency(reference.Name)),
                    Is.Empty, assembly.name);

                var result = CompileWithoutRos(assembly, SdkSourcePaths(assembly), ReservedNamespace);
                Assert.That(result.ExitCode, Is.Zero, assembly.name + Environment.NewLine + result.Diagnostics);
            }
        }

        [Test]
        public void IsolationCompilerRejectsRosImportsTypesAndNamespaceOwnership()
        {
            var assembly = CompilationPipeline.GetAssemblies(AssembliesType.Editor)
                .Single(item => item.name == "Unity.FoxgloveSDK");
            var cases = new[]
            {
                ("using ROS2;", "CS0138"),
                ("using sensor_msgs.msg;", "CS0246"),
                ("using std_msgs.msg;", "CS0246"),
                ("using builtin_interfaces.msg;", "CS0246"),
                ("using tf2_msgs.msg;", "CS0246"),
                ("using geometry_msgs.msg;", "CS0246"),
                ("sealed class Probe { ROS2.ROS2UnityComponent member; }", "CS0426"),
                ("sealed class Probe { ROS2.ROS2Node member; }", "CS0426"),
                ("sealed class Probe { ROS2.IPublisher<int> member; }", "CS0426"),
                ("namespace ROS2 { }", "CS0101")
            };

            foreach (var (source, diagnostic) in cases)
            {
                var result = CompileWithoutRos(assembly, Array.Empty<string>(), source, ReservedNamespace);
                Assert.That(result.ExitCode, Is.Not.Zero, source);
                Assert.That(result.Diagnostics, Does.Contain(diagnostic), result.Diagnostics);
            }
        }

        [Test]
        public void SdkPlayerAssembliesCompileWithoutOptionalRosAssemblies()
        {
            var assemblies = CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                .Where(assembly => assembly.name.StartsWith("Unity.FoxgloveSDK", StringComparison.Ordinal)
                    && assembly.sourceFiles.Any(path => path.Replace('\\', '/').Contains(PackagePath + "Runtime/")))
                .ToArray();
            Assert.That(assemblies.Select(assembly => assembly.name), Is.SupersetOf(new[]
            {
                "Unity.FoxgloveSDK",
                "Unity.FoxgloveSDK.Sensors",
                "Unity.FoxgloveSDK.Proto",
                "Unity.FoxgloveSDK.Proto.Generated"
            }));

            foreach (var assembly in assemblies)
            {
                Assert.That(
                    assembly.allReferences
                        .Select(Path.GetFileNameWithoutExtension)
                        .Where(IsOptionalRosDependency),
                    Is.Empty,
                    assembly.name);
                var result = CompileWithoutRos(assembly, SdkSourcePaths(assembly), ReservedNamespace);
                Assert.That(result.ExitCode, Is.Zero, assembly.name + Environment.NewLine + result.Diagnostics);
            }
        }

        private static IEnumerable<string> SdkSourcePaths(ScriptAssembly assembly)
        {
            foreach (var file in assembly.sourceFiles)
            {
                var path = file.Replace('\\', '/');
                if (path.StartsWith(PackagePath, StringComparison.Ordinal))
                    yield return Path.Combine(ProjectPath, "..", path);
                else
                    yield return file;
            }
        }

        private static bool IsOptionalRosDependency(string name)
            => name.StartsWith("ros2cs", StringComparison.OrdinalIgnoreCase)
               || name.StartsWith("Unity2Foxglove.Ros2", StringComparison.OrdinalIgnoreCase)
               || name.StartsWith("Unity2Foxglove.FoxRun.Ros2", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith("_assembly", StringComparison.OrdinalIgnoreCase);

        private static string ProjectPath => Path.GetDirectoryName(Application.dataPath);

        private static (int ExitCode, string Diagnostics) CompileWithoutRos(
            ScriptAssembly assembly,
            IEnumerable<string> sources,
            params string[] probes)
        {
            var workspace = Directory.CreateDirectory(Path.GetFullPath(Path.Combine(
                ProjectPath, "..", "build", "sdk-ros-isolation", Guid.NewGuid().ToString("N")))).FullName;
            try
            {
                var args = new List<string>
                {
                    "-nologo",
                    "-target:library",
                    "-nostdlib+",
                    "-out:" + QuoteCompilerPath(Path.Combine(workspace, assembly.name + ".dll")),
                    "-define:" + string.Join(";", assembly.defines)
                };
                if (assembly.compilerOptions.AllowUnsafeCode)
                    args.Add("-unsafe+");
                foreach (var path in assembly.allReferences.Distinct())
                {
                    if (!IsOptionalRosDependency(Path.GetFileNameWithoutExtension(path)))
                        args.Add("-r:" + QuoteCompilerPath(path));
                }
                foreach (var analyzer in assembly.compilerOptions.RoslynAnalyzerDllPaths)
                    args.Add("-a:" + QuoteCompilerPath(analyzer));
                args.AddRange(sources.Select(QuoteCompilerPath));
                for (var i = 0; i < probes.Length; i++)
                {
                    var probePath = Path.Combine(workspace, "Probe" + i + ".cs");
                    File.WriteAllText(probePath, probes[i]);
                    args.Add(QuoteCompilerPath(probePath));
                }

                var response = Path.Combine(workspace, "compile.rsp");
                File.WriteAllLines(response, args);
                var editorData = EditorApplication.applicationContentsPath;
                var host = Path.DirectorySeparatorChar == '\\' ? "dotnet.exe" : "dotnet";
                var compiler = Path.Combine(editorData, "DotNetSdkRoslyn", "csc.dll");
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = Path.Combine(editorData, "NetCoreRuntime", host),
                    Arguments = QuoteCompilerPath(compiler) + " @" + QuoteCompilerPath(response),
                    WorkingDirectory = ProjectPath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                });
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(90000))
                {
                    process.Kill();
                    process.WaitForExit();
                    Assert.Fail("The Unity Roslyn compiler exceeded its 90 second test budget.");
                }
                return (process.ExitCode, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
            }
            finally
            {
                Directory.Delete(workspace, recursive: true);
            }
        }

        private static string QuoteCompilerPath(string path) => "\"" + path + "\"";
    }
}
