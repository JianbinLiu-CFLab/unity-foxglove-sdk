// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunServiceSchema
// Purpose: Small schema model for generated TerunService request/response previews.

using System;
using System.Collections.Generic;

namespace Unity.FoxgloveSDK.Editor
{
    public sealed class TerunServiceSchemaModel
    {
        private TerunServiceSchemaModel(
            string jsonType,
            IReadOnlyList<TerunServiceSchemaProperty> properties,
            TerunServiceSchemaModel element,
            TerunServiceSchemaModel additionalProperties)
        {
            JsonType = jsonType ?? "object";
            Properties = properties ?? Array.Empty<TerunServiceSchemaProperty>();
            Element = element;
            AdditionalProperties = additionalProperties;
        }

        public string JsonType { get; }
        public IReadOnlyList<TerunServiceSchemaProperty> Properties { get; }
        public TerunServiceSchemaModel Element { get; }
        public TerunServiceSchemaModel AdditionalProperties { get; }

        public static TerunServiceSchemaModel Scalar(string jsonType)
        {
            if (string.IsNullOrWhiteSpace(jsonType))
                throw new ArgumentException("TerunServiceSchemaModel.JsonType must be non-empty.", nameof(jsonType));

            return new TerunServiceSchemaModel(jsonType, Array.Empty<TerunServiceSchemaProperty>(), null, null);
        }

        public static TerunServiceSchemaModel Object(IReadOnlyList<TerunServiceSchemaProperty> properties)
            => new TerunServiceSchemaModel("object", properties, null, null);

        public static TerunServiceSchemaModel ArrayOf(TerunServiceSchemaModel element)
            => new TerunServiceSchemaModel("array", Array.Empty<TerunServiceSchemaProperty>(), element, null);

        public static TerunServiceSchemaModel Dictionary(TerunServiceSchemaModel value)
            => new TerunServiceSchemaModel("object", Array.Empty<TerunServiceSchemaProperty>(), null, value);
    }

    public sealed class TerunServiceSchemaProperty
    {
        public TerunServiceSchemaProperty(string name, TerunServiceSchemaModel schema)
        {
            Name = name ?? string.Empty;
            Schema = schema ?? TerunServiceSchemaModel.Object(Array.Empty<TerunServiceSchemaProperty>());
        }

        public string Name { get; }
        public TerunServiceSchemaModel Schema { get; }
    }
}
