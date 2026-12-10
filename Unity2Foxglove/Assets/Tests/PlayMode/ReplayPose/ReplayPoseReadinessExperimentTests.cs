// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity2Foxglove.Tests.PlayMode
{
    public sealed class ReplayPoseReadinessExperimentTests
    {
        private const string FixtureDigest = "b3fbf6fd4b510e89b22a17ae6d005c450ac3afba73b8c11f806361adfc99e173";
        private ReplayPoseFixture _fixture;

        [Serializable]
        private sealed class RunInfo
        {
            public string mode;
            public string platform;
            public string unityVersion;
            public string applicationVersion;
            public string buildGuid;
            public string graphicsDevice;
            public string fixtureSha256;
            public int repeats;
            public int targetFrameRate;
        }

        [UnityTearDown]
        public IEnumerator ReleaseReplayReadinessFixture()
        {
            if (_fixture != null)
                yield return _fixture.StopReplayPoseScene();
            _fixture = null;
        }

        [UnityTest, Category("ReplayReadinessExperiment"), Explicit("Run the Plan 222 readiness experiment driver."), Timeout(600000)]
        public IEnumerator MeasurePostSeekReadiness()
        {
            var output = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_READINESS_OUTPUT");
            var references = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_READINESS_FIXTURE");
            var mode = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_READINESS_MODE");
            var repeatText = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_READINESS_REPEATS");
            Assert.That(output, Is.Not.Null.And.Not.Empty);
            Assert.That(references, Is.Not.Null.And.Not.Empty);
            Assert.That(int.TryParse(repeatText, NumberStyles.None, CultureInfo.InvariantCulture, out var repeats)
                && repeats > 0 && repeats <= 20, Is.True);
            Assert.That(mode, Is.EqualTo(RuntimeMode()));

            var priorFrameRate = Application.targetFrameRate;
            var priorVSync = QualitySettings.vSyncCount;
            var priorBackground = Application.runInBackground;
            try
            {
                Application.targetFrameRate = 120;
                QualitySettings.vSyncCount = 0;
                Application.runInBackground = true;
                _fixture = new ReplayPoseFixture();
                yield return _fixture.StartReplayPoseScene(referenceDirectory: references, stagingDirectory: output);
                Assert.That(_fixture.StartupProblem, Is.Null);
                Assert.That(_fixture.VerifiedDigest, Is.EqualTo(FixtureDigest));
                var scorer = _fixture.Root.AddComponent<ReplayPoseFrameObserver>();
                File.WriteAllText(Path.Combine(output, "runtime.json"), JsonUtility.ToJson(new RunInfo
                {
                    mode = mode,
                    platform = Application.platform.ToString(),
                    unityVersion = Application.unityVersion,
                    applicationVersion = Application.version,
                    buildGuid = Application.buildGUID,
                    graphicsDevice = SystemInfo.graphicsDeviceType.ToString(),
                    fixtureSha256 = _fixture.VerifiedDigest,
                    repeats = repeats,
                    targetFrameRate = Application.targetFrameRate
                }, true));

                for (var repeat = 0; repeat < repeats; repeat++)
                {
                    foreach (var workload in new[] { "light", "heavy", "script-follow", "held-post" })
                    {
                        foreach (var row in new[] { "gap", "exact", "clamped" })
                        {
                            var trial = new ReplayPoseReadinessTrial(_fixture, scorer, workload, row);
                            yield return trial.Observe();
                            var traceName = FormattableString.Invariant($"trial-{repeat + 1:D2}-{workload}-{row}.json");
                            File.WriteAllText(Path.Combine(output, traceName), JsonUtility.ToJson(trial.Trace));
                            Assert.That(trial.Trace.postTick, Is.Positive, trial.Trace.identityProblem);
                            if (workload == "held-post")
                                Assert.That(trial.Trace.postPendingAtM0, Is.True, "M0 had to declare while the POST was pending.");
                            yield return null;
                        }
                    }
                }
            }
            finally
            {
                Application.targetFrameRate = priorFrameRate;
                QualitySettings.vSyncCount = priorVSync;
                Application.runInBackground = priorBackground;
            }
        }

        private static string RuntimeMode()
        {
#if ENABLE_IL2CPP && !UNITY_EDITOR
            return "il2cpp";
#else
            if (Application.isEditor)
                return Application.isBatchMode ? "playmode" : "editor";
            return "other-player";
#endif
        }
    }
}
