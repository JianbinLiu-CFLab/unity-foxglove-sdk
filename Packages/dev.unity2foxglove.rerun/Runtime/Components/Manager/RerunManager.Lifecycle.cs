// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Owns Unity lifecycle callbacks for the Rerun manager component.

using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    public partial class RerunManager
    {
        private void Awake()
        {
            if (_runInBackground)
                Application.runInBackground = true;

            MigrateLegacyOutputPath();
        }

        private void OnValidate()
        {
            MigrateLegacyOutputPath();
        }

        private void OnEnable()
        {
            if (_startedOnce)
                StartAutomatically();
        }

        private void Start()
        {
            _startedOnce = true;
            StartAutomatically();
        }

        private void Update()
        {
            ReportOutputProblems();
            DiscoverGeneratedLogSourcesIfDue();
            DriveGeneratedLogSources();
        }

        private void OnDisable()
        {
            StopReplay();
            StopRecording();
        }

        private void OnDestroy()
        {
            StopReplay();
            StopRecording();
        }
    }
}
