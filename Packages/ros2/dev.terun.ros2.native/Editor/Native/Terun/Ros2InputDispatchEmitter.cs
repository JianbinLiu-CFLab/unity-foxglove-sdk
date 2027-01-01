// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/FoxgloveSourceEmitter
// Purpose: Emits closed native ROS2 registration, owned deep copy/dispose, and main-thread apply.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Unity.FoxgloveSDK.Editor
{
    internal static class Ros2InputDispatchEmitter
    {
        internal const string NativeNamespace = "global::Unity2Foxglove.Ros2ForUnity.Native.";

        internal static void EmitConditionalPartial(
            StringBuilder sb,
            string ns,
            string className,
            IReadOnlyList<ITerunR2fuEmitterMember> members,
            IReadOnlyList<string> publishTopics)
        {
            if (members == null || members.Count == 0)
                return;

            var escapedNamespace = IdentifierUtils.EscapeQualifiedName(ns);
            var escapedClassName = IdentifierUtils.EscapeIdentifier(className);
            var pad = string.IsNullOrEmpty(ns) ? string.Empty : "    ";
            var declaringType = string.IsNullOrEmpty(ns) ? className : ns + "." + className;
            sb.AppendLine();
            sb.AppendLine("#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)");
            if (!string.IsNullOrEmpty(escapedNamespace))
            {
                sb.AppendLine("namespace " + escapedNamespace);
                sb.AppendLine("{");
            }

            sb.AppendLine(pad + "partial class " + escapedClassName + " : " + NativeNamespace + "ITerunRos2SubscriptionSource");
            sb.AppendLine(pad + "{");
            for (var i = 0; i < members.Count; i++)
            {
                if (members[i].IsStream)
                    continue;
                var typeName = GlobalTypeName(members[i].Ros2MessageShape.FullyQualifiedTypeName);
                sb.AppendLine(pad + "    private " + typeName + " __terunRos2AppliedOwned_" + i + ";");
                if (members[i].Policy == 4)
                    sb.AppendLine(pad + "    private int __terunRos2Trigger_" + TriggerFieldSuffix(members[i]) + ";");
            }

            sb.AppendLine();
            sb.AppendLine(pad + "    int " + NativeNamespace + "ITerunRos2SubscriptionSource.TerunRos2SubscriptionCount => " + members.Count + ";");
            sb.AppendLine();
            sb.AppendLine(pad + "    void " + NativeNamespace + "ITerunRos2SubscriptionSource.TerunRos2RegisterSubscriptions(");
            sb.AppendLine(pad + "        " + NativeNamespace + "ITerunRos2SubscriptionRegistrar registrar)");
            sb.AppendLine(pad + "    {");
            sb.AppendLine(pad + "        if (registrar == null) throw new global::System.ArgumentNullException(nameof(registrar));");
            for (var i = 0; i < members.Count; i++)
                EmitRegistration(sb, pad, declaringType, members[i], i);
            sb.AppendLine(pad + "    }");

            for (var i = 0; i < members.Count; i++)
                EmitBindingMethods(sb, pad, members[i], i, publishTopics);

            sb.AppendLine(pad + "}");
            if (!string.IsNullOrEmpty(escapedNamespace))
                sb.AppendLine("}");
            sb.AppendLine("#endif");
        }

        private static void EmitRegistration(
            StringBuilder sb,
            string pad,
            string declaringType,
            ITerunR2fuEmitterMember member,
            int index)
        {
            var shape = member.Ros2MessageShape;
            var typeName = GlobalTypeName(shape.FullyQualifiedTypeName);
            var id = BuildContractId(
                declaringType,
                member.MemberName,
                member.Topic,
                member.Source,
                shape.CanonicalRosType,
                member);
            if (member.IsStream)
            {
                var access = TypeExprEmitter.MemberAccess(member.MemberName);
                sb.AppendLine(pad + "        var __terunRos2Stream_" + index + " = " + access + ";");
                sb.AppendLine(
                    pad + "        var __terunRos2TryAdmit_" + index
                    + " = __terunRos2Stream_" + index
                    + " == null ? null : new global::System.Func<bool>(__terunRos2Stream_"
                    + index + ".TryAdmitInput);");
                sb.AppendLine(
                    pad + "        var __terunRos2CancelAdmission_" + index
                    + " = __terunRos2Stream_" + index
                    + " == null ? null : new global::System.Func<bool>(__terunRos2Stream_"
                    + index + ".CancelAdmissionCredit);");
            }
            sb.AppendLine(
                pad + "        registrar."
                + (member.IsStream
                    ? "RegisterStream<" + typeName + ", " + typeName + ">("
                    : "Register<" + typeName + ">("));
            sb.AppendLine(pad + "            new " + NativeNamespace + "TerunRos2GeneratedContract(");
            sb.AppendLine(pad + "                \"" + StringLiteralEmitter.CSharpStringLiteral(id) + "\",");
            sb.AppendLine(pad + "                \"" + StringLiteralEmitter.CSharpStringLiteral(member.Topic) + "\",");
            sb.AppendLine(pad + "                \"" + StringLiteralEmitter.CSharpStringLiteral(declaringType) + "\",");
            sb.AppendLine(pad + "                \"" + StringLiteralEmitter.CSharpStringLiteral(member.MemberName) + "\",");
            sb.AppendLine(pad + "                \"" + StringLiteralEmitter.CSharpStringLiteral(shape.CanonicalRosType) + "\",");
            sb.AppendLine(pad + "                " + ModeLiteral(member.Mode) + ",");
            sb.AppendLine(pad + "                " + SourceLiteral(member.Source) + ",");
            AppendQosArguments(sb, pad + "                ", member);
            sb.AppendLine(pad + "                " + (member.GeneratesRos2NativeRegistration ? "true" : "false") + ",");
            sb.AppendLine(pad + "                " + PolicyLiteral(member.Policy) + ",");
            sb.AppendLine(pad + "                " + TypeExprEmitter.FloatLiteral(member.Hz) + ",");
            sb.AppendLine(pad + "                " + (member.HasExplicitHz ? "true" : "false") + ",");
            sb.AppendLine(pad + "                " + TypeExprEmitter.FloatLiteral(
                member.Policy == 2 && member.HasExplicitHz && member.Hz > 0f
                    ? 1f / member.Hz
                    : 0f) + "),");
            sb.AppendLine(pad + "            "
                + (member.IsStream
                    ? "__terunRos2TryAdmit_" + index + ","
                    : "static (source, budget) => __TerunRos2Copy_" + index + "(source, budget),"));
            if (member.IsStream)
                sb.AppendLine(pad + "            static (source, budget) => __TerunRos2Copy_" + index + "(source, budget),");
            if (member.IsStream)
            {
                sb.AppendLine(pad + "            owned =>");
                sb.AppendLine(pad + "            {");
                sb.AppendLine(pad + "                __terunRos2Stream_" + index + ".TryEnqueueOwnedAfterAdmission(");
                sb.AppendLine(pad + "                    owned,");
                sb.AppendLine(pad + "                    static value => __TerunRos2Dispose_" + index + "(value));");
                sb.AppendLine(pad + "            },");
                sb.AppendLine(pad + "            () => __terunRos2Stream_" + index + ".Clear(),");
                sb.AppendLine(pad + "            __terunRos2CancelAdmission_" + index + ");");
                return;
            }
            sb.AppendLine(pad + "            static owned => __TerunRos2Dispose_" + index + "(owned),");
            sb.AppendLine(pad + "            owned => __TerunRos2Apply_" + index + "(owned),");
            sb.AppendLine(pad + "            owned => __TerunRos2ClearIfOwned_" + index + "(owned),");
            sb.AppendLine(pad + "            static (left, right) => __TerunRos2Equals_" + index + "(left, right),");
            sb.AppendLine(pad + "            " + (member.Policy == 4
                ? "() => global::System.Threading.Interlocked.Exchange(ref __terunRos2Trigger_" + TriggerFieldSuffix(member) + ", 0) != 0"
                : "static () => false") + ",");
            sb.AppendLine(pad + "            " + ConditionDelegate(member) + ");");
        }

        private static string ModeLiteral(int mode)
            => "(global::Terun.TerunFlow)" +
               mode.ToString(CultureInfo.InvariantCulture);

        private static string PolicyLiteral(int policy)
            => "(global::Terun.TerunPolicy)" +
               policy.ToString(CultureInfo.InvariantCulture);

        private static string TriggerFieldSuffix(ITerunR2fuEmitterMember member)
            => IdentifierUtils.SanitizeIdentifier(member.MemberName.TrimStart('_'))
               + "_"
               + TopicMetadataEmitter.Sha256Hex(
                       (member.MemberName ?? string.Empty) + "|" + (member.Topic ?? string.Empty))
                   .Substring(0, 8);

        private static string SourceLiteral(string provider)
        {
            if (string.Equals(
                    provider,
                    TerunR2fuGenerationConstants.ProviderId,
                    StringComparison.Ordinal))
                return NativeNamespace + "TerunRos2RouteEndpoint.R2fu";
            if (string.Equals(
                    provider,
                    TerunR2fuGenerationConstants.WebSocketProviderId,
                    StringComparison.Ordinal))
                return NativeNamespace + "TerunRos2RouteEndpoint.WebSocket";
            return "(" + NativeNamespace + "TerunRos2RouteEndpoint)0";
        }

        internal static void AppendQosArguments(
            StringBuilder sb,
            string pad,
            ITerunR2fuEmitterMember member,
            bool trailingComma = true)
        {
            sb.AppendLine(pad + QosProfileLiteral(member.QosProfile) + ",");
            sb.AppendLine(pad + "false,");
            sb.AppendLine(pad + QosReliabilityLiteral(member.QosReliability) + ",");
            sb.AppendLine(pad + Has(member, TerunNamedArgumentPresence.Reliability) + ",");
            sb.AppendLine(pad + QosDurabilityLiteral(member.QosDurability) + ",");
            sb.AppendLine(pad + Has(member, TerunNamedArgumentPresence.Durability) + ",");
            sb.AppendLine(pad + QosHistoryLiteral(member.QosHistory) + ",");
            sb.AppendLine(pad + Has(member, TerunNamedArgumentPresence.History) + ",");
            sb.AppendLine(pad + member.QosDepth.ToString(CultureInfo.InvariantCulture) + ",");
            sb.AppendLine(
                pad
                + Has(member, TerunNamedArgumentPresence.Depth)
                + (trailingComma ? "," : string.Empty));
        }

        internal static string BuildContractId(
            string declaringType,
            string memberName,
            string topic,
            string source,
            string canonicalRosType,
            ITerunR2fuEmitterMember member)
        {
            var id = new StringBuilder("terun-ros2-subscription:v2|");
            AppendContractIdSegment(id, declaringType);
            AppendContractIdSegment(id, memberName);
            AppendContractIdSegment(id, topic);
            AppendContractIdSegment(id, source);
            AppendContractIdSegment(id, canonicalRosType);
            AppendContractIdSegment(id, member.QosProfile);
            AppendContractIdSegment(id, member.QosReliability);
            AppendContractIdSegment(id, member.QosDurability);
            AppendContractIdSegment(id, member.QosHistory);
            AppendContractIdSegment(id, member.QosDepth.ToString(CultureInfo.InvariantCulture));
            AppendContractIdSegment(
                id,
                ((long)(member.NamedArgumentPresence
                        & (TerunNamedArgumentPresence.Reliability
                           | TerunNamedArgumentPresence.Durability
                           | TerunNamedArgumentPresence.History
                           | TerunNamedArgumentPresence.Depth)))
                .ToString(CultureInfo.InvariantCulture));
            return id.ToString();
        }

        private static string Has(
            ITerunR2fuEmitterMember member,
            TerunNamedArgumentPresence presence)
            => (member.NamedArgumentPresence & presence) != 0 ? "true" : "false";

        private static string QosProfileLiteral(string value)
        {
            return "(global::Unity2Foxglove.Ros2ForUnity.Native.TerunQosProfile)0";
        }

        private static string QosReliabilityLiteral(string value)
        {
            if (string.Equals(value, "reliable", StringComparison.Ordinal))
                return "global::Unity2Foxglove.Ros2ForUnity.Native.TerunQosReliability.Reliable";
            if (string.Equals(value, "best-effort", StringComparison.Ordinal))
                return "global::Unity2Foxglove.Ros2ForUnity.Native.TerunQosReliability.BestEffort";
            if (string.Equals(value, "system-default", StringComparison.Ordinal))
                return "global::Unity2Foxglove.Ros2ForUnity.Native.TerunQosReliability.SystemDefault";
            return "(global::Unity2Foxglove.Ros2ForUnity.Native.TerunQosReliability)0";
        }

        private static string QosDurabilityLiteral(string value)
        {
            if (string.Equals(value, "volatile", StringComparison.Ordinal))
                return "global::Unity2Foxglove.Ros2ForUnity.Native.TerunQosDurability.Volatile";
            if (string.Equals(value, "transient-local", StringComparison.Ordinal))
                return "global::Unity2Foxglove.Ros2ForUnity.Native.TerunQosDurability.TransientLocal";
            if (string.Equals(value, "system-default", StringComparison.Ordinal))
                return "global::Unity2Foxglove.Ros2ForUnity.Native.TerunQosDurability.SystemDefault";
            return "(global::Unity2Foxglove.Ros2ForUnity.Native.TerunQosDurability)0";
        }

        private static string QosHistoryLiteral(string value)
        {
            if (string.Equals(value, "keep-last", StringComparison.Ordinal))
                return "global::Unity2Foxglove.Ros2ForUnity.Native.TerunQosHistory.KeepLast";
            if (string.Equals(value, "keep-all", StringComparison.Ordinal))
                return "global::Unity2Foxglove.Ros2ForUnity.Native.TerunQosHistory.KeepAll";
            if (string.Equals(value, "system-default", StringComparison.Ordinal))
                return "global::Unity2Foxglove.Ros2ForUnity.Native.TerunQosHistory.SystemDefault";
            return "(global::Unity2Foxglove.Ros2ForUnity.Native.TerunQosHistory)0";
        }

        private static void AppendContractIdSegment(StringBuilder id, string value)
        {
            value = value ?? string.Empty;
            id.Append(value.Length.ToString(CultureInfo.InvariantCulture));
            id.Append(':');
            id.Append(value);
        }

        private static void EmitBindingMethods(
            StringBuilder sb,
            string pad,
            ITerunR2fuEmitterMember member,
            int index,
            IReadOnlyList<string> publishTopics)
        {
            var shape = member.Ros2MessageShape;
            var typeName = GlobalTypeName(shape.FullyQualifiedTypeName);
            var helpers = new Ros2OwnedCopyEmitter.NestedHelperRegistry(index);
            sb.AppendLine();
            Ros2OwnedCopyEmitter.EmitCopyMethod(sb, pad, "__TerunRos2Copy_" + index, "__TerunRos2Dispose_" + index, shape, helpers);
            sb.AppendLine();
            Ros2OwnedCopyEmitter.EmitDisposeMethod(sb, pad, "__TerunRos2Dispose_" + index, shape, helpers);

            for (var helperIndex = 0; helperIndex < helpers.Count; helperIndex++)
            {
                var helper = helpers[helperIndex];
                sb.AppendLine();
                Ros2OwnedCopyEmitter.EmitCopyMethod(sb, pad, helper.CopyName, helper.DisposeName, helper.Shape, helpers);
                sb.AppendLine();
                Ros2OwnedCopyEmitter.EmitDisposeMethod(sb, pad, helper.DisposeName, helper.Shape, helpers);
            }

            if (member.IsStream)
                return;

            sb.AppendLine();
            Ros2OwnedCopyEmitter.EmitEqualsMethod(sb, pad, "__TerunRos2Equals_" + index, shape, helpers);
            for (var helperIndex = 0; helperIndex < helpers.Count; helperIndex++)
            {
                var helper = helpers[helperIndex];
                sb.AppendLine();
                Ros2OwnedCopyEmitter.EmitEqualsMethod(sb, pad, helper.EqualsName, helper.Shape, helpers);
            }

            var access = TypeExprEmitter.MemberAccess(member.MemberName);
            sb.AppendLine();
            sb.AppendLine(pad + "    private void __TerunRos2Apply_" + index + "(" + typeName + " owned)");
            sb.AppendLine(pad + "    {");
            sb.AppendLine(pad + "        try");
            sb.AppendLine(pad + "        {");
            sb.AppendLine(pad + "            " + access + " = owned;");
            sb.AppendLine(pad + "        }");
            sb.AppendLine(pad + "        catch");
            sb.AppendLine(pad + "        {");
            sb.AppendLine(pad + "            if (global::System.Object.ReferenceEquals(" + access + ", owned))");
            sb.AppendLine(pad + "            {");
            sb.AppendLine(pad + "                try");
            sb.AppendLine(pad + "                {");
            sb.AppendLine(pad + "                    " + access + " = null;");
            sb.AppendLine(pad + "                }");
            sb.AppendLine(pad + "                catch");
            sb.AppendLine(pad + "                {");
            sb.AppendLine(pad + "                }");
            sb.AppendLine(pad + "                if (global::System.Object.ReferenceEquals(" + access + ", owned))");
            sb.AppendLine(pad + "                {");
            sb.AppendLine(pad + "                    __terunRos2AppliedOwned_" + index + " = owned;");
            EmitRemoteOriginMark(sb, pad + "                    ", member, publishTopics);
            sb.AppendLine(pad + "                    return;");
            sb.AppendLine(pad + "                }");
            sb.AppendLine(pad + "            }");
            sb.AppendLine(pad + "            throw;");
            sb.AppendLine(pad + "        }");
            sb.AppendLine(pad + "        __terunRos2AppliedOwned_" + index + " = owned;");
            EmitRemoteOriginMark(sb, pad + "        ", member, publishTopics);
            sb.AppendLine(pad + "    }");
            sb.AppendLine();
            sb.AppendLine(pad + "    private bool __TerunRos2ClearIfOwned_" + index + "(" + typeName + " owned)");
            sb.AppendLine(pad + "    {");
            sb.AppendLine(pad + "        var cleared = false;");
            sb.AppendLine(pad + "        if (global::System.Object.ReferenceEquals(" + access + ", owned))");
            sb.AppendLine(pad + "        {");
            sb.AppendLine(pad + "            " + access + " = null;");
            sb.AppendLine(pad + "            cleared = true;");
            sb.AppendLine(pad + "        }");
            sb.AppendLine(pad + "        if (global::System.Object.ReferenceEquals(__terunRos2AppliedOwned_" + index + ", owned))");
            sb.AppendLine(pad + "            __terunRos2AppliedOwned_" + index + " = null;");
            sb.AppendLine(pad + "        return cleared;");
            sb.AppendLine(pad + "    }");

        }

        private static string ConditionDelegate(ITerunR2fuEmitterMember member)
        {
            return string.IsNullOrWhiteSpace(member.OnlyIf)
                ? "null"
                : "() => " + ConditionEmitter.ConditionAccess(
                    member.OnlyIf,
                    member.ConditionMemberKind);
        }


        private static void EmitRemoteOriginMark(
            StringBuilder sb,
            string pad,
            ITerunR2fuEmitterMember member,
            IReadOnlyList<string> publishTopics)
        {
            if (member.Mode != 3 || publishTopics == null)
                return;

            for (var index = 0; index < publishTopics.Count; index++)
            {
                if (!string.Equals(publishTopics[index], member.Topic, StringComparison.Ordinal))
                    continue;

                sb.AppendLine(pad + "__TerunMarkRemoteApplied_" + index + "();");
                return;
            }
        }

        internal static string GlobalTypeName(string typeName)
        {
            var value = IdentifierUtils.EscapeTypeName(typeName ?? string.Empty);
            if (value.StartsWith("global::", StringComparison.Ordinal))
                return value;
            switch (value)
            {
                case "bool": case "byte": case "sbyte": case "short": case "ushort":
                case "int": case "uint": case "long": case "ulong": case "float":
                case "double": case "char": case "string": case "object":
                    return value;
                default:
                    return "global::" + value;
            }
        }
    }
}
