// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 183A validation migrated to the open Provider declaration model.

using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Tests
{
    public static class FoxRunDeclarationModelValidation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 183A: Provider declaration and duplex policy ===");
            _passed = 0;

            VerifyPublicDeclarationSurface();
            VerifyTransportIdentity();
            VerifyDirectionalSessionFreeze();
            VerifyDeliveryPolicy();
            VerifyDescriptorAndGeneratorBoundary();

            Console.WriteLine($"Phase 183A: {_passed} checks passed.");
        }

        private static void VerifyPublicDeclarationSurface()
        {
            var memberProperties = typeof(FoxRunAttribute)
                .GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(property => property.DeclaringType == typeof(FoxRunAttribute))
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Check(
                HasExactName(memberProperties, nameof(FoxRunAttribute.PublishTransportIds))
                && HasExactName(memberProperties, nameof(FoxRunAttribute.SubscribeTransportId))
                && HasExactName(memberProperties, nameof(FoxRunAttribute.Reliability))
                && HasExactName(memberProperties, nameof(FoxRunAttribute.Durability))
                && HasExactName(memberProperties, nameof(FoxRunAttribute.History))
                && HasExactName(memberProperties, nameof(FoxRunAttribute.Depth)),
                "183A-A1: member declarations expose open directional Provider IDs and neutral delivery axes");

            Check(
                !HasExactName(memberProperties, "Source")
                && !HasExactName(memberProperties, "Targets")
                && !HasExactName(memberProperties, "QoS"),
                "183A-A2: closed endpoint and Provider-specific profile aliases are absent");

            var aggregateProperties = typeof(FoxRunMessageAttribute)
                .GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(property => property.DeclaringType == typeof(FoxRunMessageAttribute))
                .Select(property => property.Name)
                .ToArray();
            Check(
                HasExactName(aggregateProperties, nameof(FoxRunMessageAttribute.PublishTransportIds))
                && !HasExactName(aggregateProperties, "Targets"),
                "183A-A3: aggregate declarations use the same open publish Provider selection");
        }

        private static void VerifyTransportIdentity()
        {
            var websocket = new FoxRunTransportId(
                FoxgloveWebSocketTransport.Id);
            Check(
                websocket == FoxgloveWebSocketTransport.TransportId
                && websocket.Value == "foxglove.websocket",
                "183A-B1: the built-in WebSocket Provider has a stable identity");
            Check(
                FoxRunTransportId.TryCreate(
                    "example.transport",
                    out var custom)
                && custom.Value == "example.transport",
                "183A-B2: new Providers do not require a core enum change");
            Check(
                !FoxRunTransportId.TryCreate("Everything", out _)
                && !FoxRunTransportId.TryCreate("ros2_native", out _)
                && !FoxRunTransportId.TryCreate(" example.transport", out _),
                "183A-B3: IDs use strict reverse-domain grammar");
        }

        private static void VerifyDirectionalSessionFreeze()
        {
            var publishState = new FoxRunPublishSessionState();
            var initialPublish = publishState.BeginIfNeeded(
                new[]
                {
                    new FoxRunTransportId("z.provider"),
                    FoxgloveWebSocketTransport.TransportId,
                    new FoxRunTransportId("a.provider")
                },
                FoxRunEncoding.MessagePack,
                30f,
                FoxRunDeliveryPolicy.ProviderDefault);
            var repeatedPublish = publishState.BeginIfNeeded(
                new[] { new FoxRunTransportId("other.provider") },
                FoxRunEncoding.JSON,
                5f,
                FoxRunDeliveryPolicy.ProviderDefault);
            Check(
                ReferenceEquals(initialPublish, repeatedPublish)
                && initialPublish.SessionGeneration == 1
                && initialPublish.PublishTransportIds
                    .Select(id => id.Value)
                    .SequenceEqual(
                        new[]
                        {
                            "a.provider",
                            "foxglove.websocket",
                            "z.provider"
                        })
                && initialPublish.WebSocketEncoding
                   == FoxRunEncoding.MessagePack,
                "183A-C1: publish selection is canonical and frozen for one session");

            publishState.End();
            var nextPublish = publishState.BeginIfNeeded(
                new[] { FoxgloveWebSocketTransport.TransportId },
                FoxRunEncoding.Protobuf,
                float.NaN,
                FoxRunDeliveryPolicy.ProviderDefault);
            Check(
                nextPublish.SessionGeneration == 2
                && nextPublish.DefaultPublishRateHz == 10f,
                "183A-C2: a new publish session recaptures and normalizes policy");

            var subscriptionState = new FoxRunSubscriptionSessionState();
            var initialSubscribe = subscriptionState.BeginIfNeeded(
                new FoxRunTransportId("example.source"),
                FoxRunEncoding.JSON,
                FoxRunDeliveryPolicy.ProviderDefault,
                0,
                -1,
                0);
            var repeatedSubscribe = subscriptionState.BeginIfNeeded(
                FoxgloveWebSocketTransport.TransportId,
                FoxRunEncoding.Protobuf,
                FoxRunDeliveryPolicy.ProviderDefault,
                100,
                100,
                1024);
            Check(
                ReferenceEquals(initialSubscribe, repeatedSubscribe)
                && initialSubscribe.DefaultProvider.Value
                   == "example.source"
                && initialSubscribe.TransportAdmissionRateLimitHz == 1
                && initialSubscribe.DefaultSubscribeRateHz == 1
                && initialSubscribe.MaxPayloadBytes == 1,
                "183A-C3: subscribe source and bounds are frozen and fail-safe");
        }

        private static void VerifyDeliveryPolicy()
        {
            var policy = new FoxRunDeliveryPolicy(
                FoxRunDeliveryReliability.BestEffort,
                FoxRunDeliveryDurability.Volatile,
                FoxRunDeliveryHistory.KeepLast,
                5);
            Check(
                policy.Reliability
                   == FoxRunDeliveryReliability.BestEffort
                && policy.History == FoxRunDeliveryHistory.KeepLast
                && policy.Depth == 5,
                "183A-D1: neutral delivery policy preserves explicit intent");
            Check(
                Throws<ArgumentException>(
                    () => new FoxRunDeliveryPolicy(
                        FoxRunDeliveryReliability.Reliable,
                        FoxRunDeliveryDurability.Volatile,
                        FoxRunDeliveryHistory.KeepAll,
                        1))
                && Throws<ArgumentException>(
                    () => new FoxRunDeliveryPolicy(
                        FoxRunDeliveryReliability.Reliable,
                        FoxRunDeliveryDurability.Volatile,
                        FoxRunDeliveryHistory.KeepLast,
                        0)),
                "183A-D2: invalid history/depth combinations fail closed");
        }

        private static void VerifyDescriptorAndGeneratorBoundary()
        {
            var descriptor = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/"
                + "FoxRunDescriptor/FoxRunGenerationDescriptorConstants.cs");
            var model = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/"
                + "FoxRunDescriptor/FoxRunGenerationModel.cs");
            var generator = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/"
                + "src/FoxgloveLogSourceGenerator.cs");
            var descriptorRoot = CSharpSyntaxTree.ParseText(descriptor).GetRoot();
            var modelRoot = CSharpSyntaxTree.ParseText(model).GetRoot();
            var generatorRoot = CSharpSyntaxTree.ParseText(generator).GetRoot();
            var descriptorVersionField = descriptorRoot.DescendantNodes()
                .OfType<VariableDeclaratorSyntax>()
                .FirstOrDefault(v => string.Equals(v.Identifier.ValueText, "DescriptorVersion", StringComparison.Ordinal));
            var memberClass = modelRoot.DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .FirstOrDefault(c => string.Equals(c.Identifier.ValueText, "FoxRunGenerationMember", StringComparison.Ordinal));
            var hasPublicSealed = memberClass != null
                && memberClass.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                && memberClass.Modifiers.Any(m => m.IsKind(SyntaxKind.SealedKeyword));
            var hasPublishField = memberClass != null && memberClass.Members.OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("IReadOnlyList<string>"))
                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "PublishTransportIds", StringComparison.Ordinal)));
            var hasSubscribeField = memberClass != null && memberClass.Members.OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("string"))
                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "SubscribeTransportId", StringComparison.Ordinal)));
            var hasPublicCtor = memberClass != null && memberClass.Members.OfType<ConstructorDeclarationSyntax>()
                .Any(ctor => ctor.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)));
            var toTopicMember = memberClass?.Members.OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && string.Equals(m.Identifier.ValueText, "ToTopicMember", StringComparison.Ordinal)
                    && SyntaxFactory.AreEquivalent(m.ReturnType, SyntaxFactory.ParseTypeName("FoxgloveSourceEmitter.TopicMember"))
                    && m.ParameterList.Parameters.Count == 0);
            var toTopicArgs = toTopicMember?.DescendantNodes().OfType<ArgumentSyntax>().ToArray() ?? Array.Empty<ArgumentSyntax>();
            var passesPublishIds = toTopicArgs.Any(a =>
                a.NameColon != null
                && string.Equals(a.NameColon.Name.Identifier.ValueText, "publishTransportIds", StringComparison.Ordinal)
                && SyntaxFactory.AreEquivalent(a.Expression, SyntaxFactory.ParseExpression("PublishTransportIds")));
            var passesSubscribeId = toTopicArgs.Any(a =>
                a.NameColon != null
                && string.Equals(a.NameColon.Name.Identifier.ValueText, "subscribeTransportId", StringComparison.Ordinal)
                && SyntaxFactory.AreEquivalent(a.Expression, SyntaxFactory.ParseExpression("SubscribeTransportId")));

            Check(
                descriptorVersionField?.Initializer != null
                && SyntaxFactory.AreEquivalent(descriptorVersionField.Initializer.Value, SyntaxFactory.ParseExpression("6"))
                && hasPublicSealed
                && hasPublishField
                && hasSubscribeField
                && hasPublicCtor
                && toTopicMember != null
                && passesPublishIds
                && passesSubscribeId,
                "183A-E1: descriptor v6 carries direction-specific Provider IDs through the composed model");
            var generatorText = generatorRoot.ToFullString();
            Check(
                !Regex.IsMatch(generatorText, "Ros2Native|Ros2Bridge|U2R2", RegexOptions.CultureInvariant),
                "183A-E2: the core generator contains only neutral emission");
        }

        private static bool HasExactName(string[] names, string expected)
            => names.Any(n => string.Equals(n, expected, StringComparison.Ordinal));

        private static bool Throws<T>(Action action)
            where T : Exception
        {
            try
            {
                action();
                return false;
            }
            catch (T)
            {
                return true;
            }
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException(name);
            _passed++;
            Console.WriteLine("[PASS] " + name);
        }
    }
}
