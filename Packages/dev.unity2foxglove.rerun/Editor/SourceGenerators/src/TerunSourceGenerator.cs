// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/SourceGenerators/src
// Purpose: Generates the code that records the values with [Terun].

#nullable disable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.RerunSDK.Editor;

namespace Unity.RerunSDK.SourceGenerators
{
    /// <summary>
    /// Completes every script that uses [Terun].
    /// </summary>
    [Generator]
    public sealed class TerunSourceGenerator : IIncrementalGenerator
    {
        // Fully-qualified metadata names used to match Unity runtime attributes without loading Unity.
        private const string TerunAttributeName = "Unity.RerunSDK.Unity.TerunAttribute";
        private const string MonoBehaviourName = "UnityEngine.MonoBehaviour";
        private const string TransformName = "UnityEngine.Transform";
        private static readonly SymbolDisplayFormat FullTypeNames = new(
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces);

        // A number means the same as the FOXRUN diagnostic with this number in the Foxglove SDK. 023 is not used there.
        private static readonly DiagnosticDescriptor ClassMustBePartial = Error(
            "TERUN001", "Class not partial", "Class '{0}' must be declared partial to use [Terun]");

        private static readonly DiagnosticDescriptor MultiVariableField = Error(
            "TERUN004", "Multi-variable field declaration", "A field with [Terun] must be declared on its own");

        private static readonly DiagnosticDescriptor UnsupportedMemberType = Error(
            "TERUN006", "Unsupported Terun type",
            "Member '{0}' has the type '{1}', but [Terun] records only string, numbers, Transform and GameObject");

        private static readonly DiagnosticDescriptor UnsupportedClass = Error(
            "TERUN007", "Unsupported Terun class", "Class '{0}' uses [Terun], so it must not be generic or inside another class");

        private static readonly DiagnosticDescriptor InvalidEntityPath = Error(
            "TERUN008", "Invalid Terun path", "Entity path '{0}' is invalid: {1}");

        private static readonly DiagnosticDescriptor InvalidHz = Error(
            "TERUN009", "Invalid Terun rate", "Hz of [Terun(\"{0}\")] must be a finite number");

        private static readonly DiagnosticDescriptor UnsupportedMember = Error(
            "TERUN014", "Unsupported Terun member",
            "[Terun] cannot record '{0}'. Use a field or a readable property that is not static and has no parameters.");

        private static readonly DiagnosticDescriptor InvalidAttributeTarget = Error(
            "TERUN023", "Invalid Terun target", "[Terun] works only in a class that inherits UnityEngine.MonoBehaviour");

        private static DiagnosticDescriptor Error(string id, string title, string message)
            => new(id, title, message, "Terun", DiagnosticSeverity.Error, true);

        /// <summary>
        /// Connects the generator with the compiler.
        /// </summary>
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var candidates = context.SyntaxProvider.CreateSyntaxProvider(
                    static (node, _) => IsCandidate(node),
                    static (ctx, _) => Extract(ctx))
                .Where(static result => result != null);

            context.RegisterSourceOutput(
                candidates.Collect(),
                static (spc, results) => Generate(spc, results));
        }

        private static bool IsCandidate(SyntaxNode node)
        {
            if (node is BaseFieldDeclarationSyntax field && field.AttributeLists.Count > 0)
                return true;
            if (node is BasePropertyDeclarationSyntax property && property.AttributeLists.Count > 0)
                return true;
            if (node is ClassDeclarationSyntax cls && cls.AttributeLists.Count > 0)
                return true;
            return false;
        }

        private static CandidateResult Extract(GeneratorSyntaxContext context)
        {
            if (context.Node is BaseFieldDeclarationSyntax field)
                return ExtractField(context, field);
            if (context.Node is BasePropertyDeclarationSyntax property)
                return ExtractProperty(context, property);
            if (context.Node is ClassDeclarationSyntax cls)
                return ExtractClass(context, cls);
            return null;
        }

        private static CandidateResult ExtractField(GeneratorSyntaxContext context, BaseFieldDeclarationSyntax field)
        {
            if (!HasTerunAttribute(context.SemanticModel, field.AttributeLists))
                return null;

            if (field.Parent is not ClassDeclarationSyntax classDecl)
                return DiagnosticOnly(field.GetLocation(), InvalidAttributeTarget);

            var result = CreateResult(context.SemanticModel, classDecl, field.GetLocation());
            if (result.HasBlockingDiagnostics)
                return result;

            if (field.Declaration.Variables.Count != 1)
            {
                result.Diagnostics.Add(Diagnostic.Create(MultiVariableField, field.GetLocation()));
                return result;
            }

            var variable = field.Declaration.Variables[0];
            if (context.SemanticModel.GetDeclaredSymbol(variable) is IFieldSymbol symbol)
                AddMemberEntries(result, symbol, symbol.GetAttributes(), symbol.Type, !symbol.IsStatic, field.GetLocation());
            else
                result.Diagnostics.Add(Diagnostic.Create(UnsupportedMember, field.GetLocation(), variable.Identifier.Text));
            return result;
        }

        private static CandidateResult ExtractProperty(GeneratorSyntaxContext context, BasePropertyDeclarationSyntax property)
        {
            if (!HasTerunAttribute(context.SemanticModel, property.AttributeLists))
                return null;

            if (property.Parent is not ClassDeclarationSyntax classDecl)
                return DiagnosticOnly(property.GetLocation(), InvalidAttributeTarget);

            var result = CreateResult(context.SemanticModel, classDecl, property.GetLocation());
            if (result.HasBlockingDiagnostics)
                return result;

            var symbol = context.SemanticModel.GetDeclaredSymbol(property) as IPropertySymbol;
            if (symbol == null)
                return result;

            // Only such a property can be read as this.Name.
            var isReadable = !symbol.IsStatic && !symbol.IsIndexer && symbol.GetMethod != null && symbol.ExplicitInterfaceImplementations.IsEmpty;
            // [field: Terun] belongs to the hidden field of the property. A script cannot name that field, so the property is read.
            var attributes = symbol.ContainingType.GetMembers().OfType<IFieldSymbol>()
                .Where(field => SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, symbol))
                .SelectMany(field => field.GetAttributes()).Concat(symbol.GetAttributes());
            AddMemberEntries(result, symbol, attributes, symbol.Type, isReadable, property.GetLocation());
            return result;
        }

        private static CandidateResult ExtractClass(GeneratorSyntaxContext context, ClassDeclarationSyntax cls)
        {
            if (!HasTerunAttribute(context.SemanticModel, cls.AttributeLists))
                return null;

            var result = CreateResult(context.SemanticModel, cls, cls.Identifier.GetLocation());
            if (result.HasBlockingDiagnostics)
                return result;

            var classSymbol = context.SemanticModel.GetDeclaredSymbol(cls) as INamedTypeSymbol;
            if (classSymbol == null)
                return result;

            foreach (var attr in classSymbol.GetAttributes())
            {
                if (GetFullName(attr.AttributeClass) == TerunAttributeName)
                    AddEntry(result, attr, TerunSourceEmitter.LogKind.Transform3D,
                        TerunSourceEmitter.MemberKind.ThisTransform, "this", TransformName, cls.Identifier.GetLocation());
            }

            return result;
        }

        private static CandidateResult CreateResult(SemanticModel model, ClassDeclarationSyntax classDecl, Location location)
        {
            var classSymbol = model.GetDeclaredSymbol(classDecl) as INamedTypeSymbol;
            if (classSymbol == null)
                return DiagnosticOnly(location, InvalidAttributeTarget);

            var result = new CandidateResult(
                GetNamespace(classSymbol),
                classSymbol.Name,
                ToAccessibility(classSymbol.DeclaredAccessibility),
                classSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));

            if (!classDecl.Modifiers.Any(SyntaxKind.PartialKeyword))
            {
                result.Diagnostics.Add(Diagnostic.Create(ClassMustBePartial, classDecl.Identifier.GetLocation(), classSymbol.Name));
                result.HasBlockingDiagnostics = true;
            }

            if (!InheritsFrom(classSymbol, MonoBehaviourName))
            {
                result.Diagnostics.Add(Diagnostic.Create(InvalidAttributeTarget, location));
                result.HasBlockingDiagnostics = true;
            }

            if (classSymbol.IsGenericType || classSymbol.ContainingType != null)
            {
                result.Diagnostics.Add(Diagnostic.Create(UnsupportedClass, location, classSymbol.Name));
                result.HasBlockingDiagnostics = true;
            }

            return result;
        }

        private static void AddMemberEntries(
            CandidateResult result,
            ISymbol member,
            IEnumerable<AttributeData> attributes,
            ITypeSymbol type,
            bool isReadable,
            Location location)
        {
            if (!isReadable)
            {
                result.Diagnostics.Add(Diagnostic.Create(UnsupportedMember, location, member.Name));
                return;
            }

            foreach (var attr in attributes)
            {
                if (GetFullName(attr.AttributeClass) != TerunAttributeName)
                    continue;

                var typeName = type.ToDisplayString(FullTypeNames);
                if (TerunSourceEmitter.KindOf(typeName) is { } kind)
                    AddEntry(result, attr, kind, MemberKindFor(member), member.Name, typeName, location);
                else
                    result.Diagnostics.Add(Diagnostic.Create(
                        UnsupportedMemberType, location, member.Name, type.ToDisplayString()));
            }
        }

        private static void AddEntry(
            CandidateResult result,
            AttributeData attr,
            TerunSourceEmitter.LogKind kind,
            TerunSourceEmitter.MemberKind memberKind,
            string memberName,
            string typeName,
            Location location)
        {
            var entityPath = attr.ConstructorArguments.Length > 0
                ? attr.ConstructorArguments[0].Value as string
                : null;
            var hz = GetNamedFloat(attr, "Hz", 10f);
            if (float.IsNaN(hz) || float.IsInfinity(hz))
            {
                result.Diagnostics.Add(Diagnostic.Create(InvalidHz, location, entityPath ?? ""));
                return;
            }

            try
            {
                var entry = new TerunSourceEmitter.LogEntry(
                    kind, memberKind, memberName, typeName, entityPath, hz, GetNamedString(attr, "Level", "INFO"));
                TerunSourceEmitter.ValidateEntry(entry);
                result.Entries.Add(entry);
            }
            catch (Exception ex)
            {
                result.Diagnostics.Add(Diagnostic.Create(
                    InvalidEntityPath, location, entityPath ?? "", ex.Message));
            }
        }

        private static void Generate(SourceProductionContext context, ImmutableArray<CandidateResult> results)
        {
            foreach (var diag in results.SelectMany(r => r.Diagnostics))
                context.ReportDiagnostic(diag);

            var grouped = new Dictionary<string, CandidateResult>();
            foreach (var result in results)
            {
                if (result.HasBlockingDiagnostics || result.Entries.Count == 0)
                    continue;

                if (!grouped.TryGetValue(result.FullTypeName, out var existing))
                {
                    grouped[result.FullTypeName] = result;
                    continue;
                }

                existing.Entries.AddRange(result.Entries);
            }

            foreach (var kv in grouped)
            {
                var result = kv.Value;
                var source = TerunSourceEmitter.EmitClass(
                    result.Namespace,
                    result.ClassName,
                    result.Entries,
                    result.Accessibility);
                context.AddSource(TerunSourceEmitter.FileNameOf(result.FullTypeName), source);
            }
        }

        private static CandidateResult DiagnosticOnly(Location location, DiagnosticDescriptor descriptor)
        {
            var result = new CandidateResult("", "", "public", Guid.NewGuid().ToString("N"));
            result.Diagnostics.Add(Diagnostic.Create(descriptor, location));
            result.HasBlockingDiagnostics = true;
            return result;
        }

        private static bool HasTerunAttribute(SemanticModel model, SyntaxList<AttributeListSyntax> lists)
        {
            foreach (var list in lists)
            foreach (var attr in list.Attributes)
            {
                // The name in the script can be an alias.
                if (GetFullName(model.GetTypeInfo(attr).Type) == TerunAttributeName)
                    return true;
            }
            return false;
        }

        private static TerunSourceEmitter.MemberKind MemberKindFor(ISymbol member)
            => member is IPropertySymbol
                ? TerunSourceEmitter.MemberKind.Property
                : TerunSourceEmitter.MemberKind.Field;

        private static bool InheritsFrom(INamedTypeSymbol type, string fullName)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                if (GetFullName(current) == fullName)
                    return true;
            }
            return false;
        }

        private static string GetFullName(ISymbol symbol)
        {
            if (symbol == null) return "";
            return symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
                .Replace("global::", "");
        }

        private static string GetNamespace(INamedTypeSymbol symbol)
        {
            var ns = symbol.ContainingNamespace;
            return ns == null || ns.IsGlobalNamespace ? "" : ns.ToDisplayString(FullTypeNames);
        }

        private static string ToAccessibility(Accessibility accessibility)
        {
            switch (accessibility)
            {
                case Accessibility.Public: return "public";
                case Accessibility.Internal: return "internal";
                default: return "public";
            }
        }

        private static float GetNamedFloat(AttributeData attr, string name, float fallback)
        {
            foreach (var kv in attr.NamedArguments)
            {
                if (kv.Key == name && kv.Value.Value != null)
                    return Convert.ToSingle(kv.Value.Value);
            }
            return fallback;
        }

        private static string GetNamedString(AttributeData attr, string name, string fallback)
        {
            foreach (var kv in attr.NamedArguments)
            {
                if (kv.Key == name && kv.Value.Value is string value)
                    return value;
            }
            return fallback;
        }

        /// <summary>
        /// Provides Unity Editor support for Candidate Result.
        /// </summary>
        private sealed class CandidateResult
        {
            public CandidateResult(string ns, string className, string accessibility, string fullTypeName)
            {
                Namespace = ns;
                ClassName = className;
                Accessibility = accessibility;
                FullTypeName = fullTypeName;
            }

            public string Namespace { get; }
            public string ClassName { get; }
            public string Accessibility { get; }
            public string FullTypeName { get; }
            public bool HasBlockingDiagnostics { get; set; }
            public List<TerunSourceEmitter.LogEntry> Entries { get; } = new();
            public List<Diagnostic> Diagnostics { get; } = new();
        }
    }
}
