#if UNITY_EDITOR_WIN
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity2Foxglove.Tests.PlayMode.Ros2ForUnity
{
    [Category("DirectoryValidationMigration")]
    public sealed class NativeOutputPolicySelectionTests
    {
        [UnityTest]
        [Category("NativeBridgeDelivery")]
        [Category("NativeOutputPolicySelection")]
        public IEnumerator NativeOutputPolicyRechecksManagersAfterNegativeSelection()
        {
            var suppressed = new List<(
                FoxgloveManager Manager,
                bool ComponentEnabled,
                bool GameObjectActive)>();
            var managerWithoutProvider = new GameObject(
                "NativeOutputPolicyManagerWithoutProvider");
            var managerWithProvider = new GameObject(
                "NativeOutputPolicyManagerWithProvider");

            try
            {
                managerWithoutProvider.SetActive(false);
                managerWithProvider.SetActive(false);
                foreach (var existingManager in Object.FindObjectsByType<FoxgloveManager>(
                    FindObjectsInactive.Include,
                    FindObjectsSortMode.None))
                {
                    suppressed.Add((
                        existingManager,
                        existingManager.enabled,
                        existingManager.gameObject.activeSelf));
                    existingManager.enabled = false;
                    existingManager.gameObject.SetActive(false);
                }

                var firstManager = managerWithoutProvider.AddComponent<FoxgloveManager>();
                ConfigureManagerStartup(firstManager);
                managerWithoutProvider.SetActive(true);

                var secondManager = managerWithProvider.AddComponent<FoxgloveManager>();
                ConfigureManagerStartup(secondManager);
                secondManager.enabled = false;
                managerWithProvider.AddComponent<TerunRos2TransportProvider>();
                managerWithProvider.SetActive(true);

                Assert.That(Ros2NativeOutputPolicy.Enabled, Is.False);

                secondManager.enabled = true;
                Assert.That(Ros2NativeOutputPolicy.Enabled, Is.True);
            }
            finally
            {
                Object.Destroy(managerWithoutProvider);
                Object.Destroy(managerWithProvider);
                foreach (var item in suppressed)
                {
                    if (item.Manager == null)
                        continue;
                    item.Manager.gameObject.SetActive(item.GameObjectActive);
                    item.Manager.enabled = item.ComponentEnabled;
                }
            }

            yield return null;
        }

        [UnityTest]
        [Category("NativeBridgeDelivery")]
        [Category("NativeOutputPolicySelection")]
        public IEnumerator NativeOutputPolicyRefreshesAfterManagerCollectionChanges()
        {
            var managerAObject = new GameObject(
                "NativeOutputPolicyInitialManager");
            var managerBObject = new GameObject(
                "NativeOutputPolicyReplacementManager");

            try
            {
                managerAObject.SetActive(false);
                managerBObject.SetActive(false);
                var managerA = managerAObject.AddComponent<FoxgloveManager>();
                ConfigureManagerStartup(managerA);
                managerAObject.SetActive(true);
                // A bridge may already have cached the standalone result for the frame without a Manager.
                yield return null;
                Assert.That(Ros2NativeOutputPolicy.Enabled, Is.False);

                var managerB = managerBObject.AddComponent<FoxgloveManager>();
                ConfigureManagerStartup(managerB);
                managerBObject.SetActive(true);
                managerAObject.SetActive(false);

                Assert.That(Ros2NativeOutputPolicy.Enabled, Is.False);
            }
            finally
            {
                Object.Destroy(managerAObject);
                Object.Destroy(managerBObject);
            }

            yield return null;
        }

        [UnityTest]
        [Category("NativeBridgeDelivery")]
        [Category("NativeOutputPolicySelection")]
        public IEnumerator NativeOutputPolicyRejectsUnattachedProvider()
        {
            var suppressed = new List<(
                FoxgloveManager Manager,
                bool ComponentEnabled,
                bool GameObjectActive)>();
            var host = new GameObject("NativeOutputPolicyUnattachedProvider");

            try
            {
                foreach (var existingManager in Object.FindObjectsByType<FoxgloveManager>(
                    FindObjectsInactive.Include,
                    FindObjectsSortMode.None))
                {
                    suppressed.Add((
                        existingManager,
                        existingManager.enabled,
                        existingManager.gameObject.activeSelf));
                    existingManager.enabled = false;
                    existingManager.gameObject.SetActive(false);
                }

                host.AddComponent<TerunRos2TransportProvider>();
                var manager = host.AddComponent<FoxgloveManager>();
                ConfigureManagerStartup(manager);
                Assert.That(Ros2NativeOutputPolicy.Enabled, Is.False);
            }
            finally
            {
                Object.Destroy(host);
                foreach (var item in suppressed)
                {
                    if (item.Manager == null)
                        continue;
                    item.Manager.gameObject.SetActive(item.GameObjectActive);
                    item.Manager.enabled = item.ComponentEnabled;
                }
            }

            yield return null;
        }

        [UnityTest]
        [Category("NativeBridgeDelivery")]
        [Category("NativeOutputPolicySelection")]
        public IEnumerator NativeOutputPolicyReusesStandaloneResultWithinOneFrame()
        {
            yield return null;
            Assume.That(
                Object.FindObjectsByType<FoxgloveManager>(
                    FindObjectsInactive.Include,
                    FindObjectsSortMode.None),
                Is.Empty);
            var host = new GameObject("NativeOutputPolicyLateManager");

            try
            {
                host.SetActive(false);
                Assert.That(Ros2NativeOutputPolicy.Enabled, Is.True);

                var manager = host.AddComponent<FoxgloveManager>();
                ConfigureManagerStartup(manager);
                host.SetActive(true);
                Assert.That(Ros2NativeOutputPolicy.Enabled, Is.True);

                yield return null;
                Assert.That(Ros2NativeOutputPolicy.Enabled, Is.False);
            }
            finally
            {
                Object.Destroy(host);
            }

            yield return null;
        }

        [UnityTest]
        [Category("NativeBridgeDelivery")]
        [Category("NativeOutputPolicySelection")]
        public IEnumerator DisabledProviderIsMissingFromTheManagerSession()
        {
            var managerObject = new GameObject("NativeDisabledProviderManager");
            try
            {
                managerObject.SetActive(false);
                var manager = managerObject.AddComponent<FoxgloveManager>();
                ConfigureManagerStartup(manager);
                manager.ConfigureTerunTransports(
                    new[] { "unity2foxglove.r2fu" }, subscriptionsEnabled: false, subscribeTransportId: null);
                managerObject.AddComponent<TerunRos2TransportProvider>().enabled = false;
                LogAssert.Expect(LogType.Warning, new Regex(
                    "Transport session capture failed closed for 'unity2foxglove\\.r2fu'"));

                managerObject.SetActive(true);
                yield return null;

                Assert.That(manager.ActiveTerunTransportSession, Is.Null);
                Assert.That(manager.LastTerunTransportSessionCaptureError.Value.Code,
                    Is.EqualTo(TerunTransportSessionCaptureFailure.Missing));
            }
            finally
            {
                Object.Destroy(managerObject);
            }

            yield return null;
        }

        private static void ConfigureManagerStartup(FoxgloveManager manager)
        {
            var field = typeof(FoxgloveManager).GetField(
                "_startOnEnable",
                System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, "_startOnEnable");
            field.SetValue(manager, false);
        }
    }
}
#endif
