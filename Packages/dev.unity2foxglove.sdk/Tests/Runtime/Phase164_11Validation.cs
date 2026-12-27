using System;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_11Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-11 Tests ---");
            _passed = 0;

            VerifyReplayEngineHotPathCaches();
            VerifyReplayControllerChannelContextCache();
            VerifyExistingCursorEndpointOptimizationsRemainInPlace();
            VerifyRegistry();

            Console.WriteLine("Phase 164-11: " + _passed + " checks passed.\n");
        }

        private static void VerifyReplayEngineHotPathCaches()
        {
            // 164-11A-1..3 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests and ManagerReplayAndTransportSecurityContractsTests.
        }

        private static void VerifyReplayControllerChannelContextCache()
        {
            var source = PhaseValidationSourceHelpers.ReadReplayControllerSources();
            var createContext = PhaseValidationSourceHelpers.SourceMethod(source, "private ReplayMessageContext CreateReplayMessageContext");
            var channelContext = PhaseValidationSourceHelpers.SourceType(source, "private readonly struct ReplayChannelContext");

            var sourceRoot = CSharpSyntaxTree.ParseText(source).GetRoot();
            var createContextNode = SyntaxFactory.ParseMemberDeclaration(createContext) as MethodDeclarationSyntax;
            var channelContextNode = SyntaxFactory.ParseMemberDeclaration(channelContext) as StructDeclarationSyntax;

            Check(sourceRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                      .Any(f => f.Declaration.Type.ToString() == "Dictionary<ushort, ReplayChannelContext>"
                          && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_channelContextMap"))
                  && sourceRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                      .Any(a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("_channelContextMap = new Dictionary<ushort, ReplayChannelContext>()")))
                  && sourceRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                      .Any(a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("_channelContextMap[c.Id] = new ReplayChannelContext(c, s)"))),
                "164-11C-1: replay enable builds a combined channel/schema context cache");
            Check(createContextNode != null
                  && createContextNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                      .Any(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("_channelContextMap.TryGetValue(message.ChannelId, out channelContext)")))
                  && !createContextNode.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>()
                      .Any(c => SyntaxFactory.AreEquivalent(c.Expression, SyntaxFactory.ParseExpression("_channelMap")))
                  && !createContextNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                      .Any(call => SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("_summarySchemas.TryGetValue"))),
                "164-11C-3: scene replay context creation no longer performs two dictionaries lookups per message");
            Check(channelContextNode != null
                  && channelContextNode.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                      .Any(ctor => ctor.Identifier.ValueText == "ReplayChannelContext"
                          && ctor.ParameterList.Parameters.Count == 2
                          && ctor.ParameterList.Parameters[0].Type.ToString() == "McapChannel"
                          && ctor.ParameterList.Parameters[1].Type.ToString() == "McapSchema")
                  && channelContextNode.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                      .Any(a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("Topic = channel?.Topic ?? string.Empty")))
                  && channelContextNode.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                      .Any(a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("SchemaEncoding = schema?.Encoding ?? string.Empty"))),
                "164-11C-4: combined replay context preserves empty-string fallback semantics");
        }

        private static void VerifyExistingCursorEndpointOptimizationsRemainInPlace()
        {
            // 164-11D-1..2 migrated to ManagerReplayAndTransportSecurityContractsTests and RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-11E-1..2 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests and ManagerReplayAndTransportSecurityContractsTests.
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
