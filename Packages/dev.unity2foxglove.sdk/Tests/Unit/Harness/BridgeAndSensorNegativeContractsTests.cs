// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-U4 Roslyn AST, Python AST, and C++ token negative contracts replacing ros2bridge unit source-text assertions.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class BridgeAndSensorNegativeContractsTests
    {
        private static readonly Regex SidecarInlIncludeRegex = new Regex(
            @"^\s*#include\s+""(?<rel>unity2foxglove_ros2_bridge/[^""\r\n]+\.inl)""\s*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        [Fact]
        public void CameraInfoAndBridgeProviderNegativeContractsHold()
        {
            var cameraInfoTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraInfoPublisher.cs");
            var ordinaryCalls = cameraInfoTrees
                .SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(inv => IsMethodName(inv, "PublishOrdinaryTransport"))
                .ToArray();
            Assert.NotEmpty(ordinaryCalls);
            foreach (var call in ordinaryCalls)
            {
                Assert.True(call.ArgumentList.Arguments.Count >= 2,
                    "PublishOrdinaryTransport must specify a logical schema name argument.");
                var secondArgExpr = call.ArgumentList.Arguments[1].Expression;
                var forbiddenSchemaId = secondArgExpr.DescendantNodesAndSelf()
                    .OfType<IdentifierNameSyntax>()
                    .FirstOrDefault(id => string.Equals(id.Identifier.ValueText, "SchemaName", StringComparison.Ordinal));
                Assert.Null(forbiddenSchemaId);
            }

            var providerTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeTransportProvider.cs");
            var providerPaths = providerTrees
                .Select(t => (t.SyntaxTree.FilePath ?? string.Empty).Replace('\\', '/'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            Assert.Contains(providerPaths, p => p.EndsWith("/Decomposed/Ros2BridgeTransportProvider/Mapping.cs", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(providerPaths, p => p.EndsWith("/Decomposed/Ros2BridgeTransportProvider/Session.cs", StringComparison.OrdinalIgnoreCase));
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(providerTrees, "_ros2BridgeEnabled");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(providerTrees, "FoxRunEndpoint");
            RoslynNegativeContractAssert.AssertNoInvocation(providerTrees, "TryMapFoxgloveSchema");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(providerTrees, "TryMapFoxgloveSchema");
        }

        [Fact]
        public void PointCloudLaserScanAndVirtualLidarNegativeContractsHold()
        {
            var providerTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeTransportProvider.cs");
            AssertNoPointCloudPackedDataBuilderBuildCalls(providerTrees);

            foreach (var sampleCall in new[]
                     {
                         "PointCloudPackedDataBuilder.Build(frame);",
                         "PointCloudPackedDataBuilder.BuildLayout(frame);",
                         "PointCloudPackedDataBuilder.BuildPooled(frame, layout);",
                         "Unity.FoxgloveSDK.Schemas.PointCloud.PointCloudPackedDataBuilder.BuildLayout(frame);",
                         "Unity.FoxgloveSDK.Schemas.PointCloud.PointCloudPackedDataBuilder.BuildPooled(frame, layout);",
                     })
            {
                var sampleRoot = CSharpSyntaxTree.ParseText("class C { void M() { " + sampleCall + " } }").GetCompilationUnitRoot();
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    AssertNoPointCloudPackedDataBuilderBuildCalls(new[] { sampleRoot }));
            }

            var laserTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
            var updateMethods = laserTrees
                .SelectMany(t => RoslynNegativeContractAssert.FindMethodsByName(t, "Update"))
                .ToArray();
            Assert.NotEmpty(updateMethods);
            foreach (var update in updateMethods)
            {
                var recomputedAngles = update.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(bin => bin.DescendantNodesAndSelf()
                        .OfType<IdentifierNameSyntax>()
                        .Any(id => string.Equals(id.Identifier.ValueText, "_startAngleDegrees", StringComparison.Ordinal)))
                    .ToArray();
                Assert.Empty(recomputedAngles);
            }

            var lidarTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");
            var fixedUpdateMethods = lidarTrees
                .SelectMany(t => RoslynNegativeContractAssert.FindMethodsByName(t, "FixedUpdate"))
                .ToArray();
            Assert.NotEmpty(fixedUpdateMethods);
            foreach (var fixedUpdate in fixedUpdateMethods)
            {
                Assert.Empty(fixedUpdate.DescendantNodes().OfType<AnonymousFunctionExpressionSyntax>());
                RoslynNegativeContractAssert.AssertNoObjectCreation(new SyntaxNode[] { fixedUpdate }, "Action");
                RoslynNegativeContractAssert.AssertNoObjectCreation(new SyntaxNode[] { fixedUpdate }, "System.Action");
            }

            var registryTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/LidarModelRegistry.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(registryTrees, "System.Linq");
            RoslynNegativeContractAssert.AssertNoInvocation(registryTrees, "Where");
            RoslynNegativeContractAssert.AssertNoInvocation(registryTrees, "FirstOrDefault");
        }

        [Fact]
        public void Ros2CdrWriterGeneratorAndCameraCalibrationNegativeContractsHold()
        {
            var writerTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrWriter.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                writerTrees,
                "GetBytes",
                inv => inv.Expression is MemberAccessExpressionSyntax access
                    && IsTypeReceiverName(access.Expression, "BitConverter"));
            RoslynNegativeContractAssert.AssertNoInvocation(writerTrees, "GetMaxByteCount");

            var utf8GetBytesCalls = writerTrees
                .SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(inv => IsMethodName(inv, "GetBytes")
                    && inv.Expression is MemberAccessExpressionSyntax access
                    && access.Expression.ToString().EndsWith("UTF8", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(utf8GetBytesCalls);
            foreach (var call in utf8GetBytesCalls)
            {
                Assert.True(call.ArgumentList.Arguments.Count >= 4,
                    "Encoding.UTF8.GetBytes must write directly into the backing buffer rather than allocating a byte[].");
            }

            var checkedDoubling = writerTrees
                .SelectMany(t => t.DescendantNodes().OfType<CheckedExpressionSyntax>())
                .Where(chk => chk.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Any(bin => bin.IsKind(SyntaxKind.MultiplyExpression)
                        && bin.DescendantNodes().OfType<IdentifierNameSyntax>()
                            .Any(id => string.Equals(id.Identifier.ValueText, "_buffer", StringComparison.Ordinal))))
                .ToArray();
            Assert.Empty(checkedDoubling);

            var generatedTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2CdrGeneratedSerializers.g.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(generatedTrees, "ToByteArray");

            var helperAst = StructuredConfigContract.InspectPythonModule(
                "Scripts/schema/generate_ros2_cdr_serializers/generation_helpers.py");
            var serializerAst = StructuredConfigContract.InspectPythonModule(
                "Scripts/schema/generate_ros2_cdr_serializers/serialization.py");
            Assert.True(helperAst.Functions.Any(f => string.Equals(f.Name, "writer_for_field", StringComparison.Ordinal)));
            Assert.True(serializerAst.Functions.Any(f => string.Equals(f.Name, "generate_serializers", StringComparison.Ordinal)));
            foreach (var literal in helperAst.AllStringLiterals.Concat(serializerAst.AllStringLiterals))
            {
                Assert.False(HasSubstringOrdinal(literal, "ToByteArray()"),
                    "ROS2 CDR generator modules must not embed allocating ToByteArray() templates.");
            }

            var cameraCalibTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrCameraCalibrationBuilder.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(cameraCalibTrees, "System.Linq");
            RoslynNegativeContractAssert.AssertNoInvocation(cameraCalibTrees, "ToList");
        }

        [Fact]
        public void Ros2BridgePublisherTcpSidecarAndHealthDrawerNegativeContractsHold()
        {
            var publisherTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgePublisher.cs");
            RoslynNegativeContractAssert.AssertNoObjectCreation(publisherTrees, "Ros2BridgeFrame");
            Assert.True(
                publisherTrees.SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>())
                    .Any(inv => IsMethodName(inv, "CreateOwned")),
                "Ros2BridgePublisher must construct frames via Ros2BridgeFrame.CreateOwned.");

            var tcpTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeTcpClient.cs");
            var frameWriterCalls = tcpTrees
                .SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(inv => IsMethodName(inv, "Write")
                    && inv.Expression is MemberAccessExpressionSyntax access
                    && IsTypeReceiverName(access.Expression, "Ros2BridgeFrameWriter"))
                .ToArray();
            Assert.NotEmpty(frameWriterCalls);
            foreach (var call in frameWriterCalls)
            {
                Assert.True(call.ArgumentList.Arguments.Count >= 2,
                    "Ros2BridgeTcpClient must use streaming Ros2BridgeFrameWriter.Write(frame, stream).");
            }

            var socketSendCalls = tcpTrees
                .SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(inv => IsMethodName(inv, "Send")
                    && inv.Expression is MemberAccessExpressionSyntax access
                    && string.Equals(access.Expression.ToString(), "socket", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(socketSendCalls);
            foreach (var call in socketSendCalls)
            {
                var firstArg = call.ArgumentList.Arguments.FirstOrDefault()?.Expression as IdentifierNameSyntax;
                Assert.False(
                    firstArg != null && string.Equals(firstArg.Identifier.ValueText, "bytes", StringComparison.Ordinal),
                    "Ros2BridgeTcpClient must not send a materialized byte[] buffer directly via socket.Send(bytes, ...).");
            }

            VerifySidecarCppStreamingContracts();

            var healthTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2Bridge/Ros2BridgeHealthDrawer.cs");
            var cancelMethods = healthTrees
                .SelectMany(t => RoslynNegativeContractAssert.FindMethodsByName(t, "CancelHealthCheck"))
                .ToArray();
            Assert.NotEmpty(cancelMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(cancelMethods, "Dispose");
        }

        private static void VerifySidecarCppStreamingContracts()
        {
            const string mainRelPath = "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge.cpp";
            const string srcRootRel = "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/";
            var mainFullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(mainRelPath);
            var includedInlRelPaths = new List<string>();
            foreach (var rawLine in File.ReadAllLines(mainFullPath))
            {
                var match = SidecarInlIncludeRegex.Match(rawLine);
                if (match.Success)
                    includedInlRelPaths.Add(srcRootRel + match.Groups["rel"].Value);
            }

            Assert.NotEmpty(includedInlRelPaths);
            var inlDirFull = Path.Combine(Path.GetDirectoryName(mainFullPath) ?? string.Empty, "unity2foxglove_ros2_bridge");
            Assert.True(Directory.Exists(inlDirFull), "Sidecar .inl directory is missing: " + inlDirFull);
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var diskInlPaths = Directory.GetFiles(inlDirFull, "*.inl", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetRelativePath(repoRoot, p).Replace('\\', '/'))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var uniqueIncluded = includedInlRelPaths
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            Assert.Equal(diskInlPaths, uniqueIncluded);

            var sidecarPaths = new List<string>(1 + includedInlRelPaths.Count) { mainRelPath };
            sidecarPaths.AddRange(includedInlRelPaths);

            var foundPayloadViewHelper = false;
            var forbiddenVectorSeq = new[] { "std", "::", "vector", "<", "uint8_t", ">", "payload_for_publish" };
            var forbiddenSubscriptSeq = new[] { "publishers_", "[" };
            var expectedViewSeq = new[] { "PayloadView", "payload_for_publish" };

            foreach (var relPath in sidecarPaths)
            {
                var tokens = TokenizeCppCode(RoslynNegativeContractAssert.ResolveRepositoryFile(relPath));
                Assert.False(HasTokenSequence(tokens, forbiddenVectorSeq),
                    "Sidecar file '" + relPath + "' must not allocate std::vector<uint8_t> payload_for_publish.");
                Assert.False(tokens.Any(t => string.Equals(t, "topic_signature_", StringComparison.Ordinal)),
                    "Sidecar file '" + relPath + "' must not reference legacy topic_signature_.");
                Assert.False(HasTokenSequence(tokens, forbiddenSubscriptSeq),
                    "Sidecar file '" + relPath + "' must use publishers_.find(...) instead of publishers_[...].");
                if (HasTokenSequence(tokens, expectedViewSeq))
                    foundPayloadViewHelper = true;
            }

            var digitSepProbe = TokenizeCppSource(
                "constexpr int review_limit = 1'000;\nconstexpr unsigned hex_val = 0x1'FFFF;\nint topic_signature_ = review_limit;");
            Assert.Contains("topic_signature_", digitSepProbe);

            var rawStringProbe = TokenizeCppSource(
                "const char* raw = R\"tag(fake \"quote\" and 'single')tag\";\nconst char* raw2 = u8R\"(a'b)\";\nint topic_signature_ = 1;");
            Assert.Contains("topic_signature_", rawStringProbe);

            Assert.True(foundPayloadViewHelper,
                "Expected streaming PayloadView payload_for_publish helper in sidecar PublisherRuntime.inl.");
        }

        private static IReadOnlyList<string> TokenizeCppCode(string fullPath)
        {
            var lines = File.ReadAllLines(fullPath);
            return TokenizeCppSource(string.Join("\n", lines));
        }

        private static IReadOnlyList<string> TokenizeCppSource(string text)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < text.Length)
            {
                var ch = text[i];
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    i += 2;
                    while (i < text.Length && text[i] != '\n') i++;
                    continue;
                }
                if (ch == '/' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/')) i++;
                    i = Math.Min(text.Length, i + 2);
                    continue;
                }
                if (TryConsumeCppRawString(text, ref i))
                    continue;
                if (char.IsDigit(ch) || (ch == '.' && i + 1 < text.Length && char.IsDigit(text[i + 1])))
                {
                    i++;
                    while (i < text.Length)
                    {
                        var cur = text[i];
                        if (char.IsLetterOrDigit(cur) || cur == '_' || cur == '.')
                        {
                            if ((cur == 'e' || cur == 'E' || cur == 'p' || cur == 'P')
                                && i + 1 < text.Length
                                && (text[i + 1] == '+' || text[i + 1] == '-'))
                            {
                                i += 2;
                                continue;
                            }
                            i++;
                            continue;
                        }
                        if (cur == '\'' && i + 1 < text.Length && (char.IsLetterOrDigit(text[i + 1]) || text[i + 1] == '_'))
                        {
                            i += 2;
                            continue;
                        }
                        break;
                    }
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    i++;
                    while (i < text.Length)
                    {
                        if (text[i] == '\\' && i + 1 < text.Length) { i += 2; continue; }
                        if (text[i] == quote) { i++; break; }
                        i++;
                    }
                    continue;
                }
                if (char.IsLetter(ch) || ch == '_')
                {
                    var start = i;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                    var ident = text.Substring(start, i - start);
                    if (i < text.Length && (text[i] == '"' || text[i] == '\'')
                        && (string.Equals(ident, "u8", StringComparison.Ordinal)
                            || string.Equals(ident, "u", StringComparison.Ordinal)
                            || string.Equals(ident, "U", StringComparison.Ordinal)
                            || string.Equals(ident, "L", StringComparison.Ordinal)))
                    {
                        continue;
                    }
                    tokens.Add(ident);
                    continue;
                }
                if (ch == ':' && i + 1 < text.Length && text[i + 1] == ':')
                {
                    tokens.Add("::");
                    i += 2;
                    continue;
                }
                tokens.Add(ch.ToString());
                i++;
            }
            return tokens;
        }

        private static bool TryConsumeCppRawString(string text, ref int index)
        {
            var scan = index;
            if (scan + 1 < text.Length && text[scan] == 'u' && text[scan + 1] == '8')
                scan += 2;
            else if (scan < text.Length && (text[scan] == 'u' || text[scan] == 'U' || text[scan] == 'L'))
                scan++;

            if (scan + 1 >= text.Length || text[scan] != 'R' || text[scan + 1] != '"')
                return false;

            var delimStart = scan + 2;
            var openParen = text.IndexOf('(', delimStart);
            if (openParen < 0 || openParen - delimStart > 16)
                return false;
            for (var k = delimStart; k < openParen; k++)
            {
                var dc = text[k];
                if (char.IsWhiteSpace(dc) || dc == ')' || dc == '\\')
                    return false;
            }

            var delimiter = text.Substring(delimStart, openParen - delimStart);
            var terminator = ")" + delimiter + "\"";
            var closeIdx = text.IndexOf(terminator, openParen + 1, StringComparison.Ordinal);
            index = closeIdx < 0 ? text.Length : closeIdx + terminator.Length;
            return true;
        }

        private static bool HasTokenSequence(IReadOnlyList<string> tokens, string[] sequence)
        {
            if (sequence.Length == 0 || tokens.Count < sequence.Length)
                return false;
            var limit = tokens.Count - sequence.Length;
            for (var i = 0; i <= limit; i++)
            {
                var matched = true;
                for (var j = 0; j < sequence.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], sequence[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                    return true;
            }
            return false;
        }

        private static bool HasSubstringOrdinal(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle) || haystack.Length < needle.Length)
                return false;
            var limit = haystack.Length - needle.Length;
            for (var i = 0; i <= limit; i++)
            {
                if (string.CompareOrdinal(haystack, i, needle, 0, needle.Length) == 0)
                    return true;
            }
            return false;
        }

        private static void AssertNoPointCloudPackedDataBuilderBuildCalls(IEnumerable<CompilationUnitSyntax> trees)
        {
            foreach (var tree in trees)
            {
                var forbiddenBuildCalls = tree.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(inv => inv.Expression is MemberAccessExpressionSyntax access
                        && IsTypeReceiverName(access.Expression, "PointCloudPackedDataBuilder")
                        && access.Name.Identifier.ValueText.StartsWith("Build", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(forbiddenBuildCalls);
            }
        }

        private static bool IsTypeReceiverName(ExpressionSyntax receiver, string expectedTypeName)
        {
            if (receiver is IdentifierNameSyntax id)
                return string.Equals(id.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            if (receiver is MemberAccessExpressionSyntax ma)
                return string.Equals(ma.Name.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            if (receiver is AliasQualifiedNameSyntax alias)
                return string.Equals(alias.Name.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            return false;
        }

        private static bool IsMethodName(InvocationExpressionSyntax invocation, string expectedName)
        {
            if (invocation.Expression is IdentifierNameSyntax id)
                return string.Equals(id.Identifier.ValueText, expectedName, StringComparison.Ordinal);
            if (invocation.Expression is MemberAccessExpressionSyntax access)
                return string.Equals(access.Name.Identifier.ValueText, expectedName, StringComparison.Ordinal);
            if (invocation.Expression is MemberBindingExpressionSyntax binding)
                return string.Equals(binding.Name.Identifier.ValueText, expectedName, StringComparison.Ordinal);
            return false;
        }
    }
}
