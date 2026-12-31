// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Consolidated Terun contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunProviderContractsTests
    {
        [Fact]
        public void TerunHubContracts()
        {
            var trees = ParseCSharpWithDecomposed("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.cs");

            var fields = trees.SelectMany(t => t.DescendantNodes().OfType<FieldDeclarationSyntax>()).ToList();
            Assert.Contains(fields, f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                && f.Modifiers.Any(SyntaxKind.StaticKeyword)
                && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                && f.Declaration.Type.ToString() == "object"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "PendingGate"));
            Assert.Contains(fields, f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                && f.Modifiers.Any(SyntaxKind.StaticKeyword)
                && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                && f.Declaration.Type.ToString() == "List<IFoxgloveLogSource>"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "Pending"));
            Assert.Contains(fields, f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                && f.Modifiers.Any(SyntaxKind.StaticKeyword)
                && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                && f.Declaration.Type.ToString() == "HashSet<IFoxgloveLogSource>"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "PendingSet"));

            var register = FindMethod_S28(trees, "RegisterSource");
            Assert.Contains(register.DescendantNodes().OfType<LockStatementSyntax>(),
                lk => lk.Expression.ToString() == "PendingGate"
                    && lk.Statement.DescendantNodes().OfType<IfStatementSyntax>().Any(s =>
                        s.Condition.ToString() == "PendingSet.Add(source)"
                        && s.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                            .Any(inv => inv.Expression.ToString() == "Pending.Add"
                                && inv.ArgumentList.Arguments.Count == 1
                                && inv.ArgumentList.Arguments[0].Expression.ToString() == "source")));

            var unregister = FindMethod_S28(trees, "UnregisterSource");
            Assert.Contains(unregister.DescendantNodes().OfType<LockStatementSyntax>(),
                lk => lk.Expression.ToString() == "PendingGate"
                    && HasInvocation(lk.Statement, "PendingSet.Remove", "source")
                    && HasInvocation(lk.Statement, "Pending.Remove", "source"));

            var reset = FindMethod_S28(trees, "ResetStaticState");
            Assert.Contains(reset.DescendantNodes().OfType<LockStatementSyntax>(),
                lk => lk.Expression.ToString() == "PendingGate"
                    && HasZeroArgInvocation(lk.Statement, "PendingSet.Clear")
                    && HasZeroArgInvocation(lk.Statement, "Pending.Clear"));

            var drain = FindMethod_S28(trees, "DrainPending");
            var drainLock = drain.DescendantNodes().OfType<LockStatementSyntax>()
                .FirstOrDefault(lk => lk.Expression.ToString() == "PendingGate");
            Assert.NotNull(drainLock);
            Assert.Contains(drainLock!.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "copy" && a.Right.ToString() == "Pending.ToArray()");
            Assert.True(HasZeroArgInvocation(drainLock.Statement, "Pending.Clear"));
            Assert.True(HasZeroArgInvocation(drainLock.Statement, "PendingSet.Clear"));
            var drainLoop = drain.DescendantNodes().OfType<ForEachStatementSyntax>()
                .FirstOrDefault(fe => fe.Identifier.ValueText == "source"
                    && fe.Expression.ToString() == "copy"
                    && HasInvocation(fe.Statement, "QueueAdd", "source"));
            Assert.NotNull(drainLoop);
            Assert.True(drainLock.Span.End < drainLoop!.SpanStart,
                "DrainPending must release PendingGate before calling QueueAdd.");

            var sourceStateProps = trees.SelectMany(t => t.DescendantNodes().OfType<PropertyDeclarationSyntax>()).ToList();
            Assert.Contains(sourceStateProps, p => p.Identifier.ValueText == "Topics"
                && p.Type.ToString() == "FoxgloveLogTopicInfo[]"
                && p.AccessorList != null
                && p.AccessorList.Accessors.Count == 1
                && p.AccessorList.Accessors[0].IsKind(SyntaxKind.GetAccessorDeclaration));
            Assert.Contains(sourceStateProps, p => p.Identifier.ValueText == "Timers"
                && p.Type.ToString() == "FixedRatePublishState[]"
                && p.AccessorList != null
                && p.AccessorList.Accessors.Count == 1
                && p.AccessorList.Accessors[0].IsKind(SyntaxKind.GetAccessorDeclaration));

            var addSource = FindMethod_S28(trees, "AddSourceNow");
            Assert.Contains(addSource.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "topics[index]" && a.Right.ToString() == "info");

            var hubUpdate = FindMethod_S28(trees, "Update");
            Assert.Contains(hubUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TryPublishScheduled"
                    && inv.ArgumentList.Arguments.Count == 4
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "state.Topics[index]"
                    && inv.ArgumentList.Arguments[3].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                    && inv.ArgumentList.Arguments[3].Expression.ToString() == "state.Timers[index]");

            var tryPublish = FindMethod_S28(trees, "TryPublishScheduled");
            Assert.DoesNotContain(tryPublish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => (inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "FoxgloveLog_GetTopic")
                    || (inv.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "FoxgloveLog_GetTopic"));
            Assert.Contains(tryPublish.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "TerunPolicy.Change");
            Assert.Contains(tryPublish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Expression.ToString() == "FixedRatePublishScheduler"
                    && ma.Name.Identifier.ValueText == "ShouldPublish");
            Assert.Contains(tryPublish.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "timer" && a.Right.ToString() == "default");
            Assert.Contains(tryPublish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TryPublish");

        }

        /// <summary>
        /// Verifies Phase186 third-party clean-room notice and core/Bridge provider generation boundaries.
        /// </summary>
        [Fact]
        public void CleanRoomNoticesAndProviderGenerationBoundariesHold()
        {
            var notices = MarkdownContractDocument.LoadRepositoryFile("THIRD_PARTY_NOTICES.md");
            Assert.True(notices.HasHeading("Unity-Technologies/ROS-TCP-Connector (reference-only review)", level: 2));
            var rosTcpSection = notices.GetSectionLines("Unity-Technologies/ROS-TCP-Connector (reference-only review)");
            Assert.Contains(rosTcpSection, line =>
                line.IndexOf("no implementation code or comments were copied", StringComparison.Ordinal) >= 0);
            Assert.True(notices.HasInlineCodeToken("Tools/ros2_bridge/unity2foxglove_ros2_bridge/PROVENANCE.json"));

            var coreEmitterRoots = B2BrParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs");
            var fanoutRoots = new[]
                {
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Transport/TerunTransportContributions.cs",
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Transport/TerunGeneratedTransportFanout.cs",
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Transport/TerunOrdinaryTransportFanout.cs",
                }
                .SelectMany(B2BrParseWithPartials)
                .ToArray();
            foreach (var forbidden in new[] { "Ros2Bridge", "Ros2Cdr", "U2R2" })
            {
                B2BrAssertNoSymbolOrLiteralContaining(coreEmitterRoots, forbidden, StringComparison.Ordinal);
                B2BrAssertNoSymbolOrLiteralContaining(fanoutRoots, forbidden, StringComparison.Ordinal);
            }

            var bridgeRoots = B2BrParseWithPartials(
                "Packages/ros2/dev.terun.ros2.bridge/Editor/Terun/TerunBridgeSourceEmitter/TerunBridgeSourceEmitter.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(bridgeRoots, "System.Reflection");
            B2BrAssertNoQualifiedOrLiteralContaining(bridgeRoots, "System.Reflection", StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies one-way optional package dependency direction, same-GameObject Manager
        /// attachment, neutral registry lifecycle, typed-binding dispatch, and fail-closed
        /// rejection of untyped publish/subscribe routes.
        /// </summary>
        [Fact]
        public void R2fuTransportProviderBoundaryAndTypedBindingContractsHold()
        {
            using (var doc = JsonDocument.Parse(File.ReadAllText(ResolveFile("Packages/ros2/dev.terun.ros2.native/Runtime/Unity2Foxglove.Ros2ForUnity.asmdef"))))
            {
                var refs = doc.RootElement.GetProperty("references").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("Unity.FoxgloveSDK", refs);
            }

            var provider = ParseTree(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2TransportProvider.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var providerClass = provider.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "TerunRos2TransportProvider");
            Assert.NotNull(providerClass.BaseList);
            Assert.Contains(providerClass.BaseList.Types, t => t.ToString() == "ITerunTransportProvider");
            Assert.Contains(provider.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "TerunRos2CustomPublisherHub");
            Assert.True(HasCall(provider, "GetComponent<FoxgloveManager>"));
            Assert.True(HasCall(provider, "_manager.RegisterTerunTransportProvider", "this"));
            Assert.True(HasCall(provider, "manager.UnregisterTerunTransportProvider", "this"));
            var onDisable = FindMethod_S58(provider, "OnDisable");
            Assert.NotNull(onDisable.ExpressionBody);
            Assert.Equal("Detach()", onDisable.ExpressionBody.Expression.ToString());

            var providerStrings = GatherStringValues(provider);
            Assert.Contains("The R2FU Provider must share a GameObject with one FoxgloveManager.", providerStrings);
            Assert.Contains("R2FU routes are emitted as generated typed ROS2 bindings, not untyped byte payloads.", providerStrings);
            Assert.Contains("R2FU subscriptions are emitted as generated typed ROS2 bindings.", providerStrings);
            Assert.True(HasCallAnyArgs(provider, "TerunTransportPublishResult.Rejected"));
            Assert.True(HasCallAnyArgs(provider, "TerunTransportSubscribeResult.Rejected"));

            var binding = ParseTree(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2CustomPublisherBinding.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            Assert.Contains(binding.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "ITerunRos2NativePublisherBackend");
            Assert.True(HasCall(binding, "_backend.TryPublish", "token", "mapped"));
        }

        /// <summary>
        /// Verifies descriptor semantic fields, comparer keys, recoverable schema registration
        /// isolation, topic metadata emission, channel overwrite diagnostics, and csproj entry.
        /// </summary>
        [Fact]
        public void DescriptorSemanticFieldsRegistryAndChannelDiagnosticsContractsHold()
        {
            var writerStrings = GatherStringValues(ParseTree("Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationDescriptorJsonWriter.cs"));
            foreach (var key in new[] { "onlyIf", "onlyIfMemberKind", "isAggregateMember", "isStream", "jsonFieldName" })
                Assert.Contains(key, writerStrings);

            var comparer = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationDescriptorComparer.cs");
            Assert.Contains(comparer.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "member.CanonicalType");
            Assert.Contains("jsonFieldName", GatherStringValues(comparer));

            var schemaReg = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunSchemaInfoRegistry.cs");
            Assert.Contains(schemaReg.DescendantNodes().OfType<EventFieldDeclarationSyntax>(),
                e => e.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && e.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && e.Declaration.Variables.Any(v => v.Identifier.ValueText == "GeneratedSchemaRegistrationFailed"));
            Assert.NotNull(FindMethod_S58(schemaReg, "IsRecoverableSchemaException"));

            var topicEmitter = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/TopicMetadataEmitter.cs");
            Assert.Contains(topicEmitter.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "field.CanonicalType");
            Assert.Contains(topicEmitter.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "field.JsonFieldName");

            var channelReg = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Core/Registries/ChannelRegistry.cs");
            Assert.Contains(channelReg.DescendantNodes().OfType<EventFieldDeclarationSyntax>(),
                e => e.Declaration.Variables.Any(v => v.Identifier.ValueText == "ChannelOverwritten"));
            Assert.NotNull(FindMethod_S58(channelReg, "IsConflictingDescriptor"));
        }

        private static bool HasInvocation(SyntaxNode root, string target, string singleArg)
            => root.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == target
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == singleArg);

        private static bool HasZeroArgInvocation(SyntaxNode root, string target)
            => root.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == target && inv.ArgumentList.Arguments.Count == 0);

        private static MethodDeclarationSyntax FindMethod_S28(IReadOnlyList<SyntaxNode> roots, string name)
        {
            var method = roots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method!;
        }

        private static SyntaxNode ParseCSharp(string relativePath, string[] preprocessorSymbols = null)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }

        private static List<SyntaxNode> ParseCSharpWithDecomposed(string relativePath, string[] preprocessorSymbols = null)
        {
            var result = new List<SyntaxNode> { ParseCSharp(relativePath, preprocessorSymbols) };
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            if (dir != null)
            {
                var options = preprocessorSymbols == null
                    ? CSharpParseOptions.Default
                    : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
                foreach (var file in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
                    result.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(file), options, path: file).GetRoot());
                var decomposed = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposed))
                {
                    foreach (var file in Directory.GetFiles(decomposed, "*.cs").OrderBy(p => p, StringComparer.Ordinal))
                        result.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(file), options, path: file).GetRoot());
                }
            }
            return result;
        }

        private static IReadOnlyList<CompilationUnitSyntax> B2BrParseWithPartials(string primaryRelativePath)
        {
            var rootDir = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                    .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(rootDir, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            var parsedDecomposedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                var full = RoslynNegativeContractAssert.ResolveRepositoryFile(file);
                var fileDir = Path.GetDirectoryName(full) ?? string.Empty;
                var stemDecomposedDir = Path.Combine(fileDir, "Decomposed", Path.GetFileNameWithoutExtension(full));
                IReadOnlyList<CompilationUnitSyntax> fileRoots;
                if (Directory.Exists(stemDecomposedDir))
                {
                    parsedDecomposedDirs.Add(stemDecomposedDir);
                    fileRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(file);
                }
                else
                {
                    fileRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file);
                }

                roots.AddRange(fileRoots);

                foreach (var typeName in fileRoots
                    .SelectMany(r => r.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
                    .Select(t => t.Identifier.ValueText)
                    .Distinct(StringComparer.Ordinal))
                {
                    var typeDecomposedDir = Path.Combine(fileDir, "Decomposed", typeName);
                    if (Directory.Exists(typeDecomposedDir) && parsedDecomposedDirs.Add(typeDecomposedDir))
                    {
                        foreach (var part in Directory.GetFiles(typeDecomposedDir, "*.cs", SearchOption.AllDirectories)
                            .OrderBy(p => p, StringComparer.Ordinal))
                        {
                            var partRel = Path.GetRelativePath(rootDir, part).Replace('\\', '/');
                            roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(partRel));
                        }
                    }
                }
            }
            return roots;
        }

        private static string B2BrFormatSpan(FileLinePositionSpan span)
        {
            var path = string.IsNullOrEmpty(span.Path) ? "<memory>" : span.Path;
            return path + ":" + (span.StartLinePosition.Line + 1);
        }

        private static void B2BrAssertNoStringLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(literalHit == null,
                    "Forbidden string literal containing '" + fragment + "' at "
                    + (literalHit == null ? string.Empty : B2BrFormatSpan(literalHit.GetLocation().GetLineSpan()) + ": " + literalHit));

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(interpHit == null,
                    "Forbidden interpolated string text containing '" + fragment + "' at "
                    + (interpHit == null ? string.Empty : B2BrFormatSpan(interpHit.GetLocation().GetLineSpan()) + ": " + interpHit.TextToken.ValueText));
            }
        }

        private static void B2BrAssertNoSymbolOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var identHit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(identHit == default,
                    "Forbidden identifier containing '" + fragment + "' found at "
                    + B2BrFormatSpan(identHit.GetLocation().GetLineSpan()) + ": " + identHit.ValueText);
            }

            B2BrAssertNoStringLiteralContaining(roots, fragment, comparison);
        }

        private static void B2BrAssertNoQualifiedOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string qualifiedFragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var qHit = root.DescendantNodes()
                    .OfType<QualifiedNameSyntax>()
                    .FirstOrDefault(q => q.ToString().IndexOf(qualifiedFragment, comparison) >= 0);
                Assert.True(qHit == null,
                    "Forbidden qualified name containing '" + qualifiedFragment + "' at "
                    + (qHit == null ? string.Empty : B2BrFormatSpan(qHit.GetLocation().GetLineSpan()) + ": " + qHit));

                var mHit = root.DescendantNodes()
                    .OfType<MemberAccessExpressionSyntax>()
                    .FirstOrDefault(m => m.ToString().IndexOf(qualifiedFragment, comparison) >= 0);
                Assert.True(mHit == null,
                    "Forbidden member access containing '" + qualifiedFragment + "' at "
                    + (mHit == null ? string.Empty : B2BrFormatSpan(mHit.GetLocation().GetLineSpan()) + ": " + mHit));
            }

            B2BrAssertNoStringLiteralContaining(roots, qualifiedFragment, comparison);
        }

        private static List<string> GatherStringValues(SyntaxNode root)
        {
            var results = new List<string>();
            foreach (var token in root.DescendantTokens())
            {
                if (token.IsKind(SyntaxKind.StringLiteralToken)
                    || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                {
                    results.Add(token.ValueText);
                }
            }

            return results;
        }

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && i.ArgumentList.Arguments.Count == expectedArgs.Length
                    && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok));
        }

        private static bool HasCallAnyArgs(SyntaxNode root, string expressionText)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText);
        }

        private static MethodDeclarationSyntax FindMethod_S58(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
        }
    }
}
