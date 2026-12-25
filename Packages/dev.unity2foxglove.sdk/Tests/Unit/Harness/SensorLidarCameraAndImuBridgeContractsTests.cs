// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class SensorLidarCameraAndImuBridgeContractsTests
    {
        private static readonly string P44SlRepoRoot = P44SlFindRepoRoot();

        [Fact]
        public void SensorKinematicsVideoDiagAndBuilderContractsHold()
        {
            var converter = P44SlParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Utilities/CoordinateConverter.cs");
            var angularMethod = converter.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "UnityToFoxgloveAngularVelocity");
            Assert.Contains(
                angularMethod.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "UnityEngine.Vector3"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 3
                    && o.ArgumentList.Arguments[0].Expression.ToString() == "-angular.z"
                    && o.ArgumentList.Arguments[1].Expression.ToString() == "angular.x"
                    && o.ArgumentList.Arguments[2].Expression.ToString() == "-angular.y");

            var virtualImu = P44SlParse("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            var createSample = virtualImu.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "CreateSample");
            Assert.Contains(
                createSample.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("UnityToFoxgloveAngularVelocity", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "angularBody");
            Assert.Contains(
                virtualImu.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Update" && m.ParameterList.Parameters.Count == 0);

            var scheduler = P44SlParse("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            Assert.Contains(
                scheduler.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "LidarScanTiming.AcquisitionOffsetSeconds"
                    && i.ArgumentList.Arguments.Any(a => a.ToString().Contains("timeOffset", StringComparison.Ordinal))
                    && i.ArgumentList.Arguments.Any(a => a.ToString().Contains("fixedDeltaTimeSeconds", StringComparison.Ordinal)));

            var subReg = P44SlParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Registries/SubscriptionRegistry.cs");
            Assert.Contains(
                subReg.DescendantNodes().OfType<GenericNameSyntax>(),
                g => g.ToString() == "Dictionary<uint, HashSet<(uint clientId, uint subscriptionId)>>");

            var videoPipe = P44SlParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs");
            var submitVideo = videoPipe.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "SubmitVideoFrame");
            Assert.Contains(
                submitVideo.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "captureWidth" && v.Initializer?.Value.ToString() == "identity.Width");
            Assert.Contains(
                submitVideo.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "captureHeight" && v.Initializer?.Value.ToString() == "identity.Height");

            var camDiag = P44SlParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraPublishDiagnostics.cs");
            Assert.Contains(
                camDiag.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("[Foxglove][VideoDiag]", StringComparison.Ordinal));
            var diagInterpolated = string.Concat(
                camDiag.DescendantNodes().OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText));
            Assert.Contains("dimensionMismatch", diagInterpolated, StringComparison.Ordinal);
            Assert.Contains("videoSubmitMs", diagInterpolated, StringComparison.Ordinal);
            Assert.Contains("videoDrainMs", diagInterpolated, StringComparison.Ordinal);

            var bin = P44SlParse("Packages/dev.unity2foxglove.sdk/Runtime/Protocol/BinaryEncoding.cs");
            Assert.Contains(
                bin.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "Ros1EncodingBytes"));
            var cachedSvcEnc = bin.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "GetCachedServiceEncodingBytes");
            Assert.Contains(
                cachedSvcEnc.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "string.Equals"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "encoding"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "\"ros1\""
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "StringComparison.Ordinal");

            var packedBuilder = P44SlParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");
            Assert.Contains(
                packedBuilder.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Build"
                    && m.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && m.Modifiers.Any(SyntaxKind.StaticKeyword)
                    && m.ReturnType.ToString() == "PointCloudPackedData"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "PointCloudFrame");

            var nativePackedBuilder = P44SlParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PackedPointCloudDataBuilder.cs");
            Assert.Contains(
                nativePackedBuilder.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "BuildVirtualLidarFullStride"
                    && m.Modifiers.Any(SyntaxKind.InternalKeyword)
                    && m.Modifiers.Any(SyntaxKind.StaticKeyword)
                    && m.ReturnType.ToString() == "PointCloudPackedData");

            var timeUtil = P44SlParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/MessageDefinitions/FoxgloveTimeUtil.cs");
            var nowUnix = timeUtil.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "NowUnixTimeNs");
            Assert.Contains(
                nowUnix.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Stopwatch.GetTimestamp");

            var pcMsgBuilder = P44SlParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Builders/PointCloudMessageBuilder.cs");
            var pcTrivia = string.Concat(pcMsgBuilder.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.Contains("already copied these bytes", pcTrivia, StringComparison.Ordinal);

            var camCal = P44SlParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Builders/CameraCalibrationMessageBuilder.cs");
            var camCalMethods = camCal.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("CreateAutoIntrinsicsProtobuf", camCalMethods);
            Assert.Contains("CreateAutoIntrinsicsArrays", camCalMethods);

            var foxJson = P44SlParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunJsonSchemaBuilder.cs");
            var foxJsonTrivia = string.Concat(foxJson.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.Contains("JSON has no NaN/Infinity literal", foxJsonTrivia, StringComparison.Ordinal);

            var csproj = XDocument.Load(P44SlPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compiled = csproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Phase164_13Validation.cs", compiled);
            Assert.Contains("Phase163_13Validation.cs", compiled);
        }

        [Fact]
        public void PublisherLifecycleMediaFoundationAndCertDistributorContractsHold()
        {
            var pubBase = P44SlParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var onEnable = pubBase.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "OnEnable");
            var assigns = onEnable.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression))
                .ToList();
            Assert.Contains(assigns, a => a.Left.ToString() == "_publishRateState" && a.Right.ToString() == "default");
            Assert.Contains(assigns, a => a.Left.ToString() == "_lastEncodingFallbackWarningKey" && a.Right.ToString() == "0");
            Assert.Contains(assigns, a => a.Left.ToString() == "_lastEncodingMismatchWarningKey" && a.Right.ToString() == "0");
            Assert.Contains(assigns, a => a.Left.ToString() == "_lastPublishTopicWarningKey" && a.Right.ToString() == "null");
            Assert.Contains(assigns, a => a.Left.ToString() == "_lastOrdinaryTransportWarningKey" && a.Right.ToString() == "null");

            var mfTrees = P44SlParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs");
            Assert.Contains(
                mfTrees.SelectMany(t => t.DescendantNodes().OfType<FieldDeclarationSyntax>()),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "int"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_maxOutputQueue"
                        && v.Initializer?.Value.ToString() == "4"));
            var mfStart = mfTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == "Start" && m.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.Contains(
                mfStart.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)),
                a => a.Left.ToString() == "_maxOutputQueue"
                    && a.Right.ToString() == "Math.Max(1, _options.MaxOutputQueue)");
            var mfStop = mfTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == "Stop" && m.ParameterList.Parameters.Count == 1);
            Assert.Contains(
                mfStop.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)),
                a => a.Left.ToString() == "_maxOutputQueue" && a.Right.ToString() == "4");
            var mfEnqueue = mfTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == "EnqueueAccessUnit");
            Assert.Contains(
                mfEnqueue.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "_outputCount >= _maxOutputQueue");

            var dist = P44SlParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/Security/FoxgloveCertificateDistributor.cs");
            Assert.Contains(
                dist.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                    && f.Declaration.Type.ToString() == "int"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "MaxConcurrentClients"
                        && v.Initializer?.Value.ToString() == "10"));
            Assert.Contains(
                dist.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.Increment"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].ToString() == "ref _activeClientHandlers");
            Assert.Contains(
                dist.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.Decrement"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].ToString() == "ref _activeClientHandlers");
            var distInterp = string.Concat(
                dist.DescendantNodes().OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText));
            Assert.Contains("Rejected certificate distributor client because active client limit", distInterp, StringComparison.Ordinal);

            var csproj = XDocument.Load(P44SlPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.Contains(
                csproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), "Phase164_16Validation.cs", StringComparison.Ordinal));
        }

        private static string P44SlPath(string relativePath)
            => Path.Combine(P44SlRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static CompilationUnitSyntax P44SlParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P44SlPath(relativePath))).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> P44SlParseWithPartials(string relativePath)
        {
            var full = P44SlPath(relativePath);
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetCompilationUnitRoot()
            };
            var dir = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            if (dir != null)
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
                {
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(sibling)).GetCompilationUnitRoot());
                }
                var decomposed = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposed))
                {
                    foreach (var part in Directory.GetFiles(decomposed, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                    {
                        list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(part)).GetCompilationUnitRoot());
                    }
                }
            }
            return list;
        }

        private static string P44SlFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
