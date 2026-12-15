# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Write the host-project EditMode behavior tests for each package combination."""

from __future__ import annotations

from pathlib import Path

from .common import write_json


def write_integration_tests(project: Path, mode: str) -> None:
    """Write the host-project EditMode behavior tests for one package combination."""
    if mode == "foxglove-only":
        references = ["Unity.FoxgloveSDK"]
        expected = "Unity.FoxgloveSDK"
    elif mode == "rerun-only":
        references = ["Unity.RerunSDK"]
        expected = "Unity.RerunSDK"
    else:
        references = ["Unity.FoxgloveSDK.Rerun", "Unity.FoxgloveSDK", "Unity.RerunSDK"]
        expected = "Unity.FoxgloveSDK.Rerun"
    tests = project / "Assets" / "Tests"
    tests.mkdir(parents=True, exist_ok=True)
    write_json(
        tests / "RerunIntegration.Tests.asmdef",
        {
            "name": "RerunIntegration.Tests",
            "references": references,
            "includePlatforms": ["Editor"],
            "autoReferenced": True,
            "defineConstraints": ["UNITY_INCLUDE_TESTS"],
            "optionalUnityReferences": ["TestAssemblies"],
        },
    )
    source = [
        "using System;",
        "using System.IO;",
        "using NUnit.Framework;",
        "using UnityEngine;",
        "",
        "public sealed class RerunIntegrationTests",
        "{",
        "    [Test]",
        "    public void ExpectedPackageAssemblyLoads()",
        "    {",
        f'        Assert.That(Array.Exists(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name == "{expected}"), Is.True);',
        "    }",
    ]
    if mode == "foxglove-only":
        source.extend(
            [
                "",
                "    [Test]",
                "    public void FoxgloveManagerCapturesBuiltInTransportWithoutRerunPackage()",
                "    {",
                "        var gameObject = new GameObject(\"FoxgloveOnlyIntegration\");",
                "        try",
                "        {",
                "            var manager = gameObject.AddComponent<Unity.FoxgloveSDK.Components.FoxgloveManager>();",
                "            var field = typeof(Unity.FoxgloveSDK.Components.FoxgloveManager).GetField(\"_foxgloveOutputEnabled\", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);",
                "            field.SetValue(manager, false);",
                "            manager.StartServer();",
                "            Assert.That(manager.ActiveFoxRunTransportSession, Is.Not.Null);",
                "            var statuses = manager.CaptureFoxRunTransportStatuses();",
                "            Assert.That(statuses.Count, Is.EqualTo(1));",
                "            foreach (var diag in statuses[0].Diagnostics)",
                "                Assert.That(diag.Code, Is.Not.EqualTo(\"FOXTRANSPORT003\"));",
                "            var disable = typeof(Unity.FoxgloveSDK.Components.FoxgloveManager).GetMethod(\"OnDisable\", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);",
                "            disable.Invoke(manager, null);",
                "        }",
                "        finally",
                "        {",
                "            UnityEngine.Object.DestroyImmediate(gameObject);",
                "        }",
                "    }",
            ]
        )
    elif mode == "rerun-only":
        source.extend(
            [
                "",
                "    [Test]",
                "    public void RerunOutputSessionWritesAndReleasesRrdWithoutFoxglovePackage()",
                "    {",
                "        var tempDir = Path.Combine(Path.GetTempPath(), \"u2r-only-\" + Guid.NewGuid().ToString(\"N\"));",
                "        Directory.CreateDirectory(tempDir);",
                "        var path = Path.Combine(tempDir, \"rerun-only.rrd\");",
                "        try",
                "        {",
                "            using (var session = new Unity.RerunSDK.Core.RerunOutputSession(new Unity.RerunSDK.Core.RerunOutputSessionOptions",
                "            {",
                "                ApplicationId = \"rerun-only-validation\",",
                "                RrdPath = path,",
                "                MaximumQueueMessages = 32,",
                "                MaximumQueueBytes = 1024 * 1024,",
                "                ShutdownTimeoutMilliseconds = 5000",
                "            }))",
                "            {",
                "                Assert.That(session.IsRunning, Is.True);",
                "                Assert.That(session.WriteScalar(\"telemetry/standalone\", 42.5d, Unity.RerunSDK.Core.RerunTimelineSnapshot.Create(1_700_000_000_000_000_000L, 1L)), Is.True);",
                "                session.Stop();",
                "                Assert.That(session.Diagnostics.Written, Is.EqualTo(1));",
                "                Assert.That(session.Diagnostics.Faulted, Is.EqualTo(0));",
                "            }",
                "            using (var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))",
                "            {",
                "                Assert.That(stream.Length, Is.GreaterThan(Unity.RerunSDK.IO.Rrd.RrdConstants.StreamHeaderSize));",
                "            }",
                "        }",
                "        finally",
                "        {",
                "            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);",
                "        }",
                "    }",
            ]
        )
    elif mode == "combined-positive":
        source.extend(
            [
                "",
                "    [Test]",
                "    public void ProviderReportsOneReadyPublishContract()",
                "    {",
                "        var tempDir = Path.Combine(Path.GetTempPath(), \"u2f-rerun-int-\" + Guid.NewGuid().ToString(\"N\"));",
                "        Directory.CreateDirectory(tempDir);",
                "        var gameObject = new GameObject(\"RerunIntegration\");",
                "        try",
                "        {",
                "            var provider = gameObject.AddComponent<Unity.FoxgloveSDK.Rerun.RerunTransportProvider>();",
                "            provider.ConfigureFileOnly(\"integration-smoke\", Path.Combine(tempDir, \"smoke.rrd\"), 32, 1, 5000);",
                "            Assert.That(provider.TryCaptureSession(1, out var session, out var reason), Is.True, reason);",
                "            try",
                "            {",
                "                var status = ((Unity.FoxgloveSDK.Components.IFoxRunTransportStatusSource)session).CaptureStatus(Unity.FoxgloveSDK.Components.FoxRunTransportCapabilities.Publish);",
                "                Assert.That(status.Publish.ObservedContractCount, Is.EqualTo(1));",
                "                Assert.That(status.Publish.ReadyContractCount, Is.EqualTo(1));",
                "            }",
                "            finally",
                "            {",
                "                session.Dispose();",
                "            }",
                "        }",
                "        finally",
                "        {",
                "            UnityEngine.Object.DestroyImmediate(gameObject);",
                "            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);",
                "        }",
                "    }",
                "",
                "    [Test]",
                "    public void ProviderRejectsInvalidOutputInitialization()",
                "    {",
                "        var gameObject = new GameObject(\"RerunIntegrationInvalid\");",
                "        try",
                "        {",
                "            var provider = gameObject.AddComponent<Unity.FoxgloveSDK.Rerun.RerunTransportProvider>();",
                "            provider.ConfigureFileOnly(string.Empty, Path.Combine(Path.GetTempPath(), \"invalid.rrd\"));",
                "            Assert.That(provider.TryCaptureSession(2, out var session, out var reason), Is.False);",
                "            Assert.That(session, Is.Null);",
                "            Assert.That(reason, Is.Not.Empty);",
                "        }",
                "        finally",
                "        {",
                "            UnityEngine.Object.DestroyImmediate(gameObject);",
                "        }",
                "    }",
            ]
        )
    source.extend(["}", ""])
    (tests / "RerunIntegrationTests.cs").write_text("\n".join(source), encoding="utf-8")
