// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/AdapterCompileStubs
// Purpose: Compile-only Unity host surface for the optional facade and focused Native lanes.

using System;
using System.Collections.Generic;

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
        public static event Action quitting;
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
        public static event Action<Scene, LoadSceneMode> sceneLoaded;
        public static event Action<Scene, Scene> activeSceneChanged;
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
        public Transport.FoxgloveTimeSource TimeSource { get; set; }
        public FoxRunPublishSessionPolicy ActiveFoxRunPublishSessionPolicy { get; set; }
        public FoxRunTransportSessionSnapshot ActiveFoxRunTransportSession { get; set; }
        public IReadOnlyList<FoxRunTransportId> ConfiguredFoxRunPublishTransportIds { get; set; } =
            Array.Empty<FoxRunTransportId>();
        public float ActiveFoxRunDefaultPublishRateHz { get; set; } = 10f;
        public FoxRunEncoding ActiveFoxRunPublishEncoding { get; set; } = FoxRunEncoding.Protobuf;
        public FoxRunEncoding ActiveFoxRunSubscriptionEncoding { get; set; } = FoxRunEncoding.Protobuf;
        public FoxRunSubscriptionSessionPolicy ActiveFoxRunSubscriptionSessionPolicy { get; set; }
        public event Action<FoxRunPublishSessionPolicy> FoxRunPublishSessionChanged;
        public event Action<FoxRunSubscriptionSessionPolicy> FoxRunSubscriptionSessionChanged;

        public FoxRunTransportRegistrationResult RegisterFoxRunTransportProvider(
            IFoxRunTransportProvider provider)
            => FoxRunTransportRegistrationResult.Added;

        public bool UnregisterFoxRunTransportProvider(
            IFoxRunTransportProvider provider)
            => true;

        public FoxRunEncoding ResolveFoxRunEncoding(
            FoxRunEncoding declaredEncoding,
            FoxRunFlow flow)
            => declaredEncoding == 0 ? ActiveFoxRunPublishEncoding : declaredEncoding;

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

        public void PublishFoxRunJsonBytes(
            string topic,
            string schemaName,
            byte[] payload,
            ulong logTimeNs) { }

        public void PublishFoxRunMessagePackBytes(
            string topic,
            byte[] payload,
            ulong logTimeNs) { }

        public bool TryPrepareFoxRunMessagePackRecording(
            string topic,
            out uint channelId,
            out string reason)
        {
            channelId = 0;
            reason = string.Empty;
            return false;
        }

        public bool TryPublishFoxRunMessagePackRecording(
            string topic,
            byte[] payload,
            ulong logTimeNs,
            out string reason)
        {
            reason = string.Empty;
            return false;
        }

        public FoxRunGeneratedTransportFanoutResult PublishGeneratedTransports(
            IFoxRunGeneratedTransportSource source,
            int topicIndex,
            string topic,
            IReadOnlyList<string> explicitTransportIds,
            ulong logTimeNs,
            string suppressedTransportId = "",
            ulong suppressedGeneration = 0)
            => default;

        internal bool IsActiveFoxRunPublishTransport(
            string transportId,
            ulong generation)
            => false;

        public void RaiseFoxRunPublishSessionChanged()
            => FoxRunPublishSessionChanged?.Invoke(ActiveFoxRunPublishSessionPolicy);
    }
}

namespace Unity2Foxglove.Ros2ForUnity.Native
{
#if !UNITY2FOXGLOVE_ROS2_FOR_UNITY
    /// <summary>
    /// Adapter-lane identity surface for the runtime-gated Provider component.
    /// The native lane compiles the real component instead.
    /// </summary>
    public sealed class FoxRunRos2TransportProvider
    {
        public const string IdValue = "unity2foxglove.r2fu";
    }
#endif
}
