// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Core
{
    public partial class ReplayController
    {
        private readonly struct ReplayChannelContext
        {
            public readonly string Topic;
            public readonly string MessageEncoding;
            public readonly string SchemaName;
            public readonly string SchemaEncoding;

            public ReplayChannelContext(McapChannel channel, McapSchema schema)
            {
                Topic = channel?.Topic ?? string.Empty;
                MessageEncoding = channel?.MessageEncoding ?? string.Empty;
                SchemaName = schema?.Name ?? string.Empty;
                SchemaEncoding = schema?.Encoding ?? string.Empty;
            }
        }

        private readonly struct ReplayCallbackDispatch
        {
            private ReplayCallbackDispatch(
                ReplayMessageContext? messageContext,
                IReadOnlyList<ReplayMessageContext> messageBatch,
                ReplayBatchContext? batchContext,
                bool isBatch,
                long generation = 0,
                ExternalReplayCursorReceipt receipt = null,
                ReplayCursorDispatchPath path = default)
            {
                MessageContext = messageContext;
                MessageBatch = messageBatch;
                BatchContext = batchContext;
                IsBatch = isBatch;
                Generation = generation;
                Receipt = receipt;
                Path = path;
            }

            public ReplayMessageContext? MessageContext { get; }
            public IReadOnlyList<ReplayMessageContext> MessageBatch { get; }
            public ReplayBatchContext? BatchContext { get; }
            public bool IsBatch { get; }
            public long Generation { get; }
            public ExternalReplayCursorReceipt Receipt { get; }
            public ReplayCursorDispatchPath Path { get; }

            public ReplayCallbackDispatch WithGeneration(long generation)
                => new ReplayCallbackDispatch(MessageContext, MessageBatch, BatchContext, IsBatch, generation, Receipt, Path);

            public static ReplayCallbackDispatch ForMessage(ReplayMessageContext context)
                => new ReplayCallbackDispatch(context, null, null, isBatch: false);

            public static ReplayCallbackDispatch ForMessageBatch(
                IReadOnlyList<ReplayMessageContext> messages,
                ReplayBatchContext batchContext,
                ExternalReplayCursorReceipt receipt,
                ReplayCursorDispatchPath path)
                => new ReplayCallbackDispatch(null, messages, batchContext, isBatch: false, receipt: receipt, path: path);

            public static ReplayCallbackDispatch ForEmptySceneDispatch(
                ExternalReplayCursorReceipt receipt,
                ReplayCursorDispatchPath path)
                => new ReplayCallbackDispatch(
                    null, Array.Empty<ReplayMessageContext>(), null, isBatch: false, receipt: receipt, path: path);

            public static ReplayCallbackDispatch ForBatch(ReplayBatchContext context)
                => new ReplayCallbackDispatch(null, null, context, isBatch: true);
        }
    }
}
