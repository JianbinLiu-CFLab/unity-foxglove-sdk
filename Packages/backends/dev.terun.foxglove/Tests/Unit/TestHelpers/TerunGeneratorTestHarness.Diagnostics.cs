// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.TestHelpers
{
    internal static partial class TerunGeneratorTestHarness
    {
        internal const string ManualAcceptanceUnityStubs = @"
using System;
namespace UnityEngine
{
    public class Object { public static T FindFirstObjectByType<T>() where T : Object => null; }
    public class Component : Object { }
    public class Behaviour : Component { }
    public class MonoBehaviour : Behaviour { }
    public sealed class DisallowMultipleComponentAttribute : Attribute { }
    public sealed class AddComponentMenuAttribute : Attribute { public AddComponentMenuAttribute(string menu) { } }
    public sealed class HeaderAttribute : Attribute { public HeaderAttribute(string header) { } }
    public sealed class SerializeField : Attribute { }
    public sealed class ContextMenu : Attribute { public ContextMenu(string name) { } }
    public static class Time { public static double realtimeSinceStartupAsDouble => 0d; }
    public static class Mathf { public static bool Approximately(float a, float b) => Math.Abs(a - b) < 1e-6f; }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : Attribute { } }
namespace Unity.FoxgloveSDK.Components
{
    public class FoxgloveManager : UnityEngine.MonoBehaviour
    {
        public event Action<uint, uint, string, string, byte[]> OnClientMessageWithEncoding;
    }
}";

        internal static TerunGenerationModel BuildValidationModel(params TerunGenerationMember[] members)
            => new TerunGenerationModel(new[] { new TerunGenerationType("TestNs", "TestClass", members.ToList()) });

        internal static TerunGenerationMember BuildValidationMember(string memberName, string rawType, string canonicalType)
            => new TerunGenerationMember(
                "TestNs", "TestClass", memberName, "field",
                rawType, rawType, canonicalType,
                true, false, "",
                "/test/" + memberName, 10f, "",
                (int)TerunPolicy.FixedRate, 0f, "Reflection", 0, "");

        internal static TerunGenerationDiagnostic FirstTerun006Diagnostic(TerunGenerationMember member)
            => TerunGenerationModelValidator.Validate(BuildValidationModel(member))
                .FirstOrDefault(d => d.Id == "TERUN006");

        internal static GeneratorDriverRunResult RunGeneratorOnSource(string source, string filePath)
            => RunGeneratorOnSources(new[] { (filePath, source) });

        internal static GeneratorDriverRunResult RunGeneratorOnSources((string filePath, string source)[] files)
        {
            var trees = files
                .Select(f => CSharpSyntaxTree.ParseText(f.source, path: f.filePath))
                .ToArray();
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Append(typeof(TerunAttribute).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path));

            var compilation = CSharpCompilation.Create(
                "Plan229BGeneratorProbe",
                trees,
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            var generator = new FoxgloveLogSourceGenerator();
            GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);
            driver = driver.RunGenerators(compilation);
            return driver.GetRunResult();
        }

        internal static JObject ParseDescriptorJsonFromRun(GeneratorDriverRunResult run)
        {
            var descriptorTree = run.GeneratedTrees.Single(
                t => t.FilePath.EndsWith("TerunGeneratedDescriptorInfo.g.cs", StringComparison.Ordinal));
            var root = descriptorTree.GetRoot();
            var jsonLiteral = root.DescendantNodes()
                .OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == "DescriptorJson")
                .Initializer
                ?.Value as LiteralExpressionSyntax;
            Assert.NotNull(jsonLiteral);
            return JObject.Parse(jsonLiteral.Token.ValueText);
        }

        internal static string LocateTerunRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }

        internal static GeneratorDriverRunResult RunTerunRoslynGenerator(string source, string filePath, bool verifyOutputCompiles)
        {
            var trees = verifyOutputCompiles
                ? new[]
                {
                    CSharpSyntaxTree.ParseText(source, path: filePath),
                    CSharpSyntaxTree.ParseText(GeneratedPublishCompileSurface, path: "GeneratedPublishCompileSurface.g.cs")
                }
                : new[] { CSharpSyntaxTree.ParseText(source, path: filePath) };
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Append(typeof(TerunAttribute).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path));

            var compilation = CSharpCompilation.Create(
                "Plan228GeneratorProbe",
                trees,
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            var inputErrors = compilation.GetDiagnostics()
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .ToArray();
            Assert.Empty(inputErrors);

            GeneratorDriver driver = CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out _);
            if (verifyOutputCompiles)
            {
                var outputErrors = outputCompilation.GetDiagnostics()
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .ToArray();
                Assert.Empty(outputErrors);
                using var emittedImage = new MemoryStream();
                var emitResult = outputCompilation.Emit(emittedImage);
                Assert.True(emitResult.Success, string.Join(Environment.NewLine, emitResult.Diagnostics));
            }
            return driver.GetRunResult();
        }

        private const string GeneratedPublishCompileSurface = @"
using System;
using System.Collections.Generic;
using Terun;
namespace UnityEngine
{
    public static class Debug
    {
        public static void LogWarning(object message) { }
        public static void LogException(Exception exception) { }
    }
}
namespace Unity.FoxgloveSDK.Components
{
    public sealed class FoxgloveManager
    {
        public bool SuppressLivePublishersForReplay { get; set; }
        public TerunEncoding ResolveTerunEncoding(TerunEncoding declaredEncoding, TerunFlow flow) => declaredEncoding;
        public void PublishJson<T>(string topic, string schemaName, T payload, ulong logTimeNs) { }
        public void PublishProto<T>(string topic, string schemaName, T payload, ulong logTimeNs) { }
        public void PublishTerunJsonBytes(string topic, string schemaName, byte[] payload, ulong logTimeNs) { }
        public void PublishTerunMessagePackBytes(string topic, byte[] payload, ulong logTimeNs) { }
        public bool TryPrepareTerunMessagePackRecording(string topic, out uint channelId, out string reason) { channelId = 0; reason = string.Empty; return false; }
        public bool TryPublishTerunMessagePackRecording(string topic, byte[] payload, ulong logTimeNs, out string reason) { reason = string.Empty; return false; }
        public TerunGeneratedTransportFanoutResult PublishGeneratedTransports(ITerunGeneratedTransportSource source, int topicIndex, string topic, IReadOnlyList<string> explicitTransportIds, ulong logTimeNs, string suppressedTransportId = """", ulong suppressedGeneration = 0) => default;
    }

    public interface IFoxgloveLogSource
    {
        int FoxgloveLog_TopicCount { get; }
        FoxgloveLogTopicInfo FoxgloveLog_GetTopic(int index);
        void FoxgloveLog_Publish(int topicIndex, FoxgloveManager manager, ulong nowNs);
    }

    public interface IFoxgloveTopicContractSource
    {
        string FoxgloveLog_Origin { get; }
        TerunTopicContract FoxgloveLog_GetContract(int index);
    }

    public interface IFoxgloveTopicBusSource
    {
        void FoxgloveLog_PublishToBus(int topicIndex, TerunTopicBus bus, ulong nowNs);
    }

    public interface IFoxgloveTopicBusDemandSource
    {
        bool FoxgloveLog_HasBusSubscribers(int topicIndex, TerunTopicBus bus);
    }

    public interface IFoxgloveTopicObserverSource
    {
        bool FoxgloveLog_HasObservers(int topicIndex, TerunTopicBus bus);
        void FoxgloveLog_PublishCapturedToObservers(int topicIndex, TerunTopicBus bus, ulong nowNs);
    }

    public interface IFoxgloveTopicSinkSource
    {
        void FoxgloveLog_PublishToSinks(int topicIndex, TerunTopicSinkRouter router, ulong nowNs);
    }

    public interface IFoxglovePublishCaptureSource
    {
        bool FoxgloveLog_BeginCapture(int topicIndex);
        void FoxgloveLog_EndCapture(int topicIndex);
    }

    public interface IFoxglovePublishRecordingSource
    {
        bool FoxgloveLog_IsRecordingReady(int topicIndex, FoxgloveManager manager, out string reason);
        bool FoxgloveLog_RecordCaptured(int topicIndex, FoxgloveManager manager, ulong nowNs, out string reason);
    }

    public interface IFoxglovePublishRecordingPolicySource
    {
        bool FoxgloveLog_ShouldRecord(int topicIndex);
        void FoxgloveLog_MarkRecorded(int topicIndex);
    }

    public interface ITerunWebSocketCaptureSource
    {
        void FoxgloveLog_SetWebSocketEncoding(int topicIndex, TerunEncoding encoding);
    }

    public interface IFoxglovePublishOriginSource
    {
        bool FoxgloveLog_CanPublishOrigin(int topicIndex, bool explicitTrigger);
    }

    public interface IFoxgloveLogPolicySource
    {
        bool FoxgloveLog_ShouldPublish(int topicIndex, double nowSeconds);
        void FoxgloveLog_MarkPublished(int topicIndex, double nowSeconds);
    }

    public interface IFoxgloveLogConditionSource
    {
        bool FoxgloveLog_CanPublish(int topicIndex);
    }
}";

        internal static System.Collections.Generic.List<LiteralExpressionSyntax> ExtractDescriptorChunkLiteralTokens(string source)
        {
            var tree = CSharpSyntaxTree.ParseText(source, path: "DescriptorCarrierChunkProbe.g.cs");
            var parseErrors = tree.GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToArray();
            Assert.Empty(parseErrors);

            return tree.GetRoot()
                .DescendantNodes()
                .OfType<VariableDeclaratorSyntax>()
                .Where(declarator => declarator.Identifier.ValueText.StartsWith("DescriptorJsonPart", StringComparison.Ordinal))
                .Select(declarator => declarator.Initializer?.Value as LiteralExpressionSyntax)
                .Where(literal => literal != null && literal.IsKind(SyntaxKind.StringLiteralExpression))
                .ToList();
        }

        internal static JObject ParseGeneratedDescriptorJson(GeneratorDriverRunResult runResult)
        {
            var carrierTree = Assert.Single(
                runResult.GeneratedTrees,
                tree => tree.FilePath.EndsWith("TerunGeneratedDescriptorInfo.g.cs", StringComparison.Ordinal));
            var json = CompileAndReadDescriptorCarrierJson(carrierTree.GetText().ToString(), "Plan228DescriptorProbe");
            return JObject.Parse(json);
        }

        internal static string CompileAndReadDescriptorCarrierJson(string carrierSource, string assemblyName)
        {
            var tree = CSharpSyntaxTree.ParseText(carrierSource, path: "DescriptorCarrier.g.cs");
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path));

            var compilation = CSharpCompilation.Create(
                assemblyName + "_" + Guid.NewGuid().ToString("N"),
                new[] { tree },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            using var image = new MemoryStream();
            var emit = compilation.Emit(image);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));

            var assembly = Assembly.Load(image.ToArray());
            var carrierType = assembly.GetType(
                "Unity.FoxgloveSDK.Generated.TerunGeneratedDescriptorInfo",
                throwOnError: true);
            var field = carrierType.GetField("DescriptorJson", BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(field);
            Assert.True(field.IsInitOnly);
            return (string)field.GetValue(null);
        }
    }
}
