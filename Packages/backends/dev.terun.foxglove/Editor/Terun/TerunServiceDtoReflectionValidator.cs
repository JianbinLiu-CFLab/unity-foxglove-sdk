// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Terun
// Purpose: Structured reflection-side TerunService DTO validation for Player fallback generation.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;

namespace Unity.FoxgloveSDK.Editor
{
    public static class TerunServiceDtoReflectionValidator
    {
        private static readonly PropertyInfo IsByRefLikeProperty =
            typeof(Type).GetProperty("IsByRefLike", BindingFlags.Instance | BindingFlags.Public);

        public static IReadOnlyList<TerunServiceDtoDiagnostic> Validate(Type rootType, TerunServiceDtoSide side, string serviceName)
        {
            var diagnostics = new List<TerunServiceDtoDiagnostic>();
            var stack = new HashSet<string>(StringComparer.Ordinal);
            var validatedTypes = new HashSet<string>(StringComparer.Ordinal);
            var rootPath = side == TerunServiceDtoSide.Request ? "Request" : "Response";
            ValidateType(
                rootType,
                side.ToRuleSide(),
                rootPath,
                rootType,
                diagnostics,
                stack,
                validatedTypes,
                0);
            AttachServiceName(diagnostics, serviceName);
            return diagnostics;
        }

        private static void ValidateType(
            Type type,
            string side,
            string path,
            Type rootType,
            List<TerunServiceDtoDiagnostic> diagnostics,
            HashSet<string> stack,
            HashSet<string> validatedTypes,
            int depth)
        {
            if (type == null || type == typeof(void))
                return;

            type = Nullable.GetUnderlyingType(type) ?? type;
            var typeName = DiagnosticTypeName(type);
            var rootName = DiagnosticTypeName(rootType);

            if (depth > TerunServiceDtoRules.MaxDepth)
            {
                AddDtoDiagnostic(TerunServiceDtoRules.DepthDiagnosticId, true, side, rootName, path, typeName, "DTO graph exceeds the supported traversal depth.", diagnostics);
                return;
            }

            if (type.IsPointer || type.IsByRef || type.IsGenericParameter)
            {
                AddUnsupportedDtoDiagnostic(side, rootName, path, typeName, "Pointer and open generic DTO members cannot be serialized safely.", diagnostics);
                return;
            }

            if (type.IsArray)
            {
                if (type.GetArrayRank() != 1)
                {
                    AddUnsupportedDtoDiagnostic(side, rootName, path, typeName, "Only single-dimensional arrays are supported.", diagnostics);
                    return;
                }

                ValidateType(type.GetElementType(), side, path, rootType, diagnostics, stack, validatedTypes, depth + 1);
                return;
            }

            if (IsScalarDtoType(type) || type.IsEnum)
                return;

            var fullName = FullTypeName(type);
            var stackKey = fullName;
            if (validatedTypes.Contains(stackKey))
                return;

            if (TerunServiceDtoTypeNames.IsTaskLike(fullName)
                || TerunServiceDtoTypeNames.IsUnsafeRuntimeHandle(fullName)
                || TerunServiceDtoTypeNames.IsFunctionPointerLike(fullName)
                || typeof(Delegate).IsAssignableFrom(type)
                || IsUnityObjectLike(type)
                || type == typeof(object)
                || IsByRefLike(type))
            {
                AddUnsupportedDtoDiagnostic(side, rootName, path, typeName, "DTO member type is not JSON DTO serializable.", diagnostics);
                return;
            }

            if (TryGetDictionaryValueType(type, out var keyType, out var valueType))
            {
                if (keyType != typeof(string))
                {
                    AddUnsupportedDtoDiagnostic(side, rootName, path, typeName, "Dictionary DTO members must use string keys.", diagnostics);
                    return;
                }

                ValidateType(valueType, side, path, rootType, diagnostics, stack, validatedTypes, depth + 1);
                return;
            }

            if (TryGetListElementType(type, side, out var elementType))
            {
                ValidateType(elementType, side, path, rootType, diagnostics, stack, validatedTypes, depth + 1);
                return;
            }

            if (type.IsInterface)
            {
                AddUnsupportedDtoDiagnostic(side, rootName, path, typeName, "Interface DTO members are unsupported unless they are a known collection contract.", diagnostics);
                return;
            }

            if (!stack.Add(stackKey))
            {
                AddDtoDiagnostic(TerunServiceDtoRules.CycleDiagnosticId, false, side, rootName, path, typeName, "DTO graph contains a recursive reference.", diagnostics);
                return;
            }

            var errorCountBeforeMembers = CountErrors(diagnostics);
            foreach (var member in TerunServiceDtoReflectionMembers.SerializableMembers(type))
            {
                if (member is FieldInfo field)
                {
                    if (field.IsStatic || field.IsLiteral)
                        continue;
                    if (TerunServiceDtoReflectionMembers.IsIgnored(field))
                    {
                        AddDtoWarning(side, rootName, path + "." + field.Name, DiagnosticTypeName(field.FieldType), "Member is ignored by serialization attributes.", diagnostics);
                        continue;
                    }
                    if (field.IsInitOnly)
                    {
                        if (string.Equals(
                                side,
                                TerunServiceDtoRules.ResponseSide,
                                StringComparison.Ordinal))
                        {
                            ValidateType(field.FieldType, side, path + "." + field.Name, rootType, diagnostics, stack, validatedTypes, depth + 1);
                            continue;
                        }

                        AddDtoWarning(side, rootName, path + "." + field.Name, DiagnosticTypeName(field.FieldType), "Readonly fields may serialize but may not round-trip from request JSON.", diagnostics);
                        continue;
                    }
                    ValidateType(field.FieldType, side, path + "." + field.Name, rootType, diagnostics, stack, validatedTypes, depth + 1);
                }
                else if (member is PropertyInfo property)
                {
                    if (property.GetIndexParameters().Length != 0 || property.GetMethod == null)
                        continue;
                    if (TerunServiceDtoReflectionMembers.IsIgnored(property))
                    {
                        AddDtoWarning(side, rootName, path + "." + property.Name, DiagnosticTypeName(property.PropertyType), "Member is ignored by serialization attributes.", diagnostics);
                        continue;
                    }
                    if (property.SetMethod == null)
                    {
                        if (string.Equals(
                                side,
                                TerunServiceDtoRules.ResponseSide,
                                StringComparison.Ordinal))
                        {
                            ValidateType(property.PropertyType, side, path + "." + property.Name, rootType, diagnostics, stack, validatedTypes, depth + 1);
                            continue;
                        }

                        if (TryGetListElementType(property.PropertyType, side, out var getOnlyElementType)
                            && IsMutableCollectionContract(property.PropertyType))
                        {
                            ValidateType(getOnlyElementType, side, path + "." + property.Name, rootType, diagnostics, stack, validatedTypes, depth + 1);
                            continue;
                        }

                        AddDtoWarning(side, rootName, path + "." + property.Name, DiagnosticTypeName(property.PropertyType), "Get-only properties are not populated during request deserialization.", diagnostics);
                        continue;
                    }
                    ValidateType(property.PropertyType, side, path + "." + property.Name, rootType, diagnostics, stack, validatedTypes, depth + 1);
                }
            }

            stack.Remove(stackKey);
            if (CountErrors(diagnostics) == errorCountBeforeMembers)
                validatedTypes.Add(stackKey);
        }

        private static bool IsScalarDtoType(Type type)
            => TerunServiceDtoTypeNames.IsScalar(FullTypeName(type));

        private static bool TryGetListElementType(Type type, string side, out Type elementType)
        {
            elementType = null;
            if (!type.IsGenericType)
                return false;

            var contract = GenericContractName(type.GetGenericTypeDefinition());
            if (!TerunServiceDtoTypeNames.IsListContract(contract, side))
                return false;

            elementType = type.GetGenericArguments()[0];
            return true;
        }

        private static bool TryGetDictionaryValueType(Type type, out Type keyType, out Type valueType)
        {
            keyType = null;
            valueType = null;
            if (!type.IsGenericType)
                return false;

            var contract = GenericDictionaryContractName(type.GetGenericTypeDefinition());
            if (!TerunServiceDtoTypeNames.IsDictionaryContract(contract))
                return false;

            var arguments = type.GetGenericArguments();
            keyType = arguments[0];
            valueType = arguments[1];
            return true;
        }

        private static bool IsMutableCollectionContract(Type type)
            => type.IsGenericType
               && TerunServiceDtoTypeNames.IsMutableCollectionContract(GenericContractName(type.GetGenericTypeDefinition()));

        private static string GenericContractName(Type definition)
        {
            if (definition == typeof(List<>)) return "System.Collections.Generic.List<T>";
            if (definition == typeof(IList<>)) return "System.Collections.Generic.IList<T>";
            if (definition == typeof(IReadOnlyList<>)) return "System.Collections.Generic.IReadOnlyList<T>";
            if (definition == typeof(HashSet<>)) return "System.Collections.Generic.HashSet<T>";
            if (definition == typeof(ICollection<>)) return "System.Collections.Generic.ICollection<T>";
            if (definition == typeof(IReadOnlyCollection<>)) return "System.Collections.Generic.IReadOnlyCollection<T>";
            if (definition == typeof(Queue<>)) return "System.Collections.Generic.Queue<T>";
            if (definition == typeof(Stack<>)) return "System.Collections.Generic.Stack<T>";
            if (definition == typeof(Collection<>)) return "System.Collections.ObjectModel.Collection<T>";
            return FullTypeName(definition);
        }

        private static string GenericDictionaryContractName(Type definition)
        {
            if (definition == typeof(Dictionary<,>)) return "System.Collections.Generic.Dictionary<TKey, TValue>";
            if (definition == typeof(IDictionary<,>)) return "System.Collections.Generic.IDictionary<TKey, TValue>";
            if (definition == typeof(IReadOnlyDictionary<,>)) return "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>";
            if (definition == typeof(SortedDictionary<,>)) return "System.Collections.Generic.SortedDictionary<TKey, TValue>";
            return FullTypeName(definition);
        }

        private static bool IsByRefLike(Type type)
            => IsByRefLikeProperty != null
               && IsByRefLikeProperty.PropertyType == typeof(bool)
               && type != null
               && (bool)IsByRefLikeProperty.GetValue(type);

        private static bool IsUnityObjectLike(Type type)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                if (FullTypeName(current) == "UnityEngine.Object")
                    return true;
            }

            return false;
        }

        private static string FullTypeName(Type type)
            => TerunServiceDtoTypeNames.Normalize(type == null ? string.Empty : (type.FullName ?? type.Name));

        private static string DiagnosticTypeName(Type type)
        {
            if (type == null)
                return string.Empty;
            if (type == typeof(object))
                return "object";
            if (type.IsPrimitive || type == typeof(string) || type == typeof(decimal))
                return type.Name;
            return FullTypeName(type);
        }

        private static void AddUnsupportedDtoDiagnostic(
            string side,
            string rootType,
            string path,
            string offendingType,
            string reason,
            List<TerunServiceDtoDiagnostic> diagnostics)
            => AddDtoDiagnostic(TerunServiceDtoRules.UnsupportedDiagnosticId(side), false, side, rootType, path, offendingType, reason, diagnostics);

        private static void AddDtoWarning(
            string side,
            string rootType,
            string path,
            string offendingType,
            string reason,
            List<TerunServiceDtoDiagnostic> diagnostics)
            => AddDtoDiagnostic(TerunServiceDtoRules.WarningDiagnosticId, true, side, rootType, path, offendingType, reason, diagnostics);

        private static void AddDtoDiagnostic(
            string id,
            bool isWarning,
            string side,
            string rootType,
            string path,
            string offendingType,
            string reason,
            List<TerunServiceDtoDiagnostic> diagnostics)
            => diagnostics.Add(new TerunServiceDtoDiagnostic(id, isWarning, side, rootType, path, offendingType, reason));

        private static int CountErrors(List<TerunServiceDtoDiagnostic> diagnostics)
        {
            var count = 0;
            for (var i = 0; i < diagnostics.Count; i++)
            {
                if (!diagnostics[i].IsWarning)
                    count++;
            }

            return count;
        }

        private static void AttachServiceName(List<TerunServiceDtoDiagnostic> diagnostics, string serviceName)
        {
            if (diagnostics.Count == 0 || string.IsNullOrEmpty(serviceName))
                return;

            for (var i = 0; i < diagnostics.Count; i++)
            {
                var diagnostic = diagnostics[i];
                diagnostics[i] = new TerunServiceDtoDiagnostic(
                    diagnostic.Id,
                    diagnostic.IsWarning,
                    diagnostic.Side,
                    diagnostic.RootType,
                    diagnostic.Path,
                    diagnostic.OffendingType,
                    diagnostic.Reason,
                    serviceName);
            }
        }
    }
}
