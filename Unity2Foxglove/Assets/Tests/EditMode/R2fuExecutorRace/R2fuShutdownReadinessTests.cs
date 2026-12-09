// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using ROS2;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity2Foxglove.Tests.EditMode.Ros2ForUnity
{
    [Category("R2fuExecutorRace")]
    public sealed class R2fuShutdownReadinessTests
    {
        private static readonly Type Guard = Type.GetType(
            "Unity2Foxglove.Ros2ForUnity.Editor.Ros2ForUnityRuntimePlayModeGuard, Unity2Foxglove.Ros2ForUnity.Editor", true);
        private static readonly string DomainId = Guid.NewGuid().ToString("N");

        [UnityTest]
        public IEnumerator AssemblyReloadReleasesTheLiveContextAndAllowsANewOwner()
        {
            const string domainKey = "Unity2Foxglove.Tests.R2fuReload.Domain";
            const string stoppedKey = "Unity2Foxglove.Tests.R2fuReload.Stopped";
            if (string.IsNullOrEmpty(SessionState.GetString(domainKey, string.Empty)))
            {
                var envelopeType = RegisterSelectedFoxRunAddOnForReload();
                var core = new ROS2UnityCore();
                try
                {
                    var node = core.CreateNode("u2f_reload_owner");
                    var publisher = node.CreatePublisher<std_msgs.msg.String>("/u2f_reload_owner");
                    var customEndpointsDisposed = OpenFoxRunEndpointsForReload(node, envelopeType);
                    Assert.That(core.Ok(), Is.True);
                    SessionState.SetString(domainKey, DomainId);
                    SessionState.SetBool(stoppedKey, false);
                    AssemblyReloadEvents.beforeAssemblyReload += () =>
                    {
                        var ready = (bool)Guard.GetMethod("IsNativeRuntimeShutdownReady",
                            BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
                        SessionState.SetBool(stoppedKey, ready && publisher.IsDisposed && customEndpointsDisposed());
                    };
                    EditorUtility.RequestScriptReload();
                }
                catch
                {
                    core.Dispose();
                    SessionState.EraseString(domainKey);
                    throw;
                }
            }
            yield return new WaitForDomainReload();
            try
            {
                Assert.That(SessionState.GetString(domainKey, string.Empty), Is.Not.EqualTo(DomainId));
                Assert.That(SessionState.GetBool(stoppedKey, false), Is.True);
                var envelopeType = RegisterSelectedFoxRunAddOnForReload();
                using (var restarted = new ROS2UnityCore())
                {
                    Assert.That(restarted.Ok(), Is.True);
                    if (envelopeType != null)
                        OpenFoxRunEndpointsForReload(restarted.CreateNode("u2f_reload_restarted"), envelopeType);
                }
            }
            finally
            {
                SessionState.EraseString(domainKey);
                SessionState.EraseBool(stoppedKey);
            }
        }

        private static Type RegisterSelectedFoxRunAddOnForReload()
        {
            var catalog = Type.GetType(
                "Unity2Foxglove.FoxRun.CustomRos2Typesupport.FoxRunCustomTypesupportCatalog, Unity2Foxglove.FoxRun.CustomRos2Typesupport");
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("U2F_R2FU_TEST_RMW")))
                Assert.That(catalog, Is.Not.Null, "The runner must select a FoxRun typesupport add-on.");
            if (catalog == null)
                return null;
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(catalog.Assembly);
            Assert.That(package, Is.Not.Null);
            Assert.That(Ros2ForUnityNativePluginBootstrap.RegisterEditorPackagePluginDirectory(package.resolvedPath), Is.True);
            return Type.GetType(
                "unity2foxglove_foxrun_interfaces_v1.msg.Phase181State48D288ED82F1Envelope, unity2foxglove_foxrun_interfaces_v1_assembly",
                throwOnError: true);
        }

        private static Func<bool> OpenFoxRunEndpointsForReload(ROS2Node node, Type envelopeType)
        {
            if (envelopeType == null)
                return () => true;
            var method = typeof(R2fuShutdownReadinessTests).GetMethod(
                nameof(OpenTypedFoxRunEndpointsForReload), BindingFlags.NonPublic | BindingFlags.Static);
            return (Func<bool>)method.MakeGenericMethod(envelopeType).Invoke(null, new object[] { node });
        }

        private static Func<bool> OpenTypedFoxRunEndpointsForReload<T>(ROS2Node node) where T : Message, new()
        {
            const string topic = "/u2f_reload_foxrun";
            var publisher = node.CreatePublisher<T>(topic);
            var subscription = node.CreateSubscription<T>(topic, _ => { });
            Assert.That(publisher.IsDisposed || subscription.IsDisposed, Is.False);
            Debug.Log("Opened selected FoxRun publisher and subscription for domain reload.");
            return () => publisher.IsDisposed && subscription.IsDisposed;
        }

        [Test]
        public void EnvironmentRestorationWaitsForTheLastContextOwner()
        {
            var ready = (Func<bool>)Guard.GetMethod("IsNativeRuntimeShutdownReady",
                BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate(typeof(Func<bool>));
            var restore = (Func<bool>)Guard.GetMethod("RestoreEditorProcessEnvironment",
                BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate(typeof(Func<bool>));
            Assert.That(ready(), Is.True);
            using (var owner = new ROS2UnityCore())
            {
                Assert.That(owner.Ok(), Is.True);
                using (var second = new ROS2UnityCore())
                    Assert.That(ready(), Is.False);
                Assert.That(ready(), Is.False);
                Assert.That(restore(), Is.False);
            }
            Assert.That(ready(), Is.True);
            Assert.That(restore(), Is.True);
        }

        [Test]
        public void ForeignThreadShutdownRetainsBothNodesUntilTheOwnerRetries()
        {
            using (var first = new ROS2UnityCore())
            using (var second = new ROS2UnityCore())
            {
                var firstNode = first.CreateNode("u2f_first_shutdown_probe");
                var secondNode = second.CreateNode("u2f_second_shutdown_probe");
                var firstPublisher = firstNode.CreatePublisher<std_msgs.msg.String>("/u2f_shutdown_first");
                var secondPublisher = secondNode.CreatePublisher<std_msgs.msg.String>("/u2f_shutdown_second");
                var stopped = true;
                Exception failure = null;
                var worker = new System.Threading.Thread(() =>
                {
                    try { stopped = ROS2UnityComponent.StopAllExecutorsForRosShutdown(); }
                    catch (Exception error) { failure = error; }
                });
                worker.Start();
                Assert.That(worker.Join(TimeSpan.FromSeconds(5)), Is.True);
                Assert.That(failure, Is.Null);
                Assert.That(stopped, Is.False);
                Assert.That(firstPublisher.IsDisposed, Is.False);
                Assert.That(secondPublisher.IsDisposed, Is.False);
                var retry = (Func<bool>)typeof(ROS2UnityCore).GetMethod("RetryPendingShutdownsOnCurrentThread",
                    BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate(typeof(Func<bool>));
                Assert.That(retry(), Is.True);
                Assert.That(firstPublisher.IsDisposed, Is.True);
                Assert.That(secondPublisher.IsDisposed, Is.True);
                Assert.That(first.Ok(), Is.False);
                Assert.That(second.Ok(), Is.False);
            }
        }

        [Test]
        public void LoadedRuntimeMustExposeABooleanReadinessProbe()
        {
            var query = (Func<Type, bool>)Guard.GetMethod("ReadShutdownReadiness",
                BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate(typeof(Func<Type, bool>));
            Assert.That(query(null), Is.True);
            Assert.That(query(typeof(object)), Is.False);
            Assert.That(query(typeof(WrongReadinessSignature)), Is.False);
        }

        [Test]
        public void StandaloneContextAcceptsOnlyItsOwnPreviouslyClaimedDistro()
        {
            const string ownerKey = "R2FU_STANDALONE_ROS_DISTRO_OWNER_PID";
            string distro;
            string owner;
            using (var core = new ROS2UnityCore())
            {
                Assert.That(core.Ok(), Is.True);
                distro = Environment.GetEnvironmentVariable("ROS_DISTRO");
                owner = Environment.GetEnvironmentVariable(ownerKey);
            }
            Assert.That(distro, Is.Not.Null.And.Not.Empty);
            Assert.That(owner, Is.EqualTo(System.Diagnostics.Process.GetCurrentProcess().Id.ToString()));
            try
            {
                using (var restarted = new ROS2UnityCore())
                    Assert.That(restarted.Ok(), Is.True);
                Environment.SetEnvironmentVariable("ROS_DISTRO", null);
                Environment.SetEnvironmentVariable(ownerKey, null);
                using (var clean = new ROS2UnityCore())
                    Assert.That(clean.Ok(), Is.True);
                Environment.SetEnvironmentVariable(ownerKey, null);
                AssertStandaloneDistroRejected();
                Environment.SetEnvironmentVariable(ownerKey, "0");
                AssertStandaloneDistroRejected();
                Environment.SetEnvironmentVariable(ownerKey, owner);
                Environment.SetEnvironmentVariable("ROS_DISTRO", distro == "humble" ? "jazzy" : "humble");
                AssertStandaloneDistroRejected();
            }
            finally
            {
                Environment.SetEnvironmentVariable("ROS_DISTRO", distro);
                Environment.SetEnvironmentVariable(ownerKey, owner);
            }
        }

        private static void AssertStandaloneDistroRejected()
        {
            const string error = "You should not source ROS2 in 'ros2-for-unity' standalone build.";
            LogAssert.Expect(LogType.Error, error);
            Assert.That(Assert.Throws<InvalidOperationException>(() => { using (new ROS2UnityCore()) { } }).Message, Is.EqualTo(error));
        }

        [Test]
        public void StandaloneRmwRejectsUnbundledSelectionsBeforeCreatingANativeContext()
        {
            var runtime = typeof(ROS2UnityCore).Assembly.GetType("ROS2.ROS2ForUnity", true);
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
            var generation = runtime.GetField("contextGeneration", flags);
            var before = generation.GetValue(null);
            var previous = Environment.GetEnvironmentVariable("RMW_IMPLEMENTATION");
            try
            {
                const string unsupported = "rmw_unbundled_test";
                Environment.SetEnvironmentVariable("RMW_IMPLEMENTATION", unsupported);
                var error = Assert.Throws<InvalidOperationException>(() => { using (new ROS2UnityCore()) { } });
                StringAssert.Contains("standalone package only includes", error.Message);
                StringAssert.Contains("rmw_fastrtps_cpp", error.Message);
                StringAssert.Contains(unsupported, error.Message);
                Assert.That(generation.GetValue(null), Is.SameAs(before));
                Assert.That(Environment.GetEnvironmentVariable("RMW_IMPLEMENTATION"), Is.EqualTo(unsupported));
            }
            finally
            {
                Environment.SetEnvironmentVariable("RMW_IMPLEMENTATION", previous);
            }
        }

        [Test]
        public void StandaloneRmwUsesItsDefaultAndRetainsExplicitBundledSelections()
        {
            var runtime = typeof(ROS2UnityCore).Assembly.GetType("ROS2.ROS2ForUnity", true);
            var set = (Action<string, string>)runtime.GetMethod("SetProcessEnvironmentVariable",
                BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate(typeof(Action<string, string>));
            var previous = Environment.GetEnvironmentVariable("RMW_IMPLEMENTATION");
            var values = previous == "rmw_zenoh_cpp"
                ? new[] { previous } : new[] { null, "rmw_fastrtps_cpp" };
            try
            {
                foreach (var value in values)
                {
                    set("RMW_IMPLEMENTATION", value ?? string.Empty);
                    using (var core = new ROS2UnityCore())
                    {
                        Assert.That(core.Ok(), Is.True);
                        var expected = value ?? "rmw_fastrtps_cpp";
                        Assert.That(Environment.GetEnvironmentVariable("RMW_IMPLEMENTATION"), Is.EqualTo(expected));
                        Assert.That(Ros2cs.GetRMWImplementation(), Is.EqualTo(expected));
                    }
                }
            }
            finally
            {
                set("RMW_IMPLEMENTATION", previous ?? string.Empty);
            }
        }

        private static class WrongReadinessSignature
        {
            public static string IsShutdownCompleteForEditor() => "yes";
        }
    }
}
