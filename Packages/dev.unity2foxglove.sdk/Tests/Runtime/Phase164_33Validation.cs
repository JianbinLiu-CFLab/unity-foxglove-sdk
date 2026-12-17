using System;
using System.Collections.Generic;
using System.Linq;
using YamlDotNet.Serialization;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_33Validation
    {
        private const string SampleRoot =
            "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1";
        private const string PackageSampleRoot =
            "Packages/dev.unity2foxglove.ros2forunity/Samples~";

        private static readonly IDeserializer RvizConfigDeserializer = new DeserializerBuilder()
            .WithAttemptingUnquotedStringTypeDeserialization()
            .WithDuplicateKeyChecking()
            .Build();

        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-33 Tests ---");
            _passed = 0;

            VerifyAcceptanceRvizConfigsUseLowerFrameRate();
            VerifyAcceptancePointDisplaysUseSmallQueues();
            VerifyPhase128TfQosIsExplicit();
            VerifyPhase138cDoesNotCarryDisabledTfDisplay();
            VerifyRegistry();

            Console.WriteLine("Phase 164-33: " + _passed + " checks passed.\n");
        }

        private static void VerifyAcceptanceRvizConfigsUseLowerFrameRate()
        {
            foreach (var relative in new[]
            {
                "RViz2 Standard Visualization Acceptance/rviz2_phase128_tf_laserscan.rviz",
                "RViz2 PointCloud2 Acceptance/rviz2_phase129_pointcloud2.rviz",
                "RViz2 MarkerArray Acceptance/rviz2_phase130_markerarray.rviz",
                "ROS2 Standard Message Expansion/rviz2_phase132_standard_messages.rviz",
            })
            {
                Check(RvizFrameRateMatches(Read(PackageSampleRoot + "/" + relative), 10),
                    "164-33A-package: " + relative + " uses 10 Hz acceptance rendering");
                Check(RvizFrameRateMatches(Read(SampleRoot + "/" + relative), 10),
                    "164-33A-imported: " + relative + " uses 10 Hz acceptance rendering");
            }

            Check(RvizFrameRateMatches(
                    Read(SampleRoot + "/RViz2 Standard Visualization v1/rviz2_phase131_standard_visualization.rviz"), 30),
                "164-33A-demo: Phase131 demo config keeps 30 Hz rendering");
            Check(RvizFrameRateMatches(
                    Read(SampleRoot + "/Virtual LiDAR PointCloud2 Digital Twin/rviz2_phase138c_pointcloud2.rviz"), 30),
                "164-33A-lidar: Phase138c LiDAR demo config keeps 30 Hz rendering");
        }

        private static bool RvizFrameRateMatches(string yaml, int expected)
        {
            if (RvizConfigDeserializer.Deserialize<object>(yaml) is not IDictionary<object, object> root
                || !root.TryGetValue("Visualization Manager", out var manager)
                || manager is not IDictionary<object, object> visualizationManager
                || !visualizationManager.TryGetValue("Global Options", out var options)
                || options is not IDictionary<object, object> globalOptions
                || !globalOptions.TryGetValue("Frame Rate", out var frameRate))
                return false;

            return frameRate is sbyte or byte or short or ushort or int or uint or long or ulong
                && Convert.ToDecimal(frameRate) == expected;
        }

        private static void VerifyAcceptancePointDisplaysUseSmallQueues()
        {
            VerifySmallQueues(PackageSampleRoot, "package");
            VerifySmallQueues(SampleRoot, "imported");
        }

        private static void VerifySmallQueues(string root, string label)
        {
            var pointCloud = Read(root + "/RViz2 PointCloud2 Acceptance/rviz2_phase129_pointcloud2.rviz");
            var markerArray = Read(root + "/RViz2 MarkerArray Acceptance/rviz2_phase130_markerarray.rviz");

            var pcDisplay = FindRvizDisplay(pointCloud, "PointCloud2 /points");
            Check(RvizIntMatches(RvizTopic(pcDisplay), "Depth", 2)
                  && RvizIntMatches(pcDisplay, "Queue Size", 2),
                "164-33B-1: " + label + " Phase129 PointCloud2 acceptance display uses bounded queue/depth 2");

            var markerDisplay = FindRvizDisplay(markerArray, "MarkerArray /markers");
            Check(RvizIntMatches(RvizTopic(markerDisplay), "Depth", 2)
                  && RvizIntMatches(markerDisplay, "Queue Size", 2),
                "164-33B-2: " + label + " Phase130 MarkerArray acceptance display uses bounded queue/depth 2");
        }

        private static void VerifyPhase128TfQosIsExplicit()
        {
            VerifyPhase128TfQosIsExplicit(PackageSampleRoot, "package");
            VerifyPhase128TfQosIsExplicit(SampleRoot, "imported");
        }

        private static void VerifyPhase128TfQosIsExplicit(string root, string label)
        {
            var config = Read(root + "/RViz2 Standard Visualization Acceptance/rviz2_phase128_tf_laserscan.rviz");
            var tfTopic = RvizTopic(FindRvizDisplay(config, "TF"));

            Check(tfTopic != null
                  && RvizIntMatches(tfTopic, "Depth", 5)
                  && RvizStringMatches(tfTopic, "Durability Policy", "Volatile")
                  && RvizStringMatches(tfTopic, "History Policy", "Keep Last")
                  && RvizStringMatches(tfTopic, "Reliability Policy", "Reliable")
                  && RvizStringMatches(tfTopic, "Value", "/tf"),
                "164-33C-1: " + label + " Phase128 TF display uses explicit QoS like later RViz configs");
        }

        private static void VerifyPhase138cDoesNotCarryDisabledTfDisplay()
        {
            VerifyPhase138cDoesNotCarryDisabledTfDisplay(PackageSampleRoot, "package");
            VerifyPhase138cDoesNotCarryDisabledTfDisplay(SampleRoot, "imported");
        }

        private static void VerifyPhase138cDoesNotCarryDisabledTfDisplay(string root, string label)
        {
            var config = Read(root + "/Virtual LiDAR PointCloud2 Digital Twin/rviz2_phase138c_pointcloud2.rviz");
            var displays = RvizDisplays(config);
            var globalOptions = RvizGlobalOptions(config);

            Check(!displays.Any(d => RvizStringMatches(d, "Class", "rviz_default_plugins/TF"))
                  && !displays.Any(d => d.TryGetValue("Enabled", out var enabled) && enabled is bool b && !b)
                  && displays.Any(d => RvizStringMatches(d, "Name", "PointCloud2 /points"))
                  && RvizStringMatches(globalOptions, "Fixed Frame", "os_lidar"),
                "164-33D-1: " + label + " Phase138c RViz config removes disabled TF display while preserving LiDAR view");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var project = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            Check(registry.Contains("\"--phase164-33\"", StringComparison.Ordinal), "164-33E-1: validation registry exposes Phase164-33");
            Check(project.Contains("Phase164_33Validation.cs", StringComparison.Ordinal), "164-33E-2: runtime validation project compiles Phase164-33");
        }

        private static IDictionary<object, object> RvizGlobalOptions(string yaml)
        {
            if (RvizConfigDeserializer.Deserialize<object>(yaml) is IDictionary<object, object> root
                && root.TryGetValue("Visualization Manager", out var manager)
                && manager is IDictionary<object, object> visualizationManager
                && visualizationManager.TryGetValue("Global Options", out var options)
                && options is IDictionary<object, object> globalOptions)
            {
                return globalOptions;
            }

            return null;
        }

        private static List<IDictionary<object, object>> RvizDisplays(string yaml)
        {
            var result = new List<IDictionary<object, object>>();
            if (RvizConfigDeserializer.Deserialize<object>(yaml) is IDictionary<object, object> root
                && root.TryGetValue("Visualization Manager", out var manager)
                && manager is IDictionary<object, object> visualizationManager
                && visualizationManager.TryGetValue("Displays", out var displaysObj)
                && displaysObj is IEnumerable<object> displays)
            {
                foreach (var item in displays)
                {
                    if (item is IDictionary<object, object> dict)
                        result.Add(dict);
                }
            }

            return result;
        }

        private static IDictionary<object, object> FindRvizDisplay(string yaml, string name)
            => RvizDisplays(yaml).FirstOrDefault(d => RvizStringMatches(d, "Name", name));

        private static IDictionary<object, object> RvizTopic(IDictionary<object, object> display)
            => display != null && display.TryGetValue("Topic", out var topic)
                ? topic as IDictionary<object, object>
                : null;

        private static bool RvizIntMatches(IDictionary<object, object> map, string key, int expected)
            => map != null
               && map.TryGetValue(key, out var val)
               && val is sbyte or byte or short or ushort or int or uint or long or ulong
               && Convert.ToDecimal(val) == expected;

        private static bool RvizStringMatches(IDictionary<object, object> map, string key, string expected)
            => map != null
               && map.TryGetValue(key, out var val)
               && string.Equals(val?.ToString(), expected, StringComparison.Ordinal);

        private static string Read(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
