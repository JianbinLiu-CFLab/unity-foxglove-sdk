// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness/Contracts
// Purpose: Structured JSON, XML/MSBuild, and Python AST contract readers.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;

namespace Unity.FoxgloveSDK.UnitTests.Harness.Contracts
{
    /// <summary>
    /// Represents an MSBuild Compile item read from a <c>.csproj</c> or <c>.props</c> XML file.
    /// </summary>
    internal sealed class MsBuildCompileItem
    {
        public MsBuildCompileItem(string include, string remove, string exclude, string condition, string link, string linkBase)
        {
            Include = include;
            Remove = remove;
            Exclude = exclude;
            Condition = condition;
            Link = link;
            LinkBase = linkBase;
        }

        public string Include { get; }
        public string Remove { get; }
        public string Exclude { get; }
        public string Condition { get; }
        public string Link { get; }
        public string LinkBase { get; }
    }

    /// <summary>
    /// Structured AST summary extracted from a Python module via Python's standard <c>ast</c> module.
    /// </summary>
    internal sealed class PythonModuleAstSummary
    {
        public IReadOnlyList<string> Imports { get; set; } = Array.Empty<string>();
        public IReadOnlyList<PythonFunctionAstInfo> Functions { get; set; } = Array.Empty<PythonFunctionAstInfo>();
        public IReadOnlyList<PythonCallAstInfo> Calls { get; set; } = Array.Empty<PythonCallAstInfo>();
        public IReadOnlyDictionary<string, IReadOnlyList<string>> TopLevelStringLists { get; set; }
            = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        public IReadOnlyDictionary<string, string> TopLevelStringConstants { get; set; }
            = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>
    /// Function summary extracted from a Python AST.
    /// </summary>
    internal sealed class PythonFunctionAstInfo
    {
        public string Name { get; set; } = string.Empty;
        public IReadOnlyList<string> Args { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> Calls { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> StringLiterals { get; set; } = Array.Empty<string>();
        public int Line { get; set; }
    }

    /// <summary>
    /// Call-site summary extracted from a Python AST.
    /// </summary>
    internal sealed class PythonCallAstInfo
    {
        public string Callee { get; set; } = string.Empty;
        public IReadOnlyList<string> StringArgs { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> KeywordArgs { get; set; } = Array.Empty<string>();
        public int Line { get; set; }
    }

    /// <summary>
    /// Structured readers for JSON, MSBuild XML, and Python AST inspection without raw-string searches.
    /// </summary>
    internal static class StructuredConfigContract
    {
        private const string PythonAstInspectorScript =
            "import ast, json, pathlib, sys\n"
            + "def qname(node):\n"
            + "    if isinstance(node, ast.Name): return node.id\n"
            + "    if isinstance(node, ast.Attribute):\n"
            + "        p = qname(node.value)\n"
            + "        return (p + '.' + node.attr) if p else node.attr\n"
            + "    return ''\n"
            + "def str_list(node):\n"
            + "    if isinstance(node, (ast.List, ast.Tuple, ast.Set)):\n"
            + "        vals = [e.value for e in node.elts if isinstance(e, ast.Constant) and isinstance(e.value, str)]\n"
            + "        if len(vals) == len(node.elts): return vals\n"
            + "    return None\n"
            + "tree = ast.parse(pathlib.Path(sys.argv[1]).read_text(encoding='utf-8'), filename=sys.argv[1])\n"
            + "imports, funcs, calls, slists, sconsts = [], [], [], {}, {}\n"
            + "for n in tree.body:\n"
            + "    if isinstance(n, ast.Assign):\n"
            + "        for t in n.targets:\n"
            + "            if isinstance(t, ast.Name):\n"
            + "                if isinstance(n.value, ast.Constant) and isinstance(n.value.value, str):\n"
            + "                    sconsts[t.id] = n.value.value\n"
            + "                else:\n"
            + "                    sl = str_list(n.value)\n"
            + "                    if sl is not None: slists[t.id] = sl\n"
            + "    elif isinstance(n, ast.AnnAssign) and isinstance(n.target, ast.Name) and n.value is not None:\n"
            + "        if isinstance(n.value, ast.Constant) and isinstance(n.value.value, str):\n"
            + "            sconsts[n.target.id] = n.value.value\n"
            + "        else:\n"
            + "            sl = str_list(n.value)\n"
            + "            if sl is not None: slists[n.target.id] = sl\n"
            + "for n in ast.walk(tree):\n"
            + "    if isinstance(n, ast.Import):\n"
            + "        imports.extend(a.name for a in n.names)\n"
            + "    elif isinstance(n, ast.ImportFrom):\n"
            + "        mod = n.module or ''\n"
            + "        imports.extend((mod + '.' + a.name).lstrip('.') for a in n.names)\n"
            + "    elif isinstance(n, (ast.FunctionDef, ast.AsyncFunctionDef)):\n"
            + "        fcalls = sorted({qname(c.func) for c in ast.walk(n) if isinstance(c, ast.Call) and qname(c.func)})\n"
            + "        flits = [c.value for c in ast.walk(n) if isinstance(c, ast.Constant) and isinstance(c.value, str)]\n"
            + "        funcs.append({'Name': n.name, 'Args': [a.arg for a in n.args.args], 'Calls': fcalls, 'StringLiterals': flits, 'Line': n.lineno})\n"
            + "    elif isinstance(n, ast.Call):\n"
            + "        c = qname(n.func)\n"
            + "        if c:\n"
            + "            sargs = [a.value for a in n.args if isinstance(a, ast.Constant) and isinstance(a.value, str)]\n"
            + "            kargs = [kw.arg for kw in n.keywords if kw.arg]\n"
            + "            calls.append({'Callee': c, 'StringArgs': sargs, 'KeywordArgs': kargs, 'Line': n.lineno})\n"
            + "print(json.dumps({'Imports': sorted(set(imports)), 'Functions': funcs, 'Calls': calls, 'TopLevelStringLists': slists, 'TopLevelStringConstants': sconsts}))\n";

        /// <summary>
        /// Loads a JSON file from disk using <see cref="JsonDocument"/>.
        /// </summary>
        public static JsonDocument LoadJsonDocument(string relativePath, bool allowCommentsAndTrailingCommas = false)
        {
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var options = new JsonDocumentOptions
            {
                CommentHandling = allowCommentsAndTrailingCommas ? JsonCommentHandling.Skip : JsonCommentHandling.Disallow,
                AllowTrailingCommas = allowCommentsAndTrailingCommas,
            };
            return JsonDocument.Parse(File.ReadAllBytes(fullPath), options);
        }

        /// <summary>
        /// Loads an XML file (<c>.csproj</c>, <c>.props</c>, etc.) using <see cref="XDocument"/>.
        /// </summary>
        public static XDocument LoadXmlDocument(string relativePath)
        {
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            return XDocument.Load(fullPath);
        }

        /// <summary>
        /// Extracts all MSBuild <c>&lt;Compile&gt;</c> elements from an XML project document.
        /// </summary>
        public static IReadOnlyList<MsBuildCompileItem> ExtractMsBuildCompileItems(XDocument document)
        {
            if (document == null)
                throw new ArgumentNullException(nameof(document));

            return document.Descendants()
                .Where(e => string.Equals(e.Name.LocalName, "Compile", StringComparison.Ordinal))
                .Select(e => new MsBuildCompileItem(
                    (string)e.Attribute("Include") ?? string.Empty,
                    (string)e.Attribute("Remove") ?? string.Empty,
                    (string)e.Attribute("Exclude") ?? string.Empty,
                    (string)e.Attribute("Condition") ?? string.Empty,
                    (string)e.Attribute("Link") ?? string.Empty,
                    (string)e.Attribute("LinkBase") ?? string.Empty))
                .ToArray();
        }

        /// <summary>
        /// Extracts all MSBuild <c>&lt;PackageReference&gt;</c> items as (Include, Version) pairs.
        /// </summary>
        public static IReadOnlyList<KeyValuePair<string, string>> ExtractMsBuildPackageReferences(XDocument document)
        {
            if (document == null)
                throw new ArgumentNullException(nameof(document));

            return document.Descendants()
                .Where(e => string.Equals(e.Name.LocalName, "PackageReference", StringComparison.Ordinal))
                .Select(e => new KeyValuePair<string, string>(
                    (string)e.Attribute("Include") ?? string.Empty,
                    (string)e.Attribute("Version") ?? string.Empty))
                .ToArray();
        }

        /// <summary>
        /// Inspects a repository Python script via Python's <c>ast</c> module without shell interpolation.
        /// </summary>
        public static PythonModuleAstSummary InspectPythonModule(string relativeScriptPath)
        {
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativeScriptPath);
            var pythonExecutable = LocatePythonExecutable();
            var startInfo = new ProcessStartInfo
            {
                FileName = pythonExecutable,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("-I");
            startInfo.ArgumentList.Add("-B");
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add(PythonAstInspectorScript);
            startInfo.ArgumentList.Add(fullPath);

            using (var process = Process.Start(startInfo))
            {
                if (process == null)
                    throw new InvalidOperationException("Failed to start Python process for AST inspection.");

                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                var stderrTask = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(30000))
                {
                    try { process.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python AST inspection timed out for " + relativeScriptPath);
                }

                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        "Python AST inspection failed for " + relativeScriptPath + " (exit " + process.ExitCode + "): " + stderr);
                }

                return JsonSerializer.Deserialize<PythonModuleAstSummary>(stdout)
                    ?? throw new InvalidOperationException("Python AST inspector returned null payload.");
            }
        }

        private static string LocatePythonExecutable()
        {
            foreach (var candidate in new[] { "python3", "python" })
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("--version");
                    using (var proc = Process.Start(psi))
                    {
                        if (proc != null && proc.WaitForExit(5000) && proc.ExitCode == 0)
                            return candidate;
                    }
                }
                catch
                {
                }
            }

            throw new InvalidOperationException("Neither python3 nor python was found on PATH.");
        }
    }
}
