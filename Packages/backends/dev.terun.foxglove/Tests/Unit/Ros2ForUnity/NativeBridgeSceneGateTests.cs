// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

using Unity.FoxgloveSDK.UnitTests.Harness;
namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class NativeBridgeSceneGateTests
    {
        [Fact]
        public void SceneAndEditorEventsControlColdStartAndHotShutdown()
        {
            var path = Path.Combine(TestSources.RepoRoot,
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityNativeBridgeLifecycleGate.cs");
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols(
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN", "UNITY_EDITOR");
            var assembly = CSharpCompilation.Create("SceneGate_" + Guid.NewGuid().ToString("N"),
                new[] { CSharpSyntaxTree.ParseText(File.ReadAllText(path), options, path),
                    CSharpSyntaxTree.ParseText(SceneHost, options) },
                ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator)
                    .Where(file => !Path.GetFileName(file).StartsWith("Foxglove", StringComparison.OrdinalIgnoreCase)
                        && !Path.GetFileName(file).StartsWith("Unity", StringComparison.OrdinalIgnoreCase))
                    .Select(file => MetadataReference.CreateFromFile(file)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var buffer = new MemoryStream();
            var result = assembly.Emit(buffer);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            var run = Assembly.Load(buffer.ToArray()).GetType("SceneHost", true)
                .GetMethod("Exercise").CreateDelegate<Func<string>>();
            Assert.Equal("ok", run());
        }

        private const string SceneHost = @"
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using UnityEngine.SceneManagement;
using Gate = Unity2Foxglove.Ros2ForUnity.Native.Ros2ForUnityNativeBridgeLifecycleGate;

namespace UnityEngine
{
    enum RuntimeInitializeLoadType { SubsystemRegistration, AfterSceneLoad }
    sealed class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType phase) {}
    }
    static class Application { public static bool isPlaying = true; public static Action quitting; }
}
namespace UnityEngine.SceneManagement
{
    enum LoadSceneMode { Additive }
    struct Scene { public string name, path; public int handle; public bool isLoaded; }
    static class SceneManager
    {
        public static Action<Scene, LoadSceneMode> sceneLoaded;
        public static Action<Scene, Scene> activeSceneChanged;
        public static Scene[] loaded;
        public static int sceneCount => loaded.Length;
        public static Scene GetSceneAt(int index) => loaded[index];
        public static Scene GetActiveScene() => loaded[0];
    }
}
namespace UnityEditor
{
    sealed class InitializeOnLoadMethodAttribute : Attribute {}
    enum PlayModeStateChange { EnteredPlayMode, ExitingEditMode, ExitingPlayMode, EnteredEditMode }
    static class EditorApplication
    {
        public static Action<PlayModeStateChange> playModeStateChanged;
        public static Action update, hierarchyChanged, quitting;
    }
    static class AssemblyReloadEvents { public static Action beforeAssemblyReload; }
}
namespace UnityEditor.SceneManagement
{
    enum OpenSceneMode { Single }
    static class EditorSceneManager
    {
        public static Action<Scene, OpenSceneMode> sceneOpened;
        public static Action<Scene> sceneClosed;
    }
}
namespace UnityEditor.Compilation
{
    static class CompilationPipeline { public static Action<object> compilationStarted, compilationFinished; }
}
namespace Unity2Foxglove.Ros2ForUnity.Native
{
    static class Ros2ForUnityNativeRuntimeIdentity
    {
        public static void Reset() {}
        public static bool TryObserve() => true;
    }
}
public static class SceneHost
{
    static Scene asset = new Scene { handle = 1, path = ""Assets/User.unity"", isLoaded = true };
    static Scene package = new Scene { handle = 2, path = ""Packages/Demo.unity"", isLoaded = true };
    static Scene backup = new Scene { handle = 3, path = ""Temp/__Backupscenes/0.backup"", isLoaded = true };
    static bool Open(Scene owner) => Gate.CanBootstrapBridge && Gate.IsStablePlayModeScene
        && Gate.CanInitializeNativeRuntimeForBridge(owner) && !Gate.IsShuttingDownForBridge(owner);
    static bool Closed(Scene owner) => !Gate.CanBootstrapBridge
        && !Gate.CanInitializeNativeRuntimeForBridge(owner) && Gate.IsShuttingDownForBridge(owner);
    static void Enter()
    {
        EditorApplication.playModeStateChanged(PlayModeStateChange.EnteredPlayMode);
        EditorApplication.update();
    }
    public static string Exercise()
    {
        SceneManager.loaded = new[] { asset };
        typeof(Gate).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .Single(m => m.IsDefined(typeof(InitializeOnLoadMethodAttribute), false)).Invoke(null, null);
        if (!Closed(asset)) return ""before play"";
        EditorApplication.playModeStateChanged(PlayModeStateChange.EnteredPlayMode);
        if (!Closed(asset)) return ""before editor update"";
        EditorApplication.update();
        if (!Open(asset)) return ""asset"";
        EditorApplication.hierarchyChanged();
        if (Gate.IsShuttingDownForBridge(asset)) return ""hierarchy change stopped the bridges"";
        SceneManager.loaded = new[] { asset, backup };
        EditorApplication.hierarchyChanged();
        if (!Gate.IsShuttingDownForBridge(asset)) return ""hierarchy change missed the backup scene"";
        SceneManager.loaded = new[] { asset };
        EditorApplication.hierarchyChanged();
        if (!Open(asset)) return ""backup scene closed"";
        SceneManager.loaded = new[] { package };
        SceneManager.activeSceneChanged(asset, package);
        if (!Open(package)) return ""package"";
        SceneManager.loaded = new[] { package, backup };
        if (Gate.CanInitializeNativeRuntimeForBridge(package)) return ""cold init missed additive backup"";
        if (!Closed(package) || !Gate.IsBridgeSceneUnsafe(backup) || Gate.IsBridgeSceneUnsafe(package))
            return ""owner handles"";
        var unsaved = new Scene { handle = 4, path = """", name = ""Untitled.backup"", isLoaded = true };
        SceneManager.loaded = new[] { asset, unsaved };
        SceneManager.sceneLoaded(unsaved, LoadSceneMode.Additive);
        if (!Gate.IsBridgeSceneUnsafe(unsaved) || !Closed(asset)) return ""unnamed backup"";
        SceneManager.loaded = new[] { new Scene { path = ""Temp/User.unity"", handle = 5, isLoaded = true } };
        if (!Closed(asset)) return ""non-user scene"";
        SceneManager.loaded = new[] { asset };
        if (!Open(asset)) return ""restored"";
        CompilationPipeline.compilationStarted(null);
        if (!Closed(asset)) return ""compile"";
        CompilationPipeline.compilationFinished(null);
        if (!Open(asset)) return ""compiled"";
        EditorApplication.playModeStateChanged(PlayModeStateChange.ExitingPlayMode);
        if (!Closed(asset)) return ""leaving play"";
        Enter();
        EditorApplication.playModeStateChanged(PlayModeStateChange.EnteredEditMode);
        if (!Closed(asset)) return ""entered edit"";
        Enter();
        if (!Open(asset)) return ""reentry"";
        AssemblyReloadEvents.beforeAssemblyReload();
        if (!Closed(asset)) return ""reload"";
        Enter();
        if (!Open(asset)) return ""after reload"";
        EditorApplication.quitting();
        return Closed(asset) ? ""ok"" : ""quitting"";
    }
}";
    }
}
