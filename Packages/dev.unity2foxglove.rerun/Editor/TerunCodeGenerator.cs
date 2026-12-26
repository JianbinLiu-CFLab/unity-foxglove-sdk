// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Writes the generated part of scripts with [Terun] into the project, for Player builds.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.RerunSDK.Unity;
using UnityEditor.Compilation;
using UnityEngine;
using Assembly = System.Reflection.Assembly;

namespace Unity.RerunSDK.Editor
{
    /// <summary>
    /// Writes the generated part of all scripts with [Terun] into the project. Player builds use these files.
    /// </summary>
    public static class TerunCodeGenerator
    {
        private const string OutputDir = "Assets/Scripts/Generated/Terun";
        private const string GeneratedAssembly = "Assembly-CSharp";
        /// <summary>
        /// Handles the GenerateSourceFiles workflow for this component.
        /// </summary>
        public static List<string> GenerateSourceFiles()
        {
            var byType = CollectTerunTypes();
            return GenerateSourceFiles(byType, out _);
        }
        /// <summary>
        /// Handles the GenerateSourceFiles workflow for this component.
        /// </summary>
        public static List<string> GenerateSourceFiles(
            Dictionary<Type, List<TerunSourceEmitter.LogEntry>> byType,
            out bool wroteAnyFiles)
        {
            wroteAnyFiles = DeleteFilesOfOldVersions(Application.dataPath);
            var generatedFiles = new List<string>();
            var absoluteOutputDir = Path.Combine(Application.dataPath, "Scripts/Generated/Terun");

            if (byType.Count == 0)
            {
                wroteAnyFiles |= DeleteStaleGeneratedFiles(absoluteOutputDir, generatedFiles);
                return generatedFiles;
            }

            Directory.CreateDirectory(absoluteOutputDir);
            foreach (var kv in byType)
            {
                var source = TerunSourceEmitter.EmitClass(
                    kv.Key.Namespace ?? "",
                    kv.Key.Name,
                    kv.Value,
                    GetAccessibility(kv.Key),
                    wrapForPlayerFallback: true);
                var fileName = TerunSourceEmitter.FileNameOf(kv.Key.FullName) + "_Terun.g.cs";
                var absolutePath = Path.Combine(absoluteOutputDir, fileName);

                if (!File.Exists(absolutePath) || File.ReadAllText(absolutePath) != source)
                {
                    File.WriteAllText(absolutePath, source, System.Text.Encoding.UTF8);
                    wroteAnyFiles = true;
                }

                generatedFiles.Add(absolutePath);
            }

            wroteAnyFiles |= DeleteStaleGeneratedFiles(absoluteOutputDir, generatedFiles);
            return generatedFiles;
        }

        /// <summary>
        /// Finds the scripts with [Terun] that a Player has. Scripts for the Editor and for tests do not count.
        /// </summary>
        public static Dictionary<Type, List<TerunSourceEmitter.LogEntry>> CollectTerunTypes()
        {
            var playerAssemblies = CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                .Select(assembly => assembly.name).ToHashSet();
            return CollectTerunTypes(AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => playerAssemblies.Contains(assembly.GetName().Name)).SelectMany(TypesOf));
        }

        internal static Dictionary<Type, List<TerunSourceEmitter.LogEntry>> CollectTerunTypes(IEnumerable<Type> types)
        {
            var result = new Dictionary<Type, List<TerunSourceEmitter.LogEntry>>();
            foreach (var type in types.Where(type => type.IsClass && typeof(MonoBehaviour).IsAssignableFrom(type)))
            {
                var entries = ScanType(type);
                if (entries.Count == 0)
                    continue;
                var assembly = type.Assembly.GetName().Name;
                if (assembly != GeneratedAssembly)
                    throw new InvalidOperationException(
                        $"'{type}' uses [Terun], but it belongs to the assembly '{assembly}'. The code for Player builds is part of " +
                        $"{GeneratedAssembly}. Move the script to a folder without an assembly definition (.asmdef), for example Assets/Scripts.");
                result[type] = entries;
            }

            return result;
        }

        private static IEnumerable<Type> TypesOf(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                return ex.Types.Where(type => type != null);
            }
        }
        /// <summary>
        /// Handles the EmitLinkXml workflow for this component.
        /// </summary>
        public static string EmitLinkXml(IEnumerable<Type> types)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            sb.AppendLine("<!-- Generated by TerunBuildPreprocess; do not edit by hand. -->");
            sb.AppendLine("<linker>");
            var seen = new HashSet<string>();
            foreach (var type in types.OrderBy(t => t.Assembly.GetName().Name).ThenBy(t => t.FullName))
            {
                var assemblyName = type.Assembly.GetName().Name;
                var fullName = type.FullName ?? type.Name;
                if (!seen.Add(assemblyName + ":" + fullName))
                    continue;
                sb.AppendLine($"  <assembly fullname=\"{EscapeXml(assemblyName)}\">");
                sb.AppendLine($"    <type fullname=\"{EscapeXml(fullName)}\" preserve=\"all\" />");
                sb.AppendLine("  </assembly>");
            }
            sb.AppendLine("</linker>");
            return sb.ToString();
        }

        public static string OutputDirectory => OutputDir;

        private static List<TerunSourceEmitter.LogEntry> ScanType(Type type)
        {
            var entries = new List<TerunSourceEmitter.LogEntry>();
            AddEntry(entries, type, TerunSourceEmitter.MemberKind.ThisTransform, "this", typeof(Transform));

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public |
                                       BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (var field in type.GetFields(flags))
                AddEntry(entries, field, TerunSourceEmitter.MemberKind.Field, field.Name, field.FieldType);
            foreach (var property in type.GetProperties(flags))
                if (property.GetMethod != null)
                    AddEntry(entries, property, TerunSourceEmitter.MemberKind.Property, property.Name, property.PropertyType);

            return entries;
        }

        private static void AddEntry(
            List<TerunSourceEmitter.LogEntry> entries,
            MemberInfo member,
            TerunSourceEmitter.MemberKind memberKind,
            string name,
            Type type)
        {
            var terun = member.GetCustomAttribute<TerunAttribute>(inherit: false);
            if (terun == null)
                return;

            var kind = TerunSourceEmitter.KindOf(type.FullName) ?? throw new InvalidOperationException(
                $"[Terun] does not support the type {type} of '{member.DeclaringType}.{name}'.");
            entries.Add(new TerunSourceEmitter.LogEntry(
                kind, memberKind, name, type.FullName, terun.EntityPath, terun.Hz, terun.Level));
        }

        /// <summary>
        /// Deletes what versions before [Terun] generated. These files would stop the Player build.
        /// </summary>
        /// <returns>Whether there was such a file.</returns>
        internal static bool DeleteFilesOfOldVersions(string assetsFolder)
        {
            var folder = Path.Combine(assetsFolder, "Scripts/Generated/RerunLog");
            var files = Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*_RerunLog.g.cs").ToList()
                : new List<string>();
            files.Add(Path.Combine(assetsFolder, "RerunLog_link.xml"));
            files.RemoveAll(file => !File.Exists(file));
            foreach (var file in files)
            {
                File.Delete(file);
                File.Delete(file + ".meta");
            }

            if (files.Count > 0 && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
                File.Delete(folder + ".meta");
            }

            return files.Count > 0;
        }

        private static bool DeleteStaleGeneratedFiles(string absoluteOutputDir, IReadOnlyCollection<string> generatedFiles)
        {
            if (!Directory.Exists(absoluteOutputDir))
                return false;

            var deletedAny = false;
            var keep = new HashSet<string>(generatedFiles, StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.GetFiles(absoluteOutputDir, "*_Terun.g.cs"))
            {
                if (keep.Contains(path))
                    continue;
                File.Delete(path);
                deletedAny = true;
                var meta = path + ".meta";
                if (File.Exists(meta))
                {
                    File.Delete(meta);
                    deletedAny = true;
                }
            }

            return deletedAny;
        }

        private static string GetAccessibility(Type type)
            => type.IsPublic || type.IsNestedPublic ? "public" : "internal";

        private static string EscapeXml(string value)
            => value.Replace("&", "&amp;").Replace("\"", "&quot;")
                .Replace("<", "&lt;").Replace(">", "&gt;");
    }
}
