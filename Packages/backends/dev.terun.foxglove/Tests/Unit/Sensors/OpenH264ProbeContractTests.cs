// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Structural contracts for OpenH264 experimental probe, native C++ encoder helper, and video converter .meta identity.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class OpenH264ProbeContractTests
    {
        private static readonly string[] UnityRuntimeSymbols = { "UNITY_5_3_OR_NEWER" };

        [Fact]
        public void OpenH264ProbeAndNativeHelperContractsHold()
        {
            Assert.True(Enum.IsDefined(typeof(CameraOutputMode), CameraOutputMode.H264OpenH264));

            var probe = ParseCSharpUnit(
                "Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbePublisher.cs",
                UnityRuntimeSymbols);
            Assert.Contains(probe.DescendantNodes().OfType<AttributeSyntax>(),
                a => a.Name.ToString() == "AddComponentMenu"
                     && a.ArgumentList != null
                     && a.ArgumentList.Arguments.Count == 1
                     && ExtractLiteral(a.ArgumentList.Arguments[0].Expression)
                         == "Foxglove/Experimental/OpenH264 Source Probe Publisher");
            AssertStringConstant(probe, "ProbeTopic", "/unity/camera/openh264_probe");
            AssertStringConstant(probe, "ProbeSchema", "foxglove.CompressedVideo");

            var drain = LocateMethod(probe, "DrainAccessUnits");
            Assert.Contains(drain.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CameraCompressedVideoBuilder.Serialize"
                     && i.ArgumentList.Arguments.Any(a =>
                         a.Expression.ToString() == "CameraCompressedVideoBuilder.H264Format"));

            var lateUpdate = LocateMethod(probe, "LateUpdate");
            Assert.Contains(lateUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ShouldPreparePublishPayload");
            Assert.Contains(lateUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ShouldPublishNow");
            Assert.Contains(lateUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "AsyncGPUReadback.Request");

            var convert = LocateMethod(probe, "TryConvertRgb24ToI420");
            Assert.Contains(convert.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon != null
                     && a.NameColon.Name.Identifier.ValueText == "flipVertical"
                     && a.Expression.ToString() == "true");

            var sidecar = ParseCSharpUnit(
                "Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs",
                Array.Empty<string>());
            var startInfo = LocateMethod(sidecar, "CreateStartInfo");
            AssertInitializerAssignment(startInfo, "UseShellExecute", "false");
            AssertInitializerAssignment(startInfo, "RedirectStandardInput", "true");
            AssertInitializerAssignment(startInfo, "RedirectStandardOutput", "true");
            AssertInitializerAssignment(startInfo, "RedirectStandardError", "true");
            Assert.NotNull(LocateMethod(sidecar, "ReadLittleEndianLength"));
            Assert.NotNull(LocateMethod(sidecar, "TryDequeueAccessUnit"));
            Assert.Contains(sidecar.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "LastStderrLine"
                     && !p.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));

            var cppTokens = TokenizeCppCodeOnly(ReadNormalizedText("Scripts/native/openh264_probe/openh264_probe_encoder.cpp"));
            AssertTokenSequence(cppTokens, "api", ".", "createEncoder", "=", "&", "WelsCreateSVCEncoder");
            AssertTokenSequence(cppTokens, "api", ".", "destroyEncoder", "=", "&", "WelsDestroySVCEncoder");
            AssertTokenSequence(cppTokens, "encoder", "->", "InitializeExt", "(", "&", "params", ")");
            AssertTokenSequence(cppTokens, "encoder", "->", "EncodeFrame", "(", "&", "picture", ",", "&", "info", ")");
            AssertTokenSequence(cppTokens, "std", "::", "cout", ".", "write", "(");
            AssertTokenSequence(cppTokens, "bool", "WriteLittleEndianLength", "(", "uint32_t", "length", ")");
            AssertTokenSequence(cppTokens, "!", "WriteLittleEndianLength", "(");
            AssertTokenSequence(cppTokens, "std", "::", "cerr", "<<");
            AssertTokenSequence(cppTokens, "params", ".", "iUsageType", "=", "CAMERA_VIDEO_REAL_TIME");
            AssertTokenSequence(cppTokens, "params", ".", "iRCMode", "=", "RC_BITRATE_MODE");
            AssertTokenSequence(cppTokens, "uiSliceMode", "=", "SM_SINGLE_SLICE");
            AssertTokenSequence(cppTokens, "int", "videoFormat", "=", "videoFormatI420");
        }

        [Fact]
        public void Rgb24ToNv12ConverterMetaPreservesGuidAndImporterHeader()
        {
            var metaLines = ReadNormalizedText(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/Rgb24ToNv12Converter.cs.meta")
                .Split('\n');
            var topYaml = ParseTopYaml(metaLines);
            Assert.Equal("640722833a8543f8b17e6094047f29c0", topYaml["guid"]);
            var monoImporter = ParseChildYaml(metaLines, "MonoImporter");
            Assert.Equal("2", monoImporter["serializedVersion"]);
            Assert.Equal("0", monoImporter["executionOrder"]);
        }

        private static void AssertInitializerAssignment(SyntaxNode scope, string memberName, string expectedValue)
            => Assert.Contains(scope.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == memberName && a.Right.ToString() == expectedValue);

        private static void AssertStringConstant(SyntaxNode root, string fieldName, string expected)
        {
            var variable = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == fieldName);
            var decl = (FieldDeclarationSyntax)variable.Parent.Parent;
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.NotNull(variable.Initializer);
            Assert.Equal(expected, ExtractLiteral(variable.Initializer.Value));
        }

        private static string ExtractLiteral(ExpressionSyntax expression)
        {
            var literal = Assert.IsType<LiteralExpressionSyntax>(expression);
            Assert.True(literal.IsKind(SyntaxKind.StringLiteralExpression));
            return literal.Token.ValueText;
        }

        private static MethodDeclarationSyntax LocateMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>().First(m => m.Identifier.ValueText == name);

        private static CompilationUnitSyntax ParseCSharpUnit(string relativePath, string[] symbols)
            => CSharpSyntaxTree.ParseText(
                ReadNormalizedText(relativePath),
                CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)).GetCompilationUnitRoot();

        private static string ReadNormalizedText(string relativePath)
            => File.ReadAllText(RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath)).Replace("\r\n", "\n");

        private static Dictionary<string, string> ParseTopYaml(string[] lines)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var raw in lines)
            {
                if (raw.Length == 0 || char.IsWhiteSpace(raw[0]))
                    continue;
                var sep = raw.IndexOf(':');
                if (sep > 0)
                    dict[raw.Substring(0, sep).Trim()] = raw.Substring(sep + 1).Trim();
            }

            return dict;
        }

        private static Dictionary<string, string> ParseChildYaml(string[] lines, string section)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            var inSection = false;
            foreach (var raw in lines)
            {
                if (raw.Length == 0)
                    continue;
                if (!char.IsWhiteSpace(raw[0]))
                {
                    inSection = string.Equals(raw.Trim(), section + ":", StringComparison.Ordinal);
                    continue;
                }

                if (!inSection)
                    continue;
                var sep = raw.IndexOf(':');
                if (sep > 0)
                    dict[raw.Substring(0, sep).Trim()] = raw.Substring(sep + 1).Trim();
            }

            return dict;
        }

        private static List<string> TokenizeCppCodeOnly(string source)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < source.Length)
            {
                var c = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '/' && next == '/')
                {
                    i += 2;
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }

                if (c == '/' && next == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i += 2;
                    continue;
                }

                if (c == '"' || c == '\'')
                {
                    var quote = c;
                    i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\' && i + 1 < source.Length) { i += 2; continue; }
                        if (source[i++] == quote) break;
                    }

                    continue;
                }

                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_')) i++;
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }

                if ((c == '!' || c == '=' || c == '<' || c == '>') && next == '='
                    || c == '&' && next == '&'
                    || c == '|' && next == '|'
                    || c == ':' && next == ':'
                    || c == '<' && next == '<'
                    || c == '-' && next == '>')
                {
                    tokens.Add(source.Substring(i, 2));
                    i += 2;
                    continue;
                }

                tokens.Add(c.ToString());
                i++;
            }

            return tokens;
        }

        private static void AssertTokenSequence(List<string> tokens, params string[] sequence)
        {
            for (var i = 0; i <= tokens.Count - sequence.Length; i++)
            {
                var matched = true;
                for (var j = 0; j < sequence.Length; j++)
                {
                    if (tokens[i + j] != sequence[j])
                    {
                        matched = false;
                        break;
                    }
                }

                if (matched)
                    return;
            }

            Assert.Fail("Missing C++ code token sequence: " + string.Join(" ", sequence));
        }
    }
}
