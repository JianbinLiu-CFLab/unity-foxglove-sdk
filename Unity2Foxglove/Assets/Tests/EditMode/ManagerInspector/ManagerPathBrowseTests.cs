// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.EditMode.ManagerInspector
{
    [Category("ManagerPathBrowse")]
    public sealed class ManagerPathBrowseTests
    {
        private GameObject owner;
        private FoxgloveManager manager;
        private Object[] previouslySelected;

        [SetUp]
        public void CreateSelectedManager()
        {
            previouslySelected = Selection.objects;
            owner = new GameObject("Manager Path Browse Fixture");
            owner.SetActive(false);
            manager = owner.AddComponent<FoxgloveManager>();
            Selection.activeObject = owner;
        }

        [TearDown]
        public void RestoreEditorSelection()
        {
            Selection.objects = previouslySelected;
            Object.DestroyImmediate(owner);
        }

        [TestCase("_recordingDirectory", "SelectedRecordings")]
        [TestCase("_replayFilePath", "selected-replay.mcap")]
        [TestCase("_certificatePfxPath", "selected-certificate.pfx")]
        [TestCase("_rootCaFilePath", "selected-root-ca.crt")]
        public void SelectedManagerGameObjectAppliesItsChosenPath(string propertyName, string relativePath)
        {
            using var serialized = new SerializedObject(manager);
            var property = serialized.FindProperty(propertyName);
            var pickerCalls = 0;
            var chosen = Path.Combine(Path.GetDirectoryName(Application.dataPath), relativePath);
            var callback = CreateBrowseCallback(property, () =>
            {
                pickerCalls++;
                return chosen;
            });

            callback();
            serialized.Update();

            Assert.That(pickerCalls, Is.EqualTo(1));
            Assert.That(property.stringValue, Is.EqualTo(relativePath));
        }

        [Test]
        public void ChangingSelectionSkipsTheDelayedPicker()
        {
            using var serialized = new SerializedObject(manager);
            var property = serialized.FindProperty("_replayFilePath");
            var previousPath = property.stringValue;
            var callback = CreateBrowseCallback(property, () =>
            {
                Assert.Fail("The picker opened after the Manager was deselected.");
                return "unexpected.mcap";
            });
            Selection.activeObject = null;

            callback();
            serialized.Update();

            Assert.That(property.stringValue, Is.EqualTo(previousPath));
        }

        [Test]
        public void AssetRootPickerAppliesItsChosenDirectoryWhenSelectionIsElsewhere()
        {
            using var serialized = new SerializedObject(manager);
            var assetRoots = serialized.FindProperty("_assetRoots");
            assetRoots.arraySize = 1;
            serialized.ApplyModifiedProperties();
            var localRoot = assetRoots.GetArrayElementAtIndex(0).FindPropertyRelative("localRoot");
            var chosen = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Assets");
            var callback = CreateBrowseCallback(localRoot, () => chosen, requireSelectedOwner: false);
            Selection.activeObject = null;

            callback();
            serialized.Update();

            Assert.That(localRoot.stringValue, Is.EqualTo("Assets"));
        }

        private static EditorApplication.CallbackFunction CreateBrowseCallback(
            SerializedProperty property, Func<string> pickPath, bool requireSelectedOwner = true)
        {
            var factory = typeof(FoxgloveManagerEditor).GetMethod(
                "CreatePathBrowseCallback", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(factory, Is.Not.Null);
            return (EditorApplication.CallbackFunction)factory.Invoke(null,
                new object[] { property, pickPath, requireSelectedOwner });
        }
    }
}
