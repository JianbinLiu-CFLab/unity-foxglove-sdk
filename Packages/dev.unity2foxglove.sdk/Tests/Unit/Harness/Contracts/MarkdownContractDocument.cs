// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness/Contracts
// Purpose: Structured Markdown contract parser exposing headings, code blocks, links, tables, and inline tokens.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.UnitTests.Harness.Contracts
{
    /// <summary>
    /// Represents an ATX Markdown heading (<c>#</c> through <c>######</c>).
    /// </summary>
    internal sealed class MarkdownHeading
    {
        public MarkdownHeading(int level, string text, int lineNumber)
        {
            Level = level;
            Text = text;
            LineNumber = lineNumber;
        }

        public int Level { get; }
        public string Text { get; }
        public int LineNumber { get; }
    }

    /// <summary>
    /// Represents a fenced Markdown code block (<c>```</c> or <c>~~~</c>).
    /// </summary>
    internal sealed class MarkdownCodeBlock
    {
        public MarkdownCodeBlock(string language, IReadOnlyList<string> lines, int startLineNumber)
        {
            Language = language;
            Lines = lines;
            StartLineNumber = startLineNumber;
        }

        public string Language { get; }
        public IReadOnlyList<string> Lines { get; }
        public int StartLineNumber { get; }
    }

    /// <summary>
    /// Represents an inline Markdown link or image reference (<c>[label](target)</c>).
    /// </summary>
    internal sealed class MarkdownLink
    {
        public MarkdownLink(string label, string target, int lineNumber, bool isImage)
        {
            Label = label;
            Target = target;
            LineNumber = lineNumber;
            IsImage = isImage;
        }

        public string Label { get; }
        public string Target { get; }
        public int LineNumber { get; }
        public bool IsImage { get; }
    }

    /// <summary>
    /// Represents one pipe-delimited Markdown table row.
    /// </summary>
    internal sealed class MarkdownTableRow
    {
        public MarkdownTableRow(IReadOnlyList<string> cells, int lineNumber, bool isHeader)
        {
            Cells = cells;
            LineNumber = lineNumber;
            IsHeader = isHeader;
        }

        public IReadOnlyList<string> Cells { get; }
        public int LineNumber { get; }
        public bool IsHeader { get; }
    }

    /// <summary>
    /// Structured Markdown representation for documentation contracts without raw-string substring checks.
    /// </summary>
    internal sealed class MarkdownContractDocument
    {
        private readonly string _sourceDirectory;
        private readonly IReadOnlyList<string> _allLines;

        private MarkdownContractDocument(
            string sourceDirectory,
            IReadOnlyList<string> allLines,
            IReadOnlyList<MarkdownHeading> headings,
            IReadOnlyList<MarkdownCodeBlock> codeBlocks,
            IReadOnlyList<MarkdownLink> links,
            IReadOnlyList<MarkdownTableRow> tableRows,
            IReadOnlyList<string> inlineCodeTokens,
            IReadOnlyList<string> proseLines)
        {
            _sourceDirectory = sourceDirectory;
            _allLines = allLines;
            Headings = headings;
            CodeBlocks = codeBlocks;
            Links = links;
            TableRows = tableRows;
            InlineCodeTokens = inlineCodeTokens;
            ProseLines = proseLines;
        }

        public IReadOnlyList<MarkdownHeading> Headings { get; }
        public IReadOnlyList<MarkdownCodeBlock> CodeBlocks { get; }
        public IReadOnlyList<MarkdownLink> Links { get; }
        public IReadOnlyList<MarkdownTableRow> TableRows { get; }
        public IReadOnlyList<string> InlineCodeTokens { get; }
        public IReadOnlyList<string> ProseLines { get; }

        /// <summary>
        /// Loads and parses a repository-relative Markdown file into structured elements.
        /// </summary>
        public static MarkdownContractDocument LoadRepositoryFile(string relativePath)
        {
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var lines = File.ReadAllLines(fullPath);
            return ParseLines(lines, Path.GetDirectoryName(fullPath));
        }

        /// <summary>
        /// Parses raw Markdown lines into headings, fenced code blocks, links, table rows, and inline tokens.
        /// </summary>
        public static MarkdownContractDocument ParseLines(IReadOnlyList<string> lines, string sourceDirectory = null)
        {
            if (lines == null)
                throw new ArgumentNullException(nameof(lines));

            var headings = new List<MarkdownHeading>();
            var codeBlocks = new List<MarkdownCodeBlock>();
            var links = new List<MarkdownLink>();
            var tableRows = new List<MarkdownTableRow>();
            var inlineCodeTokens = new List<string>();
            var proseLines = new List<string>();

            var inFence = false;
            var inHtmlComment = false;
            var fenceChar = '\0';
            var fenceLength = 0;
            var fenceLanguage = string.Empty;
            var fenceStartLine = 0;
            var fenceLines = new List<string>();
            var indentedCodeStartLine = 0;
            var indentedCodeLines = new List<string>();
            var canStartIndentedCode = true;

            void FlushIndentedCode()
            {
                if (indentedCodeLines.Count == 0)
                    return;
                while (indentedCodeLines.Count > 0 && string.IsNullOrEmpty(indentedCodeLines[indentedCodeLines.Count - 1]))
                    indentedCodeLines.RemoveAt(indentedCodeLines.Count - 1);
                if (indentedCodeLines.Count > 0)
                    codeBlocks.Add(new MarkdownCodeBlock(string.Empty, indentedCodeLines.ToArray(), indentedCodeStartLine));
                indentedCodeLines = new List<string>();
                indentedCodeStartLine = 0;
            }

            for (var index = 0; index < lines.Count; index++)
            {
                var rawLine = lines[index] ?? string.Empty;
                var lineNumber = index + 1;

                if (inFence)
                {
                    var fenceTrimmed = rawLine.TrimStart();
                    if (TryParseFenceLine(fenceTrimmed, out var closeChar, out var closeLen, out var closeInfo)
                        && closeChar == fenceChar
                        && closeLen >= fenceLength
                        && string.IsNullOrWhiteSpace(closeInfo))
                    {
                        codeBlocks.Add(new MarkdownCodeBlock(fenceLanguage, fenceLines.ToArray(), fenceStartLine));
                        inFence = false;
                        fenceLines = new List<string>();
                        canStartIndentedCode = true;
                        continue;
                    }

                    fenceLines.Add(rawLine);
                    continue;
                }

                if (!inHtmlComment && canStartIndentedCode && TryStripIndentedCodePrefix(rawLine, out var indentedContent))
                {
                    if (indentedCodeLines.Count == 0)
                        indentedCodeStartLine = lineNumber;
                    indentedCodeLines.Add(indentedContent);
                    continue;
                }

                if (indentedCodeLines.Count > 0)
                {
                    if (string.IsNullOrWhiteSpace(rawLine))
                    {
                        indentedCodeLines.Add(string.Empty);
                        continue;
                    }
                    FlushIndentedCode();
                }

                var line = StripHtmlCommentsFromLine(rawLine, ref inHtmlComment);
                var leadingIndent = CountLeadingMarkdownSpaces(line);
                var trimmedStart = line.TrimStart();

                if (!inHtmlComment && leadingIndent < 4 && TryParseFenceLine(trimmedStart, out var currentChar, out var currentLen, out var infoString))
                {
                    inFence = true;
                    fenceChar = currentChar;
                    fenceLength = currentLen;
                    fenceLanguage = ExtractFirstWord(infoString);
                    fenceStartLine = lineNumber;
                    fenceLines = new List<string>();
                    canStartIndentedCode = false;
                    continue;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    canStartIndentedCode = true;
                    continue;
                }

                if (leadingIndent < 4 && TryParseHeading(trimmedStart, out var level, out var headingText))
                {
                    headings.Add(new MarkdownHeading(level, headingText, lineNumber));
                    canStartIndentedCode = true;
                }
                else
                {
                    canStartIndentedCode = false;
                }

                ExtractInlineCodeTokens(line, inlineCodeTokens);
                ExtractLinks(line, lineNumber, links);

                if (TryParseTableCells(trimmedStart, out var cells))
                {
                    if (!IsTableSeparatorRow(cells))
                    {
                        var nextInComment = inHtmlComment;
                        var isHeader = index + 1 < lines.Count
                            && TryParseTableCells(
                                StripHtmlCommentsFromLine(lines[index + 1] ?? string.Empty, ref nextInComment).TrimStart(),
                                out var nextCells)
                            && IsTableSeparatorRow(nextCells);
                        tableRows.Add(new MarkdownTableRow(cells, lineNumber, isHeader));
                    }
                }

                var trimmed = line.Trim();
                if (trimmed.Length > 0)
                    proseLines.Add(trimmed);
            }

            FlushIndentedCode();

            if (inFence)
                codeBlocks.Add(new MarkdownCodeBlock(fenceLanguage, fenceLines.ToArray(), fenceStartLine));

            return new MarkdownContractDocument(
                sourceDirectory,
                lines.ToArray(),
                headings,
                codeBlocks,
                links,
                tableRows,
                inlineCodeTokens,
                proseLines);
        }

        /// <summary>
        /// Returns whether a heading with the exact text (and optional level) exists in the document.
        /// </summary>
        public bool HasHeading(string exactText, int? level = null)
        {
            return Headings.Any(h =>
                string.Equals(h.Text, exactText, StringComparison.Ordinal)
                && (!level.HasValue || h.Level == level.Value));
        }

        /// <summary>
        /// Returns whether an inline backtick code span matches <paramref name="exactToken"/>.
        /// </summary>
        public bool HasInlineCodeToken(string exactToken)
        {
            return InlineCodeTokens.Any(t => string.Equals(t, exactToken, StringComparison.Ordinal));
        }

        /// <summary>
        /// Returns whether a Markdown link targets <paramref name="targetPath"/>, optionally asserting
        /// that the resolved relative file exists on disk.
        /// </summary>
        public bool HasRelativeLink(string targetPath, bool verifyExistsOnDisk = false)
        {
            var matched = Links.FirstOrDefault(l =>
                string.Equals(StripAnchorAndQuery(l.Target), targetPath, StringComparison.Ordinal));
            if (matched == null)
                return false;
            if (!verifyExistsOnDisk)
                return true;
            if (string.IsNullOrEmpty(_sourceDirectory))
                return false;

            var cleanTarget = StripAnchorAndQuery(matched.Target);
            var fullTarget = Path.GetFullPath(Path.Combine(_sourceDirectory, cleanTarget.Replace('/', Path.DirectorySeparatorChar)));
            return File.Exists(fullTarget) || Directory.Exists(fullTarget);
        }

        /// <summary>
        /// Returns whether any fenced code block (optionally filtered by language) contains a line
        /// satisfying <paramref name="linePredicate"/>.
        /// </summary>
        public bool HasCodeBlockLine(string languageOrNull, Func<string, bool> linePredicate)
        {
            if (linePredicate == null)
                throw new ArgumentNullException(nameof(linePredicate));

            foreach (var block in CodeBlocks)
            {
                if (!string.IsNullOrEmpty(languageOrNull)
                    && !string.Equals(block.Language, languageOrNull, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                for (var i = 0; i < block.Lines.Count; i++)
                {
                    if (linePredicate(block.Lines[i]))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Returns all lines belonging to the section under the matching heading until the next heading
        /// of equal or higher level.
        /// </summary>
        public IReadOnlyList<string> GetSectionLines(string exactHeadingText)
        {
            var headingIndex = -1;
            for (var i = 0; i < Headings.Count; i++)
            {
                if (string.Equals(Headings[i].Text, exactHeadingText, StringComparison.Ordinal))
                {
                    headingIndex = i;
                    break;
                }
            }

            if (headingIndex < 0)
                return Array.Empty<string>();

            var target = Headings[headingIndex];
            var startLineIndex = target.LineNumber;
            var endLineIndex = _allLines.Count;
            for (var i = headingIndex + 1; i < Headings.Count; i++)
            {
                if (Headings[i].Level <= target.Level)
                {
                    endLineIndex = Headings[i].LineNumber - 1;
                    break;
                }
            }

            var result = new List<string>();
            for (var lineIdx = startLineIndex; lineIdx < endLineIndex; lineIdx++)
                result.Add(_allLines[lineIdx] ?? string.Empty);
            return result;
        }

        private static bool TryParseFenceLine(string trimmedStart, out char ch, out int length, out string infoString)
        {
            ch = '\0';
            length = 0;
            infoString = string.Empty;
            if (trimmedStart.Length < 3)
                return false;

            var first = trimmedStart[0];
            if (first != '`' && first != '~')
                return false;

            var count = 0;
            while (count < trimmedStart.Length && trimmedStart[count] == first)
                count++;
            if (count < 3)
                return false;

            var rest = trimmedStart.Substring(count);
            if (first == '`')
            {
                for (var i = 0; i < rest.Length; i++)
                {
                    if (rest[i] == '`')
                        return false;
                }
            }

            ch = first;
            length = count;
            infoString = rest.Trim();
            return true;
        }

        private static string ExtractFirstWord(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;
            var end = 0;
            while (end < text.Length && !char.IsWhiteSpace(text[end]))
                end++;
            return text.Substring(0, end);
        }

        private static bool TryParseHeading(string trimmedStart, out int level, out string text)
        {
            level = 0;
            text = string.Empty;
            var count = 0;
            while (count < trimmedStart.Length && count < 6 && trimmedStart[count] == '#')
                count++;
            if (count == 0 || count >= trimmedStart.Length || trimmedStart[count] != ' ')
                return false;

            var raw = trimmedStart.Substring(count + 1).Trim();
            var end = raw.Length;
            while (end > 0 && raw[end - 1] == '#')
                end--;
            if (end < raw.Length && (end == 0 || raw[end - 1] == ' '))
                raw = raw.Substring(0, end).TrimEnd();

            level = count;
            text = raw;
            return text.Length > 0;
        }

        private static int CountLeadingMarkdownSpaces(string line)
        {
            var spaces = 0;
            for (var i = 0; i < line.Length; i++)
            {
                if (line[i] == ' ')
                    spaces++;
                else if (line[i] == '\t')
                    spaces += 4;
                else
                    break;
            }
            return spaces;
        }

        private static bool TryStripIndentedCodePrefix(string line, out string content)
        {
            content = string.Empty;
            if (string.IsNullOrWhiteSpace(line))
                return false;
            if (line[0] == '\t')
            {
                content = line.Substring(1);
                return true;
            }
            if (line.Length >= 4 && line[0] == ' ' && line[1] == ' ' && line[2] == ' ' && line[3] == ' ')
            {
                content = line.Substring(4);
                return true;
            }
            return false;
        }

        private static string StripHtmlCommentsFromLine(string line, ref bool inHtmlComment)
        {
            if (string.IsNullOrEmpty(line))
                return string.Empty;

            var sb = new System.Text.StringBuilder(line.Length);
            var i = 0;
            while (i < line.Length)
            {
                if (inHtmlComment)
                {
                    if (i + 2 < line.Length && line[i] == '-' && line[i + 1] == '-' && line[i + 2] == '>')
                    {
                        inHtmlComment = false;
                        i += 3;
                    }
                    else
                    {
                        i++;
                    }
                    continue;
                }

                if (line[i] == '\\' && i + 1 < line.Length)
                {
                    sb.Append(line[i]);
                    sb.Append(line[i + 1]);
                    i += 2;
                    continue;
                }

                if (line[i] == '`')
                {
                    var ticks = 0;
                    while (i + ticks < line.Length && line[i + ticks] == '`')
                        ticks++;
                    var start = i;
                    var scan = i + ticks;
                    var closed = false;
                    while (scan < line.Length)
                    {
                        if (line[scan] == '`')
                        {
                            var run = 0;
                            while (scan + run < line.Length && line[scan + run] == '`')
                                run++;
                            scan += run;
                            if (run == ticks)
                            {
                                closed = true;
                                break;
                            }
                        }
                        else
                        {
                            scan++;
                        }
                    }

                    var end = closed ? scan : start + ticks;
                    sb.Append(line, start, end - start);
                    i = end;
                    continue;
                }

                if (i + 3 < line.Length
                    && line[i] == '<'
                    && line[i + 1] == '!'
                    && line[i + 2] == '-'
                    && line[i + 3] == '-')
                {
                    inHtmlComment = true;
                    i += 4;
                    continue;
                }

                sb.Append(line[i]);
                i++;
            }

            return sb.ToString();
        }

        private static void ExtractInlineCodeTokens(string line, List<string> target)
        {
            var i = 0;
            while (i < line.Length)
            {
                if (line[i] == '\\' && i + 1 < line.Length)
                {
                    i += 2;
                    continue;
                }

                if (line[i] != '`')
                {
                    i++;
                    continue;
                }

                var tickCount = 0;
                while (i + tickCount < line.Length && line[i + tickCount] == '`')
                    tickCount++;

                var contentStart = i + tickCount;
                var scan = contentStart;
                var closeIndex = -1;
                while (scan < line.Length)
                {
                    if (line[scan] == '`')
                    {
                        var run = 0;
                        while (scan + run < line.Length && line[scan + run] == '`')
                            run++;
                        if (run == tickCount)
                        {
                            closeIndex = scan;
                            break;
                        }
                        scan += run;
                    }
                    else
                    {
                        scan++;
                    }
                }

                if (closeIndex < 0)
                {
                    i = contentStart;
                    continue;
                }

                var token = line.Substring(contentStart, closeIndex - contentStart).Trim();
                if (token.Length > 0)
                    target.Add(token);
                i = closeIndex + tickCount;
            }
        }

        private static void ExtractLinks(string line, int lineNumber, List<MarkdownLink> target)
        {
            var i = 0;
            while (i < line.Length)
            {
                if (line[i] == '\\' && i + 1 < line.Length)
                {
                    i += 2;
                    continue;
                }

                if (line[i] == '`')
                {
                    var ticks = 0;
                    while (i + ticks < line.Length && line[i + ticks] == '`')
                        ticks++;
                    i += ticks;
                    while (i < line.Length)
                    {
                        if (line[i] == '`')
                        {
                            var run = 0;
                            while (i + run < line.Length && line[i + run] == '`')
                                run++;
                            i += run;
                            if (run == ticks)
                                break;
                        }
                        else
                        {
                            i++;
                        }
                    }
                    continue;
                }

                if (line[i] != '[')
                {
                    i++;
                    continue;
                }

                var isImage = i > 0 && line[i - 1] == '!';
                var closeBracket = FindChar(line, ']', i + 1);
                if (closeBracket < 0 || closeBracket + 1 >= line.Length || line[closeBracket + 1] != '(')
                {
                    i++;
                    continue;
                }

                var closeParen = FindClosingLinkParen(line, closeBracket + 2);
                if (closeParen < 0)
                {
                    i = closeBracket + 1;
                    continue;
                }

                var label = line.Substring(i + 1, closeBracket - i - 1).Trim();
                var rawTarget = line.Substring(closeBracket + 2, closeParen - (closeBracket + 2)).Trim();
                var url = ExtractLinkDestination(rawTarget);
                target.Add(new MarkdownLink(label, url, lineNumber, isImage));
                i = closeParen + 1;
            }
        }

        private static int FindChar(string text, char needle, int start)
        {
            for (var i = start; i < text.Length; i++)
            {
                if (text[i] == '\\' && i + 1 < text.Length)
                {
                    i++;
                    continue;
                }
                if (text[i] == needle)
                    return i;
            }
            return -1;
        }

        private static int FindClosingLinkParen(string text, int start)
        {
            var depth = 1;
            for (var i = start; i < text.Length; i++)
            {
                if (text[i] == '\\' && i + 1 < text.Length)
                {
                    i++;
                    continue;
                }
                if (text[i] == '(')
                    depth++;
                else if (text[i] == ')')
                {
                    depth--;
                    if (depth == 0)
                        return i;
                }
            }
            return -1;
        }

        private static string ExtractLinkDestination(string rawTarget)
        {
            if (rawTarget.Length >= 2 && rawTarget[0] == '<')
            {
                var close = FindChar(rawTarget, '>', 1);
                if (close > 0)
                    return rawTarget.Substring(1, close - 1).Trim();
            }

            var space = 0;
            while (space < rawTarget.Length && !char.IsWhiteSpace(rawTarget[space]))
                space++;
            return rawTarget.Substring(0, space);
        }

        private static string StripAnchorAndQuery(string target)
        {
            for (var i = 0; i < target.Length; i++)
            {
                if (target[i] == '#' || target[i] == '?')
                    return target.Substring(0, i);
            }
            return target;
        }

        private static bool TryParseTableCells(string trimmedStart, out string[] cells)
        {
            cells = null;
            if (trimmedStart.Length < 3 || trimmedStart[0] != '|')
                return false;

            var parsed = new List<string>();
            var start = 1;
            for (var i = 1; i < trimmedStart.Length; i++)
            {
                if (trimmedStart[i] == '\\' && i + 1 < trimmedStart.Length)
                {
                    i++;
                    continue;
                }
                if (trimmedStart[i] == '|')
                {
                    parsed.Add(trimmedStart.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }

            if (parsed.Count == 0)
                return false;
            cells = parsed.ToArray();
            return true;
        }

        private static bool IsTableSeparatorRow(IReadOnlyList<string> cells)
        {
            if (cells.Count == 0)
                return false;
            for (var i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                if (cell.Length == 0)
                    return false;
                var hasDash = false;
                for (var j = 0; j < cell.Length; j++)
                {
                    var ch = cell[j];
                    if (ch == '-')
                        hasDash = true;
                    else if (ch != ':' && ch != ' ')
                        return false;
                }
                if (!hasDash)
                    return false;
            }
            return true;
        }
    }
}
