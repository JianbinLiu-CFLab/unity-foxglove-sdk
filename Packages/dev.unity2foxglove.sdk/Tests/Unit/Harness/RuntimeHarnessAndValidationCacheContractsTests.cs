// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class RuntimeHarnessAndValidationCacheContractsTests
    {
        private static readonly string P43VhRepoRoot = P43VhFindRepoRoot();

        [Fact]
        public void ValidationHarnessOptimizationAndBoundaryContractsHold()
        {
            var sampleAssets = P43VhParse(
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Architecture/UnityDemoSamplesAssetsTests.cs");
            Assert.Contains(
                sampleAssets.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => P43VhHasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "Lazy<string>"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "RepoRoot"));
            Assert.Contains(
                sampleAssets.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "RepoRoot.Value");

            var p17 = P43VhParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase17Validation.cs");
            Assert.Contains(
                p17.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "AbsolutePathTextExtensions"));
            var shouldScan = P43VhSingleMethod(p17, "ShouldScanForAbsolutePaths");
            Assert.Contains(
                shouldScan.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "AbsolutePathTextExtensions.Contains"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "ext");
            var enumFilesCalls = p17.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == "Directory.EnumerateFiles"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "\"*\""
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "SearchOption.AllDirectories")
                .Select(i => i.ArgumentList.Arguments[0].Expression.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("dir", enumFilesCalls);
            Assert.Contains("path", enumFilesCalls);

            var p16 = P43VhParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase16Validation.cs");
            var pkgOut = P43VhSingleMethod(p16, "ValidatePackageBuildOutputsAbsent");
            var leakedIf = pkgOut.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition.ToString() == "leakedDirectories.Length > 0");
            Assert.Contains(
                leakedIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Array.Sort"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "leakedDirectories"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "StringComparer.Ordinal");

            var pyDocs = P43VhSingleMethod(p16, "ValidatePythonDocstrings");
            Assert.Contains(
                pyDocs.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Directory.EnumerateFiles"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "scriptsDir"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "\"*.py\""
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "SearchOption.AllDirectories");

            var p16Wf = P43VhParse(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Phase16Validation/IsPythonDocstringLine.cs");
            var wfRefs = P43VhSingleMethod(p16Wf, "ValidateWorkflowScriptReferences");
            var slashIf = wfRefs.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition.ToString() == "text.Contains('\\\\')");
            Assert.Contains(
                slashIf.Statement.DescendantNodesAndSelf().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "text"
                    && a.Right.ToString() == "text.Replace('\\\\', '/')");

            var mainCore = P43VhParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Program/MainCore.cs");
            var mainMethod = P43VhSingleMethod(mainCore, "MainCore");
            Assert.Contains(
                mainMethod.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "HashSet<string>"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 2
                    && o.ArgumentList.Arguments[0].Expression.ToString() == "argList"
                    && o.ArgumentList.Arguments[1].Expression.ToString() == "StringComparer.Ordinal");
            var mainArgFlags = mainMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == "argSet.Contains" && i.ArgumentList.Arguments.Count == 1)
                .Select(i => i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax l ? l.Token.ValueText : string.Empty)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("--serve", mainArgFlags);
            Assert.Contains("--demo", mainArgFlags);
            Assert.Contains("--local-evidence", mainArgFlags);

            var tryRunReg = P43VhSingleMethod(mainCore, "TryRunRegisteredValidation");
            Assert.Contains(
                tryRunReg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "argSet.Contains"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax l
                    && l.Token.ValueText == "--list-validations");
            Assert.Contains(
                tryRunReg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PhaseValidationRegistry.FindAll"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "argList");

            var reflHelper = P43VhParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationReflectionHelpers.cs");
            Assert.Contains(
                reflHelper.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TypeCache.TryGetValue"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "fullName"
                    && i.ArgumentList.Arguments[1].ToString() == "out var cached");
            Assert.Contains(
                reflHelper.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "resolved");

            var repoReaders = P43VhParse(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/PhaseValidationSourceHelpers/RepositoryReaders.cs");
            var splitReaders = P43VhParse(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/PhaseValidationSourceHelpers/SplitReaders.cs");
            Assert.Contains(
                splitReaders.DescendantNodes().OfType<UsingDirectiveSyntax>(),
                u => u.Name?.ToString() == "System.Text");
            var readCam = P43VhSingleMethod(splitReaders, "ReadCameraPublisherSources");
            Assert.Contains(
                readCam.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "StringBuilder");
            Assert.Contains(
                readCam.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "source.Append"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "File.ReadAllText(file)");
            Assert.Contains(
                repoReaders.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "FindRequiredRepoRoot");
            Assert.Contains(
                repoReaders.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ReadRequiredRepoText");
            Assert.Contains(
                repoReaders.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("Missing repository file", StringComparison.Ordinal));

            foreach (var pPath in new[]
            {
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase32Validation.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase40Validation.cs"
            })
            {
                var tree = P43VhParse(pPath);
                Assert.Contains(
                    tree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => i.Expression.ToString() == "PhaseValidationSourceHelpers.ReadRequiredRepoText");
            }

            var protoEdge = P43VhParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/ProtocolEdgeHardeningValidation.cs");
            Assert.Contains(
                protoEdge.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("ReceiveLoop private method exists", StringComparison.Ordinal));
            Assert.Contains(
                protoEdge.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PhaseValidationSourceHelpers.RepoPath");

            var originGuard = P43VhParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/Abstractions/IOriginGuardedFoxgloveTransport.cs");
            var originTrivia = string.Concat(originGuard.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.Contains("file://", originTrivia, StringComparison.Ordinal);
            Assert.Contains("opaque <c>null</c>", originTrivia, StringComparison.Ordinal);

            var wsBackend = P43VhParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/Decomposed/ManagedWsBackend/ManagedWsBackend.LifecycleAndMessaging.cs");
            var wsTrivia = string.Concat(wsBackend.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.Contains("local file origins are accepted", wsTrivia, StringComparison.Ordinal);

            foreach (var fPath in new[]
            {
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase70Validation.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase74Validation.cs"
            })
            {
                var tree = P43VhParse(fPath);
                Assert.Contains(
                    tree.DescendantNodes().OfType<ThrowStatementSyntax>(),
                    t => t.Expression is ObjectCreationExpressionSyntax o
                        && o.Type.ToString() == "Exception"
                        && o.ArgumentList != null
                        && o.ArgumentList.Arguments.Count == 1
                        && o.ArgumentList.Arguments[0].Expression.ToString() == "\"[FAIL] \" + name");
            }

            var p72 = P43VhParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase72Validation.cs");
            Assert.Contains(
                p72.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "_stateType.IsByRefLike");
            var p73 = P43VhParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase73Validation.cs");
            Assert.Contains(
                p73.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("73C-7: clearing MCAP recorder demand", StringComparison.Ordinal));
            var p75 = P43VhParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase75Validation.cs");
            var p75Lits = p75.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("FoxgloveCameraPublisher.cs", p75Lits);
            Assert.Contains("FoxgloveCameraPublisher.Video.cs", p75Lits);
            var p77 = P43VhParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase77Validation.cs");
            Assert.Contains(
                p77.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "package.json");

            var csproj = XDocument.Load(P43VhPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compiled = csproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();
            foreach (var expectedFile in new[]
            {
                "Phase164_37Validation.cs",
                "Phase164_44Validation.cs",
                "Phase163_46Validation.cs",
                "Phase163_48Validation.cs"
            })
            {
                Assert.Contains(compiled, c => string.Equals(c, expectedFile, StringComparison.Ordinal));
            }

            var registryTree = P43VhParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Assert.Contains(
                registryTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ci"
                    && i.ArgumentList.Arguments.Any(a => a.Expression is LiteralExpressionSyntax l
                        && l.IsKind(SyntaxKind.StringLiteralExpression)
                        && l.Token.ValueText == "--phase163-48")
                    && i.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "Phase163_48Validation.Validate"));
        }

        [Fact]
        public void ManifestGenerationAndReflectionSchemaCacheContractsHold()
        {
            var csproj = XDocument.Load(P43VhPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compiled = csproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();
            Assert.Contains(compiled, c => string.Equals(c, "Phase112Validation.cs", StringComparison.Ordinal));
            Assert.Contains(compiled, c => c.Contains("Editor/Shared/FoxRunManifest", StringComparison.Ordinal)
                || c.Contains("Editor\\Shared\\FoxRunManifest", StringComparison.Ordinal));
            Assert.Contains(compiled, c => string.Equals(c, "Phase164_50Validation.cs", StringComparison.Ordinal));

            var generator = P43VhParse("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs");
            Assert.Contains(
                generator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FoxrunManifestWriter.WriteManifestFiles");
            Assert.Contains(
                generator.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CollectManifestMembers");
            Assert.Contains(
                generator.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "GenerateManifestFilesOnly");

            var writer = P43VhParse("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestWriter.cs");
            Assert.Contains(
                writer.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "UTF8Encoding"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 1
                    && o.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.FalseLiteralExpression));

            var hook = P43VhParse("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestPlayModeHook.cs");
            Assert.Contains(
                hook.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "EditorApplication.playModeStateChanged");
            Assert.Contains(
                hook.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "PlayModeStateChange.ExitingEditMode");
            Assert.Contains(
                hook.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FoxrunCodeGenerator.GenerateManifestFilesOnlyWithResult");

            var svcValidator = P43VhParse("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunServiceValidator.cs");
            Assert.Contains(
                svcValidator.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => P43VhHasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "PropertyInfo"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "IsByRefLikeProperty"));
            var isByRefLike = P43VhSingleMethod(svcValidator, "IsByRefLike");
            Assert.Contains(
                isByRefLike.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.ToString() == "IsByRefLikeProperty != null");
            Assert.Contains(
                isByRefLike.DescendantNodes().OfType<CastExpressionSyntax>(),
                c => c.Type.ToString() == "bool" && c.Expression.ToString() == "IsByRefLikeProperty.GetValue(type)");

            var dtoMembers = P43VhParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxServiceDtoValidation/FoxServiceDtoReflectionMembers.cs");
            var serializable = P43VhSingleMethod(dtoMembers, "SerializableMembers");
            Assert.Contains(
                serializable.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "members" && v.Initializer?.Value.ToString() == "current.GetMembers(flags)");
            Assert.Contains(
                serializable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Array.Sort"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "members"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "CompareMemberOrder");
            var isIgnored = P43VhSingleMethod(dtoMembers, "IsIgnored");
            Assert.Contains(
                isIgnored.DescendantNodes().OfType<ForEachStatementSyntax>(),
                f => f.Identifier.ValueText == "attribute"
                    && f.Expression.ToString() == "member.GetCustomAttributes(false)");

            var schemaBuilder = P43VhParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxServiceSchema/FoxServiceSchemaReflectionBuilder.cs");
            var buildMethod = schemaBuilder.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Build" && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Contains(
                buildMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "typeKey" && v.Initializer?.Value.ToString() == "FullTypeName(type)");
            var fullTypeName = P43VhSingleMethod(schemaBuilder, "FullTypeName");
            Assert.Contains(
                fullTypeName.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.ToString() == "(type.FullName ?? type.Name).Replace('+', '.')");
        }

        private static bool P43VhHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            return actual.SequenceEqual(expected.OrderBy(k => k));
        }

        private static MethodDeclarationSyntax P43VhSingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static string P43VhPath(string relativePath)
            => Path.Combine(P43VhRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode P43VhParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P43VhPath(relativePath))).GetRoot();

        private static string P43VhFindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }

            throw new DirectoryNotFoundException("Repository root not found.");
        }
    }
}
