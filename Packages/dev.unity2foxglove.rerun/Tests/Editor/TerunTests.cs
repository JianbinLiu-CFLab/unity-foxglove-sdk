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

        [Test]
        public void FilesOfOldVersionsAreDeletedAndOthersStay()
        {
            var old = Path.Combine(TerunFolder, "Scripts/Generated/RerunLog");
            Directory.CreateDirectory(old);
            var obsolete = new[] { "Game_Player_RerunLog.g.cs", "Game_Player_RerunLog.g.cs.meta" }.Select(name => Path.Combine(old, name))
                .Concat(new[] { "RerunLog_link.xml", "RerunLog_link.xml.meta", "Scripts/Generated/RerunLog.meta" }.Select(name => Path.Combine(TerunFolder, name))).ToArray();
            foreach (var file in obsolete) File.WriteAllText(file, "");
            var mine = Path.Combine(TerunFolder, "link.xml");
            File.WriteAllText(mine, "");

            Assert.IsTrue(TerunCodeGenerator.DeleteFilesOfOldVersions(TerunFolder));
            Assert.IsFalse(TerunCodeGenerator.DeleteFilesOfOldVersions(TerunFolder));

            Assert.IsEmpty(obsolete.Where(File.Exists));
            Assert.IsFalse(Directory.Exists(old));
            Assert.IsTrue(File.Exists(mine));
        }

        [Test]
        public void OwnFilesInTheOldFolderAreKept()
        {
            var old = Path.Combine(TerunFolder, "Scripts/Generated/RerunLog");
            Directory.CreateDirectory(old);
            var mine = Path.Combine(old, "Mine.cs");
            File.WriteAllText(mine, "");
            File.WriteAllText(Path.Combine(old, "Player_RerunLog.g.cs"), "");

            TerunCodeGenerator.DeleteFilesOfOldVersions(TerunFolder);

            Assert.AreEqual(new[] { mine }, Directory.GetFiles(old));
        }
    }
}
