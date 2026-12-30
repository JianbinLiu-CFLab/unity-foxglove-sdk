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
        public IReadOnlyList<string> InvalidatedTopLevelNames { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> AllStringLiterals { get; set; } = Array.Empty<string>();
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
            + "MUTATING_METHODS = {'append', 'extend', 'insert', 'pop', 'remove', 'clear', 'sort', 'reverse', 'update', 'setdefault'}\n"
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
            + "aliases = {}\n"
            + "def link_alias(a, b):\n"
            + "    aliases.setdefault(a, set()).add(b)\n"
            + "    aliases.setdefault(b, set()).add(a)\n"
            + "def invalidate_name(name, sconsts, slists, invalidated, include_aliases=True):\n"
            + "    queue = [name]\n"
            + "    seen = set()\n"
            + "    while queue:\n"
            + "        cur = queue.pop()\n"
            + "        if cur in seen: continue\n"
            + "        seen.add(cur)\n"
            + "        sconsts.pop(cur, None)\n"
            + "        slists.pop(cur, None)\n"
            + "        invalidated.add(cur)\n"
            + "        if include_aliases:\n"
            + "            queue.extend(aliases.get(cur, ()))\n"
            + "def invalidate_target(target, sconsts, slists, invalidated):\n"
            + "    for node in ast.walk(target):\n"
            + "        if isinstance(node, ast.Name):\n"
            + "            invalidate_name(node.id, sconsts, slists, invalidated)\n"
            + "def invalidate_branch(stmt, sconsts, slists, invalidated):\n"
            + "    for node in ast.walk(stmt):\n"
            + "        if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)):\n"
            + "            invalidate_name(node.name, sconsts, slists, invalidated, include_aliases=False)\n"
            + "        elif isinstance(node, ast.Import):\n"
            + "            for a in node.names:\n"
            + "                invalidate_name(a.asname or a.name.split('.')[0], sconsts, slists, invalidated, include_aliases=False)\n"
            + "        elif isinstance(node, ast.ImportFrom):\n"
            + "            for a in node.names:\n"
            + "                if a.name == '*':\n"
            + "                    for existing in list(sconsts) + list(slists):\n"
            + "                        invalidate_name(existing, sconsts, slists, invalidated, include_aliases=False)\n"
            + "                else:\n"
            + "                    invalidate_name(a.asname or a.name, sconsts, slists, invalidated, include_aliases=False)\n"
            + "        elif isinstance(node, ast.Name) and isinstance(node.ctx, (ast.Store, ast.Del)):\n"
            + "            invalidate_name(node.id, sconsts, slists, invalidated)\n"
            + "        elif isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute) and isinstance(node.func.value, ast.Name) and node.func.attr in MUTATING_METHODS:\n"
            + "            invalidate_name(node.func.value.id, sconsts, slists, invalidated)\n"
            + "src = sys.stdin.read() if sys.argv[1] == '-' else pathlib.Path(sys.argv[1]).read_text(encoding='utf-8')\n"
            + "tree = ast.parse(src, filename='<stdin>' if sys.argv[1] == '-' else sys.argv[1])\n"
            + "imports, funcs, calls, slists, sconsts, invalidated, all_lits = [], [], [], {}, {}, set(), []\n"
            + "for n in tree.body:\n"
            + "    if isinstance(n, ast.Import):\n"
            + "        for a in n.names:\n"
            + "            invalidate_name(a.asname or a.name.split('.')[0], sconsts, slists, invalidated, include_aliases=False)\n"
            + "    elif isinstance(n, ast.ImportFrom):\n"
            + "        for a in n.names:\n"
            + "            if a.name == '*':\n"
            + "                for existing in list(sconsts) + list(slists):\n"
            + "                    invalidate_name(existing, sconsts, slists, invalidated, include_aliases=False)\n"
            + "            else:\n"
            + "                invalidate_name(a.asname or a.name, sconsts, slists, invalidated, include_aliases=False)\n"
            + "    elif isinstance(n, ast.Assign):\n"
            + "        for t in n.targets:\n"
            + "            if isinstance(t, ast.Name):\n"
            + "                sconsts.pop(t.id, None)\n"
            + "                slists.pop(t.id, None)\n"
            + "                if isinstance(n.value, ast.Constant) and isinstance(n.value.value, str):\n"
            + "                    sconsts[t.id] = n.value.value\n"
            + "                    invalidated.discard(t.id)\n"
            + "                else:\n"
            + "                    sl = str_list(n.value)\n"
            + "                    if sl is not None:\n"
            + "                        slists[t.id] = sl\n"
            + "                        invalidated.discard(t.id)\n"
            + "                    else:\n"
            + "                        if isinstance(n.value, ast.Name):\n"
            + "                            link_alias(t.id, n.value.id)\n"
            + "                        invalidated.add(t.id)\n"
            + "            else:\n"
            + "                invalidate_target(t, sconsts, slists, invalidated)\n"
            + "    elif isinstance(n, ast.AnnAssign):\n"
            + "        if isinstance(n.target, ast.Name) and n.value is not None:\n"
            + "            sconsts.pop(n.target.id, None)\n"
            + "            slists.pop(n.target.id, None)\n"
            + "            if isinstance(n.value, ast.Constant) and isinstance(n.value.value, str):\n"
            + "                sconsts[n.target.id] = n.value.value\n"
            + "                invalidated.discard(n.target.id)\n"
            + "            else:\n"
            + "                sl = str_list(n.value)\n"
            + "                if sl is not None:\n"
            + "                    slists[n.target.id] = sl\n"
            + "                    invalidated.discard(n.target.id)\n"
            + "                else:\n"
            + "                    if isinstance(n.value, ast.Name):\n"
            + "                        link_alias(n.target.id, n.value.id)\n"
            + "                    invalidated.add(n.target.id)\n"
            + "        elif n.value is not None:\n"
            + "            invalidate_target(n.target, sconsts, slists, invalidated)\n"
            + "    elif isinstance(n, ast.AugAssign):\n"
            + "        invalidate_target(n.target, sconsts, slists, invalidated)\n"
            + "    elif isinstance(n, ast.Delete):\n"
            + "        for t in n.targets: invalidate_target(t, sconsts, slists, invalidated)\n"
            + "    elif isinstance(n, ast.Expr) and isinstance(n.value, ast.Call) and isinstance(n.value.func, ast.Attribute) and isinstance(n.value.func.value, ast.Name) and n.value.func.attr in MUTATING_METHODS:\n"
            + "        invalidate_name(n.value.func.value.id, sconsts, slists, invalidated)\n"
            + "    elif isinstance(n, (ast.If, ast.For, ast.AsyncFor, ast.While, ast.With, ast.AsyncWith, ast.Try)):\n"
            + "        invalidate_branch(n, sconsts, slists, invalidated)\n"
            + "for n in ast.walk(tree):\n"
            + "    if isinstance(n, ast.Call) and isinstance(n.func, ast.Attribute) and isinstance(n.func.value, ast.Name) and n.func.attr in MUTATING_METHODS:\n"
            + "        if n.func.value.id in slists or n.func.value.id in aliases:\n"
            + "            invalidate_name(n.func.value.id, sconsts, slists, invalidated)\n"
            + "    if isinstance(n, ast.Global):\n"
            + "        for g in n.names:\n"
            + "            invalidate_name(g, sconsts, slists, invalidated)\n"
            + "    if isinstance(n, ast.Constant) and isinstance(n.value, str):\n"
            + "        all_lits.append(n.value)\n"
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
            + "print(json.dumps({'Imports': sorted(set(imports)), 'Functions': funcs, 'Calls': calls, 'TopLevelStringLists': slists, 'TopLevelStringConstants': sconsts, 'InvalidatedTopLevelNames': sorted(invalidated), 'AllStringLiterals': all_lits}))\n";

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
            return RunPythonAstInspector(fullPath, relativeScriptPath, stdinSource: null);
        }

        /// <summary>
        /// Inspects raw Python source text via Python's <c>ast</c> module over standard input.
        /// </summary>
        public static PythonModuleAstSummary InspectPythonSource(string pythonSource, string logicalName = "<memory>")
        {
            if (pythonSource == null)
                throw new ArgumentNullException(nameof(pythonSource));
            return RunPythonAstInspector("-", logicalName, stdinSource: pythonSource);
        }

        private static PythonModuleAstSummary RunPythonAstInspector(string pathArgument, string label, string stdinSource)
        {
            var pythonExecutable = LocatePythonExecutable();
            var startInfo = new ProcessStartInfo
            {
                FileName = pythonExecutable,
                UseShellExecute = false,
                RedirectStandardInput = stdinSource != null,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("-I");
            startInfo.ArgumentList.Add("-B");
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add(PythonAstInspectorScript);
            startInfo.ArgumentList.Add(pathArgument);

            using (var process = Process.Start(startInfo))
            {
                if (process == null)
                    throw new InvalidOperationException("Failed to start Python process for AST inspection.");

                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                var stderrTask = process.StandardError.ReadToEndAsync();
                if (stdinSource != null)
                {
                    process.StandardInput.Write(stdinSource);
                    process.StandardInput.Close();
                }

                if (!process.WaitForExit(30000))
                {
                    try { process.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python AST inspection timed out for " + label);
                }

                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        "Python AST inspection failed for " + label + " (exit " + process.ExitCode + "): " + stderr);
                }

                return JsonSerializer.Deserialize<PythonModuleAstSummary>(stdout)
                    ?? throw new InvalidOperationException("Python AST inspector returned null payload.");
            }
        }

        internal static string LocatePythonExecutable()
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
