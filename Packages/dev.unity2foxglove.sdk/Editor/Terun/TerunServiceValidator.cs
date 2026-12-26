// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Terun
// Purpose: Validates and groups TerunService methods for build-time generation.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Terun;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity.FoxgloveSDK.Editor
{
    public static partial class TerunCodeGenerator
    {
        private static readonly PropertyInfo IsByRefLikeProperty =
            typeof(Type).GetProperty("IsByRefLike", BindingFlags.Instance | BindingFlags.Public);

        private static TerunServiceScanResult ScanTerunServiceMethods(bool ignoreReflectionTypeLoadExceptions)
        {
            var entries = new List<TerunServiceScanEntry>();

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    foreach (var type in LoadedTerunComponentTypes(asm))
                    {

                        var methods = ScanServiceType(type);
                        if (methods.Count == 0) continue;

                        if (!TryValidatePhysicalHostIdentity(
                                type,
                                ignoreReflectionTypeLoadExceptions))
                            continue;

                        var ns = type.Namespace ?? "";
                        var key = (ns, type.Name);
                        var owner = string.IsNullOrEmpty(ns) ? type.Name : ns + "." + type.Name;

                        foreach (var method in methods)
                            entries.Add(new TerunServiceScanEntry(key, owner, method));
                    }
                }
                catch (ReflectionTypeLoadException ex)
                {
                    if (!ignoreReflectionTypeLoadExceptions)
                        throw;
                    WarnSkippedAssembly(asm, ex);
                }
            }

            return BuildTerunServiceScanResult(entries);
        }

        private static TerunServiceScanResult BuildTerunServiceScanResult(List<TerunServiceScanEntry> entries)
        {
            var duplicateNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in entries.GroupBy(entry => entry.Method.ServiceName, StringComparer.Ordinal))
            {
                if (group.Count() <= 1)
                    continue;

                duplicateNames.Add(group.Key);
                var owners = string.Join(", ", group.Select(entry => entry.Owner).Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal).ToArray());
                Debug.LogError("[TerunCodeGenerator] TERUNSERVICE005: duplicate service name '" + group.Key + "' on " + owners + "; skipping duplicate generated service wrappers.");
            }

            var byClass = new Dictionary<(string Ns, string ClassName), List<TerunServiceSourceEmitter.ServiceMethod>>();
            foreach (var entry in entries
                         .Where(entry => !duplicateNames.Contains(entry.Method.ServiceName))
                         .OrderBy(entry => entry.Method.ServiceName, StringComparer.Ordinal))
            {
                if (!byClass.TryGetValue(entry.Key, out var list))
                    byClass[entry.Key] = list = new List<TerunServiceSourceEmitter.ServiceMethod>();
                list.Add(entry.Method);
            }

            return new TerunServiceScanResult(byClass);
        }

        private static List<TerunServiceSourceEmitter.ServiceMethod> ScanServiceType(Type type)
        {
            var result = new List<TerunServiceSourceEmitter.ServiceMethod>();
            if (type.IsAbstract)
                return result;
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
            var ns = type.Namespace ?? "";
            var className = type.Name;

            foreach (var method in type.GetMethods(flags))
            {
                if (method.IsSpecialName)
                    continue;

                var attrs = method.GetCustomAttributes<TerunServiceAttribute>();
                foreach (var attr in attrs)
                {
                    var target = (string.IsNullOrEmpty(ns) ? className : ns + "." + className) + "." + method.Name;
                    ValidateServiceMethod(target, method, attr, seenNames);

                    var parameters = method.GetParameters();
                    var hasRequest = parameters.Length == 1;
                    var requestType = hasRequest ? parameters[0].ParameterType : null;
                    var responseType = method.ReturnType;
                    var hasResponse = responseType != typeof(void);
                    var serviceType = string.IsNullOrWhiteSpace(attr.Type)
                        ? target
                        : attr.Type;
                    var requestSchemaName = string.IsNullOrWhiteSpace(attr.RequestSchemaName)
                        ? (hasRequest ? SchemaNameFromType(requestType) : serviceType + ".Request")
                        : attr.RequestSchemaName;
                    var responseSchemaName = string.IsNullOrWhiteSpace(attr.ResponseSchemaName)
                        ? (hasResponse ? SchemaNameFromType(responseType) : serviceType + ".Response")
                        : attr.ResponseSchemaName;
                    var requestSchema = TerunServiceSchemaEmitter.Emit(TerunServiceSchemaReflectionBuilder.Build(requestType, TerunServiceDtoRules.RequestSide));
                    var responseSchema = TerunServiceSchemaEmitter.Emit(TerunServiceSchemaReflectionBuilder.Build(hasResponse ? responseType : null, TerunServiceDtoRules.ResponseSide));

                    if (string.IsNullOrWhiteSpace(attr.Type)
                        || string.IsNullOrWhiteSpace(attr.RequestSchemaName)
                        || string.IsNullOrWhiteSpace(attr.ResponseSchemaName))
                        Debug.LogWarning("[TerunCodeGenerator] TERUNSERVICE006: " + target + ": missing service type or schema metadata; generated defaults will be used.");

                    result.Add(new TerunServiceSourceEmitter.ServiceMethod(
                        method.Name,
                        attr.Name,
                        serviceType,
                        attr.Description,
                        requestSchemaName,
                        responseSchemaName,
                        requestSchema,
                        responseSchema,
                        hasRequest ? TerunEmissionTypeNameFormatter.FromReflectionType(requestType) : string.Empty,
                        hasResponse ? TerunEmissionTypeNameFormatter.FromReflectionType(responseType) : string.Empty,
                        hasRequest,
                        hasResponse));
                }
            }

            return result;
        }

        private static void ValidateServiceMethod(
            string target,
            MethodInfo method,
            TerunServiceAttribute attr,
            HashSet<string> seenNames)
        {
            if (attr == null || string.IsNullOrWhiteSpace(attr.Name) || !attr.Name.StartsWith("/", StringComparison.Ordinal))
                throw new InvalidOperationException("TERUNSERVICE001: " + target + ": service name must be an absolute Foxglove service path.");

            if (!seenNames.Add(attr.Name))
                throw new InvalidOperationException("TERUNSERVICE005: " + target + ": duplicate service name '" + attr.Name + "' within source.");

            var parameters = method.GetParameters();
            if (method.IsStatic
                || method.IsGenericMethod
                || method.GetCustomAttribute<AsyncStateMachineAttribute>() != null
                || parameters.Length > 1
                || parameters.Any(parameter => parameter.ParameterType.IsByRef || parameter.IsOut || parameter.IsDefined(typeof(ParamArrayAttribute), false))
                || IsUnsupportedServiceType(method.ReturnType)
                || parameters.Any(parameter => IsUnsupportedServiceType(parameter.ParameterType)))
                throw new InvalidOperationException("TERUNSERVICE002: " + target + ": service methods must be non-static, synchronous, non-generic, and accept zero or one serializable DTO parameter.");

            if (parameters.Length == 1)
                ValidateServiceDtoType(target, attr.Name, parameters[0].ParameterType, TerunServiceDtoRules.RequestSide, "Request");

            if (method.ReturnType != typeof(void))
                ValidateServiceDtoType(target, attr.Name, method.ReturnType, TerunServiceDtoRules.ResponseSide, "Response");
        }

        private static bool IsUnsupportedServiceType(Type type)
        {
            if (type == null || type == typeof(void))
                return false;

            if (type.IsPointer || type.IsByRef || type.IsGenericParameter)
                return true;

            if (type.FullName == "System.Threading.Tasks.Task"
                || (type.FullName != null && type.FullName.StartsWith("System.Threading.Tasks.Task`", StringComparison.Ordinal)))
                return true;

            if (type.IsGenericType && type.GetGenericArguments().Any(argument => argument.IsGenericParameter))
                return true;

            return IsByRefLike(type);
        }

        private static string SchemaNameFromType(Type type)
            => type == null
                ? string.Empty
                : (type.FullName ?? type.Name).Replace('+', '.');

        private static bool IsByRefLike(Type type)
        {
            return IsByRefLikeProperty != null
                   && IsByRefLikeProperty.PropertyType == typeof(bool)
                   && type != null
                   && (bool)IsByRefLikeProperty.GetValue(type);
        }

        private static void ValidateServiceDtoType(string target, string serviceName, Type type, string side, string rootPath)
        {
            var dtoSide = side == TerunServiceDtoRules.RequestSide ? TerunServiceDtoSide.Request : TerunServiceDtoSide.Response;
            foreach (var diagnostic in TerunServiceDtoReflectionValidator.Validate(type, dtoSide, serviceName))
            {
                var message = diagnostic.Id + ": " + target + ": " + diagnostic.FormatTarget(serviceName);
                if (diagnostic.IsWarning)
                    Debug.LogWarning("[TerunCodeGenerator] " + message);
                else
                    throw new InvalidOperationException(message);
            }
        }

        private sealed class TerunServiceScanResult
        {
            public readonly Dictionary<(string Ns, string ClassName), List<TerunServiceSourceEmitter.ServiceMethod>> ByClass;

            public TerunServiceScanResult(Dictionary<(string Ns, string ClassName), List<TerunServiceSourceEmitter.ServiceMethod>> byClass)
            {
                ByClass = byClass;
            }
        }

        private sealed class TerunServiceScanEntry
        {
            public readonly (string Ns, string ClassName) Key;
            public readonly string Owner;
            public readonly TerunServiceSourceEmitter.ServiceMethod Method;

            public TerunServiceScanEntry((string Ns, string ClassName) key, string owner, TerunServiceSourceEmitter.ServiceMethod method)
            {
                Key = key;
                Owner = owner ?? string.Empty;
                Method = method;
            }
        }
    }
}
