using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestRunner;
using UnityEngine.TestTools;

[assembly: TestRunCallback(typeof(Unity2Foxglove.Tests.EditMode.Ros2ForUnity.R2fuPlayEntryEnvironmentTests.FixtureCleanup))]

namespace Unity2Foxglove.Tests.EditMode.Ros2ForUnity
{
    public sealed class R2fuPlayEntryEnvironmentTests
    {
        private const string Key = "Unity2Foxglove.Tests.R2fuPlayEntryEnvironment.";
        private const string Host = "R2fuPlayEntryEnvironmentFixture";
        private const string Variable = "RMW_IMPLEMENTATION";
        private const string Inherited = "rmw_play_entry_fixture";
        private static readonly string DomainId = Guid.NewGuid().ToString("N");
        private static bool ExpectDomainReload => !EditorSettings.enterPlayModeOptionsEnabled
            || (EditorSettings.enterPlayModeOptions & EnterPlayModeOptions.DisableDomainReload) == 0;

        [UnitySetUp]
        public IEnumerator PrepareFoxRunSchemaBeforePlayEntry()
        {
            var generator = Type.GetType("Unity.FoxgloveSDK.Editor.FoxrunCodeGenerator, Unity.FoxgloveSDK.Editor", true);
            var refresh = generator.GetMethod("GenerateManifestFilesOnlyWithResult").Invoke(null, null);
            if ((bool)refresh.GetType().GetProperty("SchemaInfoChanged").GetValue(refresh))
                yield return new RecompileScripts(expectScriptCompilation: false);
        }

        [UnityTest]
        [Category("R2fuExecutorRace")]
        public IEnumerator PlayEntryKeepsPanelMiddlewareUntilReturningToEditMode()
        {
            if (!SessionState.GetBool(Key + "Active", false))
            {
                SessionState.SetString(Key + "EntryDomain", DomainId);
                var previous = Environment.GetEnvironmentVariable(Variable);
                SessionState.SetString(Key + "Previous", previous ?? string.Empty);
                SessionState.SetBool(Key + "Active", true);
                SetPlayEntryFixtureRmw(Inherited);

                var fixture = new GameObject(Host);
                fixture.SetActive(false);
                var managerType = Type.GetType("Unity.FoxgloveSDK.Components.FoxgloveManager, Unity.FoxgloveSDK", true);
                var serialized = new SerializedObject(fixture.AddComponent(managerType));
                var ids = serialized.FindProperty("_foxRunPublishTransportIds");
                ids.arraySize = 1;
                ids.GetArrayElementAtIndex(0).stringValue = "unity2foxglove.r2fu";
                serialized.ApplyModifiedPropertiesWithoutUndo();

                var selection = Type.GetType("Unity2Foxglove.Ros2ForUnity.Editor.Ros2ForUnityRuntimeSelection, Unity2Foxglove.Ros2ForUnity.Editor", true);
                var status = selection.GetMethod("GetStatus", new[] {typeof(string)}).Invoke(null,
                    new object[] {Path.GetDirectoryName(Application.dataPath)});
                var runtime = status.GetType().GetProperty("SelectedRuntime").GetValue(status);
                var mode = selection.GetMethod("GetCommunicationModeForRuntime").Invoke(null, new[] {runtime});
                var selected = (string)selection.GetMethod("GetRmwImplementationForCommunicationMode").Invoke(null, new[] {runtime, mode});
                Assert.That(selected, Is.Not.Empty);
                SessionState.SetString(Key + "Selected", selected);
            }

            yield return new EnterPlayMode(ExpectDomainReload);
            yield return new ExitPlayMode();

            var entryDomain = SessionState.GetString(Key + "EntryDomain", string.Empty);
            var observedDomain = SessionState.GetString(Key + "ObservedDomain", string.Empty);
            Assert.That(entryDomain, Is.Not.Empty);
            Assert.That(observedDomain, Is.Not.Empty);
            Assert.That(observedDomain, Is.Not.EqualTo(entryDomain), "Play Mode entry must perform a domain reload.");
            Assert.That(SessionState.GetString(Key + "Observed", "<unobserved>"), Is.EqualTo(SessionState.GetString(Key + "Selected", "")));
            Assert.That(Environment.GetEnvironmentVariable(Variable), Is.EqualTo(Inherited));
        }

        [InitializeOnLoadMethod]
        private static void ObservePlayEntryFixtureMiddleware()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Key + "Active", false))
                {
                    SessionState.SetString(Key + "Observed", Environment.GetEnvironmentVariable(Variable) ?? "<unset>");
                    SessionState.SetString(Key + "ObservedDomain", DomainId);
                }
            };
        }

        private static void ReleasePlayEntryEnvironmentFixture()
        {
            if (!SessionState.GetBool(Key + "Active", false))
                return;
            SetPlayEntryFixtureRmw(SessionState.GetString(Key + "Previous", string.Empty));
            foreach (var fixture in Resources.FindObjectsOfTypeAll<GameObject>().Where(item => item.name == Host && item.scene.IsValid()))
                UnityEngine.Object.DestroyImmediate(fixture);
            SessionState.EraseBool(Key + "Active");
            foreach (var name in new[] {"Previous", "Selected", "Observed", "EntryDomain", "ObservedDomain"})
                SessionState.EraseString(Key + name);
        }

        private static void SetPlayEntryFixtureRmw(string value)
        {
            var owner = typeof(ROS2.ROS2UnityCore).Assembly.GetType("ROS2.ROS2ForUnity", true);
            owner.GetMethod("SetProcessEnvironmentVariable", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { Variable, value });
        }

        public sealed class FixtureCleanup : ITestRunCallback
        {
            public void RunStarted(ITest testsToRun) { }
            public void TestStarted(ITest test) { }

            public void TestFinished(ITestResult result)
            {
                if (result.Test.FullName == typeof(R2fuPlayEntryEnvironmentTests).FullName + "."
                    + nameof(PlayEntryKeepsPanelMiddlewareUntilReturningToEditMode))
                    ReleasePlayEntryEnvironmentFixture();
            }

            public void RunFinished(ITestResult result) => ReleasePlayEntryEnvironmentFixture();
        }
    }
}
