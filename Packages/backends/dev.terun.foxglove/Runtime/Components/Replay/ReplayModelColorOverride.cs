// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    internal sealed class ReplayModelColorOverride
    {
        private static readonly int BaseColorProperty = Shader.PropertyToID("_BaseColor");
        private readonly Color _originalBlockColor;
        private readonly Dictionary<Material, Material> _originalByCopy;

        private ReplayModelColorOverride(Color originalBlockColor, Dictionary<Material, Material> originalByCopy)
        {
            _originalBlockColor = originalBlockColor;
            _originalByCopy = originalByCopy;
        }

        internal static ReplayModelColorOverride Begin(Renderer renderer, MaterialPropertyBlock block)
        {
            if (block.HasColor(BaseColorProperty))
                return new ReplayModelColorOverride(block.GetColor(BaseColorProperty), null);

            var materials = renderer.sharedMaterials;
            var originalByCopy = new Dictionary<Material, Material>();
            for (var i = 0; i < materials.Length; i++)
            {
                var original = materials[i];
                if (original == null || !original.HasProperty(BaseColorProperty))
                    continue;
                var copy = new Material(original) { hideFlags = HideFlags.DontSave };
                originalByCopy.Add(copy, original);
                materials[i] = copy;
            }

            if (originalByCopy.Count == 0)
                return null;
            renderer.sharedMaterials = materials;
            return new ReplayModelColorOverride(default, originalByCopy);
        }

        internal void Apply(Renderer renderer, MaterialPropertyBlock block, Color color)
        {
            if (_originalByCopy == null)
            {
                ApplyBlockColor(renderer, block, color);
                return;
            }

            foreach (var copy in _originalByCopy.Keys)
                copy.SetColor(BaseColorProperty, color);
        }

        internal void Restore(Renderer renderer, MaterialPropertyBlock block)
        {
            if (_originalByCopy == null)
            {
                if (renderer != null)
                {
                    renderer.GetPropertyBlock(block);
                    ApplyBlockColor(renderer, block, _originalBlockColor);
                }
                return;
            }

            if (renderer != null)
            {
                var materials = renderer.sharedMaterials;
                var changed = false;
                for (var i = 0; i < materials.Length; i++)
                {
                    if (materials[i] == null || !_originalByCopy.TryGetValue(materials[i], out var original))
                        continue;
                    materials[i] = original;
                    changed = true;
                }
                if (changed)
                    renderer.sharedMaterials = materials;
            }

            foreach (var copy in _originalByCopy.Keys)
                Object.Destroy(copy);
        }

        internal static void ApplyBlockColor(Renderer renderer, MaterialPropertyBlock block, Color color)
        {
            block.SetColor(BaseColorProperty, color);
            renderer.SetPropertyBlock(block);
        }
    }
}
