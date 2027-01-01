// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Unity.FoxgloveSDK.Tests;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>Loads Terun conformance vectors and this package's capability support manifest.</summary>
    internal static class TerunSpecVectorLoader
    {
        private const string SupportManifestRelativePath =
            "Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/Fixtures/TerunSpecSupport.json";

        /// <summary>Loads one parsed conformance vector along with its source file path.</summary>
        internal sealed class SpecVector
        {
            public SpecVector(
                string id,
                string capability,
                string level,
                string source,
                double tolerance,
                bool retired,
                JsonElement input,
                JsonElement expected)
            {
                Id = id;
                Capability = capability;
                Level = level;
                Source = source;
                Tolerance = tolerance;
                Retired = retired;
                Input = input;
                Expected = expected;
            }

            public string Id { get; }
            public string Capability { get; }
            public string Level { get; }
            public string Source { get; }
            public double Tolerance { get; }
            public bool Retired { get; }
            public JsonElement Input { get; }
            public JsonElement Expected { get; }
        }

        public static string RequireRepoRoot()
        {
            var root = TestRepoRootLocator.FindRepoRoot();
            if (string.IsNullOrEmpty(root))
                throw new InvalidOperationException("Repository root could not be located for Terun spec tests.");
            return root;
        }

        public static bool IsCapabilitySupported(string capability, out string reason)
        {
            var manifestPath = Path.Combine(
                RequireRepoRoot(),
                SupportManifestRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(manifestPath))
                throw new FileNotFoundException("Support manifest not found.", manifestPath);

            using (var doc = JsonDocument.Parse(File.ReadAllText(manifestPath)))
            {
                var caps = doc.RootElement.GetProperty("capabilities");
                if (!caps.TryGetProperty(capability, out var entry))
                    throw new InvalidOperationException($"Capability '{capability}' is missing from support manifest.");

                var supported = entry.GetProperty("supported").GetBoolean();
                reason = entry.TryGetProperty("reason", out var reasonEl) ? reasonEl.GetString() : null;
                if (!supported && string.IsNullOrWhiteSpace(reason))
                    throw new InvalidOperationException($"Unsupported capability '{capability}' must specify a reason.");
                return supported;
            }
        }

        public static void ValidateAllVectorDirectoriesDeclared()
        {
            var root = RequireRepoRoot();
            var manifestPath = Path.Combine(root, SupportManifestRelativePath.Replace('/', Path.DirectorySeparatorChar));
            var vectorsRoot = Path.Combine(root, "spec", "vectors");
            if (!Directory.Exists(vectorsRoot))
                throw new DirectoryNotFoundException($"Spec vectors root directory not found: {vectorsRoot}");

            using (var doc = JsonDocument.Parse(File.ReadAllText(manifestPath)))
            {
                var caps = doc.RootElement.GetProperty("capabilities");
                foreach (var dir in Directory.GetDirectories(vectorsRoot))
                {
                    var name = Path.GetFileName(dir);
                    if (!caps.TryGetProperty(name, out _))
                        throw new InvalidOperationException($"Vector directory '{name}' is missing from support manifest '{SupportManifestRelativePath}'.");
                }
            }
        }

        public static IReadOnlyList<SpecVector> LoadActiveVectors(string capability)
        {
            ValidateAllVectorDirectoriesDeclared();
            if (!IsCapabilitySupported(capability, out var reason))
                throw new InvalidOperationException($"Capability '{capability}' is declared unsupported: {reason}");

            var vectorDir = Path.Combine(RequireRepoRoot(), "spec", "vectors", capability);
            if (!Directory.Exists(vectorDir))
                throw new DirectoryNotFoundException($"Spec vector directory not found for capability '{capability}': {vectorDir}");

            var files = Directory.GetFiles(vectorDir, "*.json", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            if (files.Length == 0)
                throw new InvalidOperationException($"No vector files found for supported capability '{capability}'.");

            var results = new List<SpecVector>();
            foreach (var file in files)
            {
                using (var doc = JsonDocument.Parse(File.ReadAllText(file)))
                {
                    var root = doc.RootElement;
                    var fileCapability = root.GetProperty("capability").GetString();
                    if (!string.Equals(fileCapability, capability, StringComparison.Ordinal))
                        throw new InvalidOperationException($"Vector file '{file}' declares capability '{fileCapability}', expected '{capability}'.");

                    foreach (var item in root.GetProperty("vectors").EnumerateArray())
                    {
                        var retired = item.TryGetProperty("retired", out var retiredEl) && retiredEl.GetBoolean();
                        if (retired)
                            continue;

                        var tolerance = item.TryGetProperty("tolerance", out var tolEl) ? tolEl.GetDouble() : 0.0;
                        results.Add(new SpecVector(
                            item.GetProperty("id").GetString(),
                            item.GetProperty("capability").GetString(),
                            item.GetProperty("level").GetString(),
                            item.GetProperty("source").GetString(),
                            tolerance,
                            retired,
                            item.GetProperty("input").Clone(),
                            item.GetProperty("expected").Clone()));
                    }
                }
            }

            if (results.Count == 0)
                throw new InvalidOperationException($"Supported capability '{capability}' has zero active vectors.");
            return results;
        }

        public static byte[] ParseHex(string hex)
        {
            if (hex == null || hex.Length % 2 != 0)
                throw new FormatException($"Invalid hex string length: '{hex}'.");
            var bytes = new byte[hex.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return bytes;
        }

        public static ulong ParseU64String(JsonElement element, string fieldName)
        {
            var prop = element.GetProperty(fieldName);
            if (prop.ValueKind != JsonValueKind.String)
                throw new InvalidOperationException($"Field '{fieldName}' must be encoded as a JSON string.");
            return ulong.Parse(prop.GetString(), System.Globalization.CultureInfo.InvariantCulture);
        }

        public static double[] ReadDoubleArray(JsonElement element)
        {
            var values = new List<double>();
            foreach (var item in element.EnumerateArray())
                values.Add(item.GetDouble());
            return values.ToArray();
        }
    }
}
