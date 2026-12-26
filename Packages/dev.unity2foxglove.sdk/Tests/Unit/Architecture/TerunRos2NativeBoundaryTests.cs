// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Architecture
// Purpose: Pins the public generated/native registration seam and ROS-free emitter boundary.

using System;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Sdk;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Phase", "179-B")]
    [Trait("Domain", "Architecture")]
    public sealed class TerunRos2NativeBoundaryTests
    {
        [Fact]
        public void OptionalNativeGeneratedCodeSeamIsPublicExactAndCompileTimeClosed()
        {
            var root = FindRepoRoot();
            var nativeRoot = Path.Combine(
                root,
                "Packages",
                "dev.unity2foxglove.ros2forunity",
                "Runtime",
                "Native",
                "Terun");
            var sourceContract = File.ReadAllText(Path.Combine(nativeRoot, "ITerunRos2SubscriptionSource.cs"));
            var registrar = File.ReadAllText(Path.Combine(nativeRoot, "ITerunRos2SubscriptionRegistrar.cs"));
            var contract = File.ReadAllText(Path.Combine(nativeRoot, "TerunRos2GeneratedContract.cs"));

            Assert.Contains("public interface ITerunRos2SubscriptionSource", sourceContract, StringComparison.Ordinal);
            Assert.Contains("public interface ITerunRos2SubscriptionRegistrar", registrar, StringComparison.Ordinal);
            Assert.Contains("where T : ROS2.Message, new()", registrar, StringComparison.Ordinal);
            Assert.Contains("TerunRos2CopyContext", registrar, StringComparison.Ordinal);
            Assert.Contains("public sealed class TerunRos2GeneratedContract", contract, StringComparison.Ordinal);
            Assert.Contains("TerunFlow mode", contract, StringComparison.Ordinal);
            Assert.Contains("TerunRos2RouteEndpoint source", contract, StringComparison.Ordinal);
            Assert.Contains("TerunQosProfile qosProfile", contract, StringComparison.Ordinal);
            Assert.Contains("bool hasExplicitQosProfile", contract, StringComparison.Ordinal);
            Assert.Contains("TerunQosReliability qosReliability", contract, StringComparison.Ordinal);
            Assert.Contains("bool hasExplicitQosReliability", contract, StringComparison.Ordinal);
            Assert.Contains("TerunQosDurability qosDurability", contract, StringComparison.Ordinal);
            Assert.Contains("bool hasExplicitQosDurability", contract, StringComparison.Ordinal);
            Assert.Contains("TerunQosHistory qosHistory", contract, StringComparison.Ordinal);
            Assert.Contains("bool hasExplicitQosHistory", contract, StringComparison.Ordinal);
            Assert.Contains("int qosDepth", contract, StringComparison.Ordinal);
            Assert.Contains("bool hasExplicitQosDepth", contract, StringComparison.Ordinal);
            Assert.Contains(
                "ResolveQos(TerunResolvedQos inherited)",
                contract,
                StringComparison.Ordinal);
            Assert.DoesNotContain("TerunRos2QosPreset", contract, StringComparison.Ordinal);
            Assert.DoesNotContain("string ros2Qos", contract, StringComparison.Ordinal);
            Assert.DoesNotContain("public string Ros2Qos", contract, StringComparison.Ordinal);
            Assert.DoesNotContain("public string DeclaredSource", contract, StringComparison.Ordinal);
            Assert.Contains("HasCompleteMetadata", contract, StringComparison.Ordinal);
            Assert.Contains("public float Hz { get; }", contract, StringComparison.Ordinal);
            Assert.Contains("public bool HasExplicitHz { get; }", contract, StringComparison.Ordinal);
            Assert.Contains("public float HeartbeatIntervalSeconds { get; }", contract, StringComparison.Ordinal);
            Assert.DoesNotContain("RateHz", contract, StringComparison.Ordinal);
            Assert.DoesNotContain("ForceIntervalSeconds", contract, StringComparison.Ordinal);
            Assert.DoesNotContain("reflection", registrar, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("dynamic", registrar, StringComparison.Ordinal);
        }

        [Fact]
        public void SubscriptionBindingGenericConstraintIsRepeatedForEveryDeclaration()
        {
            var root = FindRepoRoot();
            var nativeRoot = Path.Combine(
                root,
                "Packages",
                "dev.unity2foxglove.ros2forunity",
                "Runtime",
                "Native",
                "Terun");
            var facade = Path.Combine(nativeRoot, "TerunRos2SubscriptionBinding.cs");
            var fragmentDirectory = Path.Combine(nativeRoot, "Decomposed", "TerunRos2SubscriptionBinding");
            var sources = new[] { facade }
                .Concat(Directory.Exists(fragmentDirectory)
                    ? Directory.GetFiles(fragmentDirectory, "*.cs", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal)
                    : Array.Empty<string>());

            foreach (var path in sources)
            {
                var source = File.ReadAllText(path);
                const string marker = "TerunRos2SubscriptionBinding<T>";
                var declaration = source.IndexOf(marker, StringComparison.Ordinal);
                Assert.True(declaration >= 0, "Missing subscription binding declaration: " + path);
                var openBrace = source.IndexOf('{', declaration);
                Assert.True(openBrace > declaration, "Malformed subscription binding declaration: " + path);
                Assert.Contains(
                    "where T : ROS2.Message, new()",
                    source.Substring(declaration, openBrace - declaration),
                    StringComparison.Ordinal);
            }
        }

        [Fact]
        public void NativeInboundHostDoesNotRequireWebSocketInputMetadata()
        {
            var root = FindRepoRoot();
            var host = File.ReadAllText(Path.Combine(
                root,
                "Packages",
                "dev.unity2foxglove.ros2forunity",
                "Runtime",
                "Native",
                "Terun",
                "TerunRos2SubscriptionHub.cs"));

            Assert.Contains("ITerunRos2SubscriptionSource", host, StringComparison.Ordinal);
            Assert.DoesNotContain("IFoxgloveInputSource", host, StringComparison.Ordinal);
            Assert.DoesNotContain("FoxgloveInputTopicInfo", host, StringComparison.Ordinal);
        }

        [Fact]
        public void R2fuEmitterHasNoRuntimeGenericConstruction()
        {
            var root = FindRepoRoot();
            var emitter = File.ReadAllText(Path.Combine(
                root,
                "Packages",
                "dev.unity2foxglove.ros2forunity",
                "Editor",
                "Native",
                "Terun",
                "Ros2InputDispatchEmitter.cs"));

            Assert.DoesNotContain("using ROS2", emitter, StringComparison.Ordinal);
            Assert.DoesNotContain("MakeGenericMethod", emitter, StringComparison.Ordinal);
            Assert.DoesNotContain("Activator", emitter, StringComparison.Ordinal);
            Assert.DoesNotContain("dynamic", emitter, StringComparison.Ordinal);
            Assert.Contains("registrar.", emitter, StringComparison.Ordinal);
            Assert.Contains("\"Register<\"", emitter, StringComparison.Ordinal);
            Assert.Contains("\"RegisterStream<\"", emitter, StringComparison.Ordinal);
        }

        [Fact]
        [Trait("Phase", "184-G")]
        public void NativeAssemblyCanReachSharedFatalExceptionPolicy()
        {
            var root = FindRepoRoot();
            var adapterRuntime = Path.Combine(
                root,
                "Packages",
                "dev.unity2foxglove.ros2forunity",
                "Runtime");
            var nativeAsmdef = File.ReadAllText(Path.Combine(
                adapterRuntime,
                "Native",
                "Unity2Foxglove.Ros2ForUnity.Native.asmdef"));
            var assemblyInfoPath = Path.Combine(adapterRuntime, "AssemblyInfo.cs");
            var policy = File.ReadAllText(Path.Combine(
                adapterRuntime,
                "TerunRos2NativeExceptionPolicy.cs"));

            Assert.Contains(
                "\"Unity2Foxglove.Ros2ForUnity\"",
                nativeAsmdef,
                StringComparison.Ordinal);
            Assert.True(
                File.Exists(assemblyInfoPath),
                "The adapter runtime assembly must explicitly expose internals to its Native assembly.");
            var assemblyInfo = File.ReadAllText(assemblyInfoPath);
            Assert.Contains(
                "InternalsVisibleTo(\"Unity2Foxglove.Ros2ForUnity.Native\")",
                assemblyInfo,
                StringComparison.Ordinal);
            Assert.Contains(
                "internal static class TerunRos2NativeExceptionPolicy",
                policy,
                StringComparison.Ordinal);
        }

        [Fact]
        public void CustomTypesupportCatalogHasOnlyTheDocumentedOptionalFacadeSeam()
        {
            var root = FindRepoRoot();
            var nativeRoot = Path.Combine(
                root,
                "Packages",
                "dev.unity2foxglove.ros2forunity",
                "Runtime",
                "Native",
                "Terun");
            var contract = File.ReadAllText(Path.Combine(nativeRoot, "ITerunRos2CustomTypesupportCatalog.cs"));
            var readiness = File.ReadAllText(Path.Combine(nativeRoot, "TerunRos2CustomTypesupportReadiness.cs"));
            var registry = File.ReadAllText(Path.Combine(nativeRoot, "TerunRos2CustomTypesupportCatalogRegistry.cs"));
            var builderDirectory = Path.Combine(
                root,
                "Scripts",
                "ros2forunity",
                "interfaces",
                "build_terun_custom_typesupport_addon");
            var builderSources = ReadBuilderSources(builderDirectory);
            var candidateBuilderSerialization = File.ReadAllText(Path.Combine(
                root,
                "Scripts",
                "ros2forunity",
                "interfaces",
                "build_terun_custom_typesupport_addon",
                "serialization.py"));

            Assert.Contains("public interface ITerunRos2CustomTypesupportCatalog", contract, StringComparison.Ordinal);
            Assert.Contains("public static void Register(ITerunRos2CustomTypesupportCatalog catalog)", registry, StringComparison.Ordinal);
            Assert.Contains("internal enum TerunRos2CustomTypesupportReadinessCode", readiness, StringComparison.Ordinal);
            Assert.DoesNotContain("using ROS2", contract, StringComparison.Ordinal);
            Assert.DoesNotContain("ROS2.", registry, StringComparison.Ordinal);
            Assert.DoesNotContain("Ros2cs.Init", registry, StringComparison.Ordinal);
            Assert.DoesNotContain("CreateNode", registry, StringComparison.Ordinal);
            Assert.DoesNotContain("LoadLibrary", registry, StringComparison.Ordinal);
            Assert.DoesNotContain("AppDomain", registry, StringComparison.Ordinal);
            Assert.Contains("TerunRos2CustomTypesupportCatalogRegistry.Register", candidateBuilderSerialization, StringComparison.Ordinal);
            AssertBuilderSourcesStayRosFree(builderSources);

            var coreRuntimeAsmdef = File.ReadAllText(Path.Combine(
                root,
                "Packages",
                "dev.unity2foxglove.sdk",
                "Runtime",
                "Unity.FoxgloveSDK.asmdef"));
            Assert.DoesNotContain("CustomTypesupport", coreRuntimeAsmdef, StringComparison.Ordinal);
            Assert.DoesNotContain("ROS2", coreRuntimeAsmdef, StringComparison.Ordinal);
        }


        [Fact]
        public void BuilderBoundaryMutationIsRejected()
        {
            var root = FindRepoRoot();
            var builderDirectory = Path.Combine(
                root,
                "Scripts",
                "ros2forunity",
                "interfaces",
                "build_terun_custom_typesupport_addon");
            var mutated = ReadBuilderSources(builderDirectory) + Environment.NewLine + "Ros2cs.Init";

            Assert.Throws<DoesNotContainException>(() => AssertBuilderSourcesStayRosFree(mutated));
        }


        private static string ReadBuilderSources(string builderDirectory)
        {
            return string.Join(
                Environment.NewLine,
                Directory.GetFiles(builderDirectory, "*.py").Select(path => File.ReadAllText(path)));
        }


        private static void AssertBuilderSourcesStayRosFree(string builderSources)
        {
            Assert.DoesNotContain("Ros2cs.Init", builderSources, StringComparison.Ordinal);
            Assert.DoesNotContain("CreateNode", builderSources, StringComparison.Ordinal);
        }
        private static string FindRepoRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "README.md"))
                    && Directory.Exists(Path.Combine(directory.FullName, "Packages")))
                    return directory.FullName;
                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
