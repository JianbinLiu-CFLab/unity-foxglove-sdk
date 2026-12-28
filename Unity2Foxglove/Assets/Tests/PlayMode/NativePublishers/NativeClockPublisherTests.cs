#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Concurrent;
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
    public sealed partial class NativeClockPublisherTests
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
            var manager = CreateManager(FoxgloveTimeSource.Simulation);
            var capWarnings = CountWarnings("Too many ROS2 /clock nodes");
            var clock = AddClockPublisher();
            yield return WaitForMessages(5);
            var firstPublisher = NativePublisher(clock);
            Assert.That(firstPublisher, Is.Not.Null);
            var release = new ManualResetEventSlim();
            yield return KeepExecutorBusy(clock, release);

            // First restart: old node is still in the executing snapshot and waits in pendingNodeDisposals / Ros2cs.
            clock.enabled = false;
            clock.enabled = true;
            var afterFirstRestartNs = manager.NowNs;
            Drain();
            yield return WaitUntil(
                () => NativePublisher(clock) != null && !ReferenceEquals(NativePublisher(clock), firstPublisher),
                "The clock did not create a new publisher after the first restart while the executor was busy.");
            var secondPublisher = NativePublisher(clock);
            Assert.That(firstPublisher.IsDisposed, Is.False);
            yield return WaitForFreshMessages(5, afterFirstRestartNs);

            // Second restart: the executor has not seen the new node yet, so TryRemoveNode keeps it registered for now.
            clock.enabled = false;
            clock.enabled = true;
            var afterSecondRestartNs = manager.NowNs;
            Drain();
            yield return WaitUntil(
                () => NativePublisher(clock) != null && !ReferenceEquals(NativePublisher(clock), secondPublisher),
                "The clock did not create a new publisher after the second restart while the executor was busy.");
            var thirdPublisher = NativePublisher(clock);
            Assert.That(firstPublisher.IsDisposed, Is.False);
            Assert.That(secondPublisher.IsDisposed, Is.False);
            yield return WaitForFreshMessages(5, afterSecondRestartNs);

            // Third restart reaches the third pending node; fourth disable hits the pending-node cap (4).
            clock.enabled = false;
            clock.enabled = true;
            yield return WaitUntil(
                () => NativePublisher(clock) != null && !ReferenceEquals(NativePublisher(clock), thirdPublisher),
                "The clock did not create a fourth publisher while the executor was busy.");
            var fourthPublisher = NativePublisher(clock);

            clock.enabled = false;
            clock.enabled = true;
            yield return WaitUntil(() => capWarnings() > 0, "The pending-node cap warning was not logged.");
            Assert.That(NativePublisher(clock), Is.Null);
            yield return WaitUntilClockStops();

            release.Set();
            yield return WaitUntil(
                () => firstPublisher.IsDisposed
                      && secondPublisher.IsDisposed
                      && thirdPublisher.IsDisposed
                      && fourthPublisher.IsDisposed,
                "Pending clock publishers were not released after the executor became free.");
            var recoveredNs = manager.NowNs;
            yield return WaitUntil(
                () => NativePublisher(clock) != null,
                "The clock did not recover after the executor became free.");
            yield return WaitForFreshMessages(5, recoveredNs);

            // Once pending nodes are gone, a clean restart returns to the base node name.
            var recoveredPublisher = NativePublisher(clock);
            clock.enabled = false;
            yield return WaitUntil(
                () => recoveredPublisher.IsDisposed,
                "The recovered publisher was not released after the executor became free.");
            clock.enabled = true;
            yield return WaitUntil(
                () => NativePublisher(clock) != null && !ReferenceEquals(NativePublisher(clock), recoveredPublisher),
                "The clock did not restart cleanly after the executor became free.");
            var expectedBaseName = "u2f_clock_" + unchecked((uint)clock.GetInstanceID()).ToString("x8");
            Assert.That(((ROS2Node)Get(clock, "_node")).name, Is.EqualTo(expectedBaseName));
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

            simulation.GetComponent<TerunRos2TransportProvider>().enabled = false;
            yield return WaitUntilClockStops();
        }

        [UnityTest]
        public IEnumerator ShutdownGivesNoWarningAboutSeveralManagers()
        {
            CreateManager(FoxgloveTimeSource.Simulation);
            CreateManager(FoxgloveTimeSource.Simulation);
            var ambiguous = CountWarnings("several FoxgloveManagers");
            _cleanup += () => SetApplicationQuitting(false);
            SetApplicationQuitting(true);
            var hierarchyChanged = false;
            void OnHierarchyChanged() => hierarchyChanged = true;
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            _cleanup += () => EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            AddClockPublisher();
            yield return WaitUntil(() => hierarchyChanged, "The Editor did not report a hierarchy change.");
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(ambiguous(), Is.Zero);

            SetApplicationQuitting(false);
            yield return WaitUntil(() => ambiguous() == 1, "Several Managers gave no warning.");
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
    }
}
#endif
