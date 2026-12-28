#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using ROS2;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Transport;
using Unity2Foxglove.Ros2ForUnity.Native;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.PlayMode.Ros2ForUnity
{
    public sealed partial class NativeClockPublisherTests
    {
        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(ScenePath, new LoadSceneParameters(LoadSceneMode.Additive));
            _scene = SceneManager.GetSceneByPath(ScenePath);
            Assert.That(SceneManager.SetActiveScene(_scene), Is.True);
            foreach (var manager in Object.FindObjectsByType<FoxgloveManager>(
                         FindObjectsInactive.Include,
                         FindObjectsSortMode.None))
            {
                if (manager.gameObject.scene == _scene)
                    manager.gameObject.SetActive(false);
            }
            NativePublisherDeliveryTests.DisableSceneCameras(_scene);
            yield return null;
        }

        private IEnumerator UnloadScene()
        {
            if (_scene.isLoaded)
            {
                SceneManager.SetActiveScene(_originalScene);
                yield return SceneManager.UnloadSceneAsync(_scene);
            }
            yield return null;
        }

        /// <summary>
        /// Another component can use the same executor. Its callback holds the ROS 2 handles while it runs.
        /// </summary>
        private IEnumerator KeepExecutorBusy(Ros2ForUnityClockPublisher clock, ManualResetEventSlim release)
        {
            var topic = "/u2f_clock_busy_" + Guid.NewGuid().ToString("N");
            var entered = new ManualResetEventSlim();
            _cleanup += release.Set;
            var busyNode = clock.GetComponent<ROS2UnityComponent>().CreateNode(topic.Substring(1));
            busyNode.CreateSubscription<std_msgs.msg.Empty>(topic, _ =>
            {
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(30));
            });
            var trigger = _listenerNode.CreatePublisher<std_msgs.msg.Empty>(topic);
            using (var message = new std_msgs.msg.Empty())
            {
                yield return WaitUntil(() =>
                {
                    trigger.Publish(message);
                    return entered.IsSet;
                }, "The callback did not start.");
            }
        }

        private IEnumerator WaitForMessages(int count)
            => WaitUntil(() => _received.Count >= count, "/clock did not deliver " + count + " messages.");

        private IEnumerator WaitForFreshMessages(int count, ulong afterNs)
        {
            var latest = afterNs;
            var freshCount = 0;
            return WaitUntil(() =>
            {
                foreach (var value in Drain())
                {
                    if (value > latest)
                    {
                        latest = value;
                        freshCount++;
                    }
                }
                return freshCount >= count;
            }, "/clock did not deliver " + count + " fresh messages after " + afterNs + ".");
        }

        /// <summary>Earlier messages can still wait in the listener queue, so wait until nothing arrives any more.</summary>
        private IEnumerator WaitUntilClockStops()
        {
            var quietSince = Time.realtimeSinceStartupAsDouble;
            return WaitUntil(() =>
            {
                if (Drain().Length > 0)
                    quietSince = Time.realtimeSinceStartupAsDouble;
                return Time.realtimeSinceStartupAsDouble - quietSince > 1.5d;
            }, "/clock did not stop.");
        }

        private static IEnumerator WaitUntil(Func<bool> condition, string failure)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 15d;
            while (!condition() && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
            Assert.That(condition(), Is.True, failure);
        }

        private ulong[] Drain()
        {
            var values = new List<ulong>();
            while (_received.TryDequeue(out var value))
                values.Add(value);
            return values.ToArray();
        }

        private static void AssertStrictlyIncreasing(ulong[] values)
        {
            Assert.That(values, Has.Length.GreaterThan(1));
            Assert.That(values, Is.Ordered);
            Assert.That(values, Is.Unique);
        }

        private Func<int> CountWarnings(string text)
        {
            var count = 0;
            void OnLog(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && message.Contains(text))
                    count++;
            }
            Application.logMessageReceived += OnLog;
            _cleanup += () => Application.logMessageReceived -= OnLog;
            return () => count;
        }

        /// <summary>Continues async methods on the thread pool, as without a context, and tells when they end.</summary>
        private sealed class ThreadPoolContext : SynchronizationContext
        {
            internal volatile bool Completed;

            public override void OperationCompleted() => Completed = true;
        }

        private static FoxgloveManager CreateManager(FoxgloveTimeSource source)
        {
            var host = new GameObject("NativeClockManager");
            host.SetActive(false);
            var manager = host.AddComponent<FoxgloveManager>();
            Set(manager, "_startOnEnable", false);
            Set(manager, "_timeSource", source);
            host.AddComponent<TerunRos2TransportProvider>();
            host.SetActive(true);
            return manager;
        }

        private static Ros2ForUnityClockPublisher AddClockPublisher()
            => new GameObject("NativeClock").AddComponent<Ros2ForUnityClockPublisher>();

        /// <summary>The gate derives its other states from this one again after every hierarchy change.</summary>
        private static void SetApplicationQuitting(bool value)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var gate = typeof(Ros2ForUnityClockPublisher).Assembly
                .GetType("Unity2Foxglove.Ros2ForUnity.Native.Ros2ForUnityNativeBridgeLifecycleGate", throwOnError: true);
            gate.GetField("_applicationQuitting", flags).SetValue(null, value);
            gate.GetField("_sceneStateDirty", flags).SetValue(null, true);
        }

        private static IPublisherBase NativePublisher(Ros2ForUnityClockPublisher clock)
            => (IPublisherBase)Get(clock, "_publisher");

        private static object Get(Ros2ForUnityClockPublisher clock, string field)
            => typeof(Ros2ForUnityClockPublisher).GetField(field, NonPublic).GetValue(clock);

        private static void Set(MonoBehaviour component, string field, object value)
        {
            var type = component.GetType();
            while (type.GetField(field, NonPublic) == null)
                type = type.BaseType;
            type.GetField(field, NonPublic).SetValue(component, value);
        }
    }
}
#endif
