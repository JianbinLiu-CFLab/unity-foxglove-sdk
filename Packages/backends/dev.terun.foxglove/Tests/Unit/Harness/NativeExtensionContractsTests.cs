// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class NativeExtensionContractsTests
    {
        /// <summary>
        /// Verifies native C++ bridge and OpenH264/Draco probes reuse input buffers and avoid
        /// payload copies, and the cursor bridge extension keeps DOM/format work off render.
        /// </summary>
        [Fact]
        public void NativeProbesAndCursorBridgeExtensionContractsHold()
        {
            var modelsInl = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/ModelsAndBinding.inl")));
            var framingInl = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/FramingAndParsing.inl")));
            var runtimeInl = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/PublisherRuntime.inl")));
            Assert.Contains("struct PayloadView", modelsInl, StringComparison.Ordinal);
            Assert.Contains("buffer.assign(count, 0);", framingInl, StringComparison.Ordinal);
            var payloadFn = ExtractBraceBlock(runtimeInl, "PayloadView payload_for_publish(");
            Assert.Contains("return PayloadView{frame.payload.data(), frame.payload.size()};", payloadFn, StringComparison.Ordinal);
            Assert.Contains("scratch.insert(scratch.end(), frame.payload.begin(), frame.payload.end());", payloadFn, StringComparison.Ordinal);
            Assert.Contains("return PayloadView{scratch.data(), scratch.size()};", payloadFn, StringComparison.Ordinal);

            var openh264 = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Scripts/native/openh264_probe/openh264_probe_encoder.cpp")));
            var writeAu = ExtractBraceBlock(openh264, "bool WriteAccessUnit(const SFrameBSInfo& info, std::vector<uint8_t>& accessUnit, uint64_t timestampNs, bool protocolV2)");
            Assert.Contains("accessUnit.clear();", writeAu, StringComparison.Ordinal);
            var openh264Main = ExtractBraceBlock(openh264, "int main(int argc, char** argv)");
            Assert.Contains("std::vector<uint8_t> accessUnit;", openh264Main, StringComparison.Ordinal);
            Assert.Contains("if (!WriteAccessUnit(info, accessUnit, timestampNs, protocolV2))", openh264Main, StringComparison.Ordinal);

            var draco = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Scripts/native/draco_probe/draco_probe_encoder.cpp")));
            var processOne = ExtractBraceBlock(draco, "ReadStatus ProcessOneFrame(std::vector<float>* xyz)");
            Assert.Contains("xyz->resize(float_count);", processOne, StringComparison.Ordinal);
            Assert.Contains("ReadExact(reinterpret_cast<char*>(xyz->data())", processOne, StringComparison.Ordinal);
            Assert.Contains("EncodePointCloud(*xyz, point_count, &buffer)", processOne, StringComparison.Ordinal);
            var dracoMain = ExtractBraceBlock(draco, "int main()");
            Assert.Contains("std::vector<float> xyz;", dracoMain, StringComparison.Ordinal);
            Assert.Contains("ProcessOneFrame(&xyz)", dracoMain, StringComparison.Ordinal);

            var domSrc = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Tools/foxglove-extensions/unity-cursor-bridge/src/panel_dom.ts")));
            Assert.Contains("root.innerHTML", domSrc, StringComparison.Ordinal);
            Assert.Contains("querySelector", domSrc, StringComparison.Ordinal);
            Assert.Contains("endpointInput.value = state.endpoint", domSrc, StringComparison.Ordinal);

            var panelSrc = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts")));
            Assert.Contains("panel.unityStatus.textContent", panelSrc, StringComparison.Ordinal);
            Assert.Contains("lastCursorSec", panelSrc, StringComparison.Ordinal);
            Assert.Contains("lastCursorNsec", panelSrc, StringComparison.Ordinal);
            Assert.Contains("const replayTimeCache", panelSrc, StringComparison.Ordinal);
            var renderLoop = ExtractBraceBlock(panelSrc, "context.onRender = (renderState, done) =>");
            Assert.Contains("formatReplayTimeUtc(displayTime, replayTimeCache)", renderLoop, StringComparison.Ordinal);

            var helpersSrc = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Tools/foxglove-extensions/unity-cursor-bridge/src/helpers.ts")));
            Assert.Contains("export type ReplayTimeDisplayCache", helpersSrc, StringComparison.Ordinal);
            var shouldSend = ExtractBraceBlock(helpersSrc, "export function shouldSendCursor(");
            Assert.Contains("lastSec: number", shouldSend, StringComparison.Ordinal);
            Assert.Contains("lastNsec: number", shouldSend, StringComparison.Ordinal);
            Assert.Contains("currentTime.sec !== lastSec || currentTime.nsec !== lastNsec", shouldSend, StringComparison.Ordinal);
            var formatter = ExtractBraceBlock(helpersSrc, "export function formatReplayTimeUtc(");
            Assert.Contains("cache.lastSec", formatter, StringComparison.Ordinal);
            Assert.Contains("cache.text", formatter, StringComparison.Ordinal);
            Assert.Contains("iso.slice(0, 10)", formatter, StringComparison.Ordinal);
            Assert.Contains("iso.slice(11, iso.length - 1)", formatter, StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies C++ native bridge/encoder buffer reuse and TypeScript cursor-bridge render/formatter
        /// hot-path contracts using lexical token streams.
        /// </summary>
        [Fact]
        public void NativeCppAndTypeScriptExtensionContractsHold()
        {
            var payloadTokens = U3StExtractCppFunctionTokens(
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/PublisherRuntime.inl",
                new[] { "PayloadView", "payload_for_publish" });
            Assert.NotEmpty(payloadTokens);
            Assert.False(
                TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(
                    payloadTokens, new[] { "return", "frame", ".", "payload", ";" }),
                "payload_for_publish must not return frame.payload by value.");
            Assert.False(
                TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(
                    payloadTokens, new[] { "std", "::", "vector", "<", "uint8_t", ">", "(", "frame", ".", "payload", ".", "begin", "(", ")", "+", "4" }),
                "payload_for_publish must reuse scratch instead of allocating temporary std::vector<uint8_t>.");

            var openH264Tokens = U3StExtractCppFunctionTokens(
                "Scripts/native/openh264_probe/openh264_probe_encoder.cpp",
                new[] { "bool", "WriteAccessUnit" });
            Assert.NotEmpty(openH264Tokens);
            Assert.False(
                TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(
                    openH264Tokens, new[] { "std", "::", "vector", "<", "uint8_t", ">", "accessUnit", ";" }),
                "WriteAccessUnit must reuse the caller-provided accessUnit buffer.");

            var dracoTokens = U3StExtractCppFunctionTokens(
                "Scripts/native/draco_probe/draco_probe_encoder.cpp",
                new[] { "ReadStatus", "ProcessOneFrame" });
            Assert.NotEmpty(dracoTokens);
            Assert.False(
                TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(
                    dracoTokens, new[] { "std", "::", "vector", "<", "float", ">", "xyz", "(", "float_count", ")", ";" }),
                "ProcessOneFrame must reuse the caller-provided xyz buffer.");

            var renderTokens = TypeScriptAstProbeHelpers.U3PtExtractTypeScriptFunctionTokens(
                "Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts",
                new[] { "context", ".", "onRender", "=" });
            Assert.NotEmpty(renderTokens);
            foreach (var forbiddenId in new[] { "innerHTML", "querySelector", "addEventListener", "replaceChildren", "escapeHtml", "cursorKey" })
            {
                Assert.False(
                    renderTokens.Any(tok => string.Equals(tok, forbiddenId, StringComparison.Ordinal)),
                    "panel.ts context.onRender must not reference " + forbiddenId + ".");
            }
            Assert.False(
                TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(
                    renderTokens, new[] { "1000", "/", "state", ".", "maxHz" }),
                "panel.ts context.onRender must not recompute 1000 / state.maxHz.");
            Assert.False(
                TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(
                    renderTokens, new[] { "1000", "/", "DEFAULT_MAX_HZ" }),
                "panel.ts context.onRender must not recompute 1000 / DEFAULT_MAX_HZ.");

            var formatterTokens = TypeScriptAstProbeHelpers.U3PtExtractTypeScriptFunctionTokens(
                "Tools/foxglove-extensions/unity-cursor-bridge/src/helpers.ts",
                new[] { "export", "function", "formatReplayTimeUtc" });
            Assert.NotEmpty(formatterTokens);
            foreach (var forbiddenSeq in new[]
                     {
                         new[] { ".", "replace", "(", "\"T\"" },
                         new[] { ".", "replace", "(", "'T'" },
                         new[] { ".", "replace", "(", "\"Z\"" },
                         new[] { ".", "replace", "(", "'Z'" },
                     })
            {
                Assert.False(
                    TypeScriptAstProbeHelpers.U3PtContainsTokenSequence(
                        formatterTokens, forbiddenSeq),
                    "formatReplayTimeUtc must avoid temporary .replace(\"T\"/\"Z\") string allocations.");
            }
        }

        private static string StripBlockAndLineComments(string source)
        {
            var sb = new StringBuilder(source.Length);
            for (var i = 0; i < source.Length; i++)
            {
                if (i + 1 < source.Length && source[i] == '/' && source[i + 1] == '/')
                {
                    while (i < source.Length && source[i] != '\n')
                        i++;
                    sb.Append('\n');
                }
                else if (i + 1 < source.Length && source[i] == '/' && source[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/'))
                        i++;
                    i++;
                }
                else
                {
                    sb.Append(source[i]);
                }
            }

            return sb.ToString();
        }

        private static string ExtractBraceBlock(string strippedSource, string signature)
        {
            var start = strippedSource.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, $"Missing signature '{signature}'.");
            var open = strippedSource.IndexOf('{', start + signature.Length);
            Assert.True(open >= 0, $"Missing opening brace for '{signature}'.");
            var depth = 0;
            for (var i = open; i < strippedSource.Length; i++)
            {
                if (strippedSource[i] == '{')
                    depth++;
                else if (strippedSource[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return strippedSource.Substring(start, i - start + 1);
                }
            }

            throw new InvalidOperationException($"Unclosed brace block for '{signature}'.");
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

        private static IReadOnlyList<string> U3StExtractCppFunctionTokens(
            string relativePath,
            IReadOnlyList<string> signatureTokens)
        {
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var tokens = U3StTokenizeCpp(File.ReadAllText(fullPath));
            var matchIndex = -1;
            for (var i = 0; i <= tokens.Count - signatureTokens.Count; i++)
            {
                var matched = true;
                for (var j = 0; j < signatureTokens.Count; j++)
                {
                    if (!string.Equals(tokens[i + j], signatureTokens[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                {
                    matchIndex = i;
                    break;
                }
            }
            if (matchIndex < 0)
                return Array.Empty<string>();

            var braceIndex = -1;
            for (var i = matchIndex + signatureTokens.Count; i < tokens.Count; i++)
            {
                if (string.Equals(tokens[i], "{", StringComparison.Ordinal))
                {
                    braceIndex = i;
                    break;
                }
            }
            if (braceIndex < 0)
                return Array.Empty<string>();

            var depth = 0;
            var body = new List<string>();
            for (var i = braceIndex; i < tokens.Count; i++)
            {
                var tok = tokens[i];
                body.Add(tok);
                if (string.Equals(tok, "{", StringComparison.Ordinal))
                    depth++;
                else if (string.Equals(tok, "}", StringComparison.Ordinal))
                {
                    depth--;
                    if (depth == 0)
                        return body;
                }
            }
            return body;
        }

        private static List<string> U3StTokenizeCpp(string source)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < source.Length)
            {
                var ch = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == '/' && next == '/')
                {
                    i += 2;
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }
                if (ch == '/' && next == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i = Math.Min(i + 2, source.Length);
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    var start = i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\') { i += 2; continue; }
                        if (source[i] == quote) { i++; break; }
                        i++;
                    }
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                if (char.IsLetterOrDigit(ch) || ch == '_')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_'))
                        i++;
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                if (ch == ':' && next == ':')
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
    }
}
