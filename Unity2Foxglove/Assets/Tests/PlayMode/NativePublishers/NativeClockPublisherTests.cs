#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using ROS2;
using ROS2.Internal;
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
        private ROS2Node _listenerNode;
        private Action _cleanup;

        [UnitySetUp]
        public IEnumerator ListenToClock()
        {
            _originalScene = SceneManager.GetActiveScene();
            yield return LoadScene();
            _listener = new GameObject("NativeClockListener");
            Object.DontDestroyOnLoad(_listener);
            var executor = _listener.AddComponent<ROS2UnityComponent>();
            yield return WaitUntil(executor.Ok, "The native R2FU executor did not initialize.");
            _listenerNode = executor.CreateNode("u2f_clock_test_" + Guid.NewGuid().ToString("N"));
            // The R2FU executor takes one message per spin. The default queue of 10 loses messages when a slow frame
            // runs many physics steps.
            using (var qos = new QualityOfServiceProfile(QosPresetProfile.DEFAULT))
            {
                qos.SetHistory(HistoryPolicy.QOS_POLICY_HISTORY_KEEP_LAST, 1000);
                _listenerNode.CreateSubscription<Ros2ForUnityClockMessage>(
                    "/clock",
                    message => _received.Enqueue(message.UnixNanoseconds),
                    qos);
            }
        }

        [UnityTearDown]
        public IEnumerator StopListening()
        {
            _cleanup?.Invoke();
            _cleanup = null;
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
            // A frame has about five physics steps here. DDS may lose a few messages of a slow frame.
            var steps = running.Skip(1).Zip(running, (next, previous) => next - previous).OrderBy(step => step).ToArray();
            Assert.That(steps[steps.Length / 2], Is.LessThan(Time.fixedDeltaTime * 1e9 + 1000d));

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
            _cleanup += () => EditorApplication.hierarchyChanged -= CountChange;
            yield return WaitUntil(() =>
            {
                Assert.That(NativePublisher(clock), Is.SameAs(publisher));
                Object.Destroy(new GameObject("NativeClockHierarchyChange"));
                return changes >= 3;
            }, "The Editor did not report hierarchy changes.");
        }

        [UnityTest]
        public IEnumerator SystemTimeSourceWarnsOnceAndStartsNoPublisher()
        {
            var warnings = CountWarnings("does not follow Unity game time");
            CreateManager(FoxgloveTimeSource.System);
            var clock = AddClockPublisher();
            yield return new WaitForSecondsRealtime(1.5f);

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

        [UnityTest]
        public IEnumerator BusyExecutorDelaysOnlyTheRemovalOfTheOldPublisher([Values] bool deactivateGameObject)
        {
            CreateManager(FoxgloveTimeSource.Simulation);
            var first = AddClockPublisher();
            yield return WaitForMessages(5);
            var oldPublisher = NativePublisher(first);
            var release = new ManualResetEventSlim();
            yield return KeepExecutorBusy(first, release);

            var stopwatch = Stopwatch.StartNew();
            if (deactivateGameObject)
                first.gameObject.SetActive(false);
            else
                first.enabled = false;
            Assert.That(stopwatch.ElapsedMilliseconds, Is.LessThan(200), "Unity waited for the callback.");
            Assert.That(oldPublisher.IsDisposed, Is.False);
            Drain();
            AddClockPublisher();
            yield return WaitForMessages(5);
            Assert.That(oldPublisher.IsDisposed, Is.False);

            release.Set();
            yield return WaitUntil(() => oldPublisher.IsDisposed, "The old publisher was never removed.");
        }

        [UnityTest]
        public IEnumerator ClockRestartsWhileAndAfterItsExecutorIsBusy()
        {
            CreateManager(FoxgloveTimeSource.Simulation);
            var clock = AddClockPublisher();
            yield return WaitForMessages(5);
            var release = new ManualResetEventSlim();
            yield return KeepExecutorBusy(clock, release);

            clock.enabled = false;
            clock.enabled = true;
            Drain();
            yield return WaitForMessages(5);

            // The executor has not seen the new node yet, so the component keeps it and its name for now.
            clock.enabled = false;
            clock.enabled = true;
            yield return WaitUntilClockStops();
            release.Set();
            yield return WaitForMessages(5);
        }

        [UnityTest]
        public IEnumerator NodeRemovalEndsWhenItLeavesTheMainThread()
        {
            CreateManager(FoxgloveTimeSource.Simulation);
            var clock = AddClockPublisher();
            yield return WaitForMessages(5);
            yield return KeepExecutorBusy(clock, new ManualResetEventSlim());

            var unityContext = SynchronizationContext.Current;
            var otherThreads = new ThreadPoolContext();
            SynchronizationContext.SetSynchronizationContext(otherThreads);
            clock.enabled = false;
            SynchronizationContext.SetSynchronizationContext(unityContext);

            Assert.That(otherThreads.Completed, Is.False);
            yield return WaitUntil(() => otherThreads.Completed, "The removal still runs on another thread.");
        }

        [UnityTest]
        public IEnumerator ClockContinuesAfterItsNativeObjectsAreGone([Values] bool destroyRos2Component)
        {
            CreateManager(FoxgloveTimeSource.Simulation);
            var clock = AddClockPublisher();
            yield return WaitForMessages(5);
            var publisher = NativePublisher(clock);

            if (destroyRos2Component)
                Object.Destroy(clock.GetComponent<ROS2UnityComponent>());
            else
                publisher.Dispose();
            yield return WaitUntil(
                () => NativePublisher(clock) != null && NativePublisher(clock) != publisher,
                "The clock did not create a new publisher.");
            Drain();
            yield return WaitForMessages(5);
        }

        [UnityTest]
        public IEnumerator InstanceWithoutANodeDoesNotBlockAnotherAndTriesAgain()
        {
            CreateManager(FoxgloveTimeSource.Simulation);
            var failures = CountWarnings("already exists");
            var first = AddClockPublisher();
            var ros2Unity = first.gameObject.AddComponent<ROS2UnityComponent>();
            var sameName = ros2Unity.CreateNode("u2f_clock_" + unchecked((uint)first.GetInstanceID()).ToString("x8"));
            yield return WaitUntil(() => failures() > 0, "Creating the node did not fail.");
            Assert.That(Get(first, "_message"), Is.Null);

            var second = AddClockPublisher();
            yield return WaitForMessages(5);
            Assert.That(NativePublisher(first), Is.Null);

            ros2Unity.RemoveNode(sameName);
            Object.Destroy(second.gameObject);
            yield return WaitUntil(() => NativePublisher(first) != null, "The first instance did not try again.");
            Drain();
            yield return WaitForMessages(5);
        }

        [UnityTest]
        public IEnumerator InstanceThatFailsToPublishDoesNotBlockAnother()
        {
            CreateManager(FoxgloveTimeSource.Simulation);
            var first = AddClockPublisher();
            yield return WaitForMessages(5);
            var second = AddClockPublisher();

            ((IDisposable)Get(first, "_message")).Dispose();
            yield return WaitUntil(() => NativePublisher(second) != null, "The second instance did not take over.");
            Drain();
            yield return WaitForMessages(5);
            Assert.That(NativePublisher(first), Is.Null);
        }

        [UnityTest]
        public IEnumerator SeveralManagersNeedAnExplicitChoice()
        {
            var system = CreateManager(FoxgloveTimeSource.System);
            var simulation = CreateManager(FoxgloveTimeSource.Simulation);
            var ambiguous = CountWarnings("several FoxgloveManagers");
            var notSimulation = CountWarnings("does not follow Unity game time");
            var clock = AddClockPublisher();
            yield return new WaitForSecondsRealtime(1f);
            Assert.That((ambiguous(), notSimulation()), Is.EqualTo((1, 0)));
            Assert.That(NativePublisher(clock), Is.Null);

            Set(clock, "_manager", simulation);
            yield return WaitForMessages(5);

            // Every stop has its own warning, also when the reason is the same as before.
            for (var stops = 1; stops <= 2; stops++)
            {
                Set(clock, "_manager", system);
                yield return WaitUntilClockStops();
                Assert.That((ambiguous(), notSimulation()), Is.EqualTo((1, stops)));
                Set(clock, "_manager", simulation);
                yield return WaitForMessages(5);
            }

            simulation.GetComponent<FoxRunRos2TransportProvider>().enabled = false;
            yield return WaitUntilClockStops();
        }

        [UnityTest]
        public IEnumerator InstanceThatCannotPublishDoesNotBlockAnother()
        {
            var system = CreateManager(FoxgloveTimeSource.System);
            var simulation = CreateManager(FoxgloveTimeSource.Simulation);
            var first = AddClockPublisher();
            Set(first, "_manager", system);
            yield return new WaitForSecondsRealtime(0.5f);
            var second = AddClockPublisher();
            Set(second, "_manager", simulation);
            yield return WaitForMessages(5);

            Set(first, "_manager", simulation);
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(NativePublisher(first), Is.Null);

            // The publishing instance stays enabled but can no longer publish.
            Set(second, "_manager", system);
            yield return WaitUntil(() => NativePublisher(first) != null, "The first instance did not take over.");
            Drain();
            yield return WaitForMessages(5);
            Assert.That(NativePublisher(second), Is.Null);
        }

        [Test]
        public void DisposedMessageRefusesNativeAccess()
        {
            var message = new Ros2ForUnityClockMessage { UnixNanoseconds = 1_500_000_000UL };
            var native = (MessageInternals)message;
            native.WriteNativeMessage();
            message.UnixNanoseconds = 0UL;
            native.ReadNativeMessage();
            Assert.That(message.UnixNanoseconds, Is.EqualTo(1_500_000_000UL));

            message.Dispose();
            message.Dispose();
            Assert.That(message.IsDisposed, Is.True);
            Assert.Throws<ObjectDisposedException>(() => _ = native.Handle);
            Assert.Throws<ObjectDisposedException>(native.ReadNativeMessage);
            Assert.Throws<ObjectDisposedException>(native.WriteNativeMessage);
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
            host.AddComponent<FoxRunRos2TransportProvider>();
            host.SetActive(true);
            return manager;
        }

        private static Ros2ForUnityClockPublisher AddClockPublisher()
            => new GameObject("NativeClock").AddComponent<Ros2ForUnityClockPublisher>();

        private static IPublisherBase NativePublisher(Ros2ForUnityClockPublisher clock)
            => (IPublisherBase)Get(clock, "_publisher");

        private static object Get(Ros2ForUnityClockPublisher clock, string field)
            => typeof(Ros2ForUnityClockPublisher).GetField(field, NonPublic).GetValue(clock);

        private static void Set(MonoBehaviour component, string field, object value)
            => component.GetType().GetField(field, NonPublic).SetValue(component, value);
    }
}
#endif
