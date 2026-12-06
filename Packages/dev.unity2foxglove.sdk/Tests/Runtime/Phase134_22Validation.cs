// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-22 validation for bundled Jazzy ROS2 For Unity wrapper hardening.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_22Validation.
    /// </summary>
    public static class Phase134_22Validation
    {
        private const string RuntimeRoot = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts";

        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            _passed = 0;

            VerifyRuntimeAsmdefPlatformBoundary();
            VerifyMetadataAndFinalizerDiagnostics();
            VerifySensorInitialPublishingContract();
            VerifyTimeSourceHardening();
            VerifyLifecycleAndDisposeShape();
            VerifyExecutorTimeoutCleanup("ROS2UnityCore.cs", "ROS2UnityCore");
            VerifyExecutorTimeoutCleanup("ROS2UnityComponent.cs", "ROS2UnityComponent");
            VerifyPathDeduplication();

            Console.WriteLine($"Phase134_22Validation: PASS ({_passed} checks)");
        }

        private static void VerifyRuntimeAsmdefPlatformBoundary()
        {
            var source = ReadRuntimeAsmdef();
            Check(source.Contains("\"WindowsStandalone64\"", StringComparison.Ordinal)
                  && source.Contains("\"Editor\"", StringComparison.Ordinal)
                  && source.Contains("\"Unity2Foxglove.Ros2ForUnity.Runtime\"", StringComparison.Ordinal)
                  && !source.Contains("\"includePlatforms\": []", StringComparison.Ordinal),
                "134-22-C1: Jazzy Win64 runtime asmdef is platform-limited with the stable runtime assembly name");
        }

        private static void VerifyMetadataAndFinalizerDiagnostics()
        {
            var source = ReadRuntimeSource("ROS2ForUnity.cs");
            Check(source.Contains("ros2ForUnityAssetFolderName = \"Ros2ForUnity\"", StringComparison.Ordinal)
                  && source.Contains("GetRos2ForUnityPath()", StringComparison.Ordinal)
                  && source.Contains("Application.streamingAssetsPath", StringComparison.Ordinal),
                "134-22-D1: runtime path resolution uses the stable Ros2ForUnity asset identity");
            Check(source.Contains("public void Dispose()", StringComparison.Ordinal)
                  && source.Contains("GC.SuppressFinalize(this)", StringComparison.Ordinal)
                  && !source.Contains("~ROS2ForUnity", StringComparison.Ordinal),
                "134-22-D2: ROS2ForUnity uses deterministic disposal without a managed finalizer");
            Check(source.Contains("DocumentElement == null", StringComparison.Ordinal)
                  && source.Contains("SelectSingleNode(valuePath)", StringComparison.Ordinal)
                  && source.Contains("Metadata value missing", StringComparison.Ordinal),
                "134-22-D3: metadata XPath lookup reports missing XML nodes explicitly");
            Check(source.Contains("catch (XmlException e)", StringComparison.Ordinal)
                  && source.Contains("Could not parse ros2-for-unity metadata", StringComparison.Ordinal),
                "134-22-D4: metadata load failures include malformed XML diagnostics");
            Check(source.Contains("string currentRos2Version = GetROSVersion();", StringComparison.Ordinal)
                  && source.Contains("GetMetadataValue(ros2csMetadata, \"/ros2cs/ros2\")", StringComparison.Ordinal)
                  && source.Contains("CheckROSSupport(currentRos2Version)", StringComparison.Ordinal)
                  && source.Contains("CheckIntegrity();", StringComparison.Ordinal)
                  && source.Contains("SetStandaloneRosDistro(currentRos2Version);", StringComparison.Ordinal)
                  && !source.Contains("ROS2 version in standalone process environment does not match this runtime package", StringComparison.Ordinal),
                "134-22-D5: runtime support checks metadata before standalone environment ownership");
        }

        private static void VerifySensorInitialPublishingContract()
        {
            var source = ReadRuntimeSource("Sensor.cs");
            Check(source.Contains("public bool publishing = false;", StringComparison.Ordinal)
                  && source.Contains("publishing = false;", StringComparison.Ordinal)
                  && source.Contains("publishing = true;", StringComparison.Ordinal),
                "134-22-E1: Sensor starts disabled and enables publishing only after participant creation");
        }

        private static void VerifyTimeSourceHardening()
        {
            var scalable = ReadRuntimeSource(Path.Combine("Time", "ROS2ScalableTimeSource.cs"));
            Check(scalable.Contains("mainThreadId", StringComparison.Ordinal)
                  && scalable.Contains("bool isMainThread", StringComparison.Ordinal)
                  && scalable.Contains("if (isMainThread)", StringComparison.Ordinal)
                  && scalable.Contains("UpdateUnityTimeSnapshot", StringComparison.Ordinal),
                "134-22-F1: scalable time source reads Unity time only on the main thread");

            var timeUtils = ReadRuntimeSource(Path.Combine("Time", "TimeUtils.cs"));
            Check(timeUtils.Contains("fractionalSeconds", StringComparison.Ordinal)
                  && !timeUtils.Contains("secondsIn * 1e9", StringComparison.Ordinal)
                  && timeUtils.Contains("TimeFromTotalSeconds", StringComparison.Ordinal),
                "134-22-F2: TimeUtils converts fractional seconds without full-epoch precision loss");

            var iface = ReadRuntimeSource(Path.Combine("Time", "ITimeSource.cs"));
            Check(iface.Contains("interface ITimeSource", StringComparison.Ordinal)
                  && iface.Contains("bool GetTime(out int seconds, out uint nanoseconds)", StringComparison.Ordinal),
                "134-22-F3: ITimeSource exposes the timestamp behavior contract");

            foreach (var runtimeRoot in RuntimeSourceRoots())
            {
                var runtimeIface = ReadRuntimeSource(runtimeRoot, Path.Combine("Time", "ITimeSource.cs"));
                Check(runtimeIface.Contains("interface ITimeSource", StringComparison.Ordinal)
                      && runtimeIface.Contains("bool GetTime(out int seconds, out uint nanoseconds)", StringComparison.Ordinal),
                    "134-22-F3b: ITimeSource exposes the timestamp behavior contract for " + Path.GetFileName(runtimeRoot));

                var dotnet = ReadRuntimeSource(runtimeRoot, Path.Combine("Time", "DotnetTimeSource.cs"));
                Check(dotnet.Contains("hasLastReading", StringComparison.Ordinal)
                      && dotnet.Contains("readingNanoseconds < lastReadingNanoseconds", StringComparison.Ordinal)
                      && dotnet.Contains("lastReadingNanoseconds = readingNanoseconds", StringComparison.Ordinal),
                    "134-22-F3c: DotnetTimeSource clamps backward wall-clock corrections for " + Path.GetFileName(runtimeRoot));

                var unity = ReadRuntimeSource(runtimeRoot, Path.Combine("Time", "UnityTimeSource.cs"));
                Check(unity.Contains("mainThreadId", StringComparison.Ordinal)
                      && unity.Contains("Time.timeAsDouble", StringComparison.Ordinal)
                      && unity.Contains("lastReadingSecs", StringComparison.Ordinal)
                      && unity.Contains("mainThreadId == Thread.CurrentThread.ManagedThreadId", StringComparison.Ordinal),
                    "134-22-F4: UnityTimeSource samples Unity time on the main thread and reuses the cached value for " + Path.GetFileName(runtimeRoot));
            }
        }

        private static void VerifyLifecycleAndDisposeShape()
        {
            var component = ReadRuntimeSource("ROS2UnityComponent.cs");
            Check(component.Contains("[DisallowMultipleComponent]", StringComparison.Ordinal),
                "134-22-G1: ROS2UnityComponent enforces one component per GameObject");
            Check(component.Contains("needsConstruct", StringComparison.Ordinal)
                  && component.Contains("if (initialized && cachedOk && nodes != null && ros2forUnity != null)", StringComparison.Ordinal)
                  && component.Contains("needsConstruct = ros2forUnity == null;", StringComparison.Ordinal)
                  && component.Contains("cachedOk = ros2forUnity.Ok();", StringComparison.Ordinal),
                "134-22-G2: ROS2UnityComponent Ok lazily constructs once and caches the native result");
            Check(component.Contains("CaptureSnapshot", StringComparison.Ordinal)
                  && component.Contains("!disposed", StringComparison.Ordinal)
                  && component.Contains("ros2forUnity != null", StringComparison.Ordinal)
                  && component.Contains("nodes != null", StringComparison.Ordinal)
                  && component.Contains("executableActions != null", StringComparison.Ordinal)
                  && component.Contains("ros2csNodes != null", StringComparison.Ordinal)
                  && component.Contains("cachedOk = canRun", StringComparison.Ordinal),
                "134-22-G3: ROS2UnityComponent Tick has explicit disposed/null parity guard");
            Check(component.Contains("executor = new ROS2ExecutorLifecycle", StringComparison.Ordinal)
                  && component.Contains("executor.Start();", StringComparison.Ordinal),
                "134-22-G4: ROS2UnityComponent starts the executor through its lifecycle object");

            var core = ReadRuntimeSource("ROS2UnityCore.cs");
            Check(core.Contains("ROS2ExecutorLifecycle", StringComparison.Ordinal)
                  && core.Contains("executor.Start();", StringComparison.Ordinal),
                "134-22-G5: ROS2UnityCore starts executor thread after releasing constructor lock");

            foreach (var runtimeRoot in RuntimeSourceRoots())
            {
                var node = ReadRuntimeSource(runtimeRoot, "ROS2Node.cs");
                Check(node.Contains("private readonly object mutex", StringComparison.Ordinal)
                      && node.Contains("private volatile bool disposed", StringComparison.Ordinal)
                      && node.Contains("internal bool IsDisposed", StringComparison.Ordinal)
                      && node.Contains("internal bool TryUpdateROSTimestamp", StringComparison.Ordinal)
                      && node.Contains("nodeToDispose = node", StringComparison.Ordinal)
                      && node.Contains("clockToDispose = clock", StringComparison.Ordinal),
                    "134-22-G6: ROS2Node.Dispose is lock-protected and idempotent for " + Path.GetFileName(runtimeRoot));
            }
        }

        private static void VerifyExecutorTimeoutCleanup(string fileName, string typeName)
        {
            var source = ReadRuntimeSource(fileName);
            var shutdownSignature = typeName == "ROS2UnityCore"
                ? "public void Dispose()"
                : "private void Shutdown()";
            var shutdown = PhaseValidationSourceHelpers.SourceMethod(source, shutdownSignature);
            var failure = shutdown.IndexOf("if (!executorStopped)", StringComparison.Ordinal);
            var retained = shutdown.IndexOf("native ownership remains active", StringComparison.Ordinal);
            var earlyReturn = shutdown.IndexOf("return;", failure, StringComparison.Ordinal);
            var detach = shutdown.IndexOf("TryDetachRuntimeState", StringComparison.Ordinal);
            var destroy = shutdown.IndexOf("instance.DestroyROS2ForUnity();", StringComparison.Ordinal);
            var quarantine = PhaseValidationSourceHelpers.SourceMethod(
                source,
                "private void QuarantineNodesAfterExecutorTimeout()");

            Check(source.Contains("bool executorStopped = StopExecutor();", StringComparison.Ordinal)
                  && failure >= 0,
                $"134-22-A1: {typeName} branches on the bounded executor stop result");
            Check(retained > failure && earlyReturn > retained && detach > earlyReturn,
                $"134-22-A2: {typeName} retains native ownership when the executor is still active");
            Check(destroy > detach,
                $"134-22-A3: {typeName} releases the lifecycle owner only after the executor stops");
            Check(quarantine.Contains("could not acquire", StringComparison.Ordinal)
                  && quarantine.Contains("after executor timeout", StringComparison.Ordinal)
                  && quarantine.Contains("cachedOk = false;", StringComparison.Ordinal)
                  && !quarantine.Contains("nodes.Clear();", StringComparison.Ordinal)
                  && !quarantine.Contains("ros2csNodes.Clear();", StringComparison.Ordinal),
                $"134-22-A4: {typeName} quarantines status without dropping native owners");
        }

        private static void VerifyPathDeduplication()
        {
            var source = ReadRuntimeSource("ROS2ForUnity.cs");
            Check(source.Contains("SetEnvPathVariable", StringComparison.Ordinal)
                  && source.Contains("currentPath.Split", StringComparison.Ordinal)
                  && source.Contains("pathConfigured = true", StringComparison.Ordinal),
                "134-22-B1: Windows plugin PATH setup avoids repeated configuration");
            Check(source.Contains("StringComparison.OrdinalIgnoreCase", StringComparison.Ordinal)
                  && source.Contains("currentPath.Split", StringComparison.Ordinal)
                  && source.Contains("String.Equals(entry.Trim(), pluginPath, comparison)", StringComparison.Ordinal),
                "134-22-B2: Windows plugin PATH de-duplication handles existing entries case-insensitively");
            Check(source.Contains("pluginPath + envPathSep + currentPath", StringComparison.Ordinal),
                "134-22-B3: Windows plugin PATH setup prepends only after an existing-entry check");
        }

        private static string ReadRuntimeSource(string fileName)
        {
            var path = Path.Combine(RepoRoot, RuntimeRoot.Replace('/', Path.DirectorySeparatorChar), fileName);
            if (!File.Exists(path))
                throw new FileNotFoundException("Missing bundled Jazzy runtime wrapper source: " + fileName, path);
            return PhaseValidationSourceHelpers.ReadRequiredRepoText(
                Path.Combine(RuntimeRoot, fileName).Replace('\\', '/'));
        }

        private static string ReadRuntimeSource(string runtimeRoot, string fileName)
        {
            var path = Path.Combine(RepoRoot, runtimeRoot.Replace('/', Path.DirectorySeparatorChar), fileName);
            if (!File.Exists(path))
                throw new FileNotFoundException("Missing bundled runtime wrapper source: " + fileName, path);
            return PhaseValidationSourceHelpers.ReadRequiredRepoText(
                Path.Combine(runtimeRoot, fileName).Replace('\\', '/'));
        }

        private static string[] RuntimeSourceRoots()
            => new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts",
                RuntimeRoot,
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts"
            };

        private static string ReadRuntimeAsmdef()
        {
            var path = Path.Combine(RepoRoot, RuntimeRoot.Replace('/', Path.DirectorySeparatorChar), "Unity2Foxglove.Ros2ForUnity.Runtime.JazzyWin64.asmdef");
            if (!File.Exists(path))
                throw new FileNotFoundException("Missing bundled Jazzy runtime asmdef", path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot
            => Phase16Validation.FindRepoRoot()
               ?? throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException(name);
            _passed++;
            Console.WriteLine(name);
        }
    }
}
