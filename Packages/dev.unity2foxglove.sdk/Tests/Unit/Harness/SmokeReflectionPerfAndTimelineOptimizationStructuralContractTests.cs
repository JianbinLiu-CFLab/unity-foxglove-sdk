// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, JSON, XML, and comment-trivia structural contracts for R2FU smoke/typed-binding safety, sensor validation hardening, performance metadata scoping, combined FoxRun reflection scans, and cursor CORS caching.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for R2FU real-project smoke and typed publisher bindings,
    /// sensor validation robustness, performance threshold scoping, combined FoxRun reflection
    /// scans, and cursor endpoint CORS/response optimizations.
    /// </summary>
    public sealed class SmokeReflectionPerfAndTimelineOptimizationStructuralContractTests
    {
        /// <summary>
        /// Verifies distro-neutral Phase127 smoke runtime root checks, idempotent cleanup warnings,
        /// Phase132 CameraInfo distortion arrays, and thread-safe R2FU custom publisher token reuse.
        /// </summary>
        [Fact]
        public void RealProjectSmokeAndTypedPublisherBindingContractsHold()
        {
            var p127 = ParseTree(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var p127Strings = GatherStringValues(p127);
            Assert.Contains(p127Strings, s => s.IndexOf("dev.unity2foxglove.ros2forunity.runtime.", StringComparison.Ordinal) >= 0);
            Assert.Contains(p127Strings, s => s.IndexOf("/runtime/ros2forunity", StringComparison.Ordinal) >= 0);
            var cleanedUp = FindFieldDeclarator(p127, "_cleanedUp");
            var cleanedDecl = Assert.IsType<FieldDeclarationSyntax>(cleanedUp.Parent.Parent);
            Assert.DoesNotContain(cleanedDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.NotNull(cleanedUp.Initializer);
            Assert.True(cleanedUp.Initializer.Value.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Contains(p127.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "_cleanedUp");
            Assert.True(HasCall(p127, "WarnCleanupFailure", "\"subscription\"", "ex"));

            foreach (var rel in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 Standard Message Expansion/Phase132StandardCameraSource.cs",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 Standard Message Expansion/Phase132StandardCameraSource.cs",
            })
            {
                var tree = ParseTree(rel, "UNITY_5_3_OR_NEWER", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
                Assert.Contains(tree.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "D" && a.Right.ToString() == "new double[5]");
            }

            var binding = ParseTree(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2CustomPublisherBinding.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var bindingComments = GatherCommentTrivia(binding);
            Assert.Contains(bindingComments, c => c.IndexOf("Main-thread typed-bus binding", StringComparison.Ordinal) >= 0);
            Assert.Contains(bindingComments, c => c.IndexOf("only on the Unity main thread", StringComparison.Ordinal) >= 0);
            Assert.Contains(bindingComments, c => c.IndexOf("never participates in ROS executor callbacks", StringComparison.Ordinal) >= 0);

            var tryStart = FindMethod(binding, "TryStart");
            Assert.True(HasCall(tryStart, "_backend.Register<TEnvelope>", "_contract", "_qos"));
            Assert.Contains(tryStart.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_token" && a.Right.ToString() == "registration.Token");

            var publish = FindMethod(binding, "PublishPayload");
            Assert.True(HasCall(publish, "Volatile.Read", "ref _token"));
            Assert.True(HasCall(publish, "_backend.TryPublish", "token", "mapped"));
        }

        /// <summary>
        /// Verifies sensor validation ray counters, reflection assembly scanning, YAML field-order
        /// independence, partial publisher aggregation, and bounded property extraction.
        /// </summary>
        [Fact]
        public void SensorValidationHardeningContractsHold()
        {
            var p138 = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138Validation.cs");
            Assert.Contains(p138.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "validatedCount"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "0");
            Assert.Contains(p138.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>(),
                p => p.IsKind(SyntaxKind.PostIncrementExpression) && p.Operand.ToString() == "validatedCount");
            Assert.Contains(p138.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "validatedCount"
                    && b.Right.ToString() == "expectedSampledRays");

            var p138b = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138BValidation.cs");
            Assert.Contains(p138b.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "validatedDirections"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "0");
            Assert.Contains(p138b.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "validatedDirections"
                    && b.Right.ToString() == "limit");
            Assert.Contains(GatherStringValues(p138b),
                s => s.IndexOf("TryGetRay returned every sampled Mid-360 ray", StringComparison.Ordinal) >= 0);

            var p138m = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138MValidation.cs");
            Assert.True(HasCall(p138m, "AppDomain.CurrentDomain.GetAssemblies"));

            var p138i = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138IValidation.cs");
            var verifySelfHits = FindMethod(p138i, "VerifyVirtualLidarIgnoresDemoVehicleSelfHits");
            Assert.True(HasCall(verifySelfHits, "smokeScene.Contains", "\"m_Layer: 2\"", "StringComparison.Ordinal"));
            Assert.True(HasCall(verifySelfHits, "smokeScene.Contains", "\"m_Name: Vehicle\"", "StringComparison.Ordinal"));
            var p138iStrings = GatherStringValues(p138i);
            Assert.NotNull(FindMethod(p138i, "ReadPointCloudPublisherSources"));
            Assert.Contains("FoxglovePointCloudPublisher*.cs", p138iStrings);

            var p138s = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138SValidation.cs");
            var extractProp = FindMethod(p138s, "ExtractProperty");
            Assert.Contains(extractProp.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "semicolon"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "source.IndexOf(';', index + signature.Length)");
            Assert.Contains(extractProp.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "brace"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "source.IndexOf('{', index + signature.Length)");
            Assert.Contains(extractProp.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>(),
                p => p.IsKind(SyntaxKind.PostDecrementExpression) && p.Operand.ToString() == "depth");
        }

        /// <summary>
        /// Verifies --serve CI guarding, performance threshold metadata scoping, and math stubs
        /// in the performance benchmark project.
        /// </summary>
        [Fact]
        public void ServeCiGuardAndPerformanceScopeMetadataContractsHold()
        {
            var mainCore = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Program/MainCore.cs");
            Assert.Contains(mainCore.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "IsCiEnvironment()"
                    && s.Statement.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(
                        l => l.IsKind(SyntaxKind.StringLiteralExpression)
                            && l.Token.ValueText.IndexOf("--serve is manual-only", StringComparison.Ordinal) >= 0));
            var isCi = FindMethod(mainCore, "IsCiEnvironment");
            var ciVars = GatherStringValues(isCi);
            Assert.Contains("GITHUB_ACTIONS", ciVars);
            Assert.Contains("TF_BUILD", ciVars);

            var perfResult = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Performance/PerformanceResult.cs");
            Assert.Contains(perfResult.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Type.ToString() == "string"
                    && p.Identifier.ValueText == "transportScope");
            Assert.Contains(perfResult.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Type.ToString() == "string"
                    && p.Identifier.ValueText == "calibratedOn");

            var perfRunner = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Performance/PerformanceRunner.cs");
            var defaultScope = FindFieldDeclarator(perfRunner, "DefaultTransportScope");
            Assert.NotNull(defaultScope.Initializer);
            Assert.Contains("FakePerformanceTransport serialization/dispatch path only", ExtractString(defaultScope.Initializer.Value), StringComparison.Ordinal);

            var perfProgram = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Performance/Program.cs");
            Assert.Contains(GatherStringValues(perfProgram),
                s => s.IndexOf("Performance transport:", StringComparison.Ordinal) >= 0);
            Assert.Contains(perfProgram.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "thresholdCalibratedOn");

            var thresholdsText = File.ReadAllText(ResolveFile("Packages/dev.unity2foxglove.sdk/Tests/Performance/performance-thresholds.json"));
            using (var doc = JsonDocument.Parse(thresholdsText))
            {
                var scope = doc.RootElement.GetProperty("transportScope").GetString();
                var calibrated = doc.RootElement.GetProperty("calibratedOn").GetString();
                Assert.Contains("excludes ManagedWsBackend sockets and TLS", scope, StringComparison.Ordinal);
                Assert.False(string.IsNullOrWhiteSpace(calibrated));
            }

            var perfCsproj = XDocument.Load(ResolveFile("Packages/dev.unity2foxglove.sdk/Tests/Performance/FoxgloveSdk.Performance.csproj"));
            Assert.Contains(
                perfCsproj.Descendants().Where(e => e.Name.LocalName == "Compile").Select(e => (string)e.Attribute("Include")),
                inc => inc != null && inc.Replace('\\', '/').EndsWith("UnityEngineMathTypes.cs", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies combined FoxRun/FoxService reflection scanning, zero-list payload expression
        /// emission, and hash-based source generator DLL freshness checks.
        /// </summary>
        [Fact]
        public void CombinedReflectionScanAndGeneratorFreshnessContractsHold()
        {
            var codeGen = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs");
            var generate = codeGen.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "GenerateSourceFiles"
                    && m.Body != null
                    && m.Body.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v => v.Identifier.ValueText == "byClass"));
            Assert.Contains(generate.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "editorScan"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "ScanFoxRunMembersAndServices(ignoreReflectionTypeLoadExceptions: false)");
            Assert.Contains(generate.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "scan"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "editorScan.FoxRun");
            Assert.Contains(generate.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "serviceScan"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "editorScan.Services");
            Assert.Contains(generate.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "foxRunTypes" && a.Right.ToString() == "editorScan.FoxRunTypes");

            var scanner = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunAssemblyScanner.cs");
            var combined = FindMethod(scanner, "ScanFoxRunMembersAndServices");
            Assert.Contains(combined.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "VisitLoadedFoxRunComponentTypes"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].ToString() == "ignoreReflectionTypeLoadExceptions");
            Assert.Contains(combined.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "members"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "ScanType(type)");
            Assert.Contains(combined.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "methods"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "ScanServiceType(type)");
            Assert.True(HasCall(combined, "BuildFoxServiceScanResult", "serviceEntries"));
            var sharedVisit = FindMethod(scanner, "VisitLoadedFoxRunComponentTypes");
            Assert.Single(sharedVisit.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression is MemberAccessExpressionSyntax access
                    && access.Name.Identifier.ValueText == "GetAssemblies");
            Assert.Contains(sharedVisit.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "ReflectionTypeLoadException");

            var emitter = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs");
            var payloadExpr = FindMethod(emitter, "PayloadExpr");
            Assert.Contains(payloadExpr.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "fields[j].JsonFieldName");

            var validatorLines = File.ReadAllLines(ResolveFile("Scripts/package/validate_source_generator_dll/cli.py"));
            Assert.Contains(validatorLines, l => l.Trim() == "built_hash = sha256(built_artifacts[name])");
            Assert.Contains(validatorLines, l => l.Trim() == "checked_hash = sha256(checked_in)");
            Assert.Contains(validatorLines, l => l.Trim() == "if built_hash != checked_hash:");
        }

        /// <summary>
        /// Verifies cursor endpoint pre-encoded responses, pooled request body buffers, single
        /// CorsDecision resolution per handled request, and CORS header forwarding without
        /// rescanning allowed origins.
        /// </summary>
        [Fact]
        public void CursorEndpointPreencodedResponseAndCorsCacheContractsHold()
        {
            var endpoint = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            foreach (var name in new[] { "AcceptedCursorResponseBytes", "DuplicateCursorResponseBytes" })
            {
                var field = FindFieldDeclarator(endpoint, name);
                var decl = Assert.IsType<FieldDeclarationSyntax>(field.Parent.Parent);
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            }

            var readBody = FindMethod(endpoint, "ReadBody");
            Assert.Contains(readBody.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "maxBodyBytes"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "generation.Options.MaxBodyBytes");
            Assert.True(HasCall(readBody, "ArrayPool<byte>.Shared.Rent", "maxBodyBytes + 1"));
            Assert.Contains(readBody.DescendantNodes().OfType<FinallyClauseSyntax>(),
                f => HasCall(f.Block, "ArrayPool<byte>.Shared.Return", "buffer"));

            var corsStruct = endpoint.DescendantNodes().OfType<StructDeclarationSyntax>()
                .First(s => s.Identifier.ValueText == "CorsDecision");
            Assert.Contains(corsStruct.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(corsStruct.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));

            var resolveCors = FindMethod(endpoint, "ResolveCors");
            Assert.Equal("CorsDecision", resolveCors.ReturnType.ToString());
            Assert.Contains(resolveCors.ParameterList.Parameters,
                p => p.Type.ToString() == "WorkerGeneration" && p.Identifier.ValueText == "generation");

            var handle = FindMethod(endpoint, "Handle");
            Assert.Single(handle.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == "ResolveCors"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].ToString() == "generation"
                    && i.ArgumentList.Arguments[1].ToString() == "context.Request"));
            Assert.True(HasCall(handle, "TryWrite", "context", "202", "AcceptedCursorResponseBytes", "cors"));
            Assert.True(HasCall(handle, "TryWrite", "context", "204", "string.Empty", "cors"));

            var tryWriteBytes = endpoint.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "TryWrite"
                    && m.ParameterList.Parameters.Count == 4
                    && m.ParameterList.Parameters[2].Type.ToString() == "byte[]"
                    && m.ParameterList.Parameters[3].Type.ToString() == "CorsDecision");
            Assert.Contains(tryWriteBytes.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "cors.ResponseOrigin");
            Assert.DoesNotContain(tryWriteBytes.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "IsCorsOriginAllowed");
        }

        private static List<string> GatherStringValues(SyntaxNode root)
        {
            var results = new List<string>();
            foreach (var token in root.DescendantTokens())
            {
                if (token.IsKind(SyntaxKind.StringLiteralToken)
                    || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                {
                    results.Add(token.ValueText);
                }
            }

            return results;
        }

        private static List<string> GatherCommentTrivia(SyntaxNode root)
        {
            return root.DescendantTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                .Select(t => t.ToFullString())
                .ToList();
        }

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && (expectedArgs.Length == 0
                        || (i.ArgumentList.Arguments.Count == expectedArgs.Length
                            && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok))));
        }

        private static string ExtractString(ExpressionSyntax expr)
        {
            return expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression)
                ? lit.Token.ValueText
                : null;
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
        }
    }
}
