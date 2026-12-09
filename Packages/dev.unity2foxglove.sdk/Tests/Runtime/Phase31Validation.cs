// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests
// Purpose: Phase 31 validation — Source Generator consistency test and
// MCAP chunk CRC32 integrity test.

using System;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase31Validation
    {
        /// <summary>
        /// Entry point: runs all Phase 31 checks. Throws on first failure.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine("=== Phase 31: Source Generator Consistency ===");
            SourceGeneratorOutputChecks.VerifySingleTopic();
            SourceGeneratorOutputChecks.VerifyTwoFieldsSameTopic();
            SourceGeneratorOutputChecks.VerifyTwoTopics();
            SourceGeneratorOutputChecks.VerifyVector3Decomp();
            SourceGeneratorOutputChecks.VerifyQuaternionDecomp();
            SourceGeneratorOutputChecks.VerifyColorDecomp();
            SourceGeneratorOutputChecks.VerifyUnderscoreStrip();
            SourceGeneratorOutputChecks.VerifyGlobalNamespace();
            SourceGeneratorOutputChecks.VerifySchemaName();
            SourceGeneratorOutputChecks.VerifyOutputStructure();

            // MCAP CRC32 integrity
            Console.WriteLine("=== Phase 31: MCAP Chunk CRC32 ===");
            RecordingAndIntegrityChecks.VerifyCrc32Deterministic();
            RecordingAndIntegrityChecks.VerifyCrc32ZeroOnEmpty();
            RecordingAndIntegrityChecks.VerifyCrc32Roundtrip();

            // MCAP robustness
            Console.WriteLine("=== Phase 31: MCAP Robustness ===");
            RecordingAndIntegrityChecks.VerifyMalformedMagicRejected();
            RecordingAndIntegrityChecks.VerifyTruncatedStreamRejected();
            RecordingAndIntegrityChecks.VerifyTrailingMagicMismatchRejected();
            McapReplayLoadChecks.VerifyReplayLoadReportsUnfinalizedFile();
            RecordingAndIntegrityChecks.VerifyRecorderCloseFinalizesAfterFailureFlag();
            RecordingAndIntegrityChecks.VerifyRecorderOwnsFileStreamWhenRequested();
            RecordingAndIntegrityChecks.VerifyCrcMismatchDetected();
            RecordingAndIntegrityChecks.VerifyZeroLengthTopicHandled();
            RecordingAndIntegrityChecks.VerifyAttachmentInSummaryRejected();
            RecordingAndIntegrityChecks.VerifyAttachmentIndexSafeSkip();
            McapReplayLoadChecks.VerifyReplayLoadDisposesPreviousStream();
            Console.WriteLine("Phase 31: All checks passed.\n");
        }
    }
}
