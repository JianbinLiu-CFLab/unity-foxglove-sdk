// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Extracted from TerunTopicBus.cs (TerunTopicRegistrationResult, TerunTopicSubscriberFault, TerunTopicPublishResult).

using System;

namespace Unity.FoxgloveSDK.Components
{
    public readonly struct TerunTopicRegistrationResult
    {
        public TerunTopicRegistrationResult(bool accepted, string diagnostic)
        {
            Accepted = accepted;
            Diagnostic = diagnostic ?? string.Empty;
        }

        public bool Accepted { get; }
        public string Diagnostic { get; }
    }

    public sealed class TerunTopicSubscriberFault
    {
        public TerunTopicSubscriberFault(string topic, string origin, Exception exception)
        {
            Topic = topic ?? string.Empty;
            Origin = origin ?? string.Empty;
            Exception = exception;
        }

        public string Topic { get; }
        public string Origin { get; }
        public Exception Exception { get; }
    }

    /// <summary>Aggregate result from one typed local-bus publication.</summary>
    public readonly struct TerunTopicPublishResult
    {
        internal TerunTopicPublishResult(int matched, int succeeded, int failed)
        {
            Matched = matched;
            Succeeded = succeeded;
            Failed = failed;
        }

        public int Matched { get; }
        public int Succeeded { get; }
        public int Failed { get; }
        public bool AllSucceeded => Matched > 0 && Succeeded == Matched && Failed == 0;
    }
}
