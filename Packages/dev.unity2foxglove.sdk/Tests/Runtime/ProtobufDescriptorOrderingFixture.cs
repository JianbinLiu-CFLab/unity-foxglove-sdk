// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Temporary descriptor-ordering fixture shared with Phase163_13Validation until W4c-3 retires it.

using System;
using System.Collections.Generic;
using Foxglove.Schemas;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Unity.FoxgloveSDK.Schemas;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>Independent descriptor-ordering fixture retained for Phase163_13Validation until W4c-3.</summary>
    public static class ProtobufDescriptorOrderingFixture
    {
        public static bool TryValidate(
            out int checkedSubsets,
            out int checkedDependencies,
            out int orderingFailures)
        {
            checkedSubsets = 0;
            checkedDependencies = 0;
            orderingFailures = 0;

            var registry = ProtobufSchemaRegistryLoader.FromDefault(new DefaultSchemaRegistry());
            foreach (var schemaName in registry.SchemaNames)
            {
                var bytes = registry.GetFileDescriptorSet(schemaName);
                if (bytes == null || bytes.Length == 0)
                    continue;

                TryValidateDescriptorSet(
                    bytes,
                    out var subsetDependencies,
                    out var subsetFailures);
                checkedDependencies += subsetDependencies;
                orderingFailures += subsetFailures;
                checkedSubsets++;
            }

            return checkedSubsets >= 40
                   && checkedDependencies > 0
                   && orderingFailures == 0;
        }

        /// <summary>Validates one descriptor set independently of the registry.</summary>
        public static bool TryValidateDescriptorSet(
            byte[] bytes,
            out int checkedDependencies,
            out int orderingFailures)
        {
            checkedDependencies = 0;
            orderingFailures = 0;
            if (bytes == null || bytes.Length == 0)
            {
                orderingFailures = 1;
                return false;
            }

            FileDescriptorSet subset;
            try
            {
                subset = FileDescriptorSet.Parser.ParseFrom(bytes);
            }
            catch (InvalidProtocolBufferException)
            {
                orderingFailures = 1;
                return false;
            }

            var positions = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var index = 0; index < subset.File.Count; index++)
            {
                var name = subset.File[index].Name;
                if (string.IsNullOrEmpty(name) || !positions.TryAdd(name, index))
                {
                    orderingFailures = 1;
                    return false;
                }
            }

            foreach (var file in subset.File)
            {
                foreach (var dependency in file.Dependency)
                {
                    if (!positions.TryGetValue(dependency, out var dependencyIndex))
                        continue;

                    checkedDependencies++;
                    if (dependencyIndex >= positions[file.Name])
                        orderingFailures++;
                }
            }

            return orderingFailures == 0;
        }
    }
}
