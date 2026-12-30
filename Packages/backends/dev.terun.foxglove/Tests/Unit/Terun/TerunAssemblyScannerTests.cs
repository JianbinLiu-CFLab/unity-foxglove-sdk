// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Exercises the production reflection-discovery boundary without a
//          Unity Editor process.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Reflection;
using Google.Protobuf.Reflection;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.SourceGenerators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunAssemblyScannerTests
    {
        [Fact]
        public void BestEffortScanSkipsUnsupportedHostAndKeepsValidHost()
        {
            var scan = InvokeScan(bestEffort: true);
            var topics = ReadManifestTopics(scan);

            Assert.Contains("/c5/valid", topics);
            Assert.DoesNotContain("/c5/nested", topics);
        }

        [Fact]
        public void AbstractDeclarationAndEnumAliasesMatchAcrossBothGenerationHosts()
        {
            var fixture = ProbeAssembly.Value;
            var reflection = TerunCodeGenerator.CollectReflectionGenerationModelForTransportProviders();
            string reflectionHash = null;
            foreach (var model in new[] { reflection, AbstractProbeDescriptor })
            {
                var host = Assert.Single(model.Types, type => type.DeclaringType == "C5Probe.AbstractHost");
                Assert.DoesNotContain(model.Types, type => type.ClassName == "FirstDerived" || type.ClassName == "SecondDerived");
                var member = Assert.Single(host.Members, item => item.Topic == "/c5/abstract");
                var sessionMember = Assert.Single(host.Members, item => item.Topic == "/c5/abstract-session");
                var manifest = TerunManifestBuilder.Build(new[]
                {
                    TerunManifestMember.FromGenerationMember(member),
                    TerunManifestMember.FromGenerationMember(sessionMember)
                });
                reflectionHash ??= manifest.GlobalManifestHash;
                Assert.Equal(reflectionHash, manifest.GlobalManifestHash);
                var wire = TerunProtobufContractBuilder.Build(new TerunProtobufContractInput(
                    host.DeclaringType, member.Topic, member.SchemaName, new[]
                    {
                        new TerunProtobufFieldInput("value", member.MemberName, member.EmissionTypeName, false,
                            typeShape: member.TypeShape)
                    }));
                var descriptor = Assert.Single(Assert.Single(FileDescriptorSet.Parser.ParseFrom(wire.FileDescriptorSet).File).EnumType);
                Assert.True(descriptor.Options?.AllowAlias);
                Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, descriptor.Value.Select(value => value.Name));
                Assert.Equal(new[] { 0, 0, 1 }, descriptor.Value.Select(value => value.Number));
            }

            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                fixture.GetType("Unity.FoxgloveSDK.Generated.TerunSchemaInfo", true)
                    .GetMethod("Register", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
                foreach (var name in new[] { "FirstDerived", "SecondDerived" })
                {
                    Assert.True(TerunSchemaInfoRegistry.TryResolveSessionContract(fixture.GetType("C5Probe." + name, true),
                        "/c5/abstract-session", TerunFlow.Publish, TerunEncoding.MessagePack, out var resolved, out var diagnostic),
                        diagnostic);
                    Assert.Equal("C5Probe.AbstractHost", resolved.DeclaringType);
                }
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        [Fact]
        public void AuthoritativeProviderScanRejectsUnrepresentableHostAfterEditorPreview()
        {
            _ = ProbeAssembly.Value;
            Assert.NotNull(TerunCodeGenerator.CollectReflectionGenerationModelForTransportProviders());
            var error = Assert.Throws<InvalidOperationException>(() =>
                TerunCodeGenerator.CollectReflectionGenerationModelForTransportProviders(requireComplete: true));
            Assert.Contains("TERUN623", error.Message, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("InboundInit", "property", "properties without assignable setters")]
        [InlineData("DuplexInit", "property", "properties without assignable setters")]
        [InlineData("InboundReadonly", "field", "readonly fields")]
        public void ReflectionRejectsInitOnlyInputTargets(string className, string kind, string shape)
        {
            var type = ProbeAssembly.Value.GetType("C5Probe." + className, throwOnError: true);
            var scan = typeof(TerunCodeGenerator).GetMethod("ScanType", BindingFlags.NonPublic | BindingFlags.Static);
            var failure = Assert.Throws<TargetInvocationException>(() => scan.Invoke(null, new object[] { type }));
            Assert.Equal($"TERUN203 Error: {type.FullName}.Value: Terun inbound {kind} target must be writable; "
                + $"{shape} cannot receive Subscribe or PublishAndSubscribe messages.",
                Assert.IsType<InvalidOperationException>(failure.InnerException).Message);
        }

        [Fact]
        public void SchemaEvidencePathsNormalizeAssetsRootAndRejectEscapes()
        {
            Assert.Equal("Assets/Generated", Unity2FoxgloveSchemaEvidencePaths.DefaultCurrentEvidenceRoot);
            Assert.True(Unity2FoxgloveSchemaEvidencePaths.TryNormalizeAssetsRoot("Assets/Generated/Sub/", out var normalized, out var error), error);
            Assert.Equal("Assets/Generated/Sub", normalized);

            Assert.False(Unity2FoxgloveSchemaEvidencePaths.TryNormalizeAssetsRoot("Assets/../Outside", out _, out var escapeError));
            Assert.Equal("Schema evidence root must stay inside Assets.", escapeError);

            Assert.EndsWith("Terun", Unity2FoxgloveSchemaEvidencePaths.ResolveTerunOutputDirectory(), StringComparison.Ordinal);
            Assert.EndsWith("Unity2Foxglove", Unity2FoxgloveSchemaEvidencePaths.ResolveUnity2FoxgloveOutputDirectory(), StringComparison.Ordinal);
        }

        [Fact]
        public void SchemaEvidencePathsCompareCaseUsingPlatformRule()
        {
            var pathsEqual = typeof(Unity2FoxgloveSchemaEvidencePaths)
                .GetMethod("PathsEqual", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(pathsEqual);

            var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "FoxgloveCaseProbe"));
            var upper = Path.Combine(root, "EvidenceRoot");
            var lower = Path.Combine(root, "evidenceroot");
            var different = Path.Combine(root, "OtherRoot");
            var expectedCaseMatch = Path.DirectorySeparatorChar == '\\';

            Assert.True((bool)pathsEqual.Invoke(null, new object[] { upper, upper + Path.DirectorySeparatorChar }));
            Assert.Equal(expectedCaseMatch, (bool)pathsEqual.Invoke(null, new object[] { upper, lower }));
            Assert.False((bool)pathsEqual.Invoke(null, new object[] { upper, different }));
        }

        [Fact]
        public void StrictScanStillFailsClosedForUnsupportedHost()
        {
            var error = Assert.Throws<InvalidOperationException>(
                () => InvokeScan(bestEffort: false));

            Assert.Contains("TERUN623", error.Message, StringComparison.Ordinal);
            Assert.Contains("InvalidNested", error.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void ReflectionGenerationModelIsCachedUntilDiscoveryIsInvalidated()
        {
            _ = ProbeAssembly.Value;
            var domain = AppDomain.CurrentDomain;
            const int maxObservations = 5;
            for (var observation = 0; observation < maxObservations; observation++)
            {
                var loadedAssemblies = new HashSet<Assembly>(domain.GetAssemblies());
                TerunCodeGenerator.InvalidateReflectionDiscoveryCache();
                var first = TerunCodeGenerator.CollectReflectionGenerationModelForTransportProviders();
                var second = TerunCodeGenerator.CollectReflectionGenerationModelForTransportProviders();
                TerunCodeGenerator.InvalidateReflectionDiscoveryCache();
                var afterInvalidation = TerunCodeGenerator.CollectReflectionGenerationModelForTransportProviders();
                if (!loadedAssemblies.SetEquals(domain.GetAssemblies()))
                    continue;

                Assert.Same(first, second);
                Assert.NotSame(first, afterInvalidation);
                return;
            }

            Assert.Fail($"The loaded assembly set changed during all {maxObservations} cache observations.");
        }

        [Fact]
        public void IncompleteCanonicalArtifactGateFailsBeforeExistingArtifactsCanChange()
        {
            var root = Path.Combine(
                RepositoryBuildTestRoot(),
                "u2f-phase181-canonical-gate-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var sentinelPath = Path.Combine(root, "terun.manifest.json");
            const string sentinel = "canonical-sentinel";
            File.WriteAllText(sentinelPath, sentinel);
            try
            {
                var error = Assert.Throws<InvalidOperationException>(
                    () => TerunCodeGenerator.EnsureCanonicalArtifactGenerationAllowed(false));

                Assert.Contains("TERUN901", error.Message, StringComparison.Ordinal);
                Assert.Equal(sentinel, File.ReadAllText(sentinelPath));
                Assert.Empty(Directory.GetFiles(root, "*.tmp*", SearchOption.TopDirectoryOnly));
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public void IncompleteDiscoveryThroughPublicGenerationLeavesCanonicalArtifactsUnchanged()
        {
            var previousEvidenceRoot = Unity2FoxgloveSchemaEvidenceSettings.CurrentEvidenceRoot;
            var testEvidenceRoot = "Assets/Generated/WorkstreamBClosure-" + Guid.NewGuid().ToString("N");
            Unity2FoxgloveSchemaEvidenceSettings.CurrentEvidenceRoot = testEvidenceRoot;
            Unity2FoxgloveSchemaEvidencePaths.InvalidateCurrentEvidenceRootCache();
            var outputDirectory = Unity2FoxgloveSchemaEvidencePaths.ResolveTerunOutputDirectory();
            var artifactNames = new[]
            {
                TerunManifestWriter.ManifestJsonFileName,
                TerunManifestWriter.ManifestHashFileName,
                TerunManifestWriter.ManifestReportFileName,
                TerunSchemaInfoWriter.SchemaInfoFileName,
                TerunSchemaInfoWriter.SchemaInfoMetaFileName,
                TerunGenerationDescriptorConstants.DescriptorFileName
            };

            try
            {
                Directory.CreateDirectory(outputDirectory);
                foreach (var artifactName in artifactNames)
                {
                    File.WriteAllText(
                        Path.Combine(outputDirectory, artifactName),
                        "seed-" + artifactName);
                }

                var before = SnapshotArtifactTree(outputDirectory);
                Assert.NotEmpty(before);
                foreach (var artifactName in artifactNames)
                    Assert.Contains(artifactName, before.Keys);

                var scannerType = typeof(TerunCodeGenerator);
                var resultType = scannerType.GetNestedType("TerunScanResult", BindingFlags.NonPublic);
                Assert.NotNull(resultType);
                var constructor = resultType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Single(candidate => candidate.GetParameters().Length == 3);
                var incomplete = constructor.Invoke(new object[]
                {
                    new List<TerunManifestMember>(),
                    new List<TerunReflectionGenerationMember>(),
                    false
                });
                var fingerprintMethod = scannerType.GetMethod(
                    "GetLoadedAssemblyFingerprint",
                    BindingFlags.Static | BindingFlags.NonPublic);
                Assert.NotNull(fingerprintMethod);
                var fingerprint = Assert.IsType<string>(fingerprintMethod.Invoke(null, null));
                var cacheField = scannerType.GetField(
                    "_cachedTerunScan",
                    BindingFlags.Static | BindingFlags.NonPublic);
                var fingerprintField = scannerType.GetField(
                    "_scanAssemblyFingerprint",
                    BindingFlags.Static | BindingFlags.NonPublic);
                Assert.NotNull(cacheField);
                Assert.NotNull(fingerprintField);
                cacheField.SetValue(null, incomplete);
                fingerprintField.SetValue(null, fingerprint);

                var error = Assert.Throws<InvalidOperationException>(
                    () => TerunCodeGenerator.GenerateManifestAndSchemaInfoFilesOnlyWithResult());

                Assert.Contains("TERUN901", error.Message, StringComparison.Ordinal);
                var after = SnapshotArtifactTree(outputDirectory);
                Assert.Equal(before.Keys.OrderBy(path => path), after.Keys.OrderBy(path => path));
                foreach (var pair in before)
                    Assert.True(
                        after[pair.Key].SequenceEqual(pair.Value),
                        "Canonical artifact changed: " + pair.Key);
            }
            finally
            {
                TerunCodeGenerator.InvalidateReflectionDiscoveryCache();
                if (Directory.Exists(outputDirectory))
                    Directory.Delete(outputDirectory, recursive: true);
                Unity2FoxgloveSchemaEvidenceSettings.CurrentEvidenceRoot = previousEvidenceRoot;
                Unity2FoxgloveSchemaEvidencePaths.InvalidateCurrentEvidenceRootCache();
            }
        }
        [Fact]
        public void IncompleteCanonicalArtifactGateNeverInvokesWriter()
        {
            var invoked = false;
            var error = Assert.Throws<InvalidOperationException>(
                () => TerunCodeGenerator.GenerateCanonicalArtifactsIfComplete(
                    false,
                    () => invoked = true));

            Assert.Contains("TERUN901", error.Message, StringComparison.Ordinal);
            Assert.False(invoked);
        }

        [TerunMessage("/aggregate")]
        private sealed class GenerationAggregateProbe
        {
            [TerunField("value")]
            public int Value = 1;
        }

        [Fact]
        public void ReflectionScannerIdentifiesAggregateFields()
        {
            var scan = typeof(TerunCodeGenerator).GetMethod("ScanType", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(scan);
            var scanned = Assert.IsType<List<TerunCodeGenerator.MemberData>>(
                scan.Invoke(null, new object[] { typeof(GenerationAggregateProbe) }));
            Assert.True(Assert.Single(scanned).IsAggregateMember);
        }

        [Fact]
        public void PlayerServiceScanRejectsInvalidSignaturesAndDtos()
        {
            var scan = typeof(TerunCodeGenerator).GetMethod("ScanServiceType", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(scan);
            foreach (var (name, diagnostic) in new[]
            {
                ("BadPath", "TERUNSERVICE001"),
                ("BadArity", "TERUNSERVICE002"),
                ("RepeatedName", "TERUNSERVICE005"),
                ("InvalidRequest", "TERUNSERVICE003"),
                ("InvalidResponse", "TERUNSERVICE004")
            })
            {
                var type = ProbeAssembly.Value.GetType("C5Probe." + name, throwOnError: true);
                var failure = Assert.Throws<TargetInvocationException>(() => scan.Invoke(null, new object[] { type }));
                var error = Assert.IsType<InvalidOperationException>(failure.InnerException);
                Assert.StartsWith(diagnostic + ":", error.Message, StringComparison.Ordinal);
                Assert.Contains(name, error.Message, StringComparison.Ordinal);
            }

            var valid = ProbeAssembly.Value.GetType("C5Probe.NestedRequest", throwOnError: true);
            var methods = Assert.IsType<List<TerunServiceSourceEmitter.ServiceMethod>>(scan.Invoke(null, new object[] { valid }));
            Assert.Equal("C5Probe.NestedRequest.Request", Assert.Single(methods).RequestSchemaName);
        }

        [Fact]
        public void BestEffortCombinedScanSkipsUnsupportedServiceHostAndKeepsValidService()
        {
            var scan = InvokeCombinedScan(bestEffort: true);
            var servicesField = scan.GetType().GetField(
                "Services",
                BindingFlags.Instance | BindingFlags.Public);
            Assert.NotNull(servicesField);

            var services = servicesField.GetValue(scan);
            var byClassField = services.GetType().GetField(
                "ByClass",
                BindingFlags.Instance | BindingFlags.Public);
            Assert.NotNull(byClassField);

            var byClass = Assert.IsAssignableFrom<IDictionary>(byClassField.GetValue(services));
            var keys = byClass.Keys.Cast<object>().Select(key => key.ToString()).ToArray();
            Assert.Contains(keys, key => key.Contains("ValidHost", StringComparison.Ordinal));
            Assert.DoesNotContain(keys, key => key.Contains("InvalidNested", StringComparison.Ordinal));
        }

        [Fact]
        public void StrictCombinedScanStillFailsClosedForUnsupportedServiceHost()
        {
            var error = Assert.Throws<InvalidOperationException>(
                () => InvokeCombinedScan(bestEffort: false));

            Assert.Contains("TERUN623", error.Message, StringComparison.Ordinal);
            Assert.Contains("InvalidNested", error.Message, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("Telemetry.on", "record")]
        [InlineData("Contoso.value", "async")]
        [InlineData("N.dynamic", "file")]
        public void ReflectionHostIdentityAcceptsEscapableKeywordNames(
            string ns,
            string className)
        {
            var method = typeof(TerunCodeGenerator).GetMethod(
                "ValidatePhysicalHostIdentity",
                BindingFlags.Static | BindingFlags.NonPublic,
                binder: null,
                new[] { typeof(string), typeof(string), typeof(string) },
                modifiers: null);
            Assert.NotNull(method);

            var invocation = Record.Exception(
                () => method.Invoke(
                    null,
                    new object[] { ns, className, "TERUN623" }));

            Assert.Null(invocation);
        }

        private static object InvokeScan(bool bestEffort)
        {
            _ = ProbeAssembly.Value;
            var method = typeof(TerunCodeGenerator).GetMethod(
                "ScanTerunMembers",
                BindingFlags.Static | BindingFlags.NonPublic,
                binder: null,
                new[] { typeof(bool) },
                modifiers: null);
            Assert.NotNull(method);

            try
            {
                return method.Invoke(null, new object[] { bestEffort });
            }
            catch (TargetInvocationException ex)
            {
                throw ex.InnerException ?? ex;
            }
        }

        private static object InvokeCombinedScan(bool bestEffort)
        {
            _ = ProbeAssembly.Value;
            var method = typeof(TerunCodeGenerator).GetMethod(
                "ScanTerunMembersAndServices",
                BindingFlags.Static | BindingFlags.NonPublic,
                binder: null,
                new[] { typeof(bool) },
                modifiers: null);
            Assert.NotNull(method);

            try
            {
                return method.Invoke(null, new object[] { bestEffort });
            }
            catch (TargetInvocationException ex)
            {
                throw ex.InnerException ?? ex;
            }
        }

        private static IReadOnlyList<string> ReadManifestTopics(object scan)
        {
            Assert.NotNull(scan);
            var field = scan.GetType().GetField(
                "ManifestMembers",
                BindingFlags.Instance | BindingFlags.Public);
            Assert.NotNull(field);

            var values = Assert.IsAssignableFrom<IEnumerable>(field.GetValue(scan));
            var topics = new List<string>();
            foreach (var value in values)
            {
                Assert.NotNull(value);
                var property = value.GetType().GetProperty("Topic");
                Assert.NotNull(property);
                topics.Add(Assert.IsType<string>(property.GetValue(value)));
            }

            return topics;
        }

        [Fact]
        public void GeneratedLinkXmlIsWellFormedAndOwnsOneMarker()
        {
            var linkXml = TerunCodeGenerator.EmitLinkXml(
                new List<(string AsmName, string Ns, string ClassName)>
                {
                    ("Terun & \"Sensors\"\tGroup", "Demo", "TerunPublisher"),
                    ("Terun & \"Sensors\"\tGroup", "Demo", "TerunSubscriber"),
                    ("Other", "External", "TerunPublisher"),
                    ("Unity.FoxgloveSDK", "Demo", "DuplicateCanonicalEntry")
                });

            var document = XDocument.Parse(linkXml, LoadOptions.PreserveWhitespace);

            Assert.Equal("linker", document.Root?.Name.LocalName);
            var groups = document.Root.Elements("assembly").ToDictionary(
                element => (string)element.Attribute("fullname"), StringComparer.Ordinal);
            Assert.Equal(new[] { "Demo.TerunPublisher", "Demo.TerunSubscriber" },
                groups["Terun & \"Sensors\"\tGroup"].Elements("type").Select(type => (string)type.Attribute("fullname")));
            Assert.Equal("External.TerunPublisher",
                (string)Assert.Single(groups["Other"].Elements("type")).Attribute("fullname"));
            Assert.Equal(3, document.Descendants("type").Count());
            var assemblies = document.Descendants("assembly")
                .Select(element => (string)element.Attribute("fullname"))
                .ToHashSet(StringComparer.Ordinal);
            var sdkAssembly = document.Descendants("assembly").Single(element =>
                string.Equals((string)element.Attribute("fullname"), "Unity.FoxgloveSDK", StringComparison.Ordinal));
            Assert.Equal("all", (string)sdkAssembly.Attribute("preserve"));
            Assert.Contains("Unity.FoxgloveSDK.Proto", assemblies);
            Assert.Contains("Unity.FoxgloveSDK.Proto.Generated", assemblies);
            Assert.Contains("Google.Protobuf", assemblies);
            Assert.Equal(
                1,
                document.Descendants("assembly")
                    .Count(element => string.Equals(
                        (string)element.Attribute("fullname"),
                        "Unity.FoxgloveSDK",
                        StringComparison.Ordinal)));
            Assert.Equal(1, CountOccurrences(
                linkXml,
                "<!-- Generated by TerunBuildPreprocess - do not edit by hand. -->"));
            Assert.StartsWith("<?xml", linkXml.TrimStart(), StringComparison.Ordinal);
        }

        private static int CountOccurrences(string text, string value)
        {
            var count = 0;
            var offset = 0;
            while ((offset = text.IndexOf(value, offset, StringComparison.Ordinal)) >= 0)
            {
                count++;
                offset += value.Length;
            }

            return count;
        }
        private static Dictionary<string, byte[]> SnapshotArtifactTree(string root)
        {
            if (!Directory.Exists(root))
                return new Dictionary<string, byte[]>(StringComparer.Ordinal);

            return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .ToDictionary(
                    path => Path.GetRelativePath(root, path),
                    File.ReadAllBytes,
                    StringComparer.Ordinal);
        }
        private static string RepositoryBuildTestRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "README.md"))
                    && Directory.Exists(Path.Combine(directory.FullName, "Packages")))
                {
                    return Path.Combine(directory.FullName, "build", "Tests", "Phase181");
                }

                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate the repository root.");
        }

        private static readonly Lazy<Assembly> ProbeAssembly =
            new Lazy<Assembly>(CompileProbeAssembly);

        private static TerunGenerationModel AbstractProbeDescriptor;

        private static Assembly CompileProbeAssembly()
        {
            const string source = @"
using Terun;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace C5Probe
{
    public enum AliasedMode { Alpha = 0, Beta = 0, Gamma = 1 }
    public abstract partial class AbstractHost : MonoBehaviour
    {
        [Terun(""/c5/abstract"", Encoding = TerunEncoding.Protobuf)]
        public AliasedMode Value { get; init; }

        [Terun(""/c5/abstract-session"", Encoding = TerunEncoding.MessagePack)]
        public int SessionValue;
    }
    public class FirstDerived : AbstractHost { }
    public class SecondDerived : AbstractHost { }
    public class InboundReadonly
    {
        [Terun(""/c5/readonly"", Mode = TerunFlow.Subscribe)] public readonly int Value;
    }
    public class InboundInit
    {
        [Terun(""/c5/init"", Mode = TerunFlow.Subscribe)] public int Value { get; init; }
    }
    public class DuplexInit
    {
        [Terun(""/c5/duplex"", Mode = TerunFlow.PublishAndSubscribe)] public int Value { get; init; }
    }

    public class BadPath { [TerunService(""relative"")] public void Invalid() { } }
    public class BadArity { [TerunService(""/arity"")] public void Invalid(int a, int b) { } }
    public class RepeatedName
    {
        [TerunService(""/repeated"")] public void First() { }
        [TerunService(""/repeated"")] public void Second() { }
    }
    public class InvalidRequest { [TerunService(""/request"")] public void Invalid(object input) { } }
    public class InvalidResponse { [TerunService(""/response"")] public object Invalid() => null; }
    public class NestedRequest
    {
        public sealed class Request { public int Value; }
        [TerunService(""/nested"")] public void Valid(Request input) { }
    }

    public class ValidHost : MonoBehaviour
    {
        [Terun(""/c5/valid"")]
        public int Value;

        [TerunService(""/c5/valid-service"", Type = ""C5Probe.Service"", RequestSchemaName = ""C5Probe.Request"", ResponseSchemaName = ""C5Probe.Response"")]
        public void InvokeService() { }
    }

    public class Outer
    {
        public class InvalidNested : MonoBehaviour
        {
            [Terun(""/c5/nested"")]
            public int Value;

            [TerunService(""/c5/nested-service"", Type = ""C5Probe.NestedService"", RequestSchemaName = ""C5Probe.NestedRequest"", ResponseSchemaName = ""C5Probe.NestedResponse"")]
            public void InvokeService() { }
        }
    }
}";

            var trustedAssemblies =
                AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string
                ?? string.Empty;
            var references = trustedAssemblies
                .Split(Path.PathSeparator)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => MetadataReference.CreateFromFile(path))
                .Concat(new[]
                {
                    MetadataReference.CreateFromFile(
                        typeof(TerunAttribute).Assembly.Location),
                    MetadataReference.CreateFromFile(
                        typeof(UnityEngine.MonoBehaviour).Assembly.Location)
                })
                .GroupBy(reference => reference.Display, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First());
            var compilation = CSharpCompilation.Create(
                "C5ReflectionDiscoveryProbe_" + Guid.NewGuid().ToString("N"),
                new[] { CSharpSyntaxTree.ParseText(source) },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            GeneratorDriver driver = CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            var descriptor = driver.RunGenerators(compilation).GetRunResult().GeneratedTrees.Single(
                tree => tree.FilePath.EndsWith("TerunGeneratedDescriptorInfo.g.cs", StringComparison.Ordinal));
            var json = descriptor.GetRoot().DescendantNodes().OfType<LiteralExpressionSyntax>().Single().Token.ValueText;
            AbstractProbeDescriptor = TerunGenerationDescriptorJsonReader.Read(json);
            var manifest = TerunManifestBuilder.Build(AbstractProbeDescriptor.Types
                .SelectMany(type => type.Members).Select(TerunManifestMember.FromGenerationMember).ToArray());
            var schemaTree = CSharpSyntaxTree.ParseText(TerunSchemaInfoWriter.GenerateSource(manifest));
            compilation = compilation.AddSyntaxTrees(schemaTree);
            if (compilation.GetTypeByMetadataName("UnityEngine.RuntimeInitializeOnLoadMethodAttribute") == null)
            {
                compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(@"
namespace UnityEngine
{
    public enum RuntimeInitializeLoadType { BeforeSceneLoad }
    public sealed class RuntimeInitializeOnLoadMethodAttribute : System.Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType type) { }
    }
}"));
            }

            using var image = new MemoryStream();
            var emit = compilation.Emit(image);
            Assert.True(
                emit.Success,
                string.Join(
                    Environment.NewLine,
                    emit.Diagnostics.Select(diagnostic => diagnostic.ToString())));
            return Assembly.Load(image.ToArray());
        }
    }
}
