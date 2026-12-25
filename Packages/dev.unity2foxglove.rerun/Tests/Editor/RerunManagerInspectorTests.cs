// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Linq;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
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

        private static IFoxRunTransportProviderDrawer FindRerunDrawer() =>
            FoxRunTransportProviderDrawerRegistry.Capture()
                .SingleOrDefault(drawer => drawer.TransportId == RerunTransportProvider.ProviderId);
    }
}
