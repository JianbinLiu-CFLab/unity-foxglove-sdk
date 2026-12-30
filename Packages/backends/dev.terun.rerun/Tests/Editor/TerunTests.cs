// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Records the [Terun] sample and checks which scripts Player builds keep.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using NUnit.Framework;
using Terun;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public class TerunTests
    {
        private static string TerunFolder => Path.Combine(Path.GetTempPath(), "unity2rerun-terun-tests");

        private GameObject _host;

        [SetUp]
        public void PrepareTerunFolder() => Directory.CreateDirectory(TerunFolder);

        [TearDown]
        public void RemoveTerunFolder()
        {
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
            Directory.Delete(TerunFolder, recursive: true);
        }

        private static Type SampleType()
        {
            var type = TypeCache.GetTypesWithAttribute<TerunAttribute>().SingleOrDefault(found => found.Name == "TerunSample");
            if (type == null) Assert.Ignore("The Terun Attribute sample is not imported in this project.");
            return type;
        }

        [Test]
        public void SampleIsRecorded()
        {
            var type = SampleType();
            _host = new GameObject("TerunHost");
            _host.transform.position = new Vector3(1, 2, 3);
            var source = (ITerunSource)_host.AddComponent(type);

            var manager = _host.AddComponent<RerunManager>();
            var settings = new SerializedObject(manager);
            settings.FindProperty("_recordingDirectory").stringValue = TerunFolder;
            settings.ApplyModifiedPropertiesWithoutUndo();
            manager.StartRecording();
            for (var i = 0; i < source.Terun_EntryCount; i++) source.Terun_Publish(i, manager);
            manager.StopRecording();

            var rows = RerunRecordedRow.RowsIn(manager.ResolvedOutputPath).ToDictionary(row => row.Path);
            Assert.AreEqual("hello", rows["logs/terun"].TextOf("TextLog:text"));
            Assert.AreEqual(0, rows["metrics/terun_fps"].NumberOf("Scalars:scalars"));
            Assert.AreEqual(new[] { 1f, 2f, -3f }, rows["world/terun_cube"].VectorOf("Transform3D:translation"));
            Assert.IsFalse(rows.ContainsKey("world/terun_target"));
        }

        [Test]
        public void ValueWithoutARateFollowsTheManager()
        {
            _host = new GameObject("TerunHost");
            var manager = _host.AddComponent<RerunManager>();
            manager.DefaultPublishRateHz = 25f;

            Assert.AreEqual(25f, manager.TerunRateOf(new TerunAttribute("speed").Hz));
            Assert.AreEqual(4f, manager.TerunRateOf(4f));
            Assert.AreEqual(0f, manager.TerunRateOf(0f));
        }

        private static TypeBuilder NewScriptType(string assembly, Type parent)
            => AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assembly), AssemblyBuilderAccess.Run)
                .DefineDynamicModule(assembly).DefineType("Script", TypeAttributes.Public, parent);

        [Test]
        public void DerivedClassWithoutOwnValuesIsNotKept()
        {
            var derived = NewScriptType("TerunDerived", SampleType()).CreateType();

            Assert.IsFalse(TerunBuildPreprocess.UsesTerun(derived));
        }

        [Test]
        public void ScriptWithAHiddenFieldIsKept()
        {
            // The compiler makes the same from: [field: Terun("speed")] public float Speed { get; }
            var script = NewScriptType("TerunHiddenField", typeof(MonoBehaviour));
            var hidden = script.DefineField("<Speed>k__BackingField", typeof(float), FieldAttributes.Private);
            hidden.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(TerunAttribute).GetConstructor(new[] { typeof(string) }), new object[] { "speed" }));

            Assert.IsTrue(TerunBuildPreprocess.UsesTerun(script.CreateType()));
        }

        [Test]
        public void ScriptsOfOtherAssembliesAreKept()
        {
            var script = NewScriptType("Game.Robots", typeof(MonoBehaviour));
            script.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(TerunAttribute).GetConstructor(new[] { typeof(string) }), new object[] { "robot" }));
            var type = script.CreateType();

            Assert.IsTrue(TerunBuildPreprocess.UsesTerun(type));
            StringAssert.Contains("<assembly fullname=\"Game.Robots\">", TerunBuildPreprocess.EmitLinkXml(new[] { type }));
            CollectionAssert.DoesNotContain(TerunBuildPreprocess.CollectTerunTypes(), type);
        }

        [Test]
        public void ScriptInAnAssemblyDefinitionGetsItsCode()
        {
            _host = new GameObject("TerunHost");
            Component script = _host.AddComponent<TerunAsmdefProbe>();

            Assert.That(script, Is.InstanceOf<ITerunSource>());
            var source = (ITerunSource)script;
            Assert.AreEqual(1, source.Terun_EntryCount);
            Assert.AreEqual("probe/speed", source.Terun_GetEntry(0).EntityPath);
        }
    }
}
