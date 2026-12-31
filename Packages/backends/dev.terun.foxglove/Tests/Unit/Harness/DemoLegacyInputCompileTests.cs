// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class DemoLegacyInputCompileTests
    {
        [Fact]
        public void DemoInputScriptsCompileWithOnlyTheLegacyInputBackend()
        {
            var stub = @"
namespace UnityEngine
{
    [System.AttributeUsage(System.AttributeTargets.Field)]
    public sealed class SerializeField : System.Attribute { }
    public class MonoBehaviour
    {
        public Transform transform { get; } = new Transform();
        protected T FindFirstObjectByType<T>() where T : class => null;
        protected Coroutine StartCoroutine(System.Collections.IEnumerator routine) => null;
        protected void StopCoroutine(Coroutine routine) { }
    }
    public sealed class Coroutine { }
    public sealed class WaitForSeconds { public WaitForSeconds(float seconds) { } }
    public sealed class Camera { public static Camera main; public Transform transform { get; } = new Transform(); }
    public sealed class Transform
    {
        public Vector3 position;
        public Vector3 localScale;
        public Vector3 up;
        public Vector3 right;
        public void Rotate(Vector3 axis, float angle, Space relativeTo) { }
    }
    public sealed class GameObject { }
    public struct Vector2
    {
        public static Vector2 zero => new Vector2();
        public float x;
        public float y;
        public static implicit operator Vector2(Vector3 value) => new Vector2 { x = value.x, y = value.y };
        public static Vector2 operator -(Vector2 left, Vector2 right) => new Vector2 { x = left.x - right.x, y = left.y - right.y };
    }
    public struct Vector3
    {
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public float x;
        public float y;
        public float z;
        public static Vector3 operator +(Vector3 left, Vector3 right) => new Vector3();
        public static Vector3 operator *(Vector3 left, float right) => new Vector3();
    }
    public enum Space { World }
    public static class Mathf
    {
        public static float Clamp(float value, float min, float max) => value;
    }
    public enum KeyCode { F7, F8 }
    public static class Input
    {
        public static Vector3 mousePosition;
        public static Vector2 mouseScrollDelta;
        public static bool GetMouseButton(int button) => false;
        public static bool GetKeyDown(KeyCode key) => false;
    }
    public static class Debug
    {
        public static void Log(object message) { }
    }
}

public sealed class FoxgloveDemoSetup : UnityEngine.MonoBehaviour
{
    public const float ScaleMinimum = 0.2f;
    public const float ScaleMaximum = 5f;
    public void SyncScaleToParameter(float value) { }
}

namespace Unity.FoxgloveSDK.Components
{
    public sealed class FoxgloveManager
    {
        public bool IsRunning;
        public void PublishWarningStatus(string message, string id) { }
        public void RemoveStatus(string id) { }
    }
}
";
            var parseOptions = new CSharpParseOptions(
                LanguageVersion.CSharp9,
                preprocessorSymbols: new[] { "ENABLE_LEGACY_INPUT_MANAGER" });
            var trees = new[]
            {
                CSharpSyntaxTree.ParseText(
                    TestSources.Text("Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/Scripts/MouseDragCube.cs"),
                    parseOptions),
                CSharpSyntaxTree.ParseText(
                    TestSources.Text("Unity2Foxglove/Assets/Scripts/ManualAcceptance/FoxgloveStatusSmoke.cs"),
                    parseOptions),
                CSharpSyntaxTree.ParseText(stub, parseOptions)
            };
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create(
                "UnityDemoLegacyInputFixture",
                trees,
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            var errors = compilation.GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToArray();
            Assert.Empty(errors);
        }

        [Fact]
        public void ProductionSourcesUseClosureGuards()
        {
            var directCleanupSources = new[]
            {
                TestSources.Text("Packages/ros2/dev.terun.ros2.native/Samples~/ROS2 For Unity External Adapter/Ros2ForUnityStringPublishSample.cs"),
                TestSources.Text("Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 For Unity External Adapter/Ros2ForUnityStringPublishSample.cs")
            };

            foreach (var directCleanup in directCleanupSources)
            {
                Assert.Contains("if (_directRos2Unity == null)", directCleanup, StringComparison.Ordinal);
                Assert.Contains("_directRos2Node = null;", directCleanup, StringComparison.Ordinal);
            }

        }

        [Fact]
        public void MazeSamplesUseCoordinateModeAuthorityForBothDirections()
        {
            var sources = new[]
            {
                TestSources.Text("Packages/backends/dev.terun.foxglove/Samples~/Virtual LiDAR Maze Demo/VirtualLidarMazeDemoBootstrap.cs"),
                TestSources.Text("Packages/backends/dev.terun.foxglove/Samples~/Virtual LiDAR Maze Demo/Editor/VirtualLidarMazeDemoSceneBuilder.cs"),
                TestSources.Text("Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.8/Virtual LiDAR Maze Demo/VirtualLidarMazeDemoBootstrap.cs"),
                TestSources.Text("Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.8/Virtual LiDAR Maze Demo/Editor/VirtualLidarMazeDemoSceneBuilder.cs")
            };

            foreach (var source in sources)
            {
                var root = CSharpSyntaxTree.ParseText(
                    source,
                    CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR")).GetRoot();
                var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
                var entryPoint = methods.FirstOrDefault(m =>
                    m.Identifier.ValueText == "BuildScene"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ParameterList.Parameters.Count == 0)
                    ?? methods.Single(m =>
                        m.Identifier.ValueText == "Start"
                        && m.ParameterList.Parameters.Count == 0);
                Assert.True(entryPoint.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Any(m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("CoordinateModeAuthority.Apply<CoordinateMode>"))));
                Assert.DoesNotContain("\"_coordinateMode\"", source, StringComparison.Ordinal);
            }
        }
    }
}
