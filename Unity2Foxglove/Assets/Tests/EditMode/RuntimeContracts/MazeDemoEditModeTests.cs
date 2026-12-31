// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Assets/Tests/EditMode/RuntimeContracts
// Purpose: Unity EditMode behavioral tests for Virtual LiDAR Maze Demo scene builder and bootstrap.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Sensors.Lidar;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.EditMode.RuntimeContracts
{
    public sealed class MazeDemoEditModeTests
    {
        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags NonPublicStatic = BindingFlags.Static | BindingFlags.NonPublic;

        private readonly List<GameObject> _createdObjects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (var i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                    Object.DestroyImmediate(_createdObjects[i]);
            }

            _createdObjects.Clear();
        }

        [Test]
        public void MazeDemoBootstrapAndSceneBuilderWireReplayObjectAdapterFrameOverrides()
        {
            var bootstrapType = Type.GetType(
                "Unity.FoxgloveSDK.Samples.LidarMaze.VirtualLidarMazeDemoBootstrap, Assembly-CSharp",
                throwOnError: false);
            var builderType = Type.GetType(
                "Unity.FoxgloveSDK.Samples.LidarMaze.EditorTools.VirtualLidarMazeDemoSceneBuilder, Assembly-CSharp-Editor",
                throwOnError: false);
            Assert.That(bootstrapType, Is.Not.Null, "Could not resolve VirtualLidarMazeDemoBootstrap in Assembly-CSharp.");
            Assert.That(builderType, Is.Not.Null, "Could not resolve VirtualLidarMazeDemoSceneBuilder in Assembly-CSharp-Editor.");

            VerifyMazeDemoConfigureReplayAdapter(bootstrapType, "BootstrapHost");
            VerifyMazeDemoConfigureReplayAdapter(builderType, "SceneBuilderHost");
        }

        [Test]
        public void MazeDemoSceneBuilderBuildsTheWholeScene()
            => VerifyMazeDemoScene(() => Type.GetType(
                    "Unity.FoxgloveSDK.Samples.LidarMaze.EditorTools.VirtualLidarMazeDemoSceneBuilder, Assembly-CSharp-Editor",
                    throwOnError: true)
                .GetMethod("BuildScene").Invoke(null, null),
                clearsStaleBootstrap: true);

        [Test]
        public void MazeDemoBootstrapBuildsTheWholeScene()
            => VerifyMazeDemoScene(() => InvokeNonPublic(
                CreateObject("DemoBootstrap", active: false).AddComponent(Type.GetType(
                    "Unity.FoxgloveSDK.Samples.LidarMaze.VirtualLidarMazeDemoBootstrap, Assembly-CSharp",
                    throwOnError: true)),
                "Start"));

        private void VerifyMazeDemoScene(Action build, bool clearsStaleBootstrap = false)
        {
            var previousScene = SceneManager.GetActiveScene();
            var previousRoots = previousScene.IsValid() && previousScene.isLoaded
                ? previousScene.GetRootGameObjects()
                : Array.Empty<GameObject>();
            Scene otherScene = default;
            Scene testScene = default;
            var bootstrapType = Type.GetType(
                "Unity.FoxgloveSDK.Samples.LidarMaze.VirtualLidarMazeDemoBootstrap, Assembly-CSharp",
                throwOnError: true);

            try
            {
                otherScene = OpenEmptyScene();
                testScene = OpenEmptyScene();
                Assert.That(SceneManager.SetActiveScene(otherScene), Is.True);
                var otherSceneBootstrap = new GameObject("OtherSceneBootstrap");
                otherSceneBootstrap.AddComponent(bootstrapType);

                Assert.That(SceneManager.SetActiveScene(testScene), Is.True);
                GameObject activeSceneBootstrap = null;
                if (clearsStaleBootstrap)
                {
                    activeSceneBootstrap = new GameObject("StaleBootstrapHolder");
                    activeSceneBootstrap.AddComponent(bootstrapType);
                }

                build();

                Assert.That(otherSceneBootstrap != null, Is.True,
                    "Maze Demo build destroyed a bootstrap in another loaded scene.");
                Assert.That(otherSceneBootstrap.scene, Is.EqualTo(otherScene));
                if (clearsStaleBootstrap)
                    Assert.That(activeSceneBootstrap == null, Is.True,
                        "BuildScene did not remove a stale bootstrap from the active scene.");
                if (previousScene.IsValid() && previousScene.isLoaded)
                    Assert.That(previousScene.GetRootGameObjects(), Is.EqualTo(previousRoots));

                var built = testScene.GetRootGameObjects();
                var manager = built.SelectMany(root => root.GetComponentsInChildren<FoxgloveManager>(true)).Single();
                var lidar = built.SelectMany(root => root.GetComponentsInChildren<VirtualLidar>(true)).Single();
                Assert.That(GetField<FoxgloveManager>(lidar, "_manager"), Is.SameAs(manager));
                Assert.That(
                    GetField<FoxglovePointCloudPublisher>(lidar, "_pointCloudPublisher"),
                    Is.SameAs(built.SelectMany(
                        root => root.GetComponentsInChildren<FoxglovePointCloudPublisher>(true)).Single()));
            }
            finally
            {
                if (previousScene.IsValid() && previousScene.isLoaded)
                    SceneManager.SetActiveScene(previousScene);
                CloseAndDelete(testScene);
                CloseAndDelete(otherScene);
            }
        }

        /// <summary>
        /// Opens an emptied copy of the active scene, because Unity cannot add a new scene while the test runner's
        /// untitled scene is open, and opens only scenes under Assets.
        /// </summary>
        private static Scene OpenEmptyScene()
        {
            var path = AssetDatabase.GenerateUniqueAssetPath("Assets/MazeDemoTestScene.unity");
            Assert.That(EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), path, saveAsCopy: true), Is.True);
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            foreach (var root in scene.GetRootGameObjects())
                Object.DestroyImmediate(root);
            return scene;
        }

        private static void CloseAndDelete(Scene scene)
        {
            if (!scene.IsValid())
                return;

            var path = scene.path;
            EditorSceneManager.CloseScene(scene, removeScene: true);
            AssetDatabase.DeleteAsset(path);
        }

        private void VerifyMazeDemoConfigureReplayAdapter(Type targetType, string hostName)
        {
            var configure = targetType.GetMethod("ConfigureReplayAdapter", NonPublicStatic);
            Assert.That(configure, Is.Not.Null, targetType.FullName + ".ConfigureReplayAdapter not found.");

            var mgrGo = CreateObject(hostName + "_Manager", active: false);
            var manager = mgrGo.AddComponent<FoxgloveManager>();
            SetField(manager, "_startOnEnable", false);

            var vehicle = CreateObject(hostName + "_Vehicle", active: false).transform;
            var sensorUnit = CreateObject(hostName + "_SensorUnit", active: false).transform;
            var lidarMount = CreateObject(hostName + "_Lidar", active: false).transform;
            var imuMount = CreateObject(hostName + "_Imu", active: false).transform;
            var cameraMount = CreateObject(hostName + "_Camera", active: false).transform;

            configure.Invoke(null, new object[] { mgrGo, manager, vehicle, sensorUnit, lidarMount, imuMount, cameraMount });

            var adapter = mgrGo.GetComponent<FoxgloveReplayObjectAdapter>();
            Assert.That(adapter, Is.Not.Null, targetType.Name + " did not attach FoxgloveReplayObjectAdapter.");
            Assert.That(GetField<FoxgloveManager>(adapter, "_manager"), Is.SameAs(manager));

            var overrides = GetField<FoxgloveReplayObjectAdapter.FrameMapping[]>(adapter, "_frameOverrides");
            Assert.That(overrides, Is.Not.Null);
            var map = overrides.ToDictionary(m => m.ChildFrameId, m => m.Target, StringComparer.Ordinal);
            Assert.That(map.Count, Is.EqualTo(5));
            Assert.That(map["base_link"], Is.SameAs(vehicle));
            Assert.That(map["os_sensor"], Is.SameAs(sensorUnit));
            Assert.That(map["os_lidar"], Is.SameAs(lidarMount));
            Assert.That(map["os_imu"], Is.SameAs(imuMount));
            Assert.That(map["os_camera"], Is.SameAs(cameraMount));
        }

        private GameObject CreateObject(string name, bool active)
        {
            var go = new GameObject(name);
            go.SetActive(active);
            _createdObjects.Add(go);
            return go;
        }

        private static void SetField(object target, string name, object value)
        {
            var field = FindField(target.GetType(), name);
            Assert.That(field, Is.Not.Null, "Missing field: " + name);
            field.SetValue(target, value);
        }

        private static T GetField<T>(object target, string name)
        {
            var field = FindField(target.GetType(), name);
            Assert.That(field, Is.Not.Null, "Missing field: " + name);
            return (T)field.GetValue(target);
        }

        private static FieldInfo FindField(Type type, string name)
        {
            while (type != null)
            {
                var field = type.GetField(name, NonPublicInstance);
                if (field != null)
                    return field;
                type = type.BaseType;
            }

            return null;
        }

        private static object InvokeNonPublic(object target, string methodName, params object[] args)
        {
            var method = target.GetType().GetMethod(methodName, NonPublicInstance);
            Assert.That(method, Is.Not.Null, "Missing method: " + methodName);
            return method.Invoke(target, args);
        }
    }
}
