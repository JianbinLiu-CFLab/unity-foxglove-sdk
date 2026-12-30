// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R4 (Session connection, replay adapter, debug envelope, MCAP compression/readers/amendment, and channel facade API).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Enforces multi-profile Roslyn AST and XML contracts replacing source-text assertions
    /// in Phase140_1, Phase140_2, Phase140_5, Phase140_7, Phase140_8, Phase140_9,
    /// Phase149B, and Phase150 validations (Wave 233-R4).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class SessionReplayMcapCompressionAndChannelApiContractsTests
    {
        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        /// <summary>
        /// Verifies Phase140_1/2/5/7 session connection, time broadcaster, replay object adapter,
        /// BinaryEncoding, and single-value debug envelope contracts.
        /// </summary>
        [Fact]
        public void SessionConnectionReplayAdapterAndDebugEnvelopeContractsHold()
        {
            var providersRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(providersRoots, "_ros2BridgeNamespace");

            var connRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Session/FoxgloveSession.Connection.cs");
            foreach (var root in connRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                    ca => string.Equals(ca.Expression.ToString(), "_runtime", StringComparison.Ordinal)
                          && ca.WhenNotNull is InvocationExpressionSyntax inv
                          && inv.Expression is MemberBindingExpressionSyntax mb
                          && string.Equals(mb.Name.Identifier.ValueText, "RequestReplaySubscriberBackfill", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>(),
                    i => i.ToString().IndexOf("subscribe error: {ex.Message}", StringComparison.Ordinal) >= 0
                         || i.ToString().IndexOf("unsubscribe error: {ex.Message}", StringComparison.Ordinal) >= 0);
            }

            var timeBroadcasterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Session/SessionTimeBroadcaster.cs");
            var reserveMethods = timeBroadcasterRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TryReserveBroadcast"))
                .ToArray();
            Assert.NotEmpty(reserveMethods);
            foreach (var m in reserveMethods)
            {
                Assert.DoesNotContain(
                    m.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                         && string.Equals(a.Left.ToString(), "_lastBroadcastTicks", StringComparison.Ordinal)
                         && string.Equals(a.Right.ToString(), "nowTicks", StringComparison.Ordinal));
            }

            var sessionRoots = R4SrmParseWithPartials(CoreRoot + "/Runtime/Core/Session/FoxgloveSession.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(sessionRoots, "BroadcastSessionSnapshot");

            var adapterRoots = R4SrmParseWithPartials(
                CoreRoot + "/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            var resolveFrames = adapterRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ResolveFrame"))
                .ToArray();
            var resolveEntities = adapterRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ResolveEntity"))
                .ToArray();
            Assert.NotEmpty(resolveFrames);
            Assert.NotEmpty(resolveEntities);
            foreach (var rf in resolveFrames)
            {
                Assert.Contains(
                    rf.DescendantNodes().OfType<PrefixUnaryExpressionSyntax>(),
                    u => u.IsKind(SyntaxKind.LogicalNotExpression)
                         && SyntaxFactory.AreEquivalent(u.Operand, SyntaxFactory.ParseExpression("_missedFrames.Contains(childFrameId)")));
            }
            foreach (var re in resolveEntities)
            {
                Assert.Contains(
                    re.DescendantNodes().OfType<PrefixUnaryExpressionSyntax>(),
                    u => u.IsKind(SyntaxKind.LogicalNotExpression)
                         && SyntaxFactory.AreEquivalent(u.Operand, SyntaxFactory.ParseExpression("_missedEntities.Contains(entityId)")));
            }
            foreach (var root in adapterRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<CastExpressionSyntax>(),
                    c => string.Equals(c.Type.ToString(), "float", StringComparison.Ordinal)
                         && c.Expression is ElementAccessExpressionSyntax ea
                         && ((string.Equals(ea.Expression.ToString(), "translation", StringComparison.Ordinal) && R4SrmHasStringArg(ea, "x"))
                             || (string.Equals(ea.Expression.ToString(), "rotation", StringComparison.Ordinal) && R4SrmHasStringArg(ea, "w"))
                             || (string.Equals(ea.Expression.ToString(), "scaleObj", StringComparison.Ordinal) && R4SrmHasStringArg(ea, "x"))
                             || (string.Equals(ea.Expression.ToString(), "color", StringComparison.Ordinal) && R4SrmHasStringArg(ea, "r"))));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.AddExpression)
                         && string.Equals(b.Left.ToString(), "type.FullName", StringComparison.Ordinal));
            }

            var binEncRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Protocol/BinaryEncoding.cs");
            var fetchSuccess = binEncRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "EncodeFetchAssetResponseSuccess"))
                .ToArray();
            Assert.NotEmpty(fetchSuccess);
            foreach (var m in fetchSuccess)
            {
                var zeroAssigns = m.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Where(a => a.Left is ElementAccessExpressionSyntax ea
                                && string.Equals(ea.Expression.ToString(), "frame", StringComparison.Ordinal)
                                && string.Equals(a.Right.ToString(), "0", StringComparison.Ordinal))
                    .Select(a => ((ElementAccessExpressionSyntax)a.Left).ArgumentList.Arguments.FirstOrDefault()?.Expression.ToString())
                    .ToHashSet(StringComparer.Ordinal);
                Assert.False(
                    zeroAssigns.Contains("6") && zeroAssigns.Contains("7") && zeroAssigns.Contains("8") && zeroAssigns.Contains("9"),
                    "EncodeFetchAssetResponseSuccess must use WriteU32LE instead of manual zeroing of frame[6..9].");
            }

            var envelopeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Utilities/FoxgloveDebugOverlayEnvelope.cs");
            var tryCreateValue = envelopeRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TryCreateValue"))
                .ToArray();
            Assert.NotEmpty(tryCreateValue);
            RoslynNegativeContractAssert.AssertNoObjectCreation(
                tryCreateValue,
                "Dictionary",
                creation => creation.Type is GenericNameSyntax g
                            && g.TypeArgumentList.Arguments.Count == 2
                            && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "string", StringComparison.Ordinal)
                            && string.Equals(g.TypeArgumentList.Arguments[1].ToString(), "object", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies Phase140_8/9 MCAP compression/reader/conformance zero-copy guards,
        /// Phase149B amendment safety, and Phase150 raw/proto channel API contracts.
        /// </summary>
        [Fact]
        public void McapCompressionReadersAmendmentAndChannelApiContractsHold()
        {
            var compRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/IO/Mcap/Common/McapCompression.cs");
            foreach (var root in compRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, "copy", StringComparison.Ordinal)
                         && v.Initializer?.Value is ArrayCreationExpressionSyntax arr
                         && arr.Type.ElementType is PredefinedTypeSyntax pt
                         && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                         && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s => string.Equals(s.ToString(), "sourceCount", StringComparison.Ordinal))));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(
                compRoots,
                "ToArray",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && ma.Expression is InvocationExpressionSyntax wrap
                       && wrap.Expression is MemberAccessExpressionSyntax wrapMa
                       && string.Equals(wrapMa.Expression.ToString(), "compressor", StringComparison.Ordinal)
                       && string.Equals(wrapMa.Name.Identifier.ValueText, "Wrap", StringComparison.Ordinal));

            var confWriterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/McapConformance/McapConformanceWriter.cs");
            var recorderRoots = R4SrmParseWithPartials(CoreRoot + "/Runtime/IO/Mcap/Recording/McapRecorder.cs");
            var summaryWriterRoots = confWriterRoots.Concat(recorderRoots).ToArray();
            RoslynNegativeContractAssert.AssertNoInvocation(
                summaryWriterRoots,
                "ToArray",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "summaryBuilder", StringComparison.Ordinal));
            R4SrmAssertNoByteArrayVar(summaryWriterRoots, "crcInput");

            var readerRoots = R4SrmParseWithPartials(CoreRoot + "/Runtime/IO/Mcap/Reader/McapReader.cs");
            R4SrmAssertNoByteArrayVar(readerRoots, "crcInput");
            foreach (var root in readerRoots)
            {
                var docLines = root.DescendantTrivia()
                    .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
                    .SelectMany(t => t.ToFullString().Replace("\r\n", "\n").Split('\n'))
                    .Select(l => l.Trim())
                    .ToArray();
                for (var i = 0; i + 1 < docLines.Length; i++)
                {
                    Assert.False(
                        docLines[i].EndsWith("<summary>", StringComparison.Ordinal)
                        && docLines[i + 1].EndsWith("<summary>", StringComparison.Ordinal),
                        "McapReader XML docs must not contain consecutive duplicate <summary> tags.");
                }
            }

            var decoderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/IO/Mcap/Reader/McapRecordDecoder.cs");
            foreach (var root in decoderRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, "compressed", StringComparison.Ordinal)
                         && v.Initializer?.Value is ArrayCreationExpressionSyntax arr
                         && arr.Type.ElementType is PredefinedTypeSyntax pt
                         && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                         && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                             SyntaxFactory.AreEquivalent(s, SyntaxFactory.ParseExpression("(int)compSize")))));
            }

            var streamingRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/IO/Mcap/Reader/McapStreamingReader.cs");
            foreach (var root in streamingRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, "headerBytes", StringComparison.Ordinal)
                         && v.Initializer?.Value is ArrayCreationExpressionSyntax arr
                         && arr.Type.ElementType is PredefinedTypeSyntax pt
                         && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                         && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                             string.Equals(s.ToString(), "McapWriter.RecordHeaderLength", StringComparison.Ordinal))));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => string.Equals(a.Left.ToString(), "headerBytes", StringComparison.Ordinal)
                         && a.Right is ArrayCreationExpressionSyntax arr
                         && arr.Type.ElementType is PredefinedTypeSyntax pt
                         && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                         && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                             string.Equals(s.ToString(), "McapWriter.RecordHeaderLength", StringComparison.Ordinal))));
            }

            var indexedRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/IO/Mcap/Reader/McapIndexedReader.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(indexedRoots, "_linearMessagesCache");
            RoslynNegativeContractAssert.AssertNoObjectCreation(
                indexedRoots,
                "List",
                creation => creation.Type is GenericNameSyntax g
                            && g.TypeArgumentList.Arguments.Count == 1
                            && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "McapMessage", StringComparison.Ordinal)
                            && creation.ArgumentList != null
                            && creation.ArgumentList.Arguments.Any(a =>
                                a.Expression is InvocationExpressionSyntax inv
                                && inv.Expression.ToString().EndsWith("ReadLinearMessages", StringComparison.Ordinal)));

            var amendRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/IO/Mcap/Recording/McapAmendmentWriter.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(amendRoots, "SetLength");

            var rawChanRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/Channels/FoxgloveRawChannel.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(rawChanRoots, "ReadOnlyMemory");

            var mgrChanRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Channels.cs");
            var publishRaw = mgrChanRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "PublishRawChannel"))
                .ToArray();
            Assert.NotEmpty(publishRaw);
            RoslynNegativeContractAssert.AssertNoInvocation(publishRaw, "PublishJson");
            RoslynNegativeContractAssert.AssertNoInvocation(publishRaw, "PublishProto");

            var protoChanRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Schemas/Proto/Channels/FoxgloveProtoChannel.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                protoChanRoots,
                "PublishProto",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "_manager", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count >= 2
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "Topic", StringComparison.Ordinal)
                       && string.Equals(inv.ArgumentList.Arguments[1].Expression.ToString(), "SchemaName", StringComparison.Ordinal));

            var unitCsproj = StructuredConfigContract.LoadXmlDocument(
                CoreRoot + "/Tests/Unit/FoxgloveSdk.UnitTests.csproj");
            var unitCompiles = StructuredConfigContract.ExtractMsBuildCompileItems(unitCsproj);
            Assert.DoesNotContain(unitCompiles, c =>
                c.Include.Replace('\\', '/').IndexOf("Runtime/Schemas/Proto/Channels/FoxgloveProtoChannel.cs", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool R4SrmHasStringArg(ElementAccessExpressionSyntax ea, string expected)
        {
            return ea.ArgumentList.Arguments.Count == 1
                   && ea.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                   && lit.IsKind(SyntaxKind.StringLiteralExpression)
                   && string.Equals(lit.Token.ValueText, expected, StringComparison.Ordinal);
        }

        private static void R4SrmAssertNoByteArrayVar(IEnumerable<CompilationUnitSyntax> roots, string varName)
        {
            foreach (var root in roots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, varName, StringComparison.Ordinal)
                         && v.Initializer?.Value is ArrayCreationExpressionSyntax arr
                         && arr.Type.ElementType is PredefinedTypeSyntax pt
                         && pt.Keyword.IsKind(SyntaxKind.ByteKeyword));
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> R4SrmParseWithPartials(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }
    }
}
