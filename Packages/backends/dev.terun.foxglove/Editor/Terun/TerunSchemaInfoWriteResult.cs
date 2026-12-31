// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Terun
// Purpose: Extracted from TerunSchemaInfoWriter.cs (TerunSchemaInfoWriteResult, TerunSchemaInfoVerification).

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Editor
{
    public sealed class TerunSchemaInfoWriteResult
    {
        public TerunSchemaInfoVerification Verification { get; }
        public bool SourceChanged { get; }
        public bool MetaChanged { get; }
        public bool AnyChanged => SourceChanged || MetaChanged;

        public TerunSchemaInfoWriteResult(
            TerunSchemaInfoVerification verification,
            bool sourceChanged,
            bool metaChanged)
        {
            Verification = verification ?? throw new ArgumentNullException(nameof(verification));
            SourceChanged = sourceChanged;
            MetaChanged = metaChanged;
        }
    }

    public sealed class TerunSchemaInfoVerification
    {
        private readonly List<string> _errors = new List<string>();

        public string ExpectedGlobalManifestHash { get; }
        public string ActualGlobalManifestHash { get; }
        public string ExpectedTerunManifestHash { get; }
        public string ActualTerunManifestHash { get; }
        public int ExpectedTypeCount { get; }
        public int ActualTypeCount { get; }
        public int ExpectedContractCount { get; }
        public int ActualContractCount { get; }
        public int ExpectedFieldCount { get; }
        public int ActualFieldCount { get; }
        public IReadOnlyList<string> Errors => _errors.AsReadOnly();
        public bool IsValid => _errors.Count == 0;

        public TerunSchemaInfoVerification(
            string expectedGlobalManifestHash,
            string actualGlobalManifestHash,
            string expectedTerunManifestHash,
            string actualTerunManifestHash,
            int expectedTypeCount,
            int actualTypeCount,
            int expectedContractCount,
            int actualContractCount,
            int expectedFieldCount,
            int actualFieldCount)
        {
            ExpectedGlobalManifestHash = expectedGlobalManifestHash ?? string.Empty;
            ActualGlobalManifestHash = actualGlobalManifestHash ?? string.Empty;
            ExpectedTerunManifestHash = expectedTerunManifestHash ?? string.Empty;
            ActualTerunManifestHash = actualTerunManifestHash ?? string.Empty;
            ExpectedTypeCount = expectedTypeCount;
            ActualTypeCount = actualTypeCount;
            ExpectedContractCount = expectedContractCount;
            ActualContractCount = actualContractCount;
            ExpectedFieldCount = expectedFieldCount;
            ActualFieldCount = actualFieldCount;
        }

        public void AddError(string message)
        {
            if (!string.IsNullOrEmpty(message))
                _errors.Add(message);
        }
    }
}
