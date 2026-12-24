#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using ROS2;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Transport;
using Unity2Foxglove.Ros2ForUnity.Native;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.PlayMode.Ros2ForUnity
{
    /// <summary>Publishes /clock from Unity game time and reads it back through DDS.</summary>
    [Category("NativeClock")]
    public sealed class NativeClockPublisherTests
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const BindingFlags NonPublic = BindingFlags.Instance | BindingFlags.NonPublic;

        private readonly ConcurrentQueue<ulong> _received = new ConcurrentQueue<ulong>();
        private Scene _originalScene;
        private Scene _scene;
        private GameObject _listener;

        [UnitySetUp]
        public IEnumerator ListenToClock()
        {
            _originalScene = SceneManager.GetActiveScene();
            yield return LoadScene();
            _listener = new GameObject("NativeClockListener");
            Object.DontDestroyOnLoad(_listener);
            var executor = _listener.AddComponent<ROS2UnityComponent>();
            yield return WaitUntil(executor.Ok, "The native R2FU executor did not initialize.");
            var node = executor.CreateNode("u2f_clock_test_" + Guid.NewGuid().ToString("N"));
            // The R2FU executor takes one message per spin. The default queue of 10 loses messages when a slow frame
            // runs many physics steps.
            using (var qos = new QualityOfServiceProfile(QosPresetProfile.DEFAULT))
            {
                qos.SetHistory(HistoryPolicy.QOS_POLICY_HISTORY_KEEP_LAST, 1000);
                node.CreateSubscription<Ros2ForUnityClockMessage>(
                    "/clock",
                    message => _received.Enqueue(message.UnixNanoseconds),
                    qos);
            }
        }

        [UnityTearDown]
        public IEnumerator StopListening()
        {
            Time.timeScale = 1f;
            Object.Destroy(_listener);
            yield return UnloadScene();
            Drain();
        }

        [UnityTest]
        public IEnumerator ClockFollowsPhysicsStepsAndRepeatsOncePerSecondWhileGameTimeIsStopped()
        {
            var manager = CreateManager(FoxgloveTimeSource.Simulation);
            AddClockPublisher();
            yield return WaitForMessages(5);

            Drain();
            for (var frame = 0; frame < 10; frame++)
            {
                Thread.Sleep(100);
                yield return null;
            }
            var running = Drain();
            AssertStrictlyIncreasing(running);
            var longestStep = running.Skip(1).Zip(running, (next, previous) => next - previous).Max();
            Assert.That(longestStep, Is.LessThan(Time.fixedDeltaTime * 1e9 + 1000d));

            Time.timeScale = 0f;
            yield return null;
            var stoppedNs = manager.NowNs;
            yield return WaitUntil(() => _received.LastOrDefault() == stoppedNs, "/clock did not deliver the last time.");
            Drain();
            // Three repeats need at least two full intervals. A slow frame can only make them later.
            var stoppedAt = Time.realtimeSinceStartupAsDouble;
            yield return WaitForMessages(3);
            Assert.That(Time.realtimeSinceStartupAsDouble - stoppedAt, Is.GreaterThan(1.9d));
            Assert.That(Drain(), Is.All.EqualTo(stoppedNs));

            Time.timeScale = 1f;
            yield return WaitForMessages(10);
            Assert.That(Drain().Last(), Is.GreaterThan(stoppedNs));
        }

        [UnityTest]
        public IEnumerator PublisherSurvivesChangesOfTheHierarchy()
        {
            CreateManager(FoxgloveTimeSource.Simulation);
            var clock = AddClockPublisher();
            yield return WaitForMessages(5);
            var publisher = NativePublisher(clock);
            Assert.That(publisher, Is.Not.Null);

            var changes = 0;
            void CountChange() => changes++;
            EditorApplication.hierarchyChanged += CountChange;
            yield return WaitUntil(() =>
            {
                Assert.That(NativePublisher(clock), Is.SameAs(publisher));
                Object.Destroy(new GameObject("NativeClockHierarchyChange"));
                return changes >= 3;
            }, "The Editor did not report hierarchy changes.");
            EditorApplication.hierarchyChanged -= CountChange;
        }

        [UnityTest]
        public IEnumerator SystemTimeSourceWarnsOnceAndStartsNoPublisher()
        {
            var warnings = CountWarnings("does not follow Unity game time", out var stopCounting);
            CreateManager(FoxgloveTimeSource.System);
            var clock = AddClockPublisher();
            yield return new WaitForSecondsRealtime(1.5f);
            stopCounting();

            Assert.That(warnings(), Is.EqualTo(1));
            Assert.That(clock.GetComponent<ROS2UnityComponent>() == null, Is.True);
            Assert.That(Drain(), Is.Empty);
        }

        [UnityTest]
        public IEnumerator ClockStopsWhenPlaybackControlTakesOver()
        {
            var manager = CreateManager(FoxgloveTimeSource.Simulation);
            AddClockPublisher();
            yield return WaitForMessages(5);

            Set(manager, "_enablePlaybackControl", true);
            typeof(FoxgloveManager).GetMethod("SetupPlaybackControl", NonPublic).Invoke(manager, null);
            Assert.That(manager.FollowsGameTime, Is.False);
            yield return WaitUntilClockStops();
        }

        [UnityTest]
        public IEnumerator OneInstancePublishesAndTheNextOneContinuesTheClock()
        {
            var manager = CreateManager(FoxgloveTimeSource.Simulation);
            var first = AddClockPublisher();
            yield return WaitForMessages(5);

            LogAssert.Expect(LogType.Warning, new Regex("Another Clock Publisher"));
            var second = AddClockPublisher();
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(NativePublisher(second), Is.Null);
            var fromFirst = Drain();
            AssertStrictlyIncreasing(fromFirst);

            Object.Destroy(first.gameObject);
            yield return WaitUntil(() => NativePublisher(second) != null, "The second instance did not take over.");
            var takeoverNs = manager.NowNs;
            yield return WaitUntil(() => _received.LastOrDefault() > takeoverNs, "The second instance did not publish.");
            var fromSecond = Drain();
            AssertStrictlyIncreasing(fromSecond);
            Assert.That(fromSecond[0], Is.GreaterThan(fromFirst.Last()));

            yield return UnloadScene();
            yield return WaitUntilClockStops();
            yield return LoadScene();
            CreateManager(FoxgloveTimeSource.Simulation);
            AddClockPublisher();
            yield return WaitForMessages(5);
            Assert.That(Drain()[0], Is.GreaterThan(fromSecond.Last()));
        }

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

        private IEnumerator WaitForMessages(int count)
            => WaitUntil(() => _received.Count >= count, "/clock did not deliver " + count + " messages.");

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

        private static Func<int> CountWarnings(string text, out Action stop)
        {
            var count = 0;
            void OnLog(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && message.Contains(text))
                    count++;
            }
            Application.logMessageReceived += OnLog;
            stop = () => Application.logMessageReceived -= OnLog;
            return () => count;
        }

        private static FoxgloveManager CreateManager(FoxgloveTimeSource source)
        {
            var host = new GameObject("NativeClockManager");
            host.SetActive(false);
            var manager = host.AddComponent<FoxgloveManager>();
            Set(manager, "_startOnEnable", false);
            Set(manager, "_timeSource", source);
            host.AddComponent<FoxRunRos2TransportProvider>();
            host.SetActive(true);
            return manager;
        }

        private static Ros2ForUnityClockPublisher AddClockPublisher()
            => new GameObject("NativeClock").AddComponent<Ros2ForUnityClockPublisher>();

        private static object NativePublisher(Ros2ForUnityClockPublisher clock)
            => typeof(Ros2ForUnityClockPublisher).GetField("_publisher", NonPublic).GetValue(clock);

        private static void Set(MonoBehaviour component, string field, object value)
            => component.GetType().GetField(field, NonPublic).SetValue(component, value);
    }
}
#endif
