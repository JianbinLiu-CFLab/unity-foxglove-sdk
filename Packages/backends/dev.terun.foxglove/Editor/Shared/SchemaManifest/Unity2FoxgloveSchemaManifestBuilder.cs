// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/SchemaManifest
// Purpose: Builds deterministic SDK schema manifest aggregates from SDK catalogs.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Foxglove.Schemas;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Editor
{
    public static class Unity2FoxgloveSchemaManifestBuilder
    {
        private static readonly Lazy<IReadOnlyList<Unity2FoxgloveSdkTypedPublisherEntry>> SortedSdkTypedPublisherEntries =
            new Lazy<IReadOnlyList<Unity2FoxgloveSdkTypedPublisherEntry>>(
                BuildSortedSdkTypedPublisherEntries,
                LazyThreadSafetyMode.PublicationOnly);

        public const int ManifestVersion = 2;
        public const string PackageName = "Unity2Foxglove";
        public const string GeneratorName = "Unity2FoxgloveSchemaManifest";
        public const int GeneratorMajorVersion = 1;

        public static Unity2FoxgloveSchemaManifest Build(TerunCanonicalManifest terunManifest)
        {
            var sections = new Unity2FoxgloveSchemaManifestSections(
                BuildTerunSection(terunManifest),
                BuildProtobufRegistrySection(),
                BuildSdkTypedPublishersSection());

            var sectionHashes = new Unity2FoxgloveSchemaManifestSectionHashes(
                TerunManifestHasher.Sha256Hex(Unity2FoxgloveSchemaManifestJsonWriter.WriteTerunSectionHashInput(sections.Terun)),
                TerunManifestHasher.Sha256Hex(Unity2FoxgloveSchemaManifestJsonWriter.WriteProtobufRegistrySectionHashInput(sections.ProtobufRegistry)),
                TerunManifestHasher.Sha256Hex(Unity2FoxgloveSchemaManifestJsonWriter.WriteSdkTypedPublishersSectionHashInput(sections.SdkTypedPublishers)));

            var manifestWithoutHash = new Unity2FoxgloveSchemaManifest(
                ManifestVersion,
                PackageName,
                new Unity2FoxgloveSchemaManifestGeneratorInfo(GeneratorName, GeneratorMajorVersion),
                sections,
                sectionHashes,
                "");

            var sdkHash = TerunManifestHasher.Sha256Hex(
                Unity2FoxgloveSchemaManifestJsonWriter.WriteAggregateHashInput(manifestWithoutHash));

            return new Unity2FoxgloveSchemaManifest(
                manifestWithoutHash.ManifestVersion,
                manifestWithoutHash.Package,
                manifestWithoutHash.Generator,
                manifestWithoutHash.Sections,
                manifestWithoutHash.SectionHashes,
                sdkHash);
        }

        public static Unity2FoxgloveSchemaManifest Build(TerunSchemaManifestInfo terunSchemaInfo)
        {
            var terun = terunSchemaInfo == null
                ? BuildTerunSection((TerunCanonicalManifest)null)
                : new Unity2FoxgloveTerunSummarySection(
                    true,
                    terunSchemaInfo.ManifestVersion,
                    terunSchemaInfo.GeneratorMajorVersion,
                    terunSchemaInfo.GlobalManifestHash,
                    terunSchemaInfo.TerunManifestHash,
                    terunSchemaInfo.TypeCount,
                    terunSchemaInfo.ContractCount,
                    terunSchemaInfo.FieldCount,
                    "generatedRegistry");

            var sections = new Unity2FoxgloveSchemaManifestSections(
                terun,
                BuildProtobufRegistrySection(),
                BuildSdkTypedPublishersSection());

            var sectionHashes = new Unity2FoxgloveSchemaManifestSectionHashes(
                TerunManifestHasher.Sha256Hex(Unity2FoxgloveSchemaManifestJsonWriter.WriteTerunSectionHashInput(sections.Terun)),
                TerunManifestHasher.Sha256Hex(Unity2FoxgloveSchemaManifestJsonWriter.WriteProtobufRegistrySectionHashInput(sections.ProtobufRegistry)),
                TerunManifestHasher.Sha256Hex(Unity2FoxgloveSchemaManifestJsonWriter.WriteSdkTypedPublishersSectionHashInput(sections.SdkTypedPublishers)));

            var manifestWithoutHash = new Unity2FoxgloveSchemaManifest(
                ManifestVersion,
                PackageName,
                new Unity2FoxgloveSchemaManifestGeneratorInfo(GeneratorName, GeneratorMajorVersion),
                sections,
                sectionHashes,
                "");
            var sdkHash = TerunManifestHasher.Sha256Hex(
                Unity2FoxgloveSchemaManifestJsonWriter.WriteAggregateHashInput(manifestWithoutHash));

            return new Unity2FoxgloveSchemaManifest(
                manifestWithoutHash.ManifestVersion,
                manifestWithoutHash.Package,
                manifestWithoutHash.Generator,
                manifestWithoutHash.Sections,
                manifestWithoutHash.SectionHashes,
                sdkHash);
        }

        private static Unity2FoxgloveTerunSummarySection BuildTerunSection(TerunCanonicalManifest manifest)
        {
            if (manifest == null)
            {
                return new Unity2FoxgloveTerunSummarySection(
                    false,
                    0,
                    0,
                    "",
                    "",
                    0,
                    0,
                    0,
                    "");
            }

            var types = manifest.Sections.Terun.Types ?? Array.Empty<TerunManifestType>();
            var contracts = 0;
            var fields = 0;
            foreach (var type in types)
            {
                contracts += type.Contracts.Count;
                foreach (var contract in type.Contracts)
                    fields += contract.Fields.Count;
            }

            return new Unity2FoxgloveTerunSummarySection(
                true,
                manifest.ManifestVersion,
                manifest.Generator.MajorVersion,
                manifest.GlobalManifestHash,
                manifest.Sections.Terun.ManifestHash,
                types.Count,
                contracts,
                fields,
                "generatedRegistry");
        }

        private static Unity2FoxgloveProtobufRegistrySection BuildProtobufRegistrySection()
        {
            var entries = FoxgloveProtoSchemaCatalog.Entries
                .Select(entry => new Unity2FoxgloveProtobufRegistryEntry(
                    entry.SchemaName,
                    entry.ClrType.FullName,
                    entry.Category,
                    entry.HasDedicatedUnityPublisher,
                    entry.Note))
                .OrderBy(entry => entry.SchemaName, StringComparer.Ordinal)
                .ThenBy(entry => entry.ClrTypeFullName, StringComparer.Ordinal)
                .ToList()
                .AsReadOnly();

            var catalogEntryHash = TerunManifestHasher.Sha256Hex(
                Unity2FoxgloveSchemaManifestJsonWriter.WriteProtobufCatalogEntryHashInput(entries));
            var descriptorData = FoxgloveSchemas.FileDescriptorSetData;
            if (descriptorData == null || descriptorData.Length == 0)
                throw new InvalidOperationException("Foxglove protobuf FileDescriptorSetData is empty.");

            return new Unity2FoxgloveProtobufRegistrySection(
                "protobuf",
                catalogEntryHash,
                FoxgloveSchemas.FileDescriptorSetSha256,
                entries.Count,
                entries);
        }

        private static Unity2FoxgloveSdkTypedPublishersSection BuildSdkTypedPublishersSection()
        {
            var entries = GetSortedSdkTypedPublisherEntries();
            return new Unity2FoxgloveSdkTypedPublishersSection(entries.Count, entries);
        }

        private static IReadOnlyList<Unity2FoxgloveSdkTypedPublisherEntry> GetSortedSdkTypedPublisherEntries()
        {
            try
            {
                return SortedSdkTypedPublisherEntries.Value;
            }
            catch (InvalidOperationException ex)
            {
                throw new InvalidOperationException(
                    "Unity2Foxglove SDK typed publisher catalog validation failed: " + ex.Message,
                    ex);
            }
            catch (TypeInitializationException ex) when (ex.InnerException != null)
            {
                throw new InvalidOperationException(
                    "Unity2Foxglove SDK typed publisher catalog initialization failed: " + ex.InnerException.Message,
                    ex);
            }
        }

        private static IReadOnlyList<Unity2FoxgloveSdkTypedPublisherEntry> BuildSortedSdkTypedPublisherEntries()
        {
            var entries = FoxgloveSdkPublisherCatalog.Entries
                .OrderBy(entry => entry.PublisherTypeFullName, StringComparer.Ordinal)
                .ThenBy(entry => entry.EntryKind, StringComparer.Ordinal)
                .ThenBy(entry => entry.FoxgloveSchemaName, StringComparer.Ordinal)
                .ToList()
                .AsReadOnly();

            ValidatePublisherCatalog(entries);
            return entries;
        }

        private static void ValidatePublisherCatalog(IReadOnlyList<Unity2FoxgloveSdkTypedPublisherEntry> entries)
        {
            foreach (var entry in entries)
            {
                if (entry.IsTemplate)
                {
                    if (!string.IsNullOrEmpty(entry.FoxgloveSchemaName))
                        throw new InvalidOperationException("Generic publisher template entries must not carry fixed schema names: " + entry.PublisherTypeFullName);
                    continue;
                }

                if (!string.IsNullOrEmpty(entry.FoxgloveSchemaName)
                    && !FoxgloveProtoSchemaCatalog.TryGet(entry.FoxgloveSchemaName, out _))
                {
                    throw new InvalidOperationException("SDK publisher catalog references unknown protobuf schema: " + entry.FoxgloveSchemaName);
                }

                if ((entry.SupportsJson || entry.SupportsProtobuf)
                    && string.IsNullOrEmpty(entry.FoxgloveSchemaName))
                {
                    throw new InvalidOperationException(
                        "SDK publisher catalog entry declares Foxglove encoding support without a Foxglove schema name: " +
                        entry.PublisherTypeFullName);
                }
            }
        }

    }
}
