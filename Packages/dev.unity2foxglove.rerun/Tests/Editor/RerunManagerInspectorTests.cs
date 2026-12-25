// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Rerun.Editor;
using UnityEditor;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun.EditorTests
{
    public sealed class RerunManagerInspectorTests
    {
        private GameObject _host;
        private FoxgloveManager _manager;

        [SetUp]
        public void PrepareInactiveManager()
        {
            _host = new GameObject(nameof(RerunManagerInspectorTests));
            _host.SetActive(false);
            _manager = _host.AddComponent<FoxgloveManager>();
        }

        [TearDown]
        public void ReleaseManager() => Object.DestroyImmediate(_host);

        [Test]
        public void ManagerOffersRerunAsAPublishOnlyDestination()
        {
            var drawer = FindRerunDrawer();
            Assert.That(drawer, Is.Not.Null);
            Assert.That(drawer.DisplayName, Is.EqualTo("Rerun"));
            Assert.That(drawer.Capabilities, Is.EqualTo(FoxRunTransportCapabilities.Publish));
        }

        [Test]
        public void SelectingRerunAgainKeepsOneProviderAndItsSettings()
        {
            var drawer = FindRerunDrawer();
            Assert.That(drawer, Is.Not.Null);
            drawer.EnsureProvider(_manager);
            var provider = _host.GetComponent<RerunTransportProvider>();
            provider.ConfigureFileOnly("kept", "Recordings/kept.rrd");

            drawer.EnsureProvider(_manager);

            Assert.That(_host.GetComponents<RerunTransportProvider>(), Has.Length.EqualTo(1));
            using var settings = new SerializedObject(provider);
            Assert.That(settings.FindProperty("_applicationId").stringValue, Is.EqualTo("kept"));
        }

        [Test]
        public void UndoRemovesTheProviderAddedBySelection()
        {
            var drawer = FindRerunDrawer();
            Assert.That(drawer, Is.Not.Null);
            Undo.IncrementCurrentGroup();
            drawer.EnsureProvider(_manager);
            Assert.That(_host.GetComponents<RerunTransportProvider>(), Has.Length.EqualTo(1));

            Undo.PerformUndo();

            Assert.That(_host.GetComponents<RerunTransportProvider>(), Is.Empty);
        }

        [TestCase("rerun+http://127.0.0.1:9876/proxy", "--port 9876 --bind 127.0.0.1")]
        [TestCase("rerun+http://localhost:9877/proxy", "--port 9877 --bind 127.0.0.1")]
        [TestCase("rerun+http://[::1]:9878/proxy", "--port 9878 --bind ::1")]
        public void LocalEndpointStartsAViewerOnThatPort(string endpoint, string arguments)
        {
            Assert.That(RerunViewerCommand.TryCreate(endpoint, out var start, out var reason), Is.True, reason);
            Assert.That(start.FileName, Is.EqualTo("rerun"));
            Assert.That(start.Arguments, Is.EqualTo(arguments));
            Assert.That(start.UseShellExecute, Is.EqualTo(Application.platform == RuntimePlatform.WindowsEditor),
                "On Windows a directly created child inherits the Manager's listening socket.");
        }

        [TestCase("rerun+http://192.168.1.5:9876/proxy")]
        [TestCase("rerun+https://127.0.0.1:9876/proxy")]
        [TestCase("rerun+http://127.0.0.1/proxy")]
        [TestCase("http://127.0.0.1:9876/proxy")]
        [TestCase("")]
        public void OtherEndpointsExplainWhyNoViewerOpens(string endpoint)
        {
            Assert.That(RerunViewerCommand.TryCreate(endpoint, out _, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
        }

        [Test]
        public void MissingRerunCommandReturnsInstallAdvice()
        {
            var start = new ProcessStartInfo("unity2foxglove-missing-rerun")
            {
                UseShellExecute = Application.platform == RuntimePlatform.WindowsEditor
            };
            Assert.That(RerunViewerCommand.TryStart(start, out var error), Is.False);
            Assert.That(error, Does.Contain("Install"));
        }

        private static IFoxRunTransportProviderDrawer FindRerunDrawer() =>
            FoxRunTransportProviderDrawerRegistry.Capture()
                .SingleOrDefault(drawer => drawer.TransportId == RerunTransportProvider.ProviderId);
    }
}
