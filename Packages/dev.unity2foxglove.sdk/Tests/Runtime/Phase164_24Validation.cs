using System;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_24Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-24 Tests ---");
            _passed = 0;

            VerifyPlayModeRefreshUsesChangedSignal();
            VerifyBuildPreprocessReusesGeneratedTypeList();
            VerifyManifestWritersDeferReportsAndStreamCompare();
            VerifySchemaInfoWriterAvoidsHotGenerationAllocations();
            VerifyRegistry();

            Console.WriteLine("Phase 164-24: " + _passed + " checks passed.\n");
        }

        private static void VerifyPlayModeRefreshUsesChangedSignal()
        {
            // 164-24A-1 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifyBuildPreprocessReusesGeneratedTypeList()
        {
            // 164-24B-1..2 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifyManifestWritersDeferReportsAndStreamCompare()
        {
            foreach (var path in new[]
            {
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestWriter.cs",
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestWriter.cs"
            })
            {
                var source = Read(path);
                var write = PhaseValidationSourceHelpers.SourceMethod(source, "private static bool WriteIfChanged");

                var root = CSharpSyntaxTree.ParseText(source).GetRoot();
                var reportGuard = root.DescendantNodes().OfType<IfStatementSyntax>()
                    .FirstOrDefault(branch => SyntaxFactory.AreEquivalent(
                        branch.Condition,
                        SyntaxFactory.ParseExpression("manifestChanged || hashChanged || !File.Exists(reportPath)")));
                var writeReportCall = reportGuard?.Statement.DescendantNodesAndSelf()
                    .OfType<InvocationExpressionSyntax>()
                    .FirstOrDefault(call =>
                        (call.Expression is SimpleNameSyntax name && name.Identifier.ValueText == "WriteReport")
                        || (call.Expression is MemberAccessExpressionSyntax access && access.Name.Identifier.ValueText == "WriteReport"));
                var writeNode = SyntaxFactory.ParseMemberDeclaration(write) as MethodDeclarationSyntax;

                Check(reportGuard != null && writeReportCall != null && writeReportCall.SpanStart > reportGuard.SpanStart,
                    "164-24C-1: manifest report serialization is deferred until a write is needed: " + path);
                Check(writeNode != null
                      && writeNode.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                          .Any(v => v.Identifier.ValueText == "existing"
                              && v.Initializer != null
                              && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("new FileInfo(path)")))
                      && writeNode.DescendantNodes().OfType<BinaryExpressionSyntax>()
                          .Any(bin => SyntaxFactory.AreEquivalent(bin, SyntaxFactory.ParseExpression("existing.Length == bytes.Length")))
                      && writeNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                          .Any(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("FileContentEquals(path, bytes)")))
                      && !writeNode.DescendantNodes().OfType<SimpleNameSyntax>()
                          .Any(name => name.Identifier.ValueText == "ReadAllBytes"),
                    "164-24C-2: manifest writer uses length-first streaming equality: " + path);
            }

            // 164-24C-3 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifySchemaInfoWriterAvoidsHotGenerationAllocations()
        {
            // 164-24D-2 and 164-24D-4 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifyRegistry()
        {
            // Source registry string check migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
            Check(PhaseValidationRegistry.DefaultValidations(false)
                      .Any(item => item.Flag == "--phase164-24"),
                "164-24E-1: validation registry executes Phase164-24 in the default lane");
        }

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
