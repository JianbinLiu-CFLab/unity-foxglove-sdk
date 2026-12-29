// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Verifies what the package tells the Unity linker to keep in Players.

using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using UnityEditor.Build;

namespace Unity.RerunSDK.Editor.Tests
{
    public sealed class PlayerLinkerTests
    {
        [Test]
        public void PlayersKeepTheOptionalHttp2HandlerOfLiveOutput()
        {
            IUnityLinkerProcessor processor = new TerunBuildPreprocess();
            var assemblies = XDocument.Load(processor.GenerateAdditionalLinkXmlFile(null, null)).Root.Elements("assembly");
            var handler = assemblies.Single(
                item => (string)item.Attribute("fullname") == "Cysharp.Net.Http.YetAnotherHttpHandler");
            Assert.AreEqual("all", (string)handler.Attribute("preserve"));
            Assert.AreEqual("1", (string)handler.Attribute("ignoreIfMissing"));
        }
    }
}
