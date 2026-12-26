// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Records the [Terun] sample and compares the code of the Editor with the code of Player builds.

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
        public void SampleIsRecordedLikeInAPlayer()
        {
            var type = SampleType();
            var playerEntries = TerunCodeGenerator.CollectTerunTypes()[type];
            _host = new GameObject("TerunHost");
            _host.transform.position = new Vector3(1, 2, 3);
            var source = (ITerunSource)_host.AddComponent(type);

            var editorEntries = Enumerable.Range(0, source.Terun_EntryCount).Select(source.Terun_GetEntry);
            CollectionAssert.AreEquivalent(
                playerEntries.Select(entry => $"{entry.EntityPath} {entry.Kind} {entry.Hz} {entry.Level}"),
                editorEntries.Select(entry => $"{entry.EntityPath} {entry.Kind} {entry.Hz} {entry.Level}"));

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
        public void DerivedClassWithoutOwnValuesNeedsNoCode()
        {
            var derived = NewScriptType("TerunDerived", SampleType()).CreateType();

            CollectionAssert.IsEmpty(TerunCodeGenerator.CollectTerunTypes(new[] { derived }));
        }

        [Test]
        public void PlayerCodeReadsThePropertyOfAHiddenField()
        {
            // The compiler makes the same from: [field: Terun("speed")] public float Speed { get; }
            var script = NewScriptType("TerunHiddenField", typeof(MonoBehaviour));
            var hidden = script.DefineField("<Speed>k__BackingField", typeof(float), FieldAttributes.Private);
            hidden.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(TerunAttribute).GetConstructor(new[] { typeof(string) }), new object[] { "speed" }));
            var getter = script.DefineMethod("get_Speed", MethodAttributes.Public | MethodAttributes.SpecialName, typeof(float), Type.EmptyTypes);
            var code = getter.GetILGenerator();
            code.Emit(OpCodes.Ldarg_0);
            code.Emit(OpCodes.Ldfld, hidden);
            code.Emit(OpCodes.Ret);
            script.DefineProperty("Speed", PropertyAttributes.None, typeof(float), null).SetGetMethod(getter);

            var entry = TerunCodeGenerator.ScanType(script.CreateType()).Single();
            Assert.AreEqual(("speed", "Speed", TerunSourceEmitter.MemberKind.Property), (entry.EntityPath, entry.MemberName, entry.MemberKind));
        }

        [Test]
        public void ScriptsOfOtherAssembliesAreExplained()
        {
            var script = NewScriptType("Game.Robots", typeof(MonoBehaviour));
            script.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(TerunAttribute).GetConstructor(new[] { typeof(string) }), new object[] { "robot" }));
            var type = script.CreateType();

            var error = Assert.Throws<InvalidOperationException>(() => TerunCodeGenerator.CollectTerunTypes(new[] { type }));
            StringAssert.Contains("'Game.Robots'", error.Message);
            CollectionAssert.DoesNotContain(TerunCodeGenerator.CollectTerunTypes().Keys, type);
        }
    }
}
