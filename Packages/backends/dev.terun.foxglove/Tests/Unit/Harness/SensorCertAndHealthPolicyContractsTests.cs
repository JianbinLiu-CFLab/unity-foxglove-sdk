// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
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
    public sealed class SensorCertAndHealthPolicyContractsTests
    {
        private static readonly string SensorCertHealthRepoRoot = SensorCertHealthFindRepoRoot();

        [Fact]
        public void VirtualImuOverrideQueueAndDispatchContractsHold()
        {
            var imuRoot = SensorCertHealthParse("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            SensorCertHealthAssertMutableField(imuRoot, "_initialized", "bool");
            SensorCertHealthAssertMutableField(imuRoot, "_nextDroppedSamplesLogTime", "double");

            Assert.True(imuRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "_globalPhysicsRateHzOverride > 0"));
            Assert.True(imuRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression is MemberAccessExpressionSyntax ma
                && ma.Name.Identifier.ValueText == "NormalizeRateHz"
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].ToString() == "_globalPhysicsRateHzOverride"));
            Assert.True(imuRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "Time.unscaledTimeAsDouble"));

            var fixedUpdate = SensorCertHealthFindMethod(imuRoot, "FixedUpdate");
            Assert.True(fixedUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "ImuSubStep.PlanTickSamples"));

            var update = SensorCertHealthFindMethod(imuRoot, "Update");
            Assert.True(update.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_nativeFrameDispatch.Invoke"));
        }

        [Fact]
        public void CertificateGeneratorUsesPairTransactionAndValidMeta()
        {
            var genRoot = SensorCertHealthParse("Packages/backends/dev.terun.foxglove/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs");
            Assert.True(genRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "FoxgloveCertificatePairTransaction.Begin"));
            Assert.True(genRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "transaction.PfxTempPath"));
            Assert.True(genRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "transaction.RootCaTempPath"));
            Assert.True(genRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "transaction.Commit"
                    && inv.ArgumentList.Arguments.Count == 0));

            var csprojPath = Path.Combine(SensorCertHealthRepoRoot, "Packages/backends/dev.terun.foxglove/Tests/Unit/FoxgloveSdk.UnitTests.csproj".Replace('/', Path.DirectorySeparatorChar));
            var includes = XDocument.Load(csprojPath).Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => ((string)e.Attribute("Include") ?? string.Empty).Replace('\\', '/'))
                .ToArray();
            Assert.Contains("../../Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs", includes);

            var metaLines = SensorCertHealthReadText("Packages/backends/dev.terun.foxglove/Editor/Certificates/FoxgloveCertificatePairTransaction.cs.meta")
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            var guidLine = Assert.Single(metaLines, l => l.StartsWith("guid:", StringComparison.Ordinal));
            var guid = guidLine.Substring("guid:".Length).Trim();
            Assert.True(Guid.TryParseExact(guid, "N", out _), "Expected valid 32-hex GUID in FoxgloveCertificatePairTransaction.cs.meta.");
            Assert.True(metaLines.Any(l => string.Equals(l, "MonoImporter:", StringComparison.Ordinal)));
        }

        [Fact]
        public void CameraHealthDiagnosticsSidecarAndModeResetContractsHold()
        {
            var diagRoot = SensorCertHealthParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Diagnostics.cs");
            Assert.NotNull(SensorCertHealthFindMethod(diagRoot, "AllowCameraCaptureBySourceRate"));
            Assert.True(diagRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "RecordRateSkip"
                    && inv.ArgumentList.Arguments.Count == 0));

            var ifaceRoot = SensorCertHealthParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/ICameraVideoEncoderSidecar.cs");
            var props = ifaceRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Select(p => p.Identifier.ValueText)
                .ToArray();
            Assert.Contains("OutputQueueDepth", props);
            Assert.Contains("MaxOutputQueue", props);

            var editorRoot = SensorCertHealthParse("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var applyBlocks = editorRoot.DescendantNodes().OfType<BlockSyntax>()
                .Where(b => b.Statements.Count >= 3)
                .ToArray();
            Assert.True(applyBlocks.Any(b =>
            {
                for (var i = 0; i <= b.Statements.Count - 3; i++)
                {
                    if (b.Statements[i].ToString() == "ApplyTopicForModeChange(_topic, oldMode, newMode);"
                        && b.Statements[i + 1].ToString() == "ResetFfmpegCheck();"
                        && b.Statements[i + 2].ToString() == "ResetOpenH264Check();")
                        return true;
                }
                return false;
            }));
        }

        private static void SensorCertHealthAssertMutableField(SyntaxNode root, string fieldName, string typeName)
        {
            var field = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
            Assert.True(field.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.DoesNotContain(field.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword)
                || m.IsKind(SyntaxKind.ReadOnlyKeyword)
                || m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal(typeName, field.Declaration.Type.ToString());
        }

        private static MethodDeclarationSyntax SensorCertHealthFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static SyntaxNode SensorCertHealthParse(string relativePath)
            => CSharpSyntaxTree.ParseText(SensorCertHealthReadText(relativePath)).GetRoot();

        private static string SensorCertHealthReadText(string relativePath)
        {
            var full = Path.Combine(SensorCertHealthRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string SensorCertHealthFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}
