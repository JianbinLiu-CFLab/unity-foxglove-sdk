// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Tests/Unit
// Purpose: Minimal Unity and Manager compile stubs for headless .NET xUnit validation of the Rerun adapter.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace UnityEngine
{
    public sealed class MissingReferenceException : Exception
    {
        public MissingReferenceException(string message)
            : base(message)
        {
        }
    }

    public static class Application
    {
        public static string dataPath { get; set; } = Path.Combine(Path.GetTempPath(), "Assets");
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class AddComponentMenuAttribute : Attribute
    {
        public AddComponentMenuAttribute(string menuName)
        {
        }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class DisallowMultipleComponentAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeField : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class MinAttribute : Attribute
    {
        public MinAttribute(float min)
        {
        }
    }

    public class Object
    {
        internal bool IsDestroyedStub { get; private set; }

        public static void DestroyImmediate(Object obj)
        {
            if (obj == null || obj.IsDestroyedStub)
                return;

            if (obj is Behaviour behaviour)
            {
                if (behaviour.enabled)
                    behaviour.InvokeLifecycleStub("OnDisable");
                behaviour.InvokeLifecycleStub("OnDestroy");
                behaviour.DetachFromGameObjectStub();
            }

            obj.IsDestroyedStub = true;
        }
    }

    public class GameObject : Object
    {
        private readonly List<Component> _components = new List<Component>();

        public GameObject(string name = "RerunHost")
        {
            Name = name;
        }

        public string Name { get; }

        public T AddComponent<T>() where T : Component, new()
        {
            var component = new T();
            component.AttachToGameObjectStub(this);
            _components.Add(component);
            if (component is Behaviour behaviour && behaviour.enabled)
                behaviour.InvokeLifecycleStub("OnEnable");
            return component;
        }

        public T GetComponent<T>() where T : Component
        {
            for (var index = 0; index < _components.Count; index++)
            {
                if (_components[index] is T typed && !typed.IsDestroyedStub)
                    return typed;
            }

            return null;
        }

        internal void RemoveComponentStub(Component component)
        {
            _components.Remove(component);
        }
    }

    public class Component : Object
    {
        private GameObject _gameObject;

        public GameObject gameObject
        {
            get
            {
                if (IsDestroyedStub)
                    throw new MissingReferenceException("Destroyed Component cannot access gameObject.");
                return _gameObject;
            }
        }

        public T GetComponent<T>() where T : Component
            => gameObject?.GetComponent<T>();

        internal void AttachToGameObjectStub(GameObject owner)
        {
            _gameObject = owner;
        }

        internal void DetachFromGameObjectStub()
        {
            _gameObject?.RemoveComponentStub(this);
            _gameObject = null;
        }
    }

    public class Behaviour : Component
    {
        private bool _enabled = true;

        public bool enabled
        {
            get
            {
                if (IsDestroyedStub)
                    throw new MissingReferenceException("Destroyed Behaviour cannot access enabled.");
                return _enabled;
            }
            set
            {
                if (IsDestroyedStub)
                    throw new MissingReferenceException("Destroyed Behaviour cannot change enabled.");
                if (_enabled == value)
                    return;
                _enabled = value;
                InvokeLifecycleStub(_enabled ? "OnEnable" : "OnDisable");
            }
        }

        public bool isActiveAndEnabled
        {
            get
            {
                if (IsDestroyedStub)
                    throw new MissingReferenceException("Destroyed Behaviour cannot access isActiveAndEnabled.");
                return _enabled && gameObject != null && !gameObject.IsDestroyedStub;
            }
        }

        internal void InvokeLifecycleStub(string methodName)
        {
            var method = GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            method?.Invoke(this, null);
        }
    }

    public class MonoBehaviour : Behaviour
    {
    }
}

namespace Unity.FoxgloveSDK.IO
{
    public interface IMcapMessageDecoderFactory
    {
    }
}

namespace Unity.FoxgloveSDK.Components
{
    public sealed class FoxgloveManager : UnityEngine.MonoBehaviour
    {
        internal FoxRunTransportProviderRegistry Registry { get; } =
            new FoxRunTransportProviderRegistry();

        public FoxRunTransportRegistrationResult RegisterFoxRunTransportProvider(
            IFoxRunTransportProvider provider)
            => Registry.Register(provider);

        public bool UnregisterFoxRunTransportProvider(
            IFoxRunTransportProvider provider)
            => Registry.Unregister(provider);
    }
}
