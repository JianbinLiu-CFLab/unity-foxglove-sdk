// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Runtime validation harness behavior and source-structure checks.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Unity.FoxgloveSDK.UnitTests
{


public partial class RuntimeHarnessTests
    {
        private static async Task<ProcessResult> RunHarnessAsync(params string[] args)
            => await RunHarnessAsync(args, timeoutMilliseconds: 20_000);

        private static async Task<ProcessResult> RunHarnessAsync(
            string[] args,
            int timeoutMilliseconds,
            IReadOnlyDictionary<string, string> environment = null)
        {
            var repoRoot = FindRepoRoot();
            var project = Path.Combine(repoRoot, "Packages", "dev.unity2foxglove.sdk", "Tests", "Runtime", "FoxgloveSdk.Tests.csproj");
            await EnsureHarnessBuiltAsync(repoRoot, project);
            // The Phase179 lane split deliberately isolates all test outputs. The child
            // harness build has no optional-lane property, so it always uses `default`.
            var harnessDll = Path.Combine(repoRoot, "build", "Tests", "default", "Debug", "net10.0", "FoxgloveSdk.Tests.dll");
            if (!File.Exists(harnessDll))
                throw new FileNotFoundException("Runtime harness build did not produce the expected DLL.", harnessDll);

            return await RunProcessAsync(
                "dotnet",
                repoRoot,
                timeoutMilliseconds,
                new[] { harnessDll }.Concat(args).ToArray(),
                environment);
        }


        private static async Task<ProcessResult> RunProcessAsync(
            string fileName,
            string workingDirectory,
            int timeoutMilliseconds,
            string[] args,
            IReadOnlyDictionary<string, string> environment = null)
        {
            var startInfo = new ProcessStartInfo(fileName)
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };
            foreach (var arg in args)
                startInfo.ArgumentList.Add(arg);
            if (environment != null)
            {
                foreach (var pair in environment)
                    startInfo.Environment[pair.Key] = pair.Value;
            }

            using var process = Process.Start(startInfo);
            if (process == null)
                throw new InvalidOperationException("Failed to start runtime harness process.");

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMilliseconds))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                try { process.WaitForExit(5_000); } catch { }

                var drain = Task.WhenAll(stdoutTask, stderrTask);
                var drained = await Task.WhenAny(drain, Task.Delay(TimeSpan.FromSeconds(5)));
                if (!ReferenceEquals(drained, drain))
                {
                    ObserveFault(stdoutTask);
                    ObserveFault(stderrTask);
                }
                else
                {
                    try { await drain; } catch { }
                }

                var standardOutput = stdoutTask.Status == TaskStatus.RanToCompletion
                    ? stdoutTask.Result
                    : string.Empty;
                var standardError = stderrTask.Status == TaskStatus.RanToCompletion
                    ? stderrTask.Result
                    : string.Empty;
                throw new TimeoutException(
                    "Runtime harness process did not exit before timeout." + Environment.NewLine +
                    "Standard output:" + Environment.NewLine + standardOutput + Environment.NewLine +
                    "Standard error:" + Environment.NewLine + standardError);
            }

            return new ProcessResult(process.ExitCode, await stdoutTask, await stderrTask);
        }

        private static void ObserveFault(Task task)
        {
            _ = task.ContinueWith(
                completed => _ = completed.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private sealed class ProcessResult
        {
            public ProcessResult(int exitCode, string standardOutput, string standardError)
            {
                ExitCode = exitCode;
                StandardOutput = standardOutput;
                StandardError = standardError;
            }

            public int ExitCode { get; }
            public string StandardOutput { get; }
            public string StandardError { get; }
        }
    }
}
