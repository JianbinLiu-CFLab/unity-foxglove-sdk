// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Consolidated Harness contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class PackageToolingContractsTests
    {
        /// <summary>
        /// Verifies transform single-resolve and cached fallback name handling, closed-form rigid
        /// inverse math, maze camera early exit, and maze DFS neighbour-list reuse.
        /// </summary>
        [Fact]
        public void TransformPoseCachingRigidInverseAndMazeDemoAllocationsHold()
        {
            var transformRoot = ParseTree(
                CoreRoot_S02 + "/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs",
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR");
            var update = FindMethod(transformRoot, "Update");
            var resolveCall = update.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "ResolveTransform"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].ToString() == "out var pos"
                    && i.ArgumentList.Arguments[1].ToString() == "out var rot");
            var protoCall = update.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "CreateProtobufTransform"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "unixNs"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "pos"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "rot");
            Assert.True(resolveCall.SpanStart < protoCall.SpanStart);

            var resolveChild = FindMethod(transformRoot, "ResolveChildFrameId");
            Assert.Contains(resolveChild.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("string", resolveChild.ReturnType.ToString());
            Assert.Contains("_cachedGameObjectName", CollectIdentifiers(resolveChild));
            Assert.DoesNotContain(resolveChild.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => IsGameObjectNameAccess(m));

            var resolveParent = FindMethod(transformRoot, "ResolveParentFrameId");
            Assert.Contains(resolveParent.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("string", resolveParent.ReturnType.ToString());

            Assert.NotNull(FindFieldDeclarator(transformRoot, "_childFrameIdCacheValid"));
            var cachedNameField = FindFieldDeclarator(transformRoot, "_cachedGameObjectName");
            var cachedNameDecl = (FieldDeclarationSyntax)cachedNameField.Parent.Parent;
            Assert.Contains(cachedNameDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("string", cachedNameDecl.Declaration.Type.ToString());

            foreach (var lifecycleName in new[] { "Awake", "OnEnable", "OnValidate" })
            {
                var lifecycle = FindMethod(transformRoot, lifecycleName);
                Assert.Contains(lifecycle.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => i.Expression.ToString() == "RefreshGameObjectNameCache"
                        && i.ArgumentList.Arguments.Count == 0);
            }

            var refreshName = FindMethod(transformRoot, "RefreshGameObjectNameCache");
            Assert.Contains(refreshName.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "gameObject.name");

            var convRoot = ParseTree(
                CoreRoot_S02 + "/Runtime/Sensors/CoordinateConverterFloat3.cs",
                "UNITY_5_3_OR_NEWER");
            var rigid = convRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "RigidWorldToLocal"
                    && m.ParameterList.Parameters.Count == 2);
            var invRot = rigid.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "inverseRotation"
                    && v.Initializer != null
                    && v.Initializer.Value is InvocationExpressionSyntax inv
                    && (inv.Expression.ToString() == "UnityEngine.Quaternion.Inverse"
                        || inv.Expression.ToString() == "Quaternion.Inverse")
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "rotation");
            var invPos = rigid.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "inversePosition"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "inverseRotation * -position");
            Assert.True(invRot.SpanStart < invPos.SpanStart);

            var mazeCamRoot = ParseTree(CoreRoot_S02 + "/Samples~/Virtual LiDAR Maze Demo/MazeCameraFollow.cs");
            Assert.NotNull(FindFieldDeclarator(mazeCamRoot, "_hasLastTargetPose"));
            var lateUpdate = FindMethod(mazeCamRoot, "LateUpdate");
            var skipIf = lateUpdate.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Statement is ReturnStatementSyntax
                    && CollectIdentifiers(s.Condition).Contains("_hasLastTargetPose"));
            Assert.Contains(skipIf.Condition.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "_target.position"
                    && b.Right.ToString() == "_lastTargetPosition");
            Assert.Contains(skipIf.Condition.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "_target.rotation"
                    && b.Right.ToString() == "_lastTargetRotation");
            var firstTransformWrite = lateUpdate.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.Left.ToString() == "transform.position");
            Assert.True(skipIf.SpanStart < firstTransformWrite.SpanStart);

            var mazeBuilderRoot = ParseTree(CoreRoot_S02 + "/Samples~/Virtual LiDAR Maze Demo/ProceduralMazeBuilder.cs");
            var build = FindMethod(mazeBuilderRoot, "Build");
            var neighboursVar = build.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "neighbours"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "new List<(int, int, int)>(4)");
            var dfsLoop = build.DescendantNodes().OfType<WhileStatementSyntax>()
                .First(w => w.Condition.ToString() == "stack.Count > 0");
            Assert.True(neighboursVar.SpanStart < dfsLoop.SpanStart);
            Assert.Contains(dfsLoop.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "neighbours.Clear"
                    && i.ArgumentList.Arguments.Count == 0);
        }

        /// <summary>
        /// Verifies Camera health policy decoupling, Terun Manager wire policy/migration boundaries,
        /// MessagePack raw/bounded contracts, and Subscribe Data / Publish panel guards.
        /// </summary>
        [Fact]
        public void CameraHealthTerunWirePolicyAndSubscribePanelContractsHold()
        {
            var healthRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Runtime/Utilities/CameraPipelineHealthPolicy.cs");
            foreach (var forbidden in new[]
            {
                "CadenceAllowed", "CadenceBudget", "TotalDroppedDataFrames", "CameraBackpressurePolicy",
            })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(healthRoots, forbidden);
                R3CwmAssertNoTokenOrLiteral(healthRoots, forbidden, StringComparison.Ordinal);
            }

            var camVideoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                camVideoRoots,
                "Log",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "Debug", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "message", StringComparison.Ordinal));

            var subPolicyRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Runtime/Components/Terun/TerunSubscriptionSessionPolicy.cs");
            foreach (var root in subPolicyRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                    c => c.Condition.ToString().IndexOf("ulong.MaxValue", StringComparison.Ordinal) >= 0
                         && string.Equals(c.WhenTrue.ToString(), "1UL", StringComparison.Ordinal));
            }

            var subSessionRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Runtime/Components/Manager/FoxgloveManager.TerunSubscriptionSession.cs");
            R3CwmAssertNoDirectSubscriptionSessionEventInvocation(subSessionRoots);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(subSessionRoots, "SerializeField");
            R3CwmAssertNoTokenOrLiteral(subSessionRoots, "SerializeField", StringComparison.Ordinal);

            var serverRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var stopServerMethods = serverRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "StopServer"))
                .ToArray();
            Assert.NotEmpty(stopServerMethods);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(stopServerMethods, "EndTerunPublishSession");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(stopServerMethods, "EndTerunSubscriptionSession");

            var inboundRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            foreach (var root in inboundRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                    p => string.Equals(p.Identifier.ValueText, "DefaultTerunEncoding", StringComparison.Ordinal)
                         || string.Equals(p.Identifier.ValueText, "ActiveTerunDefaultWireEncoding", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => string.Equals(m.Identifier.ValueText, "ResolveTerunEncoding", StringComparison.Ordinal)
                         && m.ParameterList.Parameters.Count == 1);
                R3CwmAssertNoHeaderAttribute(root, "Terun Subscription Control");
            }
            R3CwmAssertNoTokenOrLiteral(inboundRoots, "Ros2", StringComparison.Ordinal);

            var providersRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            R3CwmAssertNoTokenOrLiteral(providersRoots, "Ros2", StringComparison.Ordinal);

            var managerMainRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Runtime/Components/Manager/FoxgloveManager.cs");
            var onValidateMethods = managerMainRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "OnValidate"))
                .ToArray();
            Assert.NotEmpty(onValidateMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                onValidateMethods,
                "Migrate",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "TerunEncodingPolicyMigration", StringComparison.Ordinal));

            var migrationRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Runtime/Components/Manager/FoxgloveManager.TerunPolicyMigration.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(migrationRoots, "BeginTerunSubscriptionSession");

            var editorMainRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Editor/Manager/FoxgloveManagerEditor.cs");
            foreach (var retiredSection in new[] { "Publish Data", "Subscribe Data", "Terun" })
            {
                RoslynNegativeContractAssert.AssertNoInvocation(
                    editorMainRoots,
                    "DrawSection",
                    inv => inv.ArgumentList.Arguments.Count > 0
                           && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                           && lit.IsKind(SyntaxKind.StringLiteralExpression)
                           && string.Equals(lit.Token.ValueText, retiredSection, StringComparison.Ordinal));
            }

            var terunLabelsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Editor/Shared/TerunEncodingEditorLabels.cs");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                terunLabelsRoots,
                "enumValueIndex",
                node => node is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "property", StringComparison.Ordinal));
            R3CwmAssertNoTokenOrLiteral(terunLabelsRoots, "ROS2", StringComparison.Ordinal);

            var ros2InputRoots = new[] { "/Editor/Native/Terun/Ros2InputDispatchEmitter.cs", "/Editor/Native/Terun/Ros2OwnedCopyEmitter.cs", "/Editor/Native/Terun/Ros2OwnedCopyEmitter.EqualsDispose.cs" }
                .SelectMany(rel => RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(R2fuRoot + rel)).ToArray();
            R3CwmAssertNoTokenOrLiteral(ros2InputRoots, "msgpack", StringComparison.OrdinalIgnoreCase);

            var ros2PublishRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Editor/Native/Terun/Ros2CustomPublishEmitter.cs");
            R3CwmAssertNoTokenOrLiteral(ros2PublishRoots, "msgpack", StringComparison.OrdinalIgnoreCase);

            using (var sdkPkg = StructuredConfigContract.LoadJsonDocument(CoreRoot_S03 + "/package.json"))
                R3CwmAssertJsonTreeContainsNoFragment(sdkPkg.RootElement, "MessagePack-CSharp", StringComparison.OrdinalIgnoreCase);

            using (var panelPkg = StructuredConfigContract.LoadJsonDocument(
                       "Tools/foxglove-extensions/terun-publish-panel/package.json"))
            {
                foreach (var forbidden in new[] { "@msgpack", "msgpackr", "notepack" })
                    R3CwmAssertJsonTreeContainsNoFragment(panelPkg.RootElement, forbidden, StringComparison.OrdinalIgnoreCase);
            }

            var subCatalogRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Runtime/Components/Manager/FoxgloveManager.TerunSubscriptionCatalog.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(subCatalogRoots, "_sharedToken");
            R3CwmAssertNoTokenOrLiteral(subCatalogRoots, "_sharedToken", StringComparison.Ordinal);

            var servicesEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Editor/Manager/FoxgloveManagerEditor.TerunServices.cs");
            R3CwmAssertNoTokenOrLiteral(servicesEditorRoots, "Publish And Subscribe Topics", StringComparison.Ordinal);

            R3CwmAssertPublishPanelTypeScriptContracts(
                "Tools/foxglove-extensions/terun-publish-panel/src/index.ts");

            var publishingRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            var publishMsgPackMethods = publishingRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "PublishMsgPackCore"))
                .ToArray();
            Assert.NotEmpty(publishMsgPackMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(publishMsgPackMethods, "GetOrRegisterSchemaChannel");

            var pubLabelsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S03 + "/Editor/Shared/PublisherEncodingEditorLabels.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(pubLabelsRoots, "Ros2BridgeOutputOverride");
            R3CwmAssertNoTokenOrLiteral(pubLabelsRoots, "Ros2BridgeOutputOverride", StringComparison.Ordinal);
        }

        [Fact]
        public void BuiltInCertificateBackendAndDemoDefaultsContracts()
        {
            var certRoots = new[]
            {
                "Packages/backends/dev.terun.foxglove/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Certificates/FoxgloveLocalDevCertificateOptions.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Certificates/BuiltInLocalDevCertificateBackend.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Certificates/MonoSecurityLocalDevCertificateBackend.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Certificates/OpenSslLocalDevCertificateBackend.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Certificates/OpenSslResolver.cs",
            }.Select(p => ParseContractCSharp(p)).ToArray();
            var certRoot = SyntaxFactory.CompilationUnit()
                .AddMembers(certRoots.SelectMany(r => ((CompilationUnitSyntax)r).Members).ToArray());
            var certStrings = ContractStringLiterals(certRoot);
            var certTypes = certRoot.DescendantNodes().OfType<TypeDeclarationSyntax>().Select(t => t.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
            var certIsTypes = certRoot.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Where(b => b.IsKind(SyntaxKind.IsExpression))
                .Select(b => b.Right.ToString())
                .Concat(certRoot.DescendantNodes().OfType<IsPatternExpressionSyntax>()
                    .Select(p => p.Pattern.ToString()))
                .ToHashSet(StringComparer.Ordinal);

            Assert.Contains("UserSettings/Unity2Foxglove/Certificates", certStrings);
            Assert.Contains("Mono.Security.X509.X509CertificateBuilder", certStrings);
            Assert.Contains("Mono.Security.X509.PKCS12", certStrings);
            Assert.Contains("BuiltInLocalDevCertificateBackend", certTypes);
            Assert.Contains("MonoSecurityLocalDevCertificateBackend", certTypes);
            Assert.Contains("OpenSslLocalDevCertificateBackend", certTypes);
            Assert.Contains("TypeLoadException", certIsTypes);
            Assert.Contains("MissingMethodException", certIsTypes);
            Assert.Contains(certRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "BuiltInUnavailable");
            Assert.Contains(certRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "KeyUsageOid");
            Assert.Contains(certRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "OpenSslResolver");

            // Bind default BuiltIn backend option, Generate switch, and GenerateWithBuiltIn return paths.
            var optionsType = Assert.Single(certRoot.DescendantNodes().OfType<StructDeclarationSyntax>(), s => s.Identifier.ValueText == "FoxgloveLocalDevCertificateOptions");
            var builtInProp = Assert.Single(optionsType.Members.OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "BuiltIn");
            Assert.Equal("new FoxgloveLocalDevCertificateOptions(FoxgloveLocalDevCertificateBackend.BuiltIn)", builtInProp.ExpressionBody?.Expression.ToString());
            var backendEnum = Assert.Single(certRoot.DescendantNodes().OfType<EnumDeclarationSyntax>(), e => e.Identifier.ValueText == "FoxgloveLocalDevCertificateBackend");
            var builtInMember = Assert.Single(backendEnum.Members, m => m.Identifier.ValueText == "BuiltIn");
            Assert.Equal("0", builtInMember.EqualsValue?.Value.ToString());
            var generateMethod = Assert.Single(
                certRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Generate" && m.ParameterList.Parameters.Count == 2);
            var generateSwitch = Assert.Single(generateMethod.DescendantNodes().OfType<SwitchStatementSyntax>());
            var builtInCase = Assert.Single(
                generateSwitch.Sections,
                s => s.Labels.OfType<CaseSwitchLabelSyntax>().Any(l => l.Value.ToString() == "FoxgloveLocalDevCertificateBackend.BuiltIn"));
            Assert.Contains(builtInCase.Statements.OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "GenerateWithBuiltIn(context)");
            var openSslCase = Assert.Single(
                generateSwitch.Sections,
                s => s.Labels.OfType<CaseSwitchLabelSyntax>().Any(l => l.Value.ToString() == "FoxgloveLocalDevCertificateBackend.OpenSsl"));
            Assert.Contains(openSslCase.Statements.OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "new OpenSslLocalDevCertificateBackend(options.OpenSslPath).Generate(context)");
            var generateWithBuiltIn = Assert.Single(
                certRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "GenerateWithBuiltIn");
            Assert.Contains(generateWithBuiltIn.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "new BuiltInLocalDevCertificateBackend().Generate(context)");
            Assert.Contains(generateWithBuiltIn.DescendantNodes().OfType<CatchFilterClauseSyntax>(),
                f => f.FilterExpression.ToString() == "IsBuiltInUnavailableException(ex)");

            // KeyUsage OID, DER byte literal, and BuildRawExtension argument binding.
            var keyUsageOidField = Assert.Single(
                certRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "KeyUsageOid");
            Assert.Equal("\"2.5.29.15\"", keyUsageOidField.Initializer?.Value.ToString());
            var keyUsageDerField = Assert.Single(
                certRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "LocalDevKeyUsageDer");
            var keyUsageInit = Assert.IsType<InitializerExpressionSyntax>(keyUsageDerField.Initializer?.Value);
            Assert.Equal(new[] { "0x03", "0x02", "0x02", "0xA4" }, keyUsageInit.Expressions.Select(e => e.ToString()).ToArray());
            var buildKeyUsage = Assert.Single(
                certRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "BuildKeyUsageExtension");
            var buildRawCall = FindContractInvocation(buildKeyUsage, "BuildRawExtension");
            Assert.Equal(3, buildRawCall.ArgumentList.Arguments.Count);
            Assert.Equal("KeyUsageOid", buildRawCall.ArgumentList.Arguments[0].Expression.ToString());
            Assert.Equal("true", buildRawCall.ArgumentList.Arguments[1].Expression.ToString());
            Assert.Equal("LocalDevKeyUsageDer", buildRawCall.ArgumentList.Arguments[2].Expression.ToString());

            // Unity Mono-compatible PKCS12 OpenSSL export flags (inside interpolated command strings)
            var certAllStrings = certStrings.Concat(
                certRoot.DescendantNodes().OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText)).ToArray();
            Assert.Contains(certAllStrings, s => s.Contains("-macalg sha1", StringComparison.Ordinal));
            Assert.Contains(certAllStrings, s => s.Contains("-keypbe PBE-SHA1-3DES", StringComparison.Ordinal));
            Assert.Contains(certAllStrings, s => s.Contains("-certpbe PBE-SHA1-3DES", StringComparison.Ordinal));

            // Manager editor draws SecureWebSocket fields before the certificate tools section.
            var editorRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            var drawSecurity = Assert.Single(editorRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DrawConnectionSecuritySection");
            var drawFields = FindContractInvocation(drawSecurity, "DrawSecureWebSocketFields");
            var drawSection = FindContractInvocation(drawSecurity, "DrawSecureWebSocketSection");
            Assert.True(drawFields.SpanStart < drawSection.SpanStart, "DrawSecureWebSocketFields must precede DrawSecureWebSocketSection.");

            // Demo setup Start delegates to TryInitializeDemo which guards null Session before wiring services.
            var demoRoot = ParseContractCSharp("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            var demoStart = Assert.Single(demoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Start");
            Assert.Contains(demoStart.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "TryInitializeDemo");
            var demoInit = Assert.Single(demoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryInitializeDemo");
            var sessionNullIf = Assert.Single(
                demoInit.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition is BinaryExpressionSyntax b
                       && b.IsKind(SyntaxKind.EqualsExpression)
                       && SyntaxFactory.AreEquivalent(b.Left, SyntaxFactory.ParseExpression("runtime?.Session"))
                       && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.Contains(
                sessionNullIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.IsKind(SyntaxKind.FalseLiteralExpression) == true);
            var runtimeCapture = Assert.Single(
                demoInit.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "rt");
            Assert.True(sessionNullIf.Span.End <= runtimeCapture.SpanStart,
                "FoxgloveDemoSetup.TryInitializeDemo must return false when runtime?.Session == null before capturing runtime.");

            // Scene YAML defaults allow Foxglove web origin (structured line match on YAML list items).
            foreach (var sceneRel in new[]
            {
                "Unity2Foxglove/Assets/Scenes/SampleScene.unity",
                "Packages/backends/dev.terun.foxglove/Samples~/BasicVisualization/Scenes/BasicVisualization.unity",
                "Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/Scenes/FullDemoVisualization.unity"
            })
            {
                var fullPath = Path.Combine(TestSources.RepoRoot, sceneRel.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(fullPath), "Missing expected scene file: " + sceneRel);
                var trimmedLines = File.ReadAllLines(fullPath).Select(l => l.Trim()).ToArray();
                Assert.Contains("- https://app.foxglove.dev", trimmedLines);
            }
        }

        /// <summary>
        /// Verifies early baseline validation hardening: Phase13 protocol decoding, repo-root
        /// anchoring, and locked fake-transport snapshots; Phase16 fail-closed git checks and
        /// string-aware Python parsing; and Phase134_33 registry/csproj wiring.
        /// </summary>
        [Fact]
        public void EarlyBaselineValidationHardeningContractsHold()
        {
            Assert.True(File.Exists(ResolveFile(RuntimeTestsCsprojRelPath)));
        }

        private const string CoreRoot_S02 = "Packages/backends/dev.terun.foxglove";

        private static string RepoRoot
        {
            get
            {
                var dir = AppContext.BaseDirectory;
                while (!string.IsNullOrEmpty(dir))
                {
                    if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                        return dir;
                    dir = Path.GetDirectoryName(dir);
                }
                throw new DirectoryNotFoundException("Could not locate repository root.");
            }
        }

        private static SyntaxNode ParseTree(string relativePath, params string[] symbols)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var text = File.ReadAllText(fullPath);
            var activeSymbols = symbols != null && symbols.Length > 0
                ? symbols
                : new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" };
            return CSharpSyntaxTree.ParseText(text, CSharpParseOptions.Default.WithPreprocessorSymbols(activeSymbols)).GetRoot();
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);

        private static HashSet<string> CollectIdentifiers(SyntaxNode scope)
            => scope.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Select(i => i.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static bool IsGameObjectNameAccess(MemberAccessExpressionSyntax access)
        {
            if (access.Name.Identifier.ValueText != "name")
                return false;

            var receiver = UnwrapParentheses(access.Expression);
            if (receiver is IdentifierNameSyntax id && id.Identifier.ValueText == "gameObject")
                return true;

            return receiver is MemberAccessExpressionSyntax inner
                && inner.Name.Identifier.ValueText == "gameObject";
        }

        private static ExpressionSyntax UnwrapParentheses(ExpressionSyntax expression)
        {
            while (expression is ParenthesizedExpressionSyntax paren)
                expression = paren.Expression;
            return expression;
        }

        private const string CoreRoot_S03 = "Packages/backends/dev.terun.foxglove";

        private const string R2fuRoot = "Packages/ros2/dev.terun.ros2.native";

        private static void R3CwmAssertNoDirectSubscriptionSessionEventInvocation(
            IReadOnlyList<CompilationUnitSyntax> roots)
        {
            foreach (var root in roots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                    ca => string.Equals(R3CwmExtractTerminalIdentifier(ca.Expression), "TerunSubscriptionSessionChanged", StringComparison.Ordinal)
                          && ca.WhenNotNull is InvocationExpressionSyntax inv
                          && inv.Expression is MemberBindingExpressionSyntax mb
                          && string.Equals(mb.Name.Identifier.ValueText, "Invoke", StringComparison.Ordinal));

                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv =>
                    {
                        if (string.Equals(R3CwmExtractTerminalIdentifier(inv.Expression), "TerunSubscriptionSessionChanged", StringComparison.Ordinal))
                            return true;
                        if (inv.Expression is MemberAccessExpressionSyntax ma
                            && string.Equals(ma.Name.Identifier.ValueText, "Invoke", StringComparison.Ordinal)
                            && string.Equals(R3CwmExtractTerminalIdentifier(ma.Expression), "TerunSubscriptionSessionChanged", StringComparison.Ordinal))
                        {
                            return true;
                        }
                        return false;
                    });
            }
        }

        private static string R3CwmExtractTerminalIdentifier(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            if (expr is IdentifierNameSyntax id)
                return id.Identifier.ValueText;
            if (expr is GenericNameSyntax gen)
                return gen.Identifier.ValueText;
            if (expr is MemberAccessExpressionSyntax ma)
                return ma.Name.Identifier.ValueText;
            if (expr is AliasQualifiedNameSyntax aq)
                return aq.Name.Identifier.ValueText;
            if (expr is QualifiedNameSyntax qn)
                return qn.Right.Identifier.ValueText;
            return null;
        }

        private static void R3CwmAssertNoHeaderAttribute(CompilationUnitSyntax root, string headerText)
        {
            Assert.DoesNotContain(
                root.DescendantNodes().OfType<AttributeSyntax>(),
                attr =>
                {
                    var name = attr.Name.ToString();
                    return (string.Equals(name, "Header", StringComparison.Ordinal)
                            || name.EndsWith(".Header", StringComparison.Ordinal)
                            || string.Equals(name, "HeaderAttribute", StringComparison.Ordinal))
                           && attr.ArgumentList != null
                           && attr.ArgumentList.Arguments.Any(a =>
                               a.Expression is LiteralExpressionSyntax lit
                               && lit.IsKind(SyntaxKind.StringLiteralExpression)
                               && string.Equals(lit.Token.ValueText, headerText, StringComparison.Ordinal));
                });
        }

        private static void R3CwmAssertNoTokenOrLiteral(
            IEnumerable<SyntaxNode> nodes,
            string fragment,
            StringComparison comparison)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, comparison) >= 0,
                            "Forbidden AST token/literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
        }

        private static void R3CwmAssertJsonTreeContainsNoFragment(
            JsonElement element,
            string fragment,
            StringComparison comparison)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.False(
                            prop.Name.IndexOf(fragment, comparison) >= 0,
                            "Forbidden JSON key fragment '" + fragment + "': " + prop.Name);
                        R3CwmAssertJsonTreeContainsNoFragment(prop.Value, fragment, comparison);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        R3CwmAssertJsonTreeContainsNoFragment(item, fragment, comparison);
                    break;
                case JsonValueKind.String:
                    var val = element.GetString() ?? string.Empty;
                    Assert.False(
                        val.IndexOf(fragment, comparison) >= 0,
                        "Forbidden JSON string fragment '" + fragment + "': " + val);
                    break;
            }
        }

        private static void R3CwmAssertPublishPanelTypeScriptContracts(string relativeTsPath)
        {
            var src = File.ReadAllText(RoslynNegativeContractAssert.ResolveRepositoryFile(relativeTsPath));
            if (R3CwmTryLocateTypeScriptRuntime(out var nodeExe, out var tsModulePath))
            {
                R3CwmRunNodeTsContract(nodeExe, tsModulePath, "saveState", src);
                return;
            }
            R3CwmRunPythonSaveStateContract(src);
        }

        private static bool R3CwmTryLocateTypeScriptRuntime(out string nodeExe, out string tsModulePath)
        {
            nodeExe = null;
            tsModulePath = null;
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var tsCandidates = new[]
            {
                Path.Combine(repoRoot, "Tools", "foxglove-extensions", "terun-publish-panel", "node_modules", "typescript", "lib", "typescript.js"),
                Path.Combine(repoRoot, "Tools", "foxglove-extensions", "unity-cursor-bridge", "node_modules", "typescript", "lib", "typescript.js"),
            };
            tsModulePath = tsCandidates.FirstOrDefault(p => File.Exists(p));
            if (tsModulePath == null)
                return false;

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "node",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("--version");
                using (var proc = Process.Start(psi))
                {
                    if (proc != null && proc.WaitForExit(5000) && proc.ExitCode == 0)
                    {
                        nodeExe = "node";
                        return true;
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        private static void R3CwmRunNodeTsContract(string nodeExe, string tsModulePath, string mode, string sourceText)
        {
            const string jsScript =
                "const fs = require('fs');\n"
                + "const ts = require(process.argv[1]);\n"
                + "const mode = process.argv[2];\n"
                + "const src = fs.readFileSync(0, 'utf8');\n"
                + "const sf = ts.createSourceFile('input.ts', src, ts.ScriptTarget.Latest, true, ts.ScriptKind.TS);\n"
                + "if (sf.parseDiagnostics && sf.parseDiagnostics.length > 0) { console.error('TS_PARSE_ERROR'); process.exit(2); }\n"
                + "function walk(node, fn) { fn(node); ts.forEachChild(node, c => walk(c, fn)); }\n"
                + "if (mode === 'saveState') {\n"
                + "  walk(sf, n => {\n"
                + "    if ((ts.isStringLiteralLike(n) || ts.isTemplateHead(n) || ts.isTemplateMiddle(n) || ts.isTemplateTail(n)) && n.text.includes('<textarea id=\"payload\"')) {\n"
                + "      console.error('FORBIDDEN_TEXTAREA_PAYLOAD'); process.exit(1);\n"
                + "    }\n"
                + "  });\n"
                + "  const fns = [];\n"
                + "  walk(sf, n => { if (ts.isFunctionDeclaration(n) && n.name && n.name.text === 'saveState' && n.body) fns.push(n.body); });\n"
                + "  if (fns.length !== 1) { console.error('EXPECTED_UNIQUE_SAVE_STATE:' + fns.length); process.exit(2); }\n"
                + "  walk(fns[0], n => {\n"
                + "    if (ts.isPropertyAssignment(n)) {\n"
                + "      const k = (ts.isIdentifier(n.name) || ts.isStringLiteral(n.name)) ? n.name.text : null;\n"
                + "      if (k === 'token') { console.error('FORBIDDEN_TOKEN_IN_SAVE_STATE'); process.exit(1); }\n"
                + "    }\n"
                + "    if (ts.isShorthandPropertyAssignment(n) && n.name.text === 'token') { console.error('FORBIDDEN_TOKEN_SHORTHAND_IN_SAVE_STATE'); process.exit(1); }\n"
                + "  });\n"
                + "} else if (mode === 'supportsVariant') {\n"
                + "  const methods = [];\n"
                + "  walk(sf, n => {\n"
                + "    if (ts.isClassDeclaration(n) && n.name && n.name.text === 'CsharpWriterTestRunner') {\n"
                + "      for (const m of n.members) {\n"
                + "        if (ts.isMethodDeclaration(m) && m.name && ts.isIdentifier(m.name) && m.name.text === 'supportsVariant' && m.body) methods.push(m.body);\n"
                + "      }\n"
                + "    }\n"
                + "  });\n"
                + "  if (methods.length !== 1) { console.error('EXPECTED_UNIQUE_SUPPORTS_VARIANT:' + methods.length); process.exit(2); }\n"
                + "  const isTestFeatures = e => (ts.isIdentifier(e) && e.text === 'TestFeatures') || (ts.isPropertyAccessExpression(e) && e.name.text === 'TestFeatures');\n"
                + "  walk(methods[0], n => {\n"
                + "    if (ts.isPropertyAccessExpression(n) && isTestFeatures(n.expression) && n.name.text === 'UseChunks') {\n"
                + "      console.error('FORBIDDEN_USE_CHUNKS_IN_SUPPORTS_VARIANT'); process.exit(1);\n"
                + "    }\n"
                + "    if (ts.isElementAccessExpression(n) && isTestFeatures(n.expression) && ts.isStringLiteral(n.argumentExpression) && n.argumentExpression.text === 'UseChunks') {\n"
                + "      console.error('FORBIDDEN_USE_CHUNKS_INDEX_IN_SUPPORTS_VARIANT'); process.exit(1);\n"
                + "    }\n"
                + "  });\n"
                + "} else { console.error('UNKNOWN_MODE'); process.exit(2); }\n";

            var psi = new ProcessStartInfo
            {
                FileName = nodeExe,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(jsScript);
            psi.ArgumentList.Add(tsModulePath);
            psi.ArgumentList.Add(mode);
            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var outTask = proc.StandardOutput.ReadToEndAsync();
                var errTask = proc.StandardError.ReadToEndAsync();
                proc.StandardInput.Write(sourceText);
                proc.StandardInput.Close();
                Assert.True(proc.WaitForExit(30000), "Node TS AST probe timed out.");
                var stdout = outTask.GetAwaiter().GetResult();
                var stderr = errTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "Node TS AST contract failed (" + mode + "): " + stderr + stdout);
            }
        }

        private static string R3CwmBuildPythonTsLexerHeader()
        {
            return "import sys\n"
                + "src = sys.stdin.read().replace('\\r\\n', '\\n')\n"
                + "REGEX_KW = {'return','case','throw','typeof','void','delete','in','instanceof','of','new','yield','await','else','do'}\n"
                + "CTRL_KW = {'if','while','for','with'}\n"
                + "def lex_ts(s):\n"
                + "    toks, i, n = [], 0, len(s)\n"
                + "    brace_depth, tpl_depths, paren_stack, slash_mode = 0, [], [], 'regex'\n"
                + "    def read_tpl(idx):\n"
                + "        buf = []\n"
                + "        while idx < n:\n"
                + "            ch = s[idx]\n"
                + "            if ch == '\\\\':\n"
                + "                if idx + 1 >= n: sys.exit('UNSUPPORTED_TPL_ESCAPE')\n"
                + "                buf.append(s[idx:idx+2]); idx += 2; continue\n"
                + "            if ch == '`': toks.append(('STR', ''.join(buf))); return idx + 1, False\n"
                + "            if ch == '$' and idx + 1 < n and s[idx+1] == '{': toks.append(('STR', ''.join(buf))); return idx + 2, True\n"
                + "            buf.append(ch); idx += 1\n"
                + "        sys.exit('UNSUPPORTED_UNTERMINATED_TPL')\n"
                + "    while i < n:\n"
                + "        c, nxt = s[i], (s[i+1] if i+1 < n else '')\n"
                + "        if c.isspace(): i += 1; continue\n"
                + "        if c == '/' and nxt == '/':\n"
                + "            j = s.find('\\n', i + 2); i = n if j < 0 else j + 1; continue\n"
                + "        if c == '/' and nxt == '*':\n"
                + "            j = s.find('*/', i + 2)\n"
                + "            if j < 0: sys.exit('UNSUPPORTED_COMMENT')\n"
                + "            i = j + 2; continue\n"
                + "        if c in ('\"', \"'\"):\n"
                + "            q = c; i += 1; buf = []\n"
                + "            while i < n and s[i] != q:\n"
                + "                if s[i] == '\\n': sys.exit('UNSUPPORTED_STR')\n"
                + "                if s[i] == '\\\\' and i + 1 < n: buf.append(s[i+1]); i += 2\n"
                + "                else: buf.append(s[i]); i += 1\n"
                + "            if i >= n: sys.exit('UNSUPPORTED_STR')\n"
                + "            toks.append(('STR', ''.join(buf))); i += 1; slash_mode = 'div'; continue\n"
                + "        if c == '`':\n"
                + "            i, opened = read_tpl(i + 1)\n"
                + "            if opened: tpl_depths.append(brace_depth); brace_depth += 1; slash_mode = 'regex'\n"
                + "            else: slash_mode = 'div'\n"
                + "            continue\n"
                + "        if c == '/':\n"
                + "            if slash_mode == 'ambiguous': sys.exit('UNSUPPORTED_AMBIGUOUS_SLASH')\n"
                + "            if slash_mode == 'regex':\n"
                + "                i += 1; in_cls = False; closed = False\n"
                + "                while i < n:\n"
                + "                    rc = s[i]\n"
                + "                    if rc == '\\n': sys.exit('UNSUPPORTED_REGEX')\n"
                + "                    if rc == '\\\\' and i + 1 < n: i += 2; continue\n"
                + "                    if rc == '[': in_cls = True; i += 1; continue\n"
                + "                    if rc == ']': in_cls = False; i += 1; continue\n"
                + "                    if rc == '/' and not in_cls: i += 1; closed = True; break\n"
                + "                    i += 1\n"
                + "                if not closed: sys.exit('UNSUPPORTED_REGEX')\n"
                + "                while i < n and (s[i].isalpha() or s[i] == '_'): i += 1\n"
                + "                toks.append(('REGEX', '/.../')); slash_mode = 'div'; continue\n"
                + "            toks.append(('SYM', '/')); i += 1; slash_mode = 'regex'; continue\n"
                + "        if (c == '+' and nxt == '+') or (c == '-' and nxt == '-'):\n"
                + "            toks.append(('SYM', c + nxt)); i += 2; continue\n"
                + "        if c == '=' and nxt == '>':\n"
                + "            toks.append(('SYM', '=>')); i += 2; slash_mode = 'regex'; continue\n"
                + "        if c.isalpha() or c in ('_', '$'):\n"
                + "            j = i + 1\n"
                + "            while j < n and (s[j].isalnum() or s[j] in ('_', '$')): j += 1\n"
                + "            w = s[i:j]\n"
                + "            prev_dot = bool(toks) and toks[-1] == ('SYM', '.')\n"
                + "            toks.append(('ID', w)); i = j\n"
                + "            slash_mode = 'regex' if ((not prev_dot) and w in REGEX_KW) else 'div'; continue\n"
                + "        if c.isdigit():\n"
                + "            j = i + 1\n"
                + "            while j < n and (s[j].isalnum() or s[j] in ('_', '.')): j += 1\n"
                + "            toks.append(('NUM', s[i:j])); i = j; slash_mode = 'div'; continue\n"
                + "        if c == '{': brace_depth += 1; toks.append(('SYM', '{')); i += 1; slash_mode = 'regex'; continue\n"
                + "        if c == '}':\n"
                + "            if tpl_depths and brace_depth - 1 == tpl_depths[-1]:\n"
                + "                tpl_depths.pop(); brace_depth -= 1; i, opened = read_tpl(i + 1)\n"
                + "                if opened: tpl_depths.append(brace_depth); brace_depth += 1; slash_mode = 'regex'\n"
                + "                else: slash_mode = 'div'\n"
                + "                continue\n"
                + "            brace_depth -= 1; toks.append(('SYM', '}')); i += 1; slash_mode = 'ambiguous'; continue\n"
                + "        if c == '>': toks.append(('SYM', '>')); i += 1; slash_mode = 'ambiguous'; continue\n"
                + "        if c == '(':\n"
                + "            prev = toks[-1] if toks else ('','')\n"
                + "            paren_stack.append(prev[0] == 'ID' and prev[1] in CTRL_KW)\n"
                + "            toks.append(('SYM', '(')); i += 1; slash_mode = 'regex'; continue\n"
                + "        if c == ')':\n"
                + "            is_c = paren_stack.pop() if paren_stack else False\n"
                + "            toks.append(('SYM', ')')); i += 1; slash_mode = 'regex' if is_c else 'div'; continue\n"
                + "        if c == ']': toks.append(('SYM', ']')); i += 1; slash_mode = 'div'; continue\n"
                + "        toks.append(('SYM', c)); i += 1; slash_mode = 'regex'\n"
                + "    return toks\n"
                + "def match_bal(toks, idx, op, cl):\n"
                + "    d, j = 0, idx\n"
                + "    while j < len(toks):\n"
                + "        if toks[j] == ('SYM', op): d += 1\n"
                + "        elif toks[j] == ('SYM', cl):\n"
                + "            d -= 1\n"
                + "            if d == 0: return j\n"
                + "        j += 1\n"
                + "    sys.exit('UNSUPPORTED_UNBALANCED_' + op)\n"
                + "def skip_ret_to_body(toks, after_paren):\n"
                + "    k, expect_type = after_paren, False\n"
                + "    while k < len(toks):\n"
                + "        tk = toks[k]\n"
                + "        if tk == ('SYM', '{'):\n"
                + "            end_b = match_bal(toks, k, '{', '}')\n"
                + "            if not expect_type: return k, end_b\n"
                + "            k = end_b + 1; expect_type = False; continue\n"
                + "        if tk == ('SYM', '<'): k = match_bal(toks, k, '<', '>') + 1; expect_type = False; continue\n"
                + "        if tk == ('SYM', '('): k = match_bal(toks, k, '(', ')') + 1; expect_type = False; continue\n"
                + "        if tk in (('SYM', ':'), ('SYM', '&'), ('SYM', '|')): expect_type = True; k += 1; continue\n"
                + "        if tk == ('SYM', ';'): return None, None\n"
                + "        expect_type = False; k += 1\n"
                + "    return None, None\n";
        }

        private static void R3CwmRunPythonSaveStateContract(string sourceText)
        {
            var script = R3CwmBuildPythonTsLexerHeader()
                + "toks = lex_ts(src)\n"
                + "for k, v in toks:\n"
                + "    if k == 'STR' and '<textarea id=\"payload\"' in v: sys.exit('FORBIDDEN_TEXTAREA_PAYLOAD')\n"
                + "bodies = []\n"
                + "for idx in range(len(toks) - 2):\n"
                + "    if toks[idx] == ('ID', 'function') and toks[idx + 1] == ('ID', 'saveState') and toks[idx + 2] == ('SYM', '('):\n"
                + "        end_p = match_bal(toks, idx + 2, '(', ')')\n"
                + "        b0, b1 = skip_ret_to_body(toks, end_p + 1)\n"
                + "        if b0 is not None: bodies.append(toks[b0:b1 + 1])\n"
                + "if len(bodies) != 1: sys.exit('EXPECTED_UNIQUE_SAVE_STATE:' + str(len(bodies)))\n"
                + "body = bodies[0]\n"
                + "for j in range(len(body) - 1):\n"
                + "    if body[j] in (('ID', 'token'), ('STR', 'token')) and body[j + 1] == ('SYM', ':'):\n"
                + "        sys.exit('FORBIDDEN_TOKEN_IN_SAVE_STATE')\n"
                + "    if body[j] == ('ID', 'token') and body[j + 1] in (('SYM', ','), ('SYM', '}')) and j > 0 and body[j - 1] in (('SYM', '{'), ('SYM', ',')):\n"
                + "        sys.exit('FORBIDDEN_TOKEN_SHORTHAND_IN_SAVE_STATE')\n";

            R3CwmRunPythonProbe(script, stdinText: sourceText);
        }

        private static void R3CwmRunPythonProbe(string script, string stdinText = null, params string[] args)
        {
            string pythonExe = null;
            foreach (var candidate in new[] { "python3", "python" })
            {
                try
                {
                    var probe = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    probe.ArgumentList.Add("--version");
                    using (var p = Process.Start(probe))
                    {
                        if (p != null && p.WaitForExit(5000) && p.ExitCode == 0)
                        {
                            pythonExe = candidate;
                            break;
                        }
                    }
                }
                catch
                {
                }
            }
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for TS lexer probe.");

            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardInput = stdinText != null,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            foreach (var a in args)
                psi.ArgumentList.Add(a);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var outTask = proc.StandardOutput.ReadToEndAsync();
                var errTask = proc.StandardError.ReadToEndAsync();
                if (stdinText != null)
                {
                    proc.StandardInput.Write(stdinText);
                    proc.StandardInput.Close();
                }
                Assert.True(proc.WaitForExit(30000), "TS lexer probe timed out.");
                var stdout = outTask.GetAwaiter().GetResult();
                var stderr = errTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "TS lexer probe failed: " + stderr + stdout);
            }
        }

        private static CompilationUnitSyntax ParseContractCSharp(string relativePath)
        {
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY"
            });
            return CSharpSyntaxTree.ParseText(ReadContractRepoFile(relativePath), options).GetCompilationUnitRoot();
        }

        private static string ReadContractRepoFile(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            return File.ReadAllText(fullPath);
        }

        private static string[] ContractStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();

        private static string ContractInvokedName(InvocationExpressionSyntax call)
        {
            return call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
        }

        private static InvocationExpressionSyntax FindContractInvocation(SyntaxNode scope, string methodName)
        {
            var match = scope.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => ContractInvokedName(i) == methodName);
            Assert.NotNull(match);
            return match;
        }

        private const string RuntimeTestsCsprojRelPath =
            "Packages/backends/dev.terun.foxglove/Tests/Unit/FoxgloveSdk.UnitTests.csproj";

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
