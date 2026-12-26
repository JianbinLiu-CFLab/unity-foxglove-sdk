using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_50Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-50 Tests ---");
            _passed = 0;

            VerifyTerunServiceValidationReferenceCaches();
            VerifyBuildFallbackReflectionCaches();
            VerifyReflectionMemberScanAvoidsLinqAllocations();
            VerifySchemaBuilderUsesCompactMemoKeys();
            VerifyRegistry();

            Console.WriteLine("Phase 164-50: " + _passed + " checks passed.\n");
        }

        private static void VerifyTerunServiceValidationReferenceCaches()
        {
            foreach (var path in new[]
            {
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/TerunServiceDeclarativeRpcValidation.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/TerunServiceDtoSerializationAnalyzerValidation.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/TerunServiceEditorSchemaPolishValidation.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/TerunServiceDtoGraphWalkerConvergenceValidation.cs"
            })
            {
                var root = CSharpSyntaxTree.ParseText(Read(path)).GetRoot();
                var hasCachedField = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Any(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                        && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                        && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                        && f.Declaration.Type.ToString() == "Lazy<MetadataReference[]>"
                        && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "CachedReferences"));
                var referencesMethod = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .FirstOrDefault(m => m.Identifier.ValueText == "References"
                        && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                        && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                        && m.ParameterList.Parameters.Count == 0);
                var hasReferencesForward = referencesMethod != null
                    && referencesMethod.ReturnType.ToString() == "MetadataReference[]"
                    && referencesMethod.ExpressionBody != null
                    && SyntaxFactory.AreEquivalent(referencesMethod.ExpressionBody.Expression, SyntaxFactory.ParseExpression("CachedReferences.Value"));
                var hasCreateReferences = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Identifier.ValueText == "CreateReferences"
                        && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                        && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                        && m.ReturnType.ToString() == "MetadataReference[]"
                        && m.ParameterList.Parameters.Count == 0);
                Check(hasCachedField && hasReferencesForward && hasCreateReferences,
                    "164-50A-1: " + path + " caches Roslyn metadata references");
            }
        }

        private static void VerifyBuildFallbackReflectionCaches()
        {
            var generator = Read("Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunServiceValidator.cs");
            var byRefLike = SourceMethod(generator, "private static bool IsByRefLike(Type type)");
            // Positive checks in 164-50B-1 migrated to RuntimeHarnessAndValidationCacheContractsTests.
            Check(!byRefLike.Contains("typeof(Type).GetProperty", StringComparison.Ordinal),
                "164-50B-1: build fallback avoids per-call Type.IsByRefLike reflection lookup");
        }

        private static void VerifyReflectionMemberScanAvoidsLinqAllocations()
        {
            var members = Read("Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunServiceDtoValidation/TerunServiceDtoReflectionMembers.cs");
            var serializable = SourceMethod(members, "public static IEnumerable<MemberInfo> SerializableMembers(Type type)");
            var ignored = SourceMethod(members, "public static bool IsIgnored(MemberInfo member)");
            // Positive checks in 164-50C-1..2 migrated to RuntimeHarnessAndValidationCacheContractsTests.
            Check(!members.Contains("using System.Linq;", StringComparison.Ordinal)
                  && !serializable.Contains(".OrderBy(", StringComparison.Ordinal),
                "164-50C-1: reflection DTO member scan avoids System.Linq and OrderBy");
            Check(!ignored.Contains(".Any(", StringComparison.Ordinal),
                "164-50C-2: ignored-member detection scans attributes without LINQ closures");
            var membersRoot = CSharpSyntaxTree.ParseText(members).GetRoot();
            Check(membersRoot.DescendantNodes().OfType<ForEachStatementSyntax>()
                .Any(loop => loop.Identifier.ValueText == "attribute"
                    && SyntaxFactory.AreEquivalent(loop.Expression, SyntaxFactory.ParseExpression("member.GetCustomAttributes(false)"))),
                "164-50C-3: DTO member attribute reads use non-inherited custom attributes");
        }

        private static void VerifySchemaBuilderUsesCompactMemoKeys()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunServiceSchema/TerunServiceSchemaReflectionBuilder.cs");
            var build = SourceMethod(source, "private static TerunServiceSchemaModel Build(");
            // Positive checks in 164-50D-1..2 migrated to RuntimeHarnessAndValidationCacheContractsTests.
            Check(!build.Contains("AssemblyQualifiedName", StringComparison.Ordinal),
                "164-50D-1: reflection schema builder avoids AssemblyQualifiedName memo keys");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            // 164-50E-2 migrated to RuntimeHarnessAndValidationCacheContractsTests.
            Check(registry.Contains("\"--phase164-50\"", StringComparison.Ordinal), "164-50E-1: validation registry exposes Phase164-50");
        }

        private static string SourceMethod(string source, string signature)
            => PhaseValidationSourceHelpers.SourceMethod(source, signature);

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
