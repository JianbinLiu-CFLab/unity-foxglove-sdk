// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/AdapterCompileStubs
// Purpose: Compile-only Unity host surface for the optional facade and focused Native lanes.

using System;
using System.Collections.Generic;
using Terun;

namespace UnityEngine
{
    [Flags]
    public enum HideFlags
    {
        None = 0,
        HideAndDontSave = 1
    }

    public enum FindObjectsInactive { Exclude, Include }
    public enum FindObjectsSortMode { None }
    public enum RuntimeInitializeLoadType { SubsystemRegistration, AfterSceneLoad, BeforeSceneLoad }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class AddComponentMenuAttribute : Attribute
    {
        public AddComponentMenuAttribute(string menuName) { }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class DefaultExecutionOrderAttribute : Attribute
    {
        public DefaultExecutionOrderAttribute(int order) { }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class DisallowMultipleComponentAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeField : Attribute { }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class MinAttribute : Attribute
    {
        public MinAttribute(float min) { }
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType loadType) { }
    }

    public class Object
    {
        private static readonly List<Object> RegisteredObjects = new List<Object>();
        private static int s_nextId;
        private readonly int _instanceId = ++s_nextId;
        public string name { get; set; }
        public HideFlags hideFlags { get; set; }
        public int GetInstanceID() => _instanceId;
        public static T FindFirstObjectByType<T>() where T : class => null;
        public static T[] FindObjectsByType<T>(FindObjectsInactive inactive, FindObjectsSortMode sortMode)
        {
            var result = new List<T>();
            for (var index = 0; index < RegisteredObjects.Count; index++)
                if (RegisteredObjects[index] is T value)
                    result.Add(value);
            return result.ToArray();
        }
        public static void RegisterForTests(Object value)
        {
            if (value != null && !RegisteredObjects.Contains(value))
                RegisteredObjects.Add(value);
        }
        public static void ResetForTests() => RegisteredObjects.Clear();
        public static void DestroyImmediate(Object value) { }
        public static void Destroy(Object value) { }
        public static void DontDestroyOnLoad(Object value) { }
    }

    public class GameObject : Object
    {
        public GameObject(string objectName) { name = objectName; }
        public UnityEngine.SceneManagement.Scene scene { get; set; }
        public T AddComponent<T>() => default;
    }

    public class MonoBehaviour : Object
    {
        public bool isActiveAndEnabled { get; set; }
        public GameObject gameObject { get; set; }
        public T GetComponent<T>() where T : class => null;
    }

    public static class Application
    {
        public static string dataPath => "Project/Assets";
        public static RuntimePlatform platform => RuntimePlatform.WindowsEditor;
        public static bool isPlaying { get; set; }
#pragma warning disable CS0067 // Compile stub events vary by compile surface.
        public static event Action quitting;
#pragma warning restore CS0067
    }

    public enum RuntimePlatform
    {
        WindowsEditor
    }

    public static class Time
    {
        public static float deltaTime { get; set; }
        public static float unscaledDeltaTime { get; set; }
        public static double timeAsDouble { get; set; }
        public static float realtimeSinceStartup { get; set; }
        public static double realtimeSinceStartupAsDouble { get; set; }
    }

    public static class Debug
    {
        public static void LogWarning(object message) { }
        public static void LogException(Exception exception) { }
    }
}

namespace Unity.Profiling
{
    public readonly struct ProfilerMarker
    {
        public ProfilerMarker(string name) { }
        public AutoScope Auto() => new AutoScope();

        public readonly struct AutoScope : IDisposable
        {
            public void Dispose() { }
        }
    }
}

namespace UnityEngine.SceneManagement
{
    public enum LoadSceneMode { Single, Additive }

    public struct Scene
    {
        public int handle { get; set; }
        public string path { get; set; }
        public string name { get; set; }
        public bool isLoaded { get; set; }
    }

    public static class SceneManager
    {
        public static int sceneCount { get; set; }
#pragma warning disable CS0067 // Compile stub events vary by compile surface.
        public static event Action<Scene, LoadSceneMode> sceneLoaded;
        public static event Action<Scene, Scene> activeSceneChanged;
#pragma warning restore CS0067
        public static Scene GetActiveScene() => default;
        public static Scene GetSceneAt(int index) => default;
    }
}

namespace Unity.FoxgloveSDK.Components
{
    public sealed class FoxgloveManager
    {
        public bool IsRunning { get; set; }
        public bool SuppressLivePublishersForReplay { get; set; }
        public ulong NowNs { get; set; }
        public bool FollowsGameTime { get; set; }
        public TerunPublishSessionPolicy ActiveTerunPublishSessionPolicy { get; set; }
        public TerunTransportSessionSnapshot ActiveTerunTransportSession { get; set; }
        public IReadOnlyList<TerunTransportId> ConfiguredTerunPublishTransportIds { get; set; } =
            Array.Empty<TerunTransportId>();
        public float ActiveTerunDefaultPublishRateHz { get; set; } = 10f;
        public TerunEncoding ActiveTerunPublishEncoding { get; set; } = TerunEncoding.Protobuf;
        public TerunEncoding ActiveTerunSubscriptionEncoding { get; set; } = TerunEncoding.Protobuf;
        public TerunSubscriptionSessionPolicy ActiveTerunSubscriptionSessionPolicy { get; set; }
        public event Action<TerunPublishSessionPolicy> TerunPublishSessionChanged;
#pragma warning disable CS0067 // Compile stub events vary by compile surface.
        public event Action<TerunSubscriptionSessionPolicy> TerunSubscriptionSessionChanged;
#pragma warning restore CS0067

        public TerunTransportRegistrationResult RegisterTerunTransportProvider(
            ITerunTransportProvider provider)
            => TerunTransportRegistrationResult.Added;

        public bool UnregisterTerunTransportProvider(
            ITerunTransportProvider provider)
            => true;

        public TerunEncoding ResolveTerunEncoding(
            TerunEncoding declaredEncoding,
            TerunFlow flow)
            => declaredEncoding == 0 ? ActiveTerunPublishEncoding : declaredEncoding;

        public void PublishJson<T>(
            string topic,
            string schemaName,
            T payload,
            ulong logTimeNs) { }

        public void PublishProto<T>(
            string topic,
            string schemaName,
            T payload,
            ulong logTimeNs) { }

        public void PublishTerunJsonBytes(
            string topic,
            string schemaName,
            byte[] payload,
            ulong logTimeNs) { }

        public void PublishTerunMessagePackBytes(
            string topic,
            byte[] payload,
            ulong logTimeNs) { }

        public bool TryPrepareTerunMessagePackRecording(
            string topic,
            out uint channelId,
            out string reason)
        {
            channelId = 0;
            reason = string.Empty;
            return false;
        }

        public bool TryPublishTerunMessagePackRecording(
            string topic,
            byte[] payload,
            ulong logTimeNs,
            out string reason)
        {
            reason = string.Empty;
            return false;
        }

        public TerunGeneratedTransportFanoutResult PublishGeneratedTransports(
            ITerunGeneratedTransportSource source,
            int topicIndex,
            string topic,
            IReadOnlyList<string> explicitTransportIds,
            ulong logTimeNs,
            string suppressedTransportId = "",
            ulong suppressedGeneration = 0)
            => default;

        internal bool IsActiveTerunPublishTransport(
            string transportId,
            ulong generation)
            => false;

        public void RaiseTerunPublishSessionChanged()
            => TerunPublishSessionChanged?.Invoke(ActiveTerunPublishSessionPolicy);
    }
}

namespace Unity2Foxglove.Ros2ForUnity.Native
{
#if !UNITY2FOXGLOVE_ROS2_FOR_UNITY
    /// <summary>
    /// Adapter-lane identity surface for the runtime-gated Provider component.
    /// The native lane compiles the real component instead.
    /// </summary>
    public sealed class TerunRos2TransportProvider
    {
        public const string IdValue = "unity2foxglove.r2fu";
    }
#endif
}
