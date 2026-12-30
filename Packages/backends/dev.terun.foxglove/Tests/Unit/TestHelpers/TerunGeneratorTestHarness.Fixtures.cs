// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/TestHelpers
// Purpose: Shared reflection fixtures and acceptance probes for Terun generator unit tests.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Terun;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.TestHelpers
{
    internal static partial class TerunGeneratorTestHarness
    {
        internal sealed class ReflectionArgumentsFixture
        {
            private bool Enabled => true;

            [Terun("/phase184/reflection/omitted")]
            public float Omitted;

            [Terun(
                "/phase184/reflection/invalid-policy",
                Policy = (TerunPolicy)99)]
            public float InvalidPolicy;

            [Terun(
                "/phase184/reflection/whitespace-condition",
                OnlyIf = " Enabled ")]
            public float WhitespaceCondition;

            [Terun(
                "/phase186/reflection/providers",
                Mode = TerunFlow.PublishAndSubscribe,
                PublishTransportIds = new[]
                {
                    "unity2foxglove.zeta",
                    "foxglove.websocket"
                },
                SubscribeTransportId = "unity2foxglove.alpha")]
            public float ProviderSelection;
        }

        [TerunMessage(
            "/phase186/reflection/aggregate",
            PublishTransportIds = new[]
            {
                "unity2foxglove.zeta",
                "foxglove.websocket"
            })]
        internal sealed class ReflectionAggregateFixture
        {
            [TerunField("value")]
            public int Value;
        }

        internal class ReflectionInheritedConditionGrandBase
        {
            protected bool ShadowedCondition => true;
        }

        internal class ReflectionInheritedConditionBase : ReflectionInheritedConditionGrandBase
        {
            public bool PublicField;
            protected bool ProtectedProperty => true;
            protected internal bool ProtectedInternalMethod() => true;
            internal bool InternalField;
            private protected bool PrivateProtectedProperty => true;
            private bool PrivateBaseCondition => true;
            public new int ShadowedCondition;
        }

        internal sealed class ReflectionInheritedConditionFixture : ReflectionInheritedConditionBase
        {
            private bool CurrentPrivateCondition() => true;

            [Terun("/phase184/reflection/public-field", OnlyIf = "PublicField")]
            public float PublicFieldProbe;

            [Terun("/phase184/reflection/protected-property", OnlyIf = "ProtectedProperty")]
            public float ProtectedPropertyProbe;

            [Terun("/phase184/reflection/protected-internal-method", OnlyIf = "ProtectedInternalMethod")]
            public float ProtectedInternalMethodProbe;

            [Terun("/phase184/reflection/internal-field", OnlyIf = "InternalField")]
            public float InternalFieldProbe;

            [Terun("/phase184/reflection/private-protected-property", OnlyIf = "PrivateProtectedProperty")]
            public float PrivateProtectedPropertyProbe;

            [Terun("/phase184/reflection/current-private-method", OnlyIf = nameof(CurrentPrivateCondition))]
            public float CurrentPrivateMethodProbe;

            [Terun("/phase184/reflection/private-base", OnlyIf = "PrivateBaseCondition")]
            public float PrivateBase;

            [Terun("/phase184/reflection/invalid-shadow", OnlyIf = "ShadowedCondition")]
            public float InvalidShadowProbe;
        }

        internal sealed class E01ReadonlyResponse
        {
            public readonly IntPtr Handle;
            public IntPtr ReadonlyProperty { get; }
        }

        internal sealed class Phase184ContextDiagnosticProbe
        {
            private readonly MethodInfo _format;

            internal Phase184ContextDiagnosticProbe(string acceptanceSource)
            {
                var declaration = CSharpSyntaxTree.ParseText(acceptanceSource)
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<ClassDeclarationSyntax>()
                    .Single(type => type.Identifier.ValueText == "Phase184ContextDiagnostic")
                    .NormalizeWhitespace()
                    .ToFullString();
                var isolatedSource =
                    "using System;\n"
                    + "namespace Unity2Foxglove.ManualAcceptance\n{\n"
                    + declaration
                    + "\n}";
                var trustedAssemblies =
                    AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string
                    ?? string.Empty;
                var references = trustedAssemblies
                    .Split(Path.PathSeparator)
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .Select(path => MetadataReference.CreateFromFile(path));
                var compilation = CSharpCompilation.Create(
                    "Phase184ContextDiagnosticProbe_" + Guid.NewGuid().ToString("N"),
                    new[] { CSharpSyntaxTree.ParseText(isolatedSource) },
                    references,
                    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
                using var image = new MemoryStream();
                var emit = compilation.Emit(image);
                Assert.True(
                    emit.Success,
                    string.Join(
                        Environment.NewLine,
                        emit.Diagnostics.Select(diagnostic => diagnostic.ToString())));
                var type = Assembly.Load(image.ToArray()).GetType(
                    "Unity2Foxglove.ManualAcceptance.Phase184ContextDiagnostic",
                    throwOnError: true);
                _format = type.GetMethod(
                    "Format",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.NotNull(_format);
            }

            internal string Format(string reason, bool isManual)
                => Assert.IsType<string>(_format.Invoke(null, new object[] { reason, isManual }));
        }

        internal sealed class Phase184TransportClientMarkerStateProbe
        {
            private const BindingFlags InstanceMembers =
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            private readonly object _state;
            private readonly MethodInfo _observe;
            private readonly MethodInfo _resetPending;
            private readonly MethodInfo _reset;
            private readonly PropertyInfo _isOverflowed;
            private readonly PropertyInfo _kind;
            private readonly PropertyInfo _active;
            private readonly PropertyInfo _accepted;

            internal Phase184TransportClientMarkerStateProbe(
                string acceptanceSource,
                int maximumMarkerCount)
            {
                var syntaxRoot = CSharpSyntaxTree.ParseText(acceptanceSource).GetRoot();
                var declarations = new[]
                    {
                        "Phase184TransportClientMarkerKind",
                        "Phase184TransportClientMarkerDecision",
                        "Phase184TransportClientMarkerState",
                    }
                    .Select(name => syntaxRoot.DescendantNodes()
                        .OfType<BaseTypeDeclarationSyntax>()
                        .Single(type => type.Identifier.ValueText == name)
                        .NormalizeWhitespace()
                        .ToFullString());
                var isolatedSource =
                    "using System;\n"
                    + "namespace Unity2Foxglove.ManualAcceptance\n{\n"
                    + string.Join(Environment.NewLine, declarations)
                    + "\n}";
                var trustedAssemblies =
                    AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string
                    ?? string.Empty;
                var references = trustedAssemblies
                    .Split(Path.PathSeparator)
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .Select(path => MetadataReference.CreateFromFile(path));
                var compilation = CSharpCompilation.Create(
                    "Phase184TransportMarkerProbe_" + Guid.NewGuid().ToString("N"),
                    new[] { CSharpSyntaxTree.ParseText(isolatedSource) },
                    references,
                    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
                using var image = new MemoryStream();
                var emit = compilation.Emit(image);
                Assert.True(
                    emit.Success,
                    string.Join(
                        Environment.NewLine,
                        emit.Diagnostics.Select(diagnostic => diagnostic.ToString())));
                var assembly = Assembly.Load(image.ToArray());
                const string typePrefix =
                    "Unity2Foxglove.ManualAcceptance.";
                KindType = assembly.GetType(
                    typePrefix + "Phase184TransportClientMarkerKind",
                    throwOnError: true);
                DecisionType = assembly.GetType(
                    typePrefix + "Phase184TransportClientMarkerDecision",
                    throwOnError: true);
                var stateType = assembly.GetType(
                    typePrefix + "Phase184TransportClientMarkerState",
                    throwOnError: true);
                var constructor = stateType.GetConstructor(
                    InstanceMembers,
                    binder: null,
                    new[] { typeof(int) },
                    modifiers: null);
                Assert.NotNull(constructor);
                _state = constructor.Invoke(new object[] { maximumMarkerCount });
                _observe = RequiredMethod(stateType, "Observe");
                _resetPending = RequiredMethod(stateType, "ResetPending");
                _reset = RequiredMethod(stateType, "Reset");
                _isOverflowed = RequiredProperty(stateType, "IsOverflowed");
                _kind = RequiredProperty(DecisionType, "Kind");
                _active = RequiredProperty(DecisionType, "ActiveClientCount");
                _accepted = RequiredProperty(DecisionType, "TotalAcceptedClients");
            }

            internal Type KindType { get; }
            internal Type DecisionType { get; }

            internal bool IsOverflowed =>
                Assert.IsType<bool>(_isOverflowed.GetValue(_state));

            internal (string Kind, int Active, long Accepted) Observe(
                int active,
                long accepted)
            {
                var decision = _observe.Invoke(_state, new object[] { active, accepted });
                Assert.NotNull(decision);
                var kind = _kind.GetValue(decision);
                Assert.NotNull(kind);
                return (
                    kind.ToString(),
                    Assert.IsType<int>(_active.GetValue(decision)),
                    Assert.IsType<long>(_accepted.GetValue(decision)));
            }

            internal void ResetPending()
                => _resetPending.Invoke(_state, Array.Empty<object>());

            internal void Reset()
                => _reset.Invoke(_state, Array.Empty<object>());

            private static MethodInfo RequiredMethod(Type type, string name)
            {
                var method = type.GetMethod(name, InstanceMembers);
                Assert.NotNull(method);
                return method;
            }

            private static PropertyInfo RequiredProperty(Type type, string name)
            {
                var property = type.GetProperty(name, InstanceMembers);
                Assert.NotNull(property);
                return property;
            }
        }
    }
}
