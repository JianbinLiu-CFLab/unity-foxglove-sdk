// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class SensorClockAndDiagnosticsContractsTests
    {
        private static readonly string SensorDiagRepoRoot = SensorDiagFindRepoRoot();

        [Fact]
        public void McapDecoderServerLidarAndEncoderGuardsHold()
        {
            var decodedRoot = SensorDiagParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDecodedDataLoaderTypes.cs");
            var decodedClass = decodedRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "McapDecodedMessage");
            SensorDiagAssertField(decodedClass, "_problems", "List<McapDecodeProblem>", SyntaxKind.PrivateKeyword, expectReadOnly: false);
            var problemsProp = decodedClass.Members.OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "Problems");
            Assert.NotNull(problemsProp.AccessorList);
            var getter = problemsProp.AccessorList.Accessors.Single(a => a.IsKind(SyntaxKind.GetAccessorDeclaration));
            var setter = problemsProp.AccessorList.Accessors.Single(a => a.IsKind(SyntaxKind.SetAccessorDeclaration));
            Assert.Equal("_problems ?? (_problems = new List<McapDecodeProblem>())", getter.ExpressionBody?.Expression.ToString());
            Assert.Equal("_problems = value", setter.ExpressionBody?.Expression.ToString());

            var httpRoot = SensorDiagParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapHttpServer.cs");
            var ctor = httpRoot.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single(c =>
                c.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && c.ParameterList.Parameters.Count == 1
                && c.ParameterList.Parameters[0].Type.ToString() == "RemoteMcapHttpOptions");
            Assert.True(ctor.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                v.Identifier.ValueText == "stop"
                && v.Initializer != null
                && v.Initializer.Value is ObjectCreationExpressionSyntax oc
                && oc.Type.ToString() == "CancellationTokenSource"));
            Assert.True(SensorDiagHasInvocation(ctor, "stop.Dispose"));
            Assert.True(ctor.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>().Any(ca =>
                ca.Expression.ToString() == "listener"
                && ca.WhenNotNull.ToString() == ".Close()"));
            var httpComments = SensorDiagGatherComments(httpRoot);
            Assert.Contains("can block for up to 500 ms", httpComments, StringComparison.Ordinal);
            var isListeningAsync = SensorDiagFindMethod(httpRoot, "IsListeningAsync");
            Assert.True(isListeningAsync.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)));
            Assert.True(isListeningAsync.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.True(isListeningAsync.Modifiers.Any(m => m.IsKind(SyntaxKind.AsyncKeyword)));
            Assert.Equal("Task<bool>", isListeningAsync.ReturnType.ToString());
            Assert.True(SensorDiagHasInvocation(isListeningAsync, "Task.WhenAny", "connect", "timeout"));

            var lidarRoot = SensorDiagParse("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/LidarScanDiagnostics.cs");
            SensorDiagAssertField(lidarRoot, "_scans", "int", SyntaxKind.PrivateKeyword, expectReadOnly: false);
            Assert.True(lidarRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "_scans < LogIntervalTicks"));
            Assert.True(lidarRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                v.Identifier.ValueText == "divisor"
                && v.Initializer != null
                && v.Initializer.Value.ToString() == "Math.Max(1, _scans)"));

            var ffmpegRoot = SensorDiagParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/FfmpegH265EncoderOptions.cs");
            var createStartInfo = ffmpegRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "CreateStartInfo" && m.ParameterList.Parameters.Count == 2);
            Assert.True(createStartInfo.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "!Validate(out var error)"));
        }

        [Fact]
        public void VirtualImuSystemInfoAndCameraCalibrationCacheContractsHold()
        {
            var imuRoot = SensorDiagParse("Packages/backends/dev.terun.foxglove/Editor/Sensors/VirtualImuEditor.cs");
            var showAdvanced = SensorDiagAssertField(imuRoot, "_showAdvancedImuModel", "bool", SyntaxKind.PrivateKeyword, expectReadOnly: false);
            Assert.Null(showAdvanced.Declaration.Variables.Single(v => v.Identifier.ValueText == "_showAdvancedImuModel").Initializer);
            var onEnable = SensorDiagFindMethod(imuRoot, "OnEnable");
            Assert.True(SensorDiagHasInvocation(onEnable, "CacheProperties"));
            SensorDiagAssertField(imuRoot, "_orientationCovarianceElements", "SerializedProperty[]", SyntaxKind.PrivateKeyword, expectReadOnly: true);
            var cacheProps = SensorDiagFindMethod(imuRoot, "CacheProperties");
            Assert.True(SensorDiagHasInvocation(cacheProps, "CacheCovarianceElements", "_orientationCovarianceProperty", "_orientationCovarianceElements"));

            var sysInfoRoot = SensorDiagParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxgloveSystemInfoPublisher.cs");
            var update = SensorDiagFindMethod(sysInfoRoot, "Update");
            Assert.True(update.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Equal("void", update.ReturnType.ToString());
            Assert.True(update.DescendantNodes().OfType<IfStatementSyntax>().Any(ifs =>
                ifs.Condition.ToString() == "!EnsureManagerAvailable()"
                && ifs.Statement is ReturnStatementSyntax));

            var calRoot = SensorDiagParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraCalibrationPublisher.cs");
            SensorDiagAssertMatrixField(calRoot, "_k", "9");
            SensorDiagAssertMatrixField(calRoot, "_r", "9");
            SensorDiagAssertMatrixField(calRoot, "_p", "12");
            SensorDiagAssertField(calRoot, "_cachedMainCamera", "Camera", SyntaxKind.PrivateKeyword, expectReadOnly: false);
            var build = SensorDiagFindMethod(calRoot, "BuildCalibration");
            Assert.True(SensorDiagHasInvocation(build, "WriteMatrices", "fx", "fy", "cx", "cy"));
            var resolve = SensorDiagFindMethod(calRoot, "ResolveSourceCamera");
            Assert.True(resolve.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "now < _nextMainCameraResolveTime"));
            Assert.True(resolve.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left.ToString() == "_cachedMainCamera"
                && a.Right.ToString() == "Camera.main"));
        }

        [Fact]
        public void ManifestChannelCameraWarningAndLidarProbeContractsHold()
        {
            var manifestRoot = SensorDiagParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapOfficialManifestSerializer.cs");
            Assert.True(manifestRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword))
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "MaxDateTimeOffsetUnixSeconds")));
            Assert.True(manifestRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "seconds > MaxDateTimeOffsetUnixSeconds"));

            var channelsRoot = SensorDiagParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Channels.cs");
            Assert.True(channelsRoot.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Any(u => u.Name.ToString() == "System.Threading"));
            var validateGen = SensorDiagFindMethod(channelsRoot, "ValidateChannelSessionGeneration");
            Assert.True(SensorDiagHasInvocation(validateGen, "Volatile.Read", "ref _connectionState.ChannelSessionGeneration"));

            var camRoot = SensorDiagParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            SensorDiagAssertField(camRoot, "_cameraHealthLimitWarningIssued", "bool", SyntaxKind.PrivateKeyword, expectReadOnly: false);

            var diagRoot = SensorDiagParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Diagnostics.cs");
            var warnMethod = SensorDiagFindMethod(diagRoot, "WarnIfCameraHealthLimitsInvalid");
            Assert.True(warnMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "Debug.LogWarning"
                && inv.ArgumentList.Arguments.Any(arg =>
                    arg.Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText.Contains("Camera health queue limits must be positive", StringComparison.Ordinal))));

            var lidarTestsRoot = SensorDiagParse("Packages/backends/dev.terun.foxglove/Tests/Unit/Sensors/LidarProfileAndPatternTests.cs");
            foreach (var name in new[] { "RosetteAzimuthFrequencyRatio", "RosettePositiveAzimuthProbeFrequency", "RosettePositiveElevationProbeFrequency" })
            {
                Assert.True(lidarTestsRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword))
                    && f.Declaration.Type.ToString() == "double"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == name)));
            }
        }

        private static void SensorDiagAssertMatrixField(SyntaxNode root, string name, string length)
        {
            var field = SensorDiagAssertField(root, name, "double[]", SyntaxKind.PrivateKeyword, expectReadOnly: true);
            var variable = field.Declaration.Variables.Single(v => v.Identifier.ValueText == name);
            Assert.NotNull(variable.Initializer);
            Assert.Equal("new double[" + length + "]", variable.Initializer.Value.ToString());
        }

        private static FieldDeclarationSyntax SensorDiagAssertField(
            SyntaxNode root, string fieldName, string typeName, SyntaxKind accessKind, bool expectReadOnly)
        {
            var field = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
            Assert.True(field.Modifiers.Any(m => m.IsKind(accessKind)));
            Assert.DoesNotContain(field.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal(expectReadOnly, field.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword)));
            Assert.Equal(typeName, field.Declaration.Type.ToString());
            return field;
        }

        private static MethodDeclarationSyntax SensorDiagFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool SensorDiagHasInvocation(SyntaxNode scope, string target, params string[] expectedArgs)
            => scope.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == target
                && inv.ArgumentList.Arguments.Count == expectedArgs.Length
                && expectedArgs.Select((e, i) => inv.ArgumentList.Arguments[i].ToString() == e).All(x => x));

        private static string SensorDiagGatherComments(SyntaxNode root)
            => string.Join("\n", root.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToString()));

        private static SyntaxNode SensorDiagParse(string relativePath)
        {
            var full = Path.Combine(SensorDiagRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }

        private static string SensorDiagFindRepoRoot()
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
