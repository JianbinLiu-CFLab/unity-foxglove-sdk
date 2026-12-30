// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Load independently packaged Terun analyzers for combination tests.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Unity.FoxgloveSDK.SourceGenerators;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    internal static class TerunAnalyzerTestComposition
    {
        private static readonly Lazy<IIncrementalGenerator> R2fuGenerator =
            new Lazy<IIncrementalGenerator>(LoadR2fuGenerator);
        private static readonly Lazy<IIncrementalGenerator> BridgeGenerator =
            new Lazy<IIncrementalGenerator>(LoadBridgeGenerator);

        internal static ISourceGenerator[] CoreOnly()
            => new[]
            {
                new FoxgloveLogSourceGenerator().AsSourceGenerator()
            };

        internal static ISourceGenerator[] CoreAndR2fu()
            => new[]
            {
                new FoxgloveLogSourceGenerator().AsSourceGenerator(),
                R2fuGenerator.Value.AsSourceGenerator()
            };

        internal static ISourceGenerator[] R2fuOnly()
            => new[]
            {
                R2fuGenerator.Value.AsSourceGenerator()
            };

        internal static ISourceGenerator[] CoreAndBridge()
            => new[]
            {
                new FoxgloveLogSourceGenerator().AsSourceGenerator(),
                BridgeGenerator.Value.AsSourceGenerator()
            };

        internal static ISourceGenerator[] BridgeOnly()
            => new[]
            {
                BridgeGenerator.Value.AsSourceGenerator()
            };

        internal static ISourceGenerator[] AllProviders()
            => new[]
            {
                new FoxgloveLogSourceGenerator().AsSourceGenerator(),
                R2fuGenerator.Value.AsSourceGenerator(),
                BridgeGenerator.Value.AsSourceGenerator()
            };

        internal static ISourceGenerator[] LegacyCombined()
            => CoreAndR2fu();

        private static IIncrementalGenerator LoadR2fuGenerator()
        {
            var root = FindRepositoryRoot();
            var path = Path.Combine(
                root,
                "Packages",
                "ros2",
                "dev.terun.ros2.native",
                "Editor",
                "SourceGenerators",
                "analyzers",
                "dotnet",
                "cs",
                "Unity2Foxglove.Ros2ForUnity.TerunSourceGenerator.dll");
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    "The checked-in R2FU Terun analyzer is missing.",
                    path);
            }

            var assembly = Assembly.LoadFrom(path);
            var generatorType = assembly
                .GetTypes()
                .Single(type =>
                    !type.IsAbstract
                    && typeof(IIncrementalGenerator).IsAssignableFrom(type));
            return (IIncrementalGenerator)Activator.CreateInstance(generatorType);
        }

        private static IIncrementalGenerator LoadBridgeGenerator()
        {
            var root = FindRepositoryRoot();
            var path = Path.Combine(
                root,
                "Packages",
                "ros2",
                "dev.terun.ros2.bridge",
                "Editor",
                "SourceGenerators",
                "analyzers",
                "dotnet",
                "cs",
                "Unity2Foxglove.Ros2Bridge.TerunSourceGenerator.dll");
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    "The checked-in ROS2 Bridge Terun analyzer is missing.",
                    path);
            }

            var assembly = Assembly.LoadFrom(path);
            var generatorType = assembly
                .GetTypes()
                .Single(type =>
                    !type.IsAbstract
                    && typeof(IIncrementalGenerator).IsAssignableFrom(type));
            return (IIncrementalGenerator)Activator.CreateInstance(generatorType);
        }

        private static string FindRepositoryRoot()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current != null)
            {
                if (Directory.Exists(Path.Combine(
                        current.FullName,
                        "Packages",
                        "backends",
                        "dev.terun.foxglove")))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }

            throw new DirectoryNotFoundException(
                "Could not locate the Unity2Foxglove repository root.");
        }
    }
}
