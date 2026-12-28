// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 107 ROS2 For Unity optional package distribution gate validation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase107Validation.
    /// </summary>
    public static partial class Phase107Validation
    {
        private static bool IsAllowedRuntimeSource(string path)
        {
            var extension = Path.GetExtension(path);
            return extension.Equals(".cs", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".asmdef", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".meta", StringComparison.OrdinalIgnoreCase);
        }

        private static bool _conditionalBranchSelfCheckVerified;

        private static bool ContainsForbiddenRuntimeToken(string path)
        {
            if (!_conditionalBranchSelfCheckVerified)
            {
                VerifyForbiddenTokenConditionalBranchCoverage();
                _conditionalBranchSelfCheckVerified = true;
            }

            if (IsAllowedRuntimeTokenSource(path))
            {
                return false;
            }

            if (!HasTextExtension(path))
                return false;

            var text = File.ReadAllText(path);
            var extension = Path.GetExtension(path);
            if (extension.Equals(".cs", StringComparison.OrdinalIgnoreCase))
            {
                return HasForbiddenRos2CSharpSyntax(text);
            }

            if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".asmdef", StringComparison.OrdinalIgnoreCase))
            {
                var token = JToken.Parse(text);
                return HasForbiddenRos2JsonToken(token);
            }

            if (extension.Equals(".xml", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".props", StringComparison.OrdinalIgnoreCase))
            {
                var doc = XDocument.Parse(text);
                return doc.Descendants().Any(element =>
                    HasAnyForbiddenFragment(element.Value)
                    || element.Attributes().Any(attr => HasAnyForbiddenFragment(attr.Value)));
            }

            return HasAnyForbiddenFragment(text);
        }

        private static void VerifyForbiddenTokenConditionalBranchCoverage()
        {
            var negativeFixtures = new[]
            {
                "#if UNITY_EDITOR_LINUX\nusing ROS2;\n#endif",
                "#if UNITY_EDITOR_OSX\nclass Probe { ROS2UnityComponent c; }\n#endif",
                "#if UNITY_STANDALONE_LINUX\nclass Probe { ROS2Node n; }\n#endif",
                "#if UNITY_STANDALONE_OSX\nclass Probe { IPublisher<int> p; }\n#endif",
                "#if PHASE107_ARBITRARY_CUSTOM_DEFINE\nusing ROS2;\n#endif"
            };
            foreach (var fixture in negativeFixtures)
            {
                if (!HasForbiddenRos2CSharpSyntax(fixture))
                    throw new InvalidOperationException("Phase107 conditional-compilation guard missed forbidden ROS2 branch: " + fixture);
            }

            const string cleanFixture = "#if UNITY_EDITOR_LINUX\npublic sealed class CleanEditorProbe { public int Value; }\n#endif";
            if (HasForbiddenRos2CSharpSyntax(cleanFixture))
                throw new InvalidOperationException("Phase107 conditional-compilation guard falsely flagged clean fixture.");
        }

        private static bool HasForbiddenRos2CSharpSyntax(string source)
        {
            // Cover every supported Unity Editor / Standalone build profile plus
            // any remaining disabled #if/#elif/#else trivia branches.
            var parseConfigs = new[]
            {
                CSharpParseOptions.Default,
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR", "UNITY_EDITOR_WIN"),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR", "UNITY_EDITOR_LINUX"),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR", "UNITY_EDITOR_OSX"),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_STANDALONE", "UNITY_STANDALONE_WIN"),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_STANDALONE", "UNITY_STANDALONE_LINUX"),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_STANDALONE", "UNITY_STANDALONE_OSX"),
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                    "UNITY_EDITOR",
                    "UNITY_EDITOR_WIN"),
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                    "UNITY_EDITOR",
                    "UNITY_EDITOR_LINUX"),
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                    "UNITY_EDITOR",
                    "UNITY_EDITOR_OSX"),
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                    "UNITY_STANDALONE",
                    "UNITY_STANDALONE_WIN"),
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                    "UNITY_STANDALONE",
                    "UNITY_STANDALONE_LINUX"),
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                    "UNITY_STANDALONE",
                    "UNITY_STANDALONE_OSX")
            };
            var disabledBranches = new HashSet<string>(StringComparer.Ordinal);
            foreach (var options in parseConfigs)
            {
                var root = CSharpSyntaxTree.ParseText(source, options).GetRoot();
                if (HasForbiddenRos2SyntaxNode(root))
                    return true;

                foreach (var trivia in root.DescendantTrivia())
                {
                    if (trivia.IsKind(SyntaxKind.DisabledTextTrivia))
                        disabledBranches.Add(trivia.ToFullString());
                }
            }

            // Re-parse any preprocessor branch that stayed inactive under every supported profile.
            foreach (var branchText in disabledBranches)
            {
                var branchRoot = CSharpSyntaxTree.ParseText(branchText).GetRoot();
                if (HasForbiddenRos2SyntaxNode(branchRoot))
                    return true;
            }

            return false;
        }

        private static bool HasForbiddenRos2SyntaxNode(SyntaxNode root)
        {
            if (root.DescendantNodes()
                .OfType<UsingDirectiveSyntax>()
                .Any(u => string.Equals(u.Name?.ToString(), "ROS2", StringComparison.Ordinal)))
            {
                return true;
            }

            if (root.DescendantNodes()
                .OfType<NamespaceDeclarationSyntax>()
                .Any(ns => string.Equals(ns.Name.ToString(), "ROS2", StringComparison.Ordinal)))
            {
                return true;
            }

            if (root.DescendantNodes()
                .OfType<GenericNameSyntax>()
                .Any(g => string.Equals(g.Identifier.ValueText, "IPublisher", StringComparison.Ordinal)
                          || string.Equals(g.Identifier.ValueText, "ISubscription", StringComparison.Ordinal)))
            {
                return true;
            }

            foreach (var tok in root.DescendantTokens())
            {
                if (tok.IsKind(SyntaxKind.IdentifierToken)
                    && (string.Equals(tok.ValueText, "ROS2UnityComponent", StringComparison.Ordinal)
                        || string.Equals(tok.ValueText, "ROS2Node", StringComparison.Ordinal)
                        || string.Equals(tok.ValueText, "std_msgs", StringComparison.Ordinal)))
                {
                    return true;
                }

                if ((tok.IsKind(SyntaxKind.StringLiteralToken) || tok.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    && HasAnyForbiddenFragment(tok.ValueText))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasForbiddenRos2JsonToken(JToken token)
        {
            if (token is JValue val && val.Type == JTokenType.String)
                return HasAnyForbiddenFragment(val.Value<string>() ?? string.Empty);
            if (token is JProperty prop)
                return HasAnyForbiddenFragment(prop.Name) || HasForbiddenRos2JsonToken(prop.Value);
            return token.Children().Any(child => HasForbiddenRos2JsonToken(child));
        }

        private static bool HasAnyForbiddenFragment(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;
            foreach (var forbidden in OptionalEditorForbiddenTokens())
            {
                if (HasOrdinalFragment(text, forbidden))
                    return true;
            }

            return false;
        }

        private static bool HasOrdinalFragment(string text, string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > text.Length)
                return false;
            var limit = text.Length - value.Length;
            for (var i = 0; i <= limit; i++)
            {
                if (string.CompareOrdinal(text, i, value, 0, value.Length) == 0)
                    return true;
            }

            return false;
        }

        private static bool IsAllowedRuntimeTokenSource(string path)
        {
            // Native runtime integration files intentionally depend on ROS2 APIs and are
            // validated as part of runtime distribution checks.
            var runtimeRoot = Path.Combine(
                RepoRoot(),
                OptionalPackage.Replace('/', Path.DirectorySeparatorChar),
                "Runtime");
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            var runtimeRootNormalized = Path.GetFullPath(runtimeRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var normalizedPath = Path.GetFullPath(path);
            if (!normalizedPath.StartsWith(runtimeRootNormalized, StringComparison.Ordinal))
            {
                return false;
            }

            var relative = Path.GetRelativePath(runtimeRoot, normalizedPath);
            var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return parts.Length > 0 && string.Equals(parts[0], "Native", StringComparison.Ordinal);
        }

        private static IReadOnlyList<string> OptionalEditorForbiddenTokens()
            => OptionalEditorForbiddenTokenList;

        private static bool HasMetadataOnlyRos2csIdentityVerifier(string editorRoot)
        {
            var relative = OptionalPackage + "/Editor/Ros2ForUnityCustomTypesupportSelectionTransaction.cs";
            var selectionTransaction = Path.Combine(editorRoot, "Ros2ForUnityCustomTypesupportSelectionTransaction.cs");
            return File.Exists(selectionTransaction)
                   && HasMetadataOnlyRos2csIdentityVerifier(
                       editorRoot,
                       selectionTransaction,
                       PhaseValidationSourceHelpers.ReadRequiredRepoText(relative));
        }

        private static bool HasMetadataOnlyRos2csIdentityVerifier(string editorRoot, string path, string text)
        {
            var expected = Path.Combine(editorRoot, "Ros2ForUnityCustomTypesupportSelectionTransaction.cs");
            var transactionDirectory = Path.Combine(
                editorRoot,
                "Decomposed",
                "Ros2ForUnityCustomTypesupportSelectionTransaction");
            var normalizedPath = Path.GetFullPath(path);
            if (!(String.Equals(normalizedPath, Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase)
                  || normalizedPath.StartsWith(
                      Path.GetFullPath(transactionDirectory) + Path.DirectorySeparatorChar,
                      StringComparison.OrdinalIgnoreCase)))
                return false;

            var root = CSharpSyntaxTree.ParseText(text).GetRoot();
            var hasRos2csPath = root.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => string.Equals(id.Identifier.ValueText, "Ros2csCommonRelativePath", StringComparison.Ordinal))
                || root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                    .Any(v => string.Equals(v.Identifier.ValueText, "Ros2csCommonRelativePath", StringComparison.Ordinal));
            var invocations = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            var hasMvidRead = invocations.Any(inv =>
                inv.Expression is IdentifierNameSyntax id
                && string.Equals(id.Identifier.ValueText, "TryReadAssemblyMvid", StringComparison.Ordinal)
                && inv.ArgumentList.Arguments.Count > 0
                && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("baseAssembly")));
            var hasSha256 = invocations.Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("FileSha256(baseAssembly)")));
            var hasUsingRos2 = root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Any(u => string.Equals(u.Name?.ToString(), "ROS2", StringComparison.Ordinal));
            var hasForbiddenRos2Id = root.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => string.Equals(id.Identifier.ValueText, "ROS2UnityComponent", StringComparison.Ordinal)
                           || string.Equals(id.Identifier.ValueText, "ROS2Node", StringComparison.Ordinal));
            var hasAssemblyLoad = root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => string.Equals(ma.Expression.ToString(), "Assembly", StringComparison.Ordinal)
                           && ma.Name.Identifier.ValueText.StartsWith("Load", StringComparison.Ordinal));

            return hasRos2csPath && hasMvidRead && hasSha256 && !hasUsingRos2 && !hasForbiddenRos2Id && !hasAssemblyLoad;
        }

        private static bool IsForbiddenR2fuArtifact(string path)
        {
            return PhaseRos2ForUnityValidationHelpers.IsForbiddenR2fuArtifact(path);
        }

        private static bool IsOptionalPackageRuntimeBinary(string path)
        {
            if (IsOwnedOptionalEditorAnalyzer(path))
                return false;

            if (!path.StartsWith(OptionalPackage + "/", StringComparison.Ordinal))
                return false;

            var extension = Path.GetExtension(path);
            return extension.Equals(".dll", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".so", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".dylib", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".unitypackage", StringComparison.OrdinalIgnoreCase)
                   || path.EndsWith("metadata_ros2cs.xml", StringComparison.OrdinalIgnoreCase)
                   || path.EndsWith("metadata_ros2_for_unity.xml", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsAllowedRuntimePackageFile(string path)
        {
            if (!IsExplicitRuntimePackagePath(path))
                return false;

            return !path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                   && !path.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase)
                   && !path.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsExplicitRuntimePackagePath(string path)
            => path.StartsWith("Packages/dev.unity2foxglove.ros2forunity.runtime.", StringComparison.Ordinal);

        private static bool IsOwnedOptionalEditorAnalyzer(string path)
        {
            var absolute = Path.IsPathRooted(path)
                ? path
                : Path.Combine(
                    RepoRoot(),
                    path.Replace('/', Path.DirectorySeparatorChar));
            var relative = Path.GetRelativePath(RepoRoot(), absolute).Replace('\\', '/');
            if (relative.Equals(
                    OptionalPackage
                    + "/Editor/SourceGenerators/analyzers/"
                    + "Unity2Foxglove.Ros2ForUnity.Analyzers.asmref",
                    StringComparison.Ordinal))
                return (string)LoadJsonObject(relative)["reference"] == "Unity2Foxglove.Ros2ForUnity";
            return relative.Equals(
                OptionalPackage
                + "/Editor/SourceGenerators/analyzers/dotnet/cs/"
                + "Unity2Foxglove.Ros2ForUnity.TerunSourceGenerator.dll",
                StringComparison.Ordinal);
        }

        private static JObject LoadJsonObject(string relativePath)
        {
            var text = ReadRepoText(relativePath);
            return JObject.Parse(text);
        }

        private static bool HasTextExtension(string path)
        {
            var extension = Path.GetExtension(path);
            return extension.Equals(".cs", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".md", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".asmdef", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".props", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".xml", StringComparison.OrdinalIgnoreCase);
        }

        private static bool RepoFileExists(string relativePath)
        {
            var path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(path);
        }

        private static bool RepoDirectoryExists(string relativePath)
        {
            var path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return Directory.Exists(path);
        }

        private static string ReadRepoText(string relativePath)
        {
            if (string.Equals(
                    relativePath.Replace('\\', '/'),
                    OptionalPackage + "/Editor/Ros2ForUnityCustomTypesupportSelectionTransaction.cs",
                    StringComparison.Ordinal)
                || string.Equals(
                    relativePath.Replace('\\', '/'),
                    OptionalPackage + "/Editor/Ros2ForUnityRuntimeSelection.cs",
                    StringComparison.Ordinal))
            {
                return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
            }

            var root = RepoRoot();
            var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                throw new FileNotFoundException("Missing required Phase107 file: " + relativePath, path);
            return File.ReadAllText(path);
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
            _passed++;
            Console.WriteLine("[PASS] " + message);
        }

        private static string RepoRoot()
        {
            var root = Phase16Validation.FindRepoRoot();
            if (string.IsNullOrEmpty(root))
                throw new DirectoryNotFoundException("Could not find repository root for Phase107 validation.");
            return root;
        }
    }
}
