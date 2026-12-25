// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Defines core Rerun runtime concepts shared by encoding, transport, and Unity layers.

using System;
using System.Text;

namespace Unity.RerunSDK.Core
{
    /// Represents a Rerun entity path (e.g. "world/cube", "logs/unity").
    public readonly struct RerunEntityPath : IEquatable<RerunEntityPath>
    {
        public string Value { get; }

        public static readonly RerunEntityPath Root = new("/");

        public RerunEntityPath(string path)
        {
            Value = string.IsNullOrEmpty(path) || path == "/" ? "/" : Normalize(path);
        }
        /// <summary>
        /// Handles the FromString workflow for this component.
        /// </summary>
        public static RerunEntityPath FromString(string raw)
        {
            return new RerunEntityPath(raw);
        }

#if UNITY_5_3_OR_NEWER
        /// Build an entity path from a GameObject's transform hierarchy.
        /// Uses the transform parent chain from leaf to root, reversed.
        public static RerunEntityPath FromGameObject(
            UnityEngine.GameObject go, string root = "world")
        {
            if (go == null) return new RerunEntityPath(root);

            var parts = new System.Collections.Generic.List<string>();
            var t = go.transform;
            while (t != null)
            {
                parts.Add(t.name);
                t = t.parent;
            }
            parts.Reverse();

            var sb = new StringBuilder(root);
            foreach (var p in parts)
                sb.Append('/').Append(p);
            return new RerunEntityPath(sb.ToString());
        }
#endif

        /// <summary>The path of an object below an entity, escaped like the paths of <see cref="FromString"/>.</summary>
        internal static string Child(string parent, string name)
        {
            var path = new StringBuilder(parent.TrimEnd('/'));
            var parts = name.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) path.Append("/_");
            foreach (var part in parts) path.Append('/').Append(EscapePart(part));
            return path.ToString();
        }

        private static string Normalize(string raw)
        {
            raw = raw.Trim('/');
            if (raw.Length == 0) return "/";

            var parts = raw.Split('/');
            var sb = new StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                if (string.IsNullOrEmpty(part))
                    throw new ArgumentException($"Entity path has empty segment: '{raw}'");

                if (i > 0) sb.Append('/');

                // First segment with __ prefix -> reserved Rerun prefix
                if (i == 0 && part.StartsWith("__"))
                    sb.Append("_user").Append(part);
                else
                    sb.Append(EscapePart(part));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Escapes a name like the official library: letters and digits of every language stay as they are.
        /// </summary>
        private static string EscapePart(string part)
        {
            var sb = new StringBuilder(part.Length);
            for (var i = 0; i < part.Length; i++)
            {
                var c = part[i];
                if (char.IsSurrogatePair(part, i))
                {
                    if (char.IsLetterOrDigit(part, i)) sb.Append(part, i, 2);
                    else AppendCodePoint(sb, char.ConvertToUtf32(part, i));
                    i++;
                }
                else if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.') sb.Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c >= ' ' && c <= '~') sb.Append('\\').Append(c);
                else AppendCodePoint(sb, char.IsSurrogate(c) ? 0xFFFD : c);
            }
            return sb.ToString();
        }

        private static void AppendCodePoint(StringBuilder path, int codePoint)
            => path.Append("\\u{").Append(codePoint.ToString("X4")).Append('}');

        /// <summary>
        /// Handles the Equals workflow for this component.
        /// </summary>
        public bool Equals(RerunEntityPath other) => Value == other.Value;
        /// <summary>
        /// Handles the Equals workflow for this component.
        /// </summary>
        public override bool Equals(object obj) => obj is RerunEntityPath other && Equals(other);
        /// <summary>
        /// Returns the current runtime value or snapshot.
        /// </summary>
        public override int GetHashCode() => Value?.GetHashCode() ?? 0;
        /// <summary>
        /// Handles the ToString workflow for this component.
        /// </summary>
        public override string ToString() => Value;

        public static bool operator ==(RerunEntityPath a, RerunEntityPath b) => a.Value == b.Value;
        public static bool operator !=(RerunEntityPath a, RerunEntityPath b) => a.Value != b.Value;
    }
}
