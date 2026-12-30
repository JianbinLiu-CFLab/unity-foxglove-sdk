// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/TerunService
// Purpose: Deterministic local invocation result for existing generated services.

using System;
using System.Diagnostics;
using Newtonsoft.Json.Linq;

namespace Unity.FoxgloveSDK.Components
{
    public enum FoxgloveLocalServiceCallStatus
    {
        Succeeded,
        CompletedButSlow,
        MissingService,
        HandlerFailed,
        TimedOut
    }

    public readonly struct FoxgloveLocalServiceCallResult
    {
        public FoxgloveLocalServiceCallResult(
            FoxgloveLocalServiceCallStatus status,
            JToken response,
            string error,
            TimeSpan elapsed)
        {
            Status = status;
            Response = response;
            Error = error ?? string.Empty;
            Elapsed = elapsed;
        }

        public FoxgloveLocalServiceCallStatus Status { get; }
        public JToken Response { get; }
        public string Error { get; }
        public TimeSpan Elapsed { get; }
    }

    public static class FoxgloveLocalServiceCall
    {
        /// <summary>
        /// Invoke a generated service handler on the caller thread.
        /// </summary>
        /// <remarks>
        /// The timeout is evaluated after the synchronous handler returns; it is a
        /// slow-call threshold, not a preemptive cancellation mechanism.
        /// </remarks>
        public static FoxgloveLocalServiceCallResult Invoke(
            FoxgloveGeneratedServiceDescriptor descriptor,
            JToken request,
            TimeSpan timeout)
        {
            if (descriptor == null)
            {
                return new FoxgloveLocalServiceCallResult(
                    FoxgloveLocalServiceCallStatus.MissingService,
                    null,
                    "Service is not registered.",
                    TimeSpan.Zero);
            }

            var stopwatch = Stopwatch.StartNew();
            JToken response;
            try
            {
                response = descriptor.Handler(request ?? JValue.CreateNull());
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException)
                                       && !(ex is StackOverflowException)
                                       && !(ex is AccessViolationException))
            {
                stopwatch.Stop();
                return new FoxgloveLocalServiceCallResult(
                    FoxgloveLocalServiceCallStatus.HandlerFailed,
                    null,
                    ex.Message,
                    stopwatch.Elapsed);
            }

            stopwatch.Stop();
            if (timeout > TimeSpan.Zero && stopwatch.Elapsed > timeout)
            {
                return new FoxgloveLocalServiceCallResult(
                    FoxgloveLocalServiceCallStatus.CompletedButSlow,
                    response ?? JValue.CreateNull(),
                    "Service handler completed after the local call timeout threshold.",
                    stopwatch.Elapsed);
            }

            return new FoxgloveLocalServiceCallResult(
                FoxgloveLocalServiceCallStatus.Succeeded,
                response ?? JValue.CreateNull(),
                string.Empty,
                stopwatch.Elapsed);
        }
    }
}
