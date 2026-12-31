// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Extracted from TerunTopicSinkRouter.cs (TerunTopicSinkFault).

using System;
using Terun;

namespace Unity.FoxgloveSDK.Components
{
    public sealed class TerunTopicSinkFault
    {
        public TerunTopicSinkFault(
            string sinkName,
            string topic,
            string operation,
            Exception exception)
        {
            SinkName = sinkName ?? string.Empty;
            Topic = topic ?? string.Empty;
            Operation = operation ?? string.Empty;
            Exception = exception;
        }

        public string SinkName { get; }
        public string Topic { get; }
        public string Operation { get; }
        public Exception Exception { get; }
    }
}
