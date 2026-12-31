// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    internal static class PackagedR2fuProbeSources
    {
        internal const string Context = @"
using System;
using System.Collections.Generic;
namespace UnityEngine {
    public enum RuntimePlatform { LinuxEditor, LinuxPlayer, WindowsEditor, WindowsPlayer }
    public static class Application {
        public static RuntimePlatform platform => RuntimePlatform.LinuxPlayer;
        public static bool isEditor => false;
        public static string streamingAssetsPath;
        public static string dataPath => streamingAssetsPath;
        public static void Quit(int code) { }
    }
    public static class Debug {
        public static void Log(object value) { }
        public static void LogWarning(object value) { }
        public static void LogError(object value) { }
        public static void LogException(Exception error) { }
    }
}
namespace ROS2 {
    public static class Environment {
        private static readonly Dictionary<string,string> values = new Dictionary<string,string>();
        public static void SetEnvironmentVariable(string key, string value) => values[key] = value;
        public static string GetEnvironmentVariable(string key) => values.TryGetValue(key, out var value) ? value : null;
    }
    public enum NativeReleaseResult { AlreadyReleased, Succeeded, RetryableFailure, TerminalFailure }
    public static class Ros2cs {
        public static int Initializations, Releases;
        public static string Reported;
        public static volatile bool HoldNativeRelease;
        public static void Init() => Initializations++;
        public static bool Ok() => Initializations > Releases;
        public static string GetRMWImplementation() => Reported ?? Environment.GetEnvironmentVariable(""RMW_IMPLEMENTATION"");
        public static NativeReleaseResult TryShutdown(out Exception error) {
            error = null;
            if (HoldNativeRelease) return NativeReleaseResult.RetryableFailure;
            Releases++;
            return NativeReleaseResult.Succeeded;
        }
    }
    public static class GlobalVariables { public static string absolutePath, preloadLibraryName; public static bool preloadLibrary; }
    public enum LogLevel { ERROR, WARNING, INFO, DEBUG }
    public static class Ros2csLogger { public static LogLevel LogLevel; public static void SetCallback(LogLevel level, Action<string> callback) {} }
    public static class Ros2ForUnityNativePluginBootstrap {
        internal static void RegisterRuntimePluginDirectory() {}
        public static void SealNativeLibraryRegistration() {}
        public static void ResetNativeLibraryRegistration() {}
    }
    public static class ROS2UnityCore { public static void RetryPendingShutdownsOnCurrentThread() {} }
    public static class ROS2UnityComponent { public static bool StopAllExecutorsForRosShutdown() => true; }
}
";

        internal const string ExecutorStart = @"
using System;
using System.Collections.Generic;
namespace ROS2 {
    internal interface INode {}
    internal static class Ros2cs { internal static void SpinOnce(List<INode> nodes, double seconds) {} }
    internal class Thread {
        internal static int Starts;
        internal static Thread CurrentThread => null;
        internal Thread(Action action) {}
        internal bool IsBackground { get; set; }
        internal void Start() { if (++Starts == 1) throw new InvalidOperationException(""injected start failure""); }
        internal bool Join(TimeSpan duration) => true;
        internal static void Sleep(int milliseconds) {}
    }
    public static class ExecutorStartProbe {
        private static readonly ROS2ExecutorLifecycle executor = new ROS2ExecutorLifecycle(
            () => null, () => {}, () => {}, e => {}, 1, 0);
        public static void TryStartingExecutor() => executor.Start();
        public static bool IsRunning => executor.IsRunning;
        public static int Starts => Thread.Starts;
        public static bool StopExecutor() => executor.Stop();
    }
}";
    }
}
