// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;

namespace Unity.RerunSDK.Core.Tests;

/// <summary>Loads Terun conformance vectors and validates the Rerun capability support manifest.</summary>
internal static class RerunSpecVectorLoader
{
    private const string SupportManifestRelativePath =
        "Packages/backends/dev.terun.rerun/Tests/Runtime/Unity.RerunSDK.Core.Tests/RerunSpecSupport.json";

    internal sealed record SpecVector(
        string Id,
        string Capability,
        string Level,
        string Source,
        double Tolerance,
        JsonElement Input,
        JsonElement Expected);

    public static string RequireRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "spec"))
                && File.Exists(Path.Combine(dir.FullName, SupportManifestRelativePath.Replace('/', Path.DirectorySeparatorChar))))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Repository root could not be located from '{AppContext.BaseDirectory}'.");
    }

    public static void ValidateAllVectorDirectoriesDeclared(string root)
    {
        var manifestPath = Path.Combine(root, SupportManifestRelativePath.Replace('/', Path.DirectorySeparatorChar));
        var vectorsRoot = Path.Combine(root, "spec", "vectors");
        if (!Directory.Exists(vectorsRoot))
            throw new DirectoryNotFoundException($"Spec vectors root directory not found: {vectorsRoot}");

        using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var caps = doc.RootElement.GetProperty("capabilities");
        foreach (var dir in Directory.GetDirectories(vectorsRoot))
        {
            var name = Path.GetFileName(dir);
            if (!caps.TryGetProperty(name, out _))
                throw new InvalidOperationException($"Vector directory '{name}' is missing from support manifest '{SupportManifestRelativePath}'.");
        }
    }

    public static IReadOnlyList<SpecVector> LoadActiveVectors(string capability)
    {
        var root = RequireRepoRoot();
        ValidateAllVectorDirectoriesDeclared(root);

        var manifestPath = Path.Combine(root, SupportManifestRelativePath.Replace('/', Path.DirectorySeparatorChar));
        using (var manifestDoc = JsonDocument.Parse(File.ReadAllText(manifestPath)))
        {
            var entry = manifestDoc.RootElement.GetProperty("capabilities").GetProperty(capability);
            if (!entry.GetProperty("supported").GetBoolean())
                throw new InvalidOperationException($"Capability '{capability}' is declared unsupported.");
        }

        var vectorDir = Path.Combine(root, "spec", "vectors", capability);
        if (!Directory.Exists(vectorDir))
            throw new DirectoryNotFoundException($"Vector directory not found for capability '{capability}': {vectorDir}");

        var files = Directory.GetFiles(vectorDir, "*.json", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.Ordinal);
        if (files.Length == 0)
            throw new InvalidOperationException($"No vector files found for capability '{capability}'.");

        var results = new List<SpecVector>();
        foreach (var file in files)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var rootEl = doc.RootElement;
            var fileCap = rootEl.GetProperty("capability").GetString();
            if (!string.Equals(fileCap, capability, StringComparison.Ordinal))
                throw new InvalidOperationException($"Vector file '{file}' declares capability '{fileCap}', expected '{capability}'.");

            foreach (var item in rootEl.GetProperty("vectors").EnumerateArray())
            {
                if (item.TryGetProperty("retired", out var retiredEl) && retiredEl.GetBoolean())
                    continue;

                results.Add(new SpecVector(
                    item.GetProperty("id").GetString() ?? throw new InvalidOperationException("Missing vector id."),
                    item.GetProperty("capability").GetString() ?? throw new InvalidOperationException("Missing vector capability."),
                    item.GetProperty("level").GetString() ?? throw new InvalidOperationException("Missing vector level."),
                    item.GetProperty("source").GetString() ?? throw new InvalidOperationException("Missing vector source."),
                    item.TryGetProperty("tolerance", out var tolEl) ? tolEl.GetDouble() : 0.0,
                    item.GetProperty("input").Clone(),
                    item.GetProperty("expected").Clone()));
            }
        }

        if (results.Count == 0)
            throw new InvalidOperationException($"Supported capability '{capability}' has zero active vectors.");
        return results;
    }

    public static double[] ReadDoubleArray(JsonElement element)
    {
        var values = new List<double>();
        foreach (var item in element.EnumerateArray())
            values.Add(item.GetDouble());
        return values.ToArray();
    }
}
