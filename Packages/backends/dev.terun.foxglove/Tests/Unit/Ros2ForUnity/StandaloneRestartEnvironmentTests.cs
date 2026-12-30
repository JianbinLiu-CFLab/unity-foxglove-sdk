// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Globalization;
using Unity2Foxglove.Ros2ForUnity.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class StandaloneRestartEnvironmentTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void RelayReleasesOnlyTheDepartingEditorsDistro(bool editorOwned)
        {
            const string ownerKey = "R2FU_STANDALONE_ROS_DISTRO_OWNER_PID";
            using var editor = Process.GetCurrentProcess();
            var replacement = new ProcessStartInfo();
            var owner = editorOwned ? editor.Id.ToString(CultureInfo.InvariantCulture) : "other-process";
            replacement.EnvironmentVariables[ownerKey] = owner;
            replacement.EnvironmentVariables["ROS_DISTRO"] = "jazzy";
            replacement.EnvironmentVariables["RMW_IMPLEMENTATION"] = "rmw_fastrtps_cpp";

            var relay = Ros2ForUnityEditorRestartRelay.CreateStartInfo(
                true, "relay", editor.Id, "Unity", ".", replacement);

            relay.Environment.TryGetValue("ROS_DISTRO", out var childDistro);
            relay.Environment.TryGetValue(ownerKey, out var childOwner);
            Assert.Equal(editorOwned ? null : "jazzy", childDistro);
            Assert.Equal(editorOwned ? null : owner, childOwner);
            Assert.Equal("rmw_fastrtps_cpp", relay.EnvironmentVariables["RMW_IMPLEMENTATION"]);
            Assert.Equal("jazzy", replacement.EnvironmentVariables["ROS_DISTRO"]);
        }
    }
}
