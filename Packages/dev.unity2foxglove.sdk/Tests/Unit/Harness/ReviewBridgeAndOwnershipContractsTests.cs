// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class ReviewBridgeAndOwnershipContractsTests
    {
        private static readonly string ReviewBridgeRepoRoot = ReviewBridgeFindRepoRoot();

        [Fact]
        public void ProviderOwnershipAngularVelocityManifestAndImageContractsHold()
        {
            var providerRoot = ReviewBridgeParse(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2TransportProvider.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "UNITY_5_3_OR_NEWER");
            var mgrField = providerRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_manager"));
            Assert.True(mgrField.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.DoesNotContain(mgrField.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword)
                || m.IsKind(SyntaxKind.ReadOnlyKeyword)
                || m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("FoxgloveManager", mgrField.Declaration.Type.ToString());
            var detach = ReviewBridgeFindMethod(providerRoot, "Detach");
            Assert.True(detach.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Equal("void", detach.ReturnType.ToString());
            Assert.True(detach.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "DetachUnderLifecycleLock"
                    && inv.ArgumentList.Arguments.Count == 0));
            var detachLocked = ReviewBridgeFindMethod(providerRoot, "DetachUnderLifecycleLock");
            Assert.True(detachLocked.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left.ToString() == "_manager"
                && a.Right.ToString() == "null"));

            var coordRoot = ReviewBridgeParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Utilities/CoordinateConverter.cs");
            var angular = ReviewBridgeFindMethod(coordRoot, "FoxgloveToUnityAngularVelocity");
            Assert.True(angular.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Any(oc =>
                oc.Type.ToString() == "UnityEngine.Vector3"
                && oc.ArgumentList != null
                && oc.ArgumentList.Arguments.Count == 3
                && oc.ArgumentList.Arguments[0].ToString() == "angular.y"
                && oc.ArgumentList.Arguments[1].ToString() == "-angular.z"
                && oc.ArgumentList.Arguments[2].ToString() == "-angular.x"));

            using (var manifest = JsonDocument.Parse(ReviewBridgeReadText(
                       "Packages/dev.unity2foxglove.remotegateway.win64/Runtime/Plugins/Windows/x86_64/foxglove-gateway-native-artifact.json")))
            {
                var found = manifest.RootElement.EnumerateObject()
                    .SelectMany(p => p.Value.ValueKind == JsonValueKind.Object ? p.Value.EnumerateObject() : Enumerable.Empty<JsonProperty>())
                    .FirstOrDefault(p => p.Name == "CARGO_TARGET_DIR");
                Assert.Equal("<build-local>", found.Value.GetString());
            }

            var camBuilderRoot = ReviewBridgeParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Builders/CameraCompressedImageBuilder.cs");
            Assert.True(camBuilderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "System.Array.Empty<byte>"
                    && inv.ArgumentList.Arguments.Count == 0));

            var auRoot = ReviewBridgeParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/EncodedVideoAccessUnit.cs");
            Assert.Contains("input ownership and encoded", ReviewBridgeGatherComments(auRoot), StringComparison.Ordinal);
        }

        [Fact]
        public void SkeletonChunkReaderAndTelemetryConditionalContractsHold()
        {
            var skeletonRoot = ReviewBridgeParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/SkeletonValidation.cs");
            var validate = ReviewBridgeFindMethod(skeletonRoot, "Validate");
            Assert.True(validate.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Any(l =>
                l.Declaration.Variables.Any(v =>
                    v.Identifier.ValueText == "passCount"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "0")));
            Assert.True(skeletonRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                m.ParameterList.Parameters.Any(p =>
                    p.Identifier.ValueText == "passCount"
                    && p.Type?.ToString() == "int"
                    && p.Modifiers.Any(mod => mod.IsKind(SyntaxKind.RefKeyword)))));

            var chunkRoot = ReviewBridgeParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapChunkReader.cs");
            var enumerateRaw = ReviewBridgeFindMethod(chunkRoot, "EnumerateRawRecords");
            foreach (var caller in new[] { "EnumerateMessages", "EnumeratePrivateRecords" })
            {
                Assert.True(ReviewBridgeFindMethod(chunkRoot, caller).DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "EnumerateRawRecords"));
            }
            foreach (var message in new[]
                     {
                         "Chunk inner record is truncated.",
                         "MCAP opcode 0x00 is invalid inside chunk.",
                         "Chunk inner record length exceeds int.MaxValue.",
                         "Chunk inner record content is truncated."
                     })
            {
                var scopedMatches = enumerateRaw.DescendantNodes().OfType<ThrowStatementSyntax>().Count(t =>
                    t.Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "InvalidDataException"
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.Count == 1
                    && oc.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText == message);
                Assert.Equal(1, scopedMatches);
                var fileMatches = chunkRoot.DescendantNodes().OfType<LiteralExpressionSyntax>().Count(lit =>
                    lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText == message);
                Assert.Equal(1, fileMatches);
            }

            var smokeRoot = ReviewBridgeParse("Unity2Foxglove/Assets/Scripts/FoxRun/FoxRunTriggerTelemetrySmoke.cs");
            var attrArgs = smokeRoot.DescendantNodes().OfType<AttributeSyntax>()
                .Where(a => a.Name.ToString() is "System.Diagnostics.Conditional" or "Conditional")
                .SelectMany(a => a.ArgumentList?.Arguments ?? default)
                .Select(arg => arg.Expression.ToString())
                .ToArray();
            Assert.Contains("\"UNITY_EDITOR\"", attrArgs);
            Assert.Contains("\"DEVELOPMENT_BUILD\"", attrArgs);
        }

        [Fact]
        public void BridgeCameraInfoAndProviderSessionContractsHold()
        {
            var camInfoRoot = ReviewBridgeParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraInfoPublisher.cs");
            Assert.True(camInfoRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "PublishOrdinaryTransport"
                && inv.ArgumentList.Arguments.Count >= 2
                && inv.ArgumentList.Arguments[1].ToString() == "typeof(SensorCameraInfoFrame).FullName"));

            var providerRoot = ReviewBridgeParse(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeTransportProvider.cs",
                "UNITY_5_3_OR_NEWER");
            var providerClass = providerRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "Ros2BridgeTransportProvider");
            Assert.NotNull(providerClass.BaseList);
            var baseTypes = providerClass.BaseList.Types.Select(t => t.Type.ToString()).ToArray();
            Assert.Contains("IFoxRunTransportProvider", baseTypes);
            Assert.Contains("IFoxRunOrdinaryPayloadMapper", baseTypes);
            Assert.NotNull(ReviewBridgeFindMethod(providerClass, "TryCaptureSession"));

            var sessionRoot = ReviewBridgeParse(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Decomposed/Ros2BridgeTransportProvider/Session.cs",
                "UNITY_5_3_OR_NEWER");
            var dispose = sessionRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Dispose"
                    && m.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                        inv.Expression is MemberBindingExpressionSyntax mb
                        && mb.Name.Identifier.ValueText == "ReleaseSession"));
            var terminalTry = Assert.Single(dispose.Body?.Statements.OfType<TryStatementSyntax>() ?? Enumerable.Empty<TryStatementSyntax>());
            Assert.NotNull(terminalTry.Finally);
            Assert.True(terminalTry.Finally.Block.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>().Any(ca =>
                ca.Expression.ToString() == "owner"
                && ca.WhenNotNull.ToString() == ".ReleaseSession(Generation)"));
        }

        private static MethodDeclarationSyntax ReviewBridgeFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static string ReviewBridgeGatherComments(SyntaxNode node)
            => string.Join("\n", node.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToString()));

        private static SyntaxNode ReviewBridgeParse(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(ReviewBridgeReadText(relativePath), options).GetRoot();
        }

        private static string ReviewBridgeReadText(string relativePath)
        {
            var full = Path.Combine(ReviewBridgeRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string ReviewBridgeFindRepoRoot()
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
