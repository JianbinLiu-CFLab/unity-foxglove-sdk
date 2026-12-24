using System;
using System.Text.RegularExpressions;
using System.Text.Json;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Components.Publishing.Session;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;
namespace Unity.FoxgloveSDK.Tests.Unit.ComponentMessagePack
{
    public sealed class ComponentPublisherSerializationBoundaryTests
    {
        [Fact]
        public void RecoverableFailureDropsSampleAndAllowsRecovery()
        {
            var warnings = 0;
            var ok = ComponentPublisherSerializationBoundary.TrySerialize(() => throw new ComponentPublisherSessionFailure("bad sample"), "codec.failure", _ => warnings++, out var payload, out var diagnostic);
            Assert.False(ok); Assert.Null(payload); Assert.Equal("codec.failure", diagnostic); Assert.Equal(1, warnings);
            ok = ComponentPublisherSerializationBoundary.TrySerialize(() => new byte[] { 1, 2 }, "codec.failure", _ => warnings++, out payload, out diagnostic);
            Assert.True(ok); Assert.Equal(new byte[] { 1, 2 }, payload); Assert.Equal(string.Empty, diagnostic);
        }
        [Fact]
        public void FatalExceptionsAreNotCaught()
        {
            Assert.Throws<InvalidOperationException>(() => ComponentPublisherSerializationBoundary.TrySerialize(() => throw new InvalidOperationException("fatal"), "x", null, out _, out _));
        }
    }

    public sealed class PublisherCatalogParityTests
    {
        [Fact]
        public void PublisherSectionPreservesMessagePackCapabilities()
        {
            var entries = FoxgloveSdkPublisherCatalog.Entries;
            var section = new Unity2FoxgloveSdkTypedPublishersSection(entries.Count, entries);
            using var document = JsonDocument.Parse(
                Unity2FoxgloveSchemaManifestJsonWriter.WriteSdkTypedPublishersSectionHashInput(section));
            var serialized = document.RootElement.GetProperty("entries");
            Assert.Equal(entries.Count, serialized.GetArrayLength());
            Assert.Contains(entries, item => item.MessagePackSupportMode == "always");
            Assert.Contains(entries, item => item.MessagePackSupportMode == "generatedCodec");
            Assert.Contains(entries, item => item.IsTemplate && item.MessagePackSupportMode == "unsupported");
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var row = serialized[i];
                Assert.Equal(entry.PublisherTypeFullName, row.GetProperty("publisherTypeFullName").GetString());
                Assert.Equal(entry.MessagePackSupportMode, row.GetProperty("messagePackSupportMode").GetString());
                Assert.Equal(entry.SupportsMsgPack, row.GetProperty("supportsMsgPack").GetBoolean());
                Assert.Equal(entry.MessagePackSupportMode == "always" ||
                    (entry.IsTemplate && entry.MessagePackSupportMode == "generatedCodec"), entry.SupportsMsgPack);
            }
        }

        [Theory]
        [InlineData("FoxgloveLaserScanPublisher")]
        [InlineData("FoxgloveCameraCalibrationPublisher")]
        [InlineData("FoxgloveCompressedVideoCameraPublisher")]
        public void ConcretePublisherCatalogDisablesMessagePackWhenRuntimeDoesNotSupportIt(string publisherType)
        {
            var catalog = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/SchemaManifest/FoxgloveSdkPublisherCatalog.cs");
            var pattern = $"Concrete\\(\\s*\\\"[^\\\"]*{publisherType}\\\"(?:(?!\\bConcrete\\().)*?messagePackSupportMode:\\s*\\\"unsupported\\\"";

            Assert.Matches(new Regex(pattern, RegexOptions.Singleline), catalog);
        }
    }
}
