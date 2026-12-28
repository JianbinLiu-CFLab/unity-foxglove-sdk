// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.EditMode.ManagerInspector
{
    [Category("DirectoryValidationMigration")]
    public sealed class ManagerInspectorRegistrationTests
    {
        private GameObject _owner;
        private FoxgloveManager _manager;

        [SetUp]
        public void SetUpManagerInspectorTarget()
        {
            _owner = new GameObject(nameof(ManagerInspectorRegistrationTests));
            _owner.SetActive(false);
            _manager = _owner.AddComponent<FoxgloveManager>();
        }

        [TearDown]
        public void ReleaseManagerInspectorTarget()
        {
            Object.DestroyImmediate(_owner);
        }

        [Test]
        public void UnitySelectsTheSdkEditorForFoxgloveManager()
        {
            AssertSingleRegistration<CustomEditor>(typeof(FoxgloveManager), typeof(FoxgloveManagerEditor));

            var editor = UnityEditor.Editor.CreateEditor(_manager);
            try
            {
                Assert.That(editor, Is.TypeOf<FoxgloveManagerEditor>());
                Assert.That(editor.target, Is.SameAs(_manager));
            }
            finally
            {
                Object.DestroyImmediate(editor);
            }
        }

        [Test]
        public void InspectorInstancesRestoreTheirOwnFoldoutState()
        {
            const string prefix = "Unity2Foxglove.FoxgloveManagerEditor.Foldout.";
            var foldouts = new[]
            {
                (Field: "_connectionSecurityExpanded", Session: "ConnectionSecurity"),
                (Field: "_dataTransportExpanded", Session: "DataTransport"),
                (Field: "_dataTransportPublishExpanded", Session: "DataTransportPublish"),
                (Field: "_dataTransportSubscribeExpanded", Session: "DataTransportSubscribe"),
                (Field: "_mcapExpanded", Session: "Mcap"),
                (Field: "_terunServicesExpanded", Session: "TerunServices"),
                (Field: "_schemaEvidenceAdvancedExpanded", Session: "SchemaEvidenceAdvanced"),
                (Field: "_remoteFileAccessExpanded", Session: "RemoteFileAccess"),
                (Field: "_diagnosticsExpanded", Session: "Diagnostics"),
            };
            var keys = foldouts.Select(foldout => prefix + foldout.Session).ToArray();
            var saved = keys.Select(key =>
            {
                var value = SessionState.GetBool(key, false);
                return (Value: value, IsSet: value == SessionState.GetBool(key, !value));
            }).ToArray();

            UnityEditor.Editor closed = null;
            UnityEditor.Editor opened = null;
            try
            {
                foreach (var key in keys)
                    SessionState.SetBool(key, false);
                closed = UnityEditor.Editor.CreateEditor(_manager);

                foreach (var key in keys)
                    SessionState.SetBool(key, true);
                opened = UnityEditor.Editor.CreateEditor(_manager);

                Assert.That(closed, Is.TypeOf<FoxgloveManagerEditor>());
                Assert.That(opened, Is.TypeOf<FoxgloveManagerEditor>());
                const BindingFlags fields = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.NonPublic;
                foreach (var foldout in foldouts)
                {
                    var field = typeof(FoxgloveManagerEditor).GetField(foldout.Field, fields);
                    Assert.That(field, Is.Not.Null, foldout.Field);
                    Assert.That(field.IsPrivate, Is.True, foldout.Field);
                    Assert.That(field.FieldType, Is.EqualTo(typeof(bool)), foldout.Field);
                    Assert.That(field.GetValue(closed), Is.False, foldout.Field);
                    Assert.That(field.GetValue(opened), Is.True, foldout.Field);
                }
            }
            finally
            {
                Object.DestroyImmediate(opened);
                Object.DestroyImmediate(closed);

                for (var index = 0; index < keys.Length; index++)
                {
                    if (saved[index].IsSet)
                        SessionState.SetBool(keys[index], saved[index].Value);
                    else
                        SessionState.EraseBool(keys[index]);
                }
            }
        }

        [Test]
        public void AssetRootDrawerControlsTheSerializedFoldoutHeight()
        {
            AssertSingleRegistration<CustomPropertyDrawer>(typeof(AssetRootDefinition), typeof(AssetRootDefinitionDrawer));

            using var serialized = new SerializedObject(_manager);
            var assetRoots = serialized.FindProperty("_assetRoots");
            assetRoots.arraySize = 1;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var root = assetRoots.GetArrayElementAtIndex(0);
            var wasExpanded = root.isExpanded;
            try
            {
                root.isExpanded = false;
                var collapsedHeight = EditorGUI.GetPropertyHeight(root, GUIContent.none, includeChildren: false);
                root.isExpanded = true;
                var expandedHeight = EditorGUI.GetPropertyHeight(root, GUIContent.none, includeChildren: false);

                Assert.That(expandedHeight, Is.GreaterThan(collapsedHeight));
            }
            finally
            {
                root.isExpanded = wasExpanded;
            }
        }

        private static void AssertSingleRegistration<TAttribute>(Type targetType, Type expectedType)
            where TAttribute : Attribute
        {
            var registered = TypeCache.GetTypesWithAttribute<TAttribute>()
                .Where(candidate => candidate.Assembly == expectedType.Assembly)
                .Where(candidate => candidate.GetCustomAttributesData().Any(attribute =>
                    attribute.AttributeType == typeof(TAttribute)
                    && attribute.ConstructorArguments[0].Value as Type == targetType));
            Assert.That(registered, Is.EqualTo(new[] { expectedType }));
        }
    }
}
