// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "TypedMessagePack")]
    public sealed class SharedTypedMessagePackCoreTests
    {
        private static string NormalizeLineEndings(string value) => value.Replace("\r\n", "\n");

        [Fact]
        public void CompleteTerunOutputIsFrozenBeforeExtraction()
        {
            var root = FindRepoRoot();
            var fixture = Path.Combine(root, "Packages", "backends", "dev.terun.foxglove", "Tests", "Unit", "Terun", "Fixtures");
            var expectedSource = File.ReadAllText(Path.Combine(fixture, "PreExtractionMessagePack_Terun.g.cs.txt"));

            var topicVectors = TerunSpecVectorLoader.LoadActiveVectors("payload.msgpack")
                .Where(vector => vector.Id.StartsWith("payload.msgpack.topic.", StringComparison.Ordinal))
                .ToArray();
            Assert.Equal(6, topicVectors.Length);
            foreach (var vector in topicVectors)
            {
                var hex = vector.Expected.GetProperty("hex").GetString();
                Assert.False(string.IsNullOrWhiteSpace(hex));
                Assert.True(hex.Length % 2 == 0);
                Assert.All(hex, character => Assert.True(Uri.IsHexDigit(character)));
            }

            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixture, "PreExtractionMessagePack_Manifest.json")));
            Assert.Equal("e072d43f7846f16193b2830ac45c04d5b9ab843c", manifest.RootElement.GetProperty("base_sha").GetString());
            Assert.Equal("e746fc120ccd9a85c78eaebb8e6e153e309d5df072c7f44ac2e0005da30fe41a", manifest.RootElement.GetProperty("source_sha256").GetString());
            Assert.Equal(
                manifest.RootElement.GetProperty("source_sha256").GetString(),
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(NormalizeLineEndings(expectedSource)))).ToLowerInvariant());
            Assert.False(string.IsNullOrWhiteSpace(manifest.RootElement.GetProperty("payload_sha256").GetString()));

            var caller = CSharpSyntaxTree.ParseText(
                "using System.Text; using Unity.FoxgloveSDK.Editor; "
                + "public static class SharedCoreCaller { public static string Build() { "
                + "var sb = new StringBuilder(); "
                + "TypedMessagePackWriterEmitter.EmitValue(sb, TerunTypeShape.Canonical(\"int32\"), \"value\", \"writer\", \"\"); "
                + "return sb.ToString(); } }");
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path))
                .Concat(new[] { MetadataReference.CreateFromFile(typeof(TerunTypeShape).Assembly.Location) });
            var compilation = CSharpCompilation.Create(
                "Phase189A_SharedCoreCaller",
                new[] { caller },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emit = compilation.Emit(image);
            Assert.True(emit.Success, string.Join("; ", emit.Diagnostics.Select(diagnostic => diagnostic.ToString())));
            var assembly = Assembly.Load(image.ToArray());
            var generated = assembly.GetType("SharedCoreCaller", throwOnError: true)!
                .GetMethod("Build", BindingFlags.Public | BindingFlags.Static)!
                .Invoke(null, null) as string;
            Assert.Contains("WriteInt32((int)value)", generated, StringComparison.Ordinal);
        }

        private static string FindRepoRoot()
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "README.md")) && Directory.Exists(Path.Combine(directory.FullName, "Packages", "backends", "dev.terun.foxglove")))
                    return directory.FullName;
            }

            throw new DirectoryNotFoundException("Could not locate the Unity2Foxglove repository root.");
        }
    }
}
