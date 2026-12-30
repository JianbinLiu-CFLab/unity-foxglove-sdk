// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness/Contracts
// Purpose: Structured YAML reader for GitHub Actions workflows and Unity multi-document scene/prefab/asset files.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Unity.FoxgloveSDK.UnitTests.Harness.Contracts
{
    /// <summary>
    /// Base class for lightweight structured YAML nodes parsed without external dependencies.
    /// </summary>
    internal abstract class StructuredYamlNode
    {
    }

    /// <summary>
    /// Scalar YAML node holding an unquoted string value.
    /// </summary>
    internal sealed class StructuredYamlScalar : StructuredYamlNode
    {
        public StructuredYamlScalar(string value)
        {
            Value = value ?? string.Empty;
        }

        public string Value { get; }
    }

    /// <summary>
    /// Sequence YAML node holding an ordered list of child nodes.
    /// </summary>
    internal sealed class StructuredYamlSequence : StructuredYamlNode
    {
        public StructuredYamlSequence(IReadOnlyList<StructuredYamlNode> items)
        {
            Items = items;
        }

        public IReadOnlyList<StructuredYamlNode> Items { get; }
    }

    /// <summary>
    /// Mapping YAML node holding ordered key-value entries.
    /// </summary>
    internal sealed class StructuredYamlMapping : StructuredYamlNode
    {
        private readonly Dictionary<string, StructuredYamlNode> _lookup;

        public StructuredYamlMapping(IReadOnlyList<KeyValuePair<string, StructuredYamlNode>> entries)
        {
            Entries = entries;
            _lookup = new Dictionary<string, StructuredYamlNode>(StringComparer.Ordinal);
            for (var i = 0; i < entries.Count; i++)
                _lookup[entries[i].Key] = entries[i].Value;
        }

        public IReadOnlyList<KeyValuePair<string, StructuredYamlNode>> Entries { get; }

        public bool TryGetNode(string key, out StructuredYamlNode node) => _lookup.TryGetValue(key, out node);

        public StructuredYamlMapping GetMapping(string key) =>
            _lookup.TryGetValue(key, out var node) ? node as StructuredYamlMapping : null;

        public StructuredYamlSequence GetSequence(string key) =>
            _lookup.TryGetValue(key, out var node) ? node as StructuredYamlSequence : null;

        public string GetScalar(string key) =>
            _lookup.TryGetValue(key, out var node) && node is StructuredYamlScalar scalar ? scalar.Value : null;
    }

    /// <summary>
    /// Represents one Unity YAML document (<c>--- !u!&lt;classId&gt; &amp;&lt;fileId&gt;</c>).
    /// </summary>
    internal sealed class UnityYamlDocument
    {
        public UnityYamlDocument(string classId, string fileId, StructuredYamlMapping root)
        {
            ClassId = classId;
            FileId = fileId;
            Root = root;
        }

        public string ClassId { get; }
        public string FileId { get; }
        public StructuredYamlMapping Root { get; }
    }

    /// <summary>
    /// Represents one step inside a GitHub Actions job.
    /// </summary>
    internal sealed class GitHubWorkflowStep
    {
        public GitHubWorkflowStep(
            string id,
            string name,
            string uses,
            string run,
            string ifCondition,
            StructuredYamlMapping withMap,
            StructuredYamlMapping envMap)
        {
            Id = id;
            Name = name;
            Uses = uses;
            Run = run;
            IfCondition = ifCondition;
            With = withMap;
            Env = envMap;
        }

        public string Id { get; }
        public string Name { get; }
        public string Uses { get; }
        public string Run { get; }
        public string IfCondition { get; }
        public StructuredYamlMapping With { get; }
        public StructuredYamlMapping Env { get; }
    }

    /// <summary>
    /// Represents one job inside a GitHub Actions workflow.
    /// </summary>
    internal sealed class GitHubWorkflowJob
    {
        public GitHubWorkflowJob(
            string id,
            string name,
            IReadOnlyList<string> runsOn,
            IReadOnlyList<string> needs,
            string ifCondition,
            IReadOnlyList<GitHubWorkflowStep> steps,
            StructuredYamlMapping rawJob)
        {
            Id = id;
            Name = name;
            RunsOn = runsOn;
            Needs = needs;
            IfCondition = ifCondition;
            Steps = steps;
            Raw = rawJob;
        }

        public string Id { get; }
        public string Name { get; }
        public IReadOnlyList<string> RunsOn { get; }
        public IReadOnlyList<string> Needs { get; }
        public string IfCondition { get; }
        public IReadOnlyList<GitHubWorkflowStep> Steps { get; }
        public StructuredYamlMapping Raw { get; }
    }

    /// <summary>
    /// Structured model of a GitHub Actions workflow YAML file.
    /// </summary>
    internal sealed class GitHubWorkflowModel
    {
        public GitHubWorkflowModel(
            string name,
            StructuredYamlMapping root,
            IReadOnlyDictionary<string, GitHubWorkflowJob> jobs)
        {
            Name = name;
            Root = root;
            Jobs = jobs;
        }

        public string Name { get; }
        public StructuredYamlMapping Root { get; }
        public IReadOnlyDictionary<string, GitHubWorkflowJob> Jobs { get; }
    }

    /// <summary>
    /// Fail-closed YAML parser for the repository subset used by GitHub Actions workflows and Unity
    /// multi-document YAML assets (block mappings/sequences, single-line flow mappings/sequences,
    /// block scalars <c>|</c>/<c>&gt;</c> with chomping/indent indicators, and Unity <c>--- !u!</c> headers).
    /// Explicitly rejects unsupported YAML features (anchors/aliases, merge keys <c>&lt;&lt;</c>,
    /// explicit complex keys <c>?</c>, multi-line or unclosed flow collections, and malformed entries)
    /// with <see cref="FormatException"/> instead of returning partial results.
    /// </summary>
    internal static class StructuredYamlContract
    {
        /// <summary>
        /// Loads and parses a GitHub Actions workflow YAML file into a structured job/step model.
        /// </summary>
        public static GitHubWorkflowModel LoadGitHubWorkflow(string relativePath)
        {
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var root = ParseYamlMappingLines(File.ReadAllLines(fullPath));
            var jobsMap = root.GetMapping("jobs");
            var jobs = new Dictionary<string, GitHubWorkflowJob>(StringComparer.Ordinal);
            if (jobsMap != null)
            {
                foreach (var entry in jobsMap.Entries)
                {
                    if (!(entry.Value is StructuredYamlMapping jobNode))
                        throw new FormatException("GitHub workflow job '" + entry.Key + "' must be a YAML mapping.");
                    var steps = new List<GitHubWorkflowStep>();
                    var stepsSeq = jobNode.GetSequence("steps");
                    if (stepsSeq != null)
                    {
                        foreach (var item in stepsSeq.Items)
                        {
                            if (!(item is StructuredYamlMapping stepMap))
                                throw new FormatException("GitHub workflow step in job '" + entry.Key + "' must be a YAML mapping.");
                            steps.Add(new GitHubWorkflowStep(
                                stepMap.GetScalar("id") ?? string.Empty,
                                stepMap.GetScalar("name") ?? string.Empty,
                                stepMap.GetScalar("uses") ?? string.Empty,
                                stepMap.GetScalar("run") ?? string.Empty,
                                stepMap.GetScalar("if") ?? string.Empty,
                                stepMap.GetMapping("with"),
                                stepMap.GetMapping("env")));
                        }
                    }

                    jobs[entry.Key] = new GitHubWorkflowJob(
                        entry.Key,
                        jobNode.GetScalar("name") ?? string.Empty,
                        ExtractScalarList(jobNode, "runs-on"),
                        ExtractScalarList(jobNode, "needs"),
                        jobNode.GetScalar("if") ?? string.Empty,
                        steps,
                        jobNode);
                }
            }

            return new GitHubWorkflowModel(root.GetScalar("name") ?? string.Empty, root, jobs);
        }

        /// <summary>
        /// Loads a Unity YAML scene, prefab, or asset file into structured per-object documents.
        /// </summary>
        public static IReadOnlyList<UnityYamlDocument> LoadUnityYamlDocuments(string relativePath)
        {
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            return ParseUnityYamlLines(File.ReadAllLines(fullPath));
        }

        /// <summary>
        /// Parses Unity multi-document YAML lines (<c>--- !u!&lt;classId&gt; &amp;&lt;fileId&gt;</c>).
        /// </summary>
        public static IReadOnlyList<UnityYamlDocument> ParseUnityYamlLines(IReadOnlyList<string> lines)
        {
            if (lines == null)
                throw new ArgumentNullException(nameof(lines));

            var docs = new List<UnityYamlDocument>();
            string currentClassId = null;
            string currentFileId = null;
            var buffer = new List<string>();

            void Flush()
            {
                if (currentClassId == null)
                    return;
                docs.Add(new UnityYamlDocument(currentClassId, currentFileId ?? string.Empty, ParseYamlMappingLines(buffer)));
                buffer.Clear();
            }

            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i] ?? string.Empty;
                if (TryParseUnityDocHeader(line, out var classId, out var fileId))
                {
                    Flush();
                    currentClassId = classId;
                    currentFileId = fileId;
                    continue;
                }
                if (line.StartsWith("%YAML", StringComparison.Ordinal) || line.StartsWith("%TAG", StringComparison.Ordinal))
                    continue;
                if (currentClassId != null)
                    buffer.Add(line);
            }
            Flush();
            return docs;
        }

        /// <summary>
        /// Parses a single YAML document into a structured mapping node.
        /// </summary>
        public static StructuredYamlMapping ParseYamlMappingLines(IReadOnlyList<string> lines)
        {
            var cursor = 0;
            return ParseMapping(lines, ref cursor, 0);
        }

        private static IReadOnlyList<string> ExtractScalarList(StructuredYamlMapping map, string key)
        {
            if (!map.TryGetNode(key, out var node))
                return Array.Empty<string>();
            if (node is StructuredYamlScalar scalar)
                return ParseInlineFlowListOrScalar(scalar.Value);
            if (node is StructuredYamlSequence seq)
            {
                return seq.Items
                    .OfType<StructuredYamlScalar>()
                    .Select(s => s.Value)
                    .ToArray();
            }
            return Array.Empty<string>();
        }

        private static IReadOnlyList<string> ParseInlineFlowListOrScalar(string raw)
        {
            var trimmed = (raw ?? string.Empty).Trim();
            if (trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[trimmed.Length - 1] == ']')
            {
                var inner = trimmed.Substring(1, trimmed.Length - 2).Trim();
                if (inner.Length == 0)
                    return Array.Empty<string>();
                return inner.Split(',').Select(part => UnquoteScalar(part.Trim())).ToArray();
            }
            return trimmed.Length == 0 ? Array.Empty<string>() : new[] { trimmed };
        }

        private static bool TryParseUnityDocHeader(string line, out string classId, out string fileId)
        {
            classId = null;
            fileId = null;
            if (!line.StartsWith("--- !u!", StringComparison.Ordinal))
                return false;

            var rest = line.Substring(7).Trim();
            var space = FindWhitespace(rest, 0);
            if (space < 0)
            {
                classId = rest;
                fileId = string.Empty;
                return classId.Length > 0;
            }

            classId = rest.Substring(0, space);
            var tail = rest.Substring(space).Trim();
            if (tail.StartsWith("&", StringComparison.Ordinal))
            {
                var endId = FindWhitespace(tail, 1);
                fileId = endId < 0 ? tail.Substring(1) : tail.Substring(1, endId - 1);
            }
            return classId.Length > 0;
        }

        private static int FindWhitespace(string text, int start)
        {
            for (var i = start; i < text.Length; i++)
            {
                if (char.IsWhiteSpace(text[i]))
                    return i;
            }
            return -1;
        }

        private static StructuredYamlMapping ParseMapping(IReadOnlyList<string> lines, ref int index, int minIndent)
        {
            var entries = new List<KeyValuePair<string, StructuredYamlNode>>();
            int? expectedIndent = minIndent > 0 ? minIndent : (int?)null;
            while (index < lines.Count)
            {
                SkipBlankAndCommentLines(lines, ref index);
                if (index >= lines.Count)
                    break;

                var line = lines[index];
                var indent = CountLeadingSpaces(line);
                if (indent < minIndent)
                    break;

                var trimmed = line.Substring(indent);
                if (trimmed.StartsWith("- ", StringComparison.Ordinal) || string.Equals(trimmed, "-", StringComparison.Ordinal))
                    break;

                if (expectedIndent.HasValue && indent != expectedIndent.Value)
                    throw new FormatException("Inconsistent YAML mapping indentation: '" + trimmed + "'.");
                expectedIndent ??= indent;

                if (trimmed.StartsWith("? ", StringComparison.Ordinal) || string.Equals(trimmed, "?", StringComparison.Ordinal))
                    throw new FormatException("Unsupported YAML explicit complex key: '" + trimmed + "'.");

                if (!TrySplitMappingKeyValue(trimmed, out var key, out var valuePart))
                    throw new FormatException("Malformed YAML mapping line: '" + trimmed + "'.");
                if (string.Equals(key, "<<", StringComparison.Ordinal))
                    throw new FormatException("Unsupported YAML merge key '<<' is outside the supported YAML subset.");

                index++;
                var effectiveValue = StripUnquotedInlineComment(valuePart).Trim();
                StructuredYamlNode valueNode;
                if (TryParseBlockScalarHeader(effectiveValue, out var blockStyle, out var blockChomp, out var explicitIndent))
                {
                    valueNode = new StructuredYamlScalar(ReadBlockScalar(lines, ref index, indent, blockStyle, blockChomp, explicitIndent));
                }
                else if (effectiveValue.Length > 0)
                {
                    valueNode = ParseInlineValue(effectiveValue);
                }
                else
                {
                    SkipBlankAndCommentLines(lines, ref index);
                    if (index < lines.Count)
                    {
                        var nextIndent = CountLeadingSpaces(lines[index]);
                        var nextTrimmed = lines[index].Substring(nextIndent);
                        var isSeqAtSameOrGreater = nextIndent >= indent
                            && (nextTrimmed.StartsWith("- ", StringComparison.Ordinal) || string.Equals(nextTrimmed, "-", StringComparison.Ordinal));
                        if (isSeqAtSameOrGreater)
                            valueNode = ParseSequence(lines, ref index, nextIndent);
                        else if (nextIndent > indent)
                            valueNode = ParseMapping(lines, ref index, nextIndent);
                        else
                            valueNode = new StructuredYamlScalar(string.Empty);
                    }
                    else
                    {
                        valueNode = new StructuredYamlScalar(string.Empty);
                    }
                }

                entries.Add(new KeyValuePair<string, StructuredYamlNode>(key, valueNode));
            }

            return new StructuredYamlMapping(entries);
        }

        private static StructuredYamlSequence ParseSequence(IReadOnlyList<string> lines, ref int index, int seqIndent)
        {
            var items = new List<StructuredYamlNode>();
            while (index < lines.Count)
            {
                SkipBlankAndCommentLines(lines, ref index);
                if (index >= lines.Count)
                    break;

                var line = lines[index];
                var indent = CountLeadingSpaces(line);
                if (indent < seqIndent)
                    break;

                var trimmed = line.Substring(indent);
                if (!(trimmed.StartsWith("- ", StringComparison.Ordinal) || string.Equals(trimmed, "-", StringComparison.Ordinal)))
                    break;

                var afterDash = trimmed.Length > 1 ? trimmed.Substring(2) : string.Empty;
                var itemIndent = indent + 2;
                index++;

                if (afterDash.Length == 0)
                {
                    SkipBlankAndCommentLines(lines, ref index);
                    if (index < lines.Count && CountLeadingSpaces(lines[index]) > indent)
                    {
                        var childIndent = CountLeadingSpaces(lines[index]);
                        var childTrimmed = lines[index].Substring(childIndent);
                        items.Add(childTrimmed.StartsWith("- ", StringComparison.Ordinal)
                            ? (StructuredYamlNode)ParseSequence(lines, ref index, childIndent)
                            : ParseMapping(lines, ref index, childIndent));
                    }
                    else
                    {
                        items.Add(new StructuredYamlScalar(string.Empty));
                    }
                    continue;
                }

                if (TrySplitMappingKeyValue(afterDash, out var firstKey, out var firstValue))
                {
                    if (string.Equals(firstKey, "<<", StringComparison.Ordinal))
                        throw new FormatException("Unsupported YAML merge key '<<' is outside the supported YAML subset.");
                    var mapEntries = new List<KeyValuePair<string, StructuredYamlNode>>();
                    var effectiveFirstValue = StripUnquotedInlineComment(firstValue).Trim();
                    StructuredYamlNode firstNode;
                    if (TryParseBlockScalarHeader(effectiveFirstValue, out var blockStyle, out var blockChomp, out var explicitIndent))
                    {
                        firstNode = new StructuredYamlScalar(ReadBlockScalar(lines, ref index, itemIndent, blockStyle, blockChomp, explicitIndent));
                    }
                    else if (effectiveFirstValue.Length > 0)
                    {
                        firstNode = ParseInlineValue(effectiveFirstValue);
                    }
                    else
                    {
                        SkipBlankAndCommentLines(lines, ref index);
                        if (index < lines.Count && CountLeadingSpaces(lines[index]) > itemIndent)
                        {
                            var childIndent = CountLeadingSpaces(lines[index]);
                            var childTrimmed = lines[index].Substring(childIndent);
                            firstNode = childTrimmed.StartsWith("- ", StringComparison.Ordinal)
                                ? (StructuredYamlNode)ParseSequence(lines, ref index, childIndent)
                                : ParseMapping(lines, ref index, childIndent);
                        }
                        else
                        {
                            firstNode = new StructuredYamlScalar(string.Empty);
                        }
                    }

                    mapEntries.Add(new KeyValuePair<string, StructuredYamlNode>(firstKey, firstNode));
                    var rest = ParseMapping(lines, ref index, itemIndent);
                    mapEntries.AddRange(rest.Entries);
                    items.Add(new StructuredYamlMapping(mapEntries));
                }
                else
                {
                    items.Add(ParseInlineValue(afterDash));
                }
            }

            return new StructuredYamlSequence(items);
        }

        private static StructuredYamlNode ParseInlineValue(string rawValue)
        {
            var cleaned = StripUnquotedInlineComment(rawValue).Trim();
            if (cleaned.Length > 0 && (cleaned[0] == '&' || cleaned[0] == '*'))
                throw new FormatException("Unsupported YAML anchor/alias expression: '" + cleaned + "'.");
            if (cleaned.Length > 0 && cleaned[0] == '{')
            {
                if (cleaned.Length < 2 || cleaned[cleaned.Length - 1] != '}')
                    throw new FormatException("Unsupported multi-line or unclosed YAML flow mapping: '" + cleaned + "'.");
                return ParseFlowMapping(cleaned);
            }
            if (cleaned.Length > 0 && cleaned[0] == '[')
            {
                if (cleaned.Length < 2 || cleaned[cleaned.Length - 1] != ']')
                    throw new FormatException("Unsupported multi-line or unclosed YAML flow sequence: '" + cleaned + "'.");
                return ParseFlowSequence(cleaned);
            }
            return new StructuredYamlScalar(UnquoteScalar(cleaned));
        }

        private static StructuredYamlMapping ParseFlowMapping(string flowText)
        {
            var inner = flowText.Substring(1, flowText.Length - 2).Trim();
            var entries = new List<KeyValuePair<string, StructuredYamlNode>>();
            if (inner.Length == 0)
                return new StructuredYamlMapping(entries);

            foreach (var segment in SplitFlowElements(inner))
            {
                var trimmedSegment = segment.Trim();
                if (!TrySplitMappingKeyValue(trimmedSegment, out var key, out var val))
                    throw new FormatException("Malformed YAML flow mapping entry: '" + trimmedSegment + "'.");
                if (string.Equals(key, "<<", StringComparison.Ordinal))
                    throw new FormatException("Unsupported YAML merge key '<<' is outside the supported YAML subset.");
                entries.Add(new KeyValuePair<string, StructuredYamlNode>(key, ParseInlineValue(val)));
            }
            return new StructuredYamlMapping(entries);
        }

        private static StructuredYamlSequence ParseFlowSequence(string flowText)
        {
            var inner = flowText.Substring(1, flowText.Length - 2).Trim();
            var items = new List<StructuredYamlNode>();
            if (inner.Length == 0)
                return new StructuredYamlSequence(items);

            foreach (var segment in SplitFlowElements(inner))
                items.Add(ParseInlineValue(segment));
            return new StructuredYamlSequence(items);
        }

        private static List<string> SplitFlowElements(string inner)
        {
            var result = new List<string>();
            var start = 0;
            var depth = 0;
            var quote = '\0';
            for (var i = 0; i < inner.Length; i++)
            {
                var ch = inner[i];
                if (quote != '\0')
                {
                    if (ch == '\\' && quote == '"' && i + 1 < inner.Length) { i++; continue; }
                    if (ch == quote) quote = '\0';
                    continue;
                }
                if (ch == '\'' || ch == '"') { quote = ch; continue; }
                if (ch == '{' || ch == '[') depth++;
                else if (ch == '}' || ch == ']')
                {
                    depth--;
                    if (depth < 0)
                        throw new FormatException("Unbalanced YAML flow collection delimiter in: '" + inner + "'.");
                }
                else if (ch == ',' && depth == 0)
                {
                    result.Add(inner.Substring(start, i - start));
                    start = i + 1;
                }
            }
            if (quote != '\0' || depth != 0)
                throw new FormatException("Unclosed YAML flow collection or quote in: '" + inner + "'.");
            result.Add(inner.Substring(start));
            return result;
        }

        private static bool TrySplitMappingKeyValue(string trimmed, out string key, out string valuePart)
        {
            key = string.Empty;
            valuePart = string.Empty;
            var quote = '\0';
            for (var i = 0; i < trimmed.Length; i++)
            {
                var ch = trimmed[i];
                if (quote != '\0')
                {
                    if (ch == '\\' && quote == '"' && i + 1 < trimmed.Length) { i++; continue; }
                    if (ch == quote) quote = '\0';
                    continue;
                }
                if (ch == '\'' || ch == '"') { quote = ch; continue; }
                if (ch == ':' && (i + 1 == trimmed.Length || char.IsWhiteSpace(trimmed[i + 1])))
                {
                    key = UnquoteScalar(trimmed.Substring(0, i).Trim());
                    valuePart = i + 1 < trimmed.Length ? trimmed.Substring(i + 1).Trim() : string.Empty;
                    return key.Length > 0;
                }
            }
            return false;
        }

        private static bool TryParseBlockScalarHeader(
            string valuePart,
            out char style,
            out char chomp,
            out int explicitIndent)
        {
            style = '\0';
            chomp = '\0';
            explicitIndent = -1;
            if (string.IsNullOrEmpty(valuePart))
                return false;

            var first = valuePart[0];
            if (first != '|' && first != '>')
                return false;

            var header = StripUnquotedInlineComment(valuePart).Trim();
            if (header.Length == 0 || (header[0] != '|' && header[0] != '>'))
                return false;

            style = header[0];
            for (var i = 1; i < header.Length; i++)
            {
                var ch = header[i];
                if ((ch == '-' || ch == '+') && chomp == '\0')
                {
                    chomp = ch;
                }
                else if (ch >= '1' && ch <= '9' && explicitIndent < 0)
                {
                    explicitIndent = ch - '0';
                }
                else
                {
                    throw new FormatException("Unsupported YAML block scalar header: '" + valuePart + "'.");
                }
            }

            return true;
        }

        private static string ReadBlockScalar(
            IReadOnlyList<string> lines,
            ref int index,
            int parentIndent,
            char style,
            char chomp,
            int explicitIndent)
        {
            var rawLines = new List<string>();
            var contentIndent = explicitIndent > 0 ? parentIndent + explicitIndent : -1;

            while (index < lines.Count)
            {
                var line = lines[index] ?? string.Empty;
                if (string.IsNullOrWhiteSpace(line))
                {
                    rawLines.Add(string.Empty);
                    index++;
                    continue;
                }

                var indent = CountLeadingSpaces(line);
                if (indent <= parentIndent)
                    break;
                if (contentIndent < 0)
                    contentIndent = indent;
                if (indent < contentIndent)
                    break;

                rawLines.Add(line.Substring(contentIndent));
                index++;
            }

            var trailingBlankCount = 0;
            while (rawLines.Count > 0 && rawLines[rawLines.Count - 1].Length == 0)
            {
                trailingBlankCount++;
                rawLines.RemoveAt(rawLines.Count - 1);
            }

            if (rawLines.Count == 0)
                return chomp == '+' && trailingBlankCount > 0 ? new string('\n', trailingBlankCount) : string.Empty;

            var sb = new StringBuilder();
            if (style == '|')
            {
                for (var i = 0; i < rawLines.Count; i++)
                {
                    if (i > 0)
                        sb.Append('\n');
                    sb.Append(rawLines[i]);
                }
            }
            else
            {
                var pendingBlanks = 0;
                var prevWasMoreIndented = false;
                var hasEmittedContent = false;
                for (var i = 0; i < rawLines.Count; i++)
                {
                    var current = rawLines[i];
                    if (current.Length == 0)
                    {
                        pendingBlanks++;
                        continue;
                    }

                    var isMoreIndented = current[0] == ' ' || current[0] == '\t';
                    if (hasEmittedContent)
                    {
                        if (prevWasMoreIndented || isMoreIndented)
                        {
                            sb.Append('\n');
                            for (var b = 0; b < pendingBlanks; b++)
                                sb.Append('\n');
                        }
                        else if (pendingBlanks > 0)
                        {
                            for (var b = 0; b < pendingBlanks; b++)
                                sb.Append('\n');
                        }
                        else
                        {
                            sb.Append(' ');
                        }
                    }
                    else if (pendingBlanks > 0)
                    {
                        for (var b = 0; b < pendingBlanks; b++)
                            sb.Append('\n');
                    }

                    sb.Append(current);
                    hasEmittedContent = true;
                    prevWasMoreIndented = isMoreIndented;
                    pendingBlanks = 0;
                }
            }

            if (chomp == '+')
            {
                sb.Append('\n');
                for (var b = 0; b < trailingBlankCount; b++)
                    sb.Append('\n');
            }
            else if (chomp != '-')
            {
                sb.Append('\n');
            }

            return sb.ToString();
        }

        private static void SkipBlankAndCommentLines(IReadOnlyList<string> lines, ref int index)
        {
            while (index < lines.Count)
            {
                var trimmed = (lines[index] ?? string.Empty).Trim();
                if (trimmed.Length == 0 || trimmed[0] == '#')
                    index++;
                else
                    break;
            }
        }

        private static int CountLeadingSpaces(string line)
        {
            var count = 0;
            while (count < line.Length && line[count] == ' ')
                count++;
            return count;
        }

        private static string StripUnquotedInlineComment(string value)
        {
            var quote = '\0';
            for (var i = 0; i < value.Length; i++)
            {
                var ch = value[i];
                if (quote != '\0')
                {
                    if (ch == '\\' && quote == '"' && i + 1 < value.Length) { i++; continue; }
                    if (ch == quote) quote = '\0';
                    continue;
                }
                if (ch == '\'' || ch == '"') { quote = ch; continue; }
                if (ch == '#' && (i == 0 || char.IsWhiteSpace(value[i - 1])))
                    return value.Substring(0, i);
            }
            return value;
        }

        private static string UnquoteScalar(string raw)
        {
            if (raw.Length >= 2)
            {
                if (raw[0] == '\'' && raw[raw.Length - 1] == '\'')
                    return raw.Substring(1, raw.Length - 2).Replace("''", "'");
                if (raw[0] == '"' && raw[raw.Length - 1] == '"')
                    return raw.Substring(1, raw.Length - 2).Replace("\\\"", "\"").Replace("\\\\", "\\");
            }
            return raw;
        }
    }
}
