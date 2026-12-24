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
    public sealed class DataLoaderManagerEvidenceAndDocContractsTests
    {
        private static readonly string DlMgrRepoRoot = DlMgrFindRepoRoot();

        [Fact]
        public void DataLoaderPartitionLoggerManagerTooltipsAndDocsContractsHold()
        {
            var selfRoot = DlMgrParse("Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/Phase173109ReviewTests.cs");
            Assert.True(selfRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "File.Exists"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "Path.Combine(dir.FullName, \".git\")"));

            var dlRoot = DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            Assert.True(dlRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.Left.ToString() == "EndTimeNs"
                    && a.Right.ToString() == "query?.TimeNs ?? ulong.MaxValue"));
            var dlCls = dlRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "McapDataLoader");
            Assert.True(dlCls.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                && dlCls.Modifiers.Any(m => m.IsKind(SyntaxKind.SealedKeyword))
                && dlCls.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)));
            foreach (var mName in new[]
            {
                "Initialize", "BuildChannelAndQueryMaps", "CopyUShorts",
                "CopyStrings", "CreateLazyIterator", "CreateDecodedIterator", "TryDecodeMessage"
            })
            {
                Assert.True(dlCls.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Identifier.ValueText == mName), "Missing method in McapDataLoader: " + mName);
            }

            var initRoot = DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoader.InitializationBuilder.cs");
            var initCls = initRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "McapDataLoaderInitializationBuilder");
            Assert.True(initCls.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))
                && initCls.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            foreach (var mName in new[]
            {
                "AddSchemas", "AddChannels", "AddTimeRange",
                "AddMetadataIndexes", "AddAttachmentIndexes", "AddSummaryCounts"
            })
            {
                Assert.True(initCls.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Identifier.ValueText == mName), "Missing method in InitializationBuilder: " + mName);
            }
            var addMeta = initCls.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "AddMetadataIndexes");
            Assert.True(addMeta.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                && addMeta.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));

            var diagRoot = DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoader.Diagnostics.cs");
            foreach (var mName in new[]
            {
                "AddSequentialFallbackProblems", "AddSchemaReferenceProblems", "AddFoxRunSchemaMetadataProblems"
            })
            {
                Assert.True(diagRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Identifier.ValueText == mName
                        && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))), mName);
            }

            var unityLogRoot = DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Logging/FoxgloveLogger.cs");
            Assert.True(unityLogRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "string.Concat"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "Prefix"
                    && inv.ArgumentList.Arguments[1].ToString() == "message"));
            var coreLogRoot = DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Abstractions/IFoxgloveLogger.cs");
            Assert.True(coreLogRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "string.Concat"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "WarningPrefix"
                    && inv.ArgumentList.Arguments[1].ToString() == "message"));

            var mgrRoot = DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            var mgrTooltips = mgrRoot.DescendantNodes().OfType<AttributeSyntax>()
                .Where(a => a.Name.ToString() == "Tooltip" && a.ArgumentList != null)
                .Select(a => a.ArgumentList.Arguments.ToString())
                .ToArray();
            foreach (var phrase in new[]
            {
                "Avoid committing machine-local or private certificate paths",
                "Prefer FOXGLOVE_CERTIFICATE_PASSWORD",
                "Prefer FOXGLOVE_SHARED_TOKEN",
                "Prefer FOXGLOVE_REPLAY_CURSOR_TOKEN",
                "Prefer FOXGLOVE_REMOTE_MCAP_TOKEN"
            })
            {
                Assert.True(mgrTooltips.Any(t => t.Contains(phrase, StringComparison.Ordinal)), "Missing tooltip: " + phrase);
            }

            var trailerRoot = DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapTrailerInfo.cs");
            Assert.True(trailerRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))
                    && f.Declaration.Type.ToString() == "ulong"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "FooterOffset"))
                || trailerRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Any(p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))
                    && p.Type.ToString() == "ulong"
                    && p.Identifier.ValueText == "FooterOffset"));

            var catTrivia = string.Concat(DlMgrParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/ValidationCategory.cs")
                .DescendantTrivia().Select(t => t.ToFullString()));
            Assert.True(catTrivia.Contains("No Unity Editor, network, hardware", StringComparison.Ordinal));
            Assert.True(catTrivia.Contains("Requires human observation", StringComparison.Ordinal));

            var nativeTrivia = string.Concat(DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/Transport/Native/NativeFoxgloveBackend.cs")
                .DescendantTrivia().Select(t => t.ToFullString()));
            Assert.True(nativeTrivia.Contains("treat this file as a partially implemented backend", StringComparison.Ordinal));
        }

        [Fact]
        public void ManagerFocusedPartialsHoldServicesAndClientEventsContracts()
        {
            var svcRoot = DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Services.cs");
            var svcCls = svcRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "FoxgloveManager");
            Assert.True(svcCls.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                && svcCls.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)));
            var svcTrivia = string.Concat(svcRoot.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.True(svcTrivia.Contains("// Module: Runtime/Components/Manager", StringComparison.Ordinal));
            Assert.True(svcTrivia.Contains("// Purpose:", StringComparison.Ordinal));
            foreach (var (ret, name) in new[]
            {
                ("void", "RegisterParameter"),
                ("bool", "UnregisterParameter"),
                ("uint", "RegisterService"),
                ("bool", "UnregisterService")
            })
            {
                Assert.True(svcCls.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                        && m.ReturnType.ToString() == ret
                        && m.Identifier.ValueText == name), name);
            }

            var ceRoot = DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs");
            var ceCls = ceRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "FoxgloveManager");
            Assert.True(ceCls.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                && ceCls.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)));
            var ceTrivia = string.Concat(ceRoot.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.True(ceTrivia.Contains("// Module: Runtime/Components/Manager", StringComparison.Ordinal));
            Assert.True(ceTrivia.Contains("// Purpose:", StringComparison.Ordinal));
            Assert.True(ceRoot.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Any(u => u.Name.ToString() == "Unity.FoxgloveSDK.Core"));
            foreach (var mName in new[]
            {
                "EnqueueConnect", "EnqueueDisconnect", "EnqueueClientLifecycleEvent",
                "EnqueueClientMessageEvent", "DrainClientEventQueue", "ClearClientEvents"
            })
            {
                Assert.True(ceCls.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                        && m.Identifier.ValueText == mName), mName);
            }
            var evtStruct = ceRoot.DescendantNodes().OfType<StructDeclarationSyntax>()
                .Single(s => s.Identifier.ValueText == "ClientEvent");
            Assert.True(evtStruct.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))
                && evtStruct.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword)));
            Assert.True(evtStruct.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .Any(c => c.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))));
            foreach (var fName in new[] { "Connect", "Disconnect", "Message" })
            {
                Assert.True(evtStruct.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                        && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                        && m.ReturnType.ToString() == "ClientEvent"
                        && m.Identifier.ValueText == fName), fName);
            }
        }

        [Fact]
        public void SchemaEvidenceWritersChannelDocsAndRunnersContractsHold()
        {
            var pathsRoot = DlMgrParse("Packages/dev.unity2foxglove.sdk/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidencePaths.cs");
            Assert.True(pathsRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "Path.GetFullPath"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "Path.Combine(ProjectRoot, candidate)"));
            Assert.True(pathsRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText == "Schema evidence root must stay inside Assets."));
            Assert.True(pathsRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Any(p => p.Identifier.ValueText == "ProjectAssetsRoot"));
            Assert.True(pathsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "IsSameOrChildPath"));

            var buildRoot = DlMgrParse("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunBuildPreprocess.cs");
            Assert.True(buildRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "RemoveStaleLinkXml"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "linkPath"));
            Assert.True(buildRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("Failed at: delete-stale-link", StringComparison.Ordinal)));
            Assert.True(buildRoot.DescendantNodes().OfType<ThrowStatementSyntax>()
                .Any(t => t.Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "BuildFailedException"));

            foreach (var writerRel in new[]
            {
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxRunSchemaInfoWriter.cs",
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestWriter.cs"
            })
            {
                var wRoot = DlMgrParse(writerRel);
                Assert.True(wRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "TryDeleteTempFile"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].ToString() == "tempPath"), writerRel);
                Assert.True(wRoot.DescendantNodes().OfType<CatchClauseSyntax>()
                    .Any(c => c.Declaration != null && c.Declaration.Type.ToString() == "IOException"), writerRel);
                Assert.True(wRoot.DescendantNodes().OfType<CatchClauseSyntax>()
                    .Any(c => c.Declaration != null && c.Declaration.Type.ToString() == "UnauthorizedAccessException"), writerRel);
            }

            var jsonChanRoot = DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/Channels/FoxgloveJsonChannel.cs");
            Assert.True(jsonChanRoot.DescendantNodes().OfType<ThrowStatementSyntax>()
                .Any(t => t.Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "ArgumentNullException"
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.ToString() == "nameof(manager)"));
            var jsonChanTrivia = string.Concat(jsonChanRoot.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.True(jsonChanTrivia.Contains("InvalidOperationException", StringComparison.Ordinal)
                && jsonChanTrivia.Contains("old server session", StringComparison.Ordinal));

            var poolTrivia = string.Concat(DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/Utilities/VirtualLidarPointSnapshotPool.cs")
                .DescendantTrivia().Select(t => t.ToFullString()));
            Assert.True(poolTrivia.Contains("not cleared for performance", StringComparison.Ordinal)
                && poolTrivia.Contains("point count as the only valid readable range", StringComparison.Ordinal));

            var sgDoc = XDocument.Load(DlMgrFullPath("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/FoxgloveLogSourceGenerator.csproj"));
            Assert.True(sgDoc.DescendantNodes().OfType<XComment>()
                .Any(c => c.Value.Contains("4.2.0 is the tested package pin", StringComparison.Ordinal)));
            Assert.True(sgDoc.Descendants().Any(e => e.Name.LocalName == "PackageReference"
                && string.Equals((string)e.Attribute("Version"), "4.2.0", StringComparison.Ordinal)));

            var dlChanTrivia = string.Concat(DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoaderChannel.cs")
                .DescendantTrivia().Select(t => t.ToFullString()));
            Assert.True(dlChanTrivia.Contains("mutable DTO snapshots", StringComparison.Ordinal));
            var dlSchemaTrivia = string.Concat(DlMgrParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoaderSchema.cs")
                .DescendantTrivia().Select(t => t.ToFullString()));
            Assert.True(dlSchemaTrivia.Contains("mutable DTO snapshots", StringComparison.Ordinal)
                && dlSchemaTrivia.Contains("<see cref=\"Data\"/> buffer", StringComparison.Ordinal));

            var streamedTs = DlMgrReadText("Scripts/mcap/conformance/csharp-runners/CsharpStreamedReaderTestRunner.ts");
            Assert.True(streamedTs.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Any(l => l.Contains("throw new Error(`C# streamed reader runner wrote to stderr", StringComparison.Ordinal)));
            var writerTs = DlMgrReadText("Scripts/mcap/conformance/csharp-runners/CsharpWriterTestRunner.ts");
            Assert.True(writerTs.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Any(l => l.Contains("throw new Error(`C# writer runner wrote to stderr", StringComparison.Ordinal)));
        }

        private static SyntaxNode DlMgrParse(string relativePath)
            => CSharpSyntaxTree.ParseText(DlMgrReadText(relativePath)).GetRoot();

        private static string DlMgrReadText(string relativePath)
        {
            var full = DlMgrFullPath(relativePath);
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string DlMgrFullPath(string relativePath)
            => Path.Combine(DlMgrRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string DlMgrFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}
