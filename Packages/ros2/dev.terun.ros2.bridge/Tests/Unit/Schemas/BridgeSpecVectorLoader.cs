// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Schemas
{
    /// <summary>Loads Terun conformance vectors and the ROS 2 bridge support manifest.</summary>
    internal static class BridgeSpecVectorLoader
    {
        private const string SupportManifestRelativePath =
            "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Schemas/Fixtures/BridgeSpecSupport.json";

        /// <summary>Represents one active conformance vector.</summary>
        internal sealed class SpecVector
        {
            public SpecVector(string id, string capability, string level, string source, JObject input, JObject expected)
            {
                Id = id;
                Capability = capability;
                Level = level;
                Source = source;
                Input = input;
                Expected = expected;
            }

            public string Id { get; }
            public string Capability { get; }
            public string Level { get; }
            public string Source { get; }
            public JObject Input { get; }
            public JObject Expected { get; }
        }

        public static string RequireRepoRoot()
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var current = new DirectoryInfo(start);
                while (current != null)
                {
                    if (Directory.Exists(Path.Combine(current.FullName, "spec", "vectors"))
                        && File.Exists(Path.Combine(current.FullName, SupportManifestRelativePath.Replace('/', Path.DirectorySeparatorChar))))
                        return current.FullName;
                    current = current.Parent;
                }
            }

            throw new DirectoryNotFoundException("Repository root could not be located for Bridge spec tests.");
        }

        public static void ValidateAllVectorDirectoriesDeclared()
        {
            var root = RequireRepoRoot();
            var manifestPath = Path.Combine(root, SupportManifestRelativePath.Replace('/', Path.DirectorySeparatorChar));
            var vectorsRoot = Path.Combine(root, "spec", "vectors");
            var caps = (JObject)JObject.Parse(File.ReadAllText(manifestPath))["capabilities"];
            foreach (var dir in Directory.GetDirectories(vectorsRoot))
            {
                var name = Path.GetFileName(dir);
                if (caps[name] == null)
                    throw new InvalidOperationException($"Vector directory '{name}' is missing from '{SupportManifestRelativePath}'.");
            }
        }

        public static IReadOnlyList<SpecVector> LoadActiveVectors(string capability)
        {
            ValidateAllVectorDirectoriesDeclared();
            var root = RequireRepoRoot();
            var manifestPath = Path.Combine(root, SupportManifestRelativePath.Replace('/', Path.DirectorySeparatorChar));
            var caps = (JObject)JObject.Parse(File.ReadAllText(manifestPath))["capabilities"];
            var capEntry = caps[capability] as JObject
                ?? throw new InvalidOperationException($"Capability '{capability}' is missing from '{SupportManifestRelativePath}'.");
            if (!capEntry.Value<bool>("supported"))
                throw new InvalidOperationException($"Capability '{capability}' is declared unsupported: {capEntry.Value<string>("reason")}");

            var vectorDir = Path.Combine(root, "spec", "vectors", capability);
            var files = Directory.GetFiles(vectorDir, "*.json", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            if (files.Length == 0)
                throw new InvalidOperationException($"No vector files found for capability '{capability}'.");

            var results = new List<SpecVector>();
            foreach (var file in files)
            {
                var doc = JObject.Parse(File.ReadAllText(file));
                if (!string.Equals(doc.Value<string>("capability"), capability, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Vector file '{file}' capability mismatch.");
                foreach (var item in (JArray)doc["vectors"])
                {
                    if (item.Value<bool?>("retired") == true)
                        continue;
                    results.Add(new SpecVector(
                        item.Value<string>("id"),
                        item.Value<string>("capability"),
                        item.Value<string>("level"),
                        item.Value<string>("source"),
                        (JObject)item["input"],
                        (JObject)item["expected"]));
                }
            }

            if (results.Count == 0)
                throw new InvalidOperationException($"Capability '{capability}' has zero active vectors.");
            return results;
        }

        public static byte[] ParseHex(string hex)
        {
            if (hex == null || hex.Length % 2 != 0)
                throw new FormatException($"Invalid hex length: '{hex}'.");
            var bytes = new byte[hex.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return bytes;
        }

        public static ulong ParseU64String(JObject obj, string fieldName)
        {
            var token = obj[fieldName];
            if (token == null || token.Type != JTokenType.String)
                throw new InvalidOperationException($"Field '{fieldName}' must be a base-10 string.");
            return ulong.Parse(token.Value<string>(), System.Globalization.CultureInfo.InvariantCulture);
        }

        public static double ParseSpecialDouble(JToken token)
        {
            if (token == null)
                throw new InvalidOperationException("CDR float token is null.");
            if (token.Type == JTokenType.Float || token.Type == JTokenType.Integer)
                return token.Value<double>();
            if (token.Type == JTokenType.String)
            {
                var text = token.Value<string>()?.ToLowerInvariant();
                if (text == "-0.0") return -0.0d;
                if (text == "+inf" || text == "inf" || text == "+infinity" || text == "infinity") return double.PositiveInfinity;
                if (text == "-inf" || text == "-infinity") return double.NegativeInfinity;
                throw new InvalidOperationException($"Unsupported CDR float marker '{text}'.");
            }
            throw new InvalidOperationException($"Unsupported CDR float token type '{token.Type}'.");
        }

        public static double[] ReadDoubleArray(JToken token)
            => ((JArray)token).Select(ParseSpecialDouble).ToArray();
    }
}
