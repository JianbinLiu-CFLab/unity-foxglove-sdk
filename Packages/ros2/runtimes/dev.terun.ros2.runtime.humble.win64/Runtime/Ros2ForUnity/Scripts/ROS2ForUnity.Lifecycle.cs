// Copyright 2019-2021 Robotec.ai.
// Modifications Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
//
// Modifications by Jianbin Liu:
// - Added Jazzy/Lyrical distro support and Lyrical ROS2CS_SPIN_FALLBACK setup.
// - Added Unicode Windows CRT environment writes for standalone native getenv callers.
// - Added reference-counted init/shutdown, editor shutdown hooks, and standalone runtime path probing.
// - Sealed custom native plugin registration before ros2cs initialization.
// - Registered the Windows runtime plugin directory with ros2cs before initialization.
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif
using System.Xml;

namespace ROS2
{

internal partial class ROS2ForUnity
{
    /// <summary>
    /// Acquires a context reference and invokes registration while holding the lifecycle admission lock.
    /// </summary>
    internal static ROS2ForUnity AcquireContextOwner(Action<ROS2ForUnity> onAcquired)
    {
        lock (initMutex)
        {
            ROS2ForUnity instance = new ROS2ForUnity();
            onAcquired(instance);
            return instance;
        }
    }

    /// <summary>
    /// Creates or shares the process-wide ROS2cs context and configures runtime paths.
    /// </summary>
    internal ROS2ForUnity()
    {
        lock (initMutex)
        {
            if (lifecycleState == LifecycleState.ShuttingDown
                || lifecycleState == LifecycleState.ShutdownPending
                || lifecycleState == LifecycleState.NativeShutdownPending)
            {
                throw new InvalidOperationException("Ros2 For Unity is shutting down and cannot create a new context reference.");
            }

            if (lifecycleState == LifecycleState.ShutdownFailed)
            {
                throw new InvalidOperationException("Ros2 For Unity shutdown failed and cannot create a new context reference.");
            }

            if (lifecycleState == LifecycleState.Initialized)
            {
                Generation = contextGeneration;
                referenceCount++;
                ownsReference = true;
                return;
            }

            // Load metadata
            LoadMetadata();
            string currentRos2Version = GetROSVersion();
            string standalone = IsStandalone() ? "standalone" : "non-standalone";

            // Self checks
            CheckROSSupport(currentRos2Version);
            CheckIntegrity();
            bool standaloneBuild = IsStandalone();
            WarnIfLyricalSpinFallbackUnset(currentRos2Version, standaloneBuild);

            // Library loading
            if (standaloneBuild)
            {
                // For standalone, currentRos2Version comes from metadata, not ROS_DISTRO.
                // SetStandaloneRosDistro must stay after CheckROSSupport/CheckIntegrity.
                string requestedRmw = Environment.GetEnvironmentVariable("RMW_IMPLEMENTATION");
                if (!String.IsNullOrEmpty(requestedRmw))
                    ValidateStandaloneRmw(requestedRmw);
                SetStandaloneRosDistro(currentRos2Version);
                SetStandaloneRos2csSpinFallback(currentRos2Version);
                SetStandalonePrefixPath();
                SetStandaloneRmwImplementation();
                SetStandaloneRcutilsConsoleMode();
            }
            if (GetOS() == Platform.Windows) {
                // Windows version can run standalone, modifies PATH to ensure all plugins visibility.
                if (!pathConfigured)
                {
                    // pathConfigured is intentionally not reset on shutdown; the process PATH
                    // persists across Play/Stop when Unity domain reload is disabled.
                    SetEnvPathVariable();
                }
                Ros2ForUnityNativePluginBootstrap.RegisterRuntimePluginDirectory();
            } else {
                // For foxy, it is necessary to use modified version of librcpputils to resolve custom msgs packages.
                ROS2.GlobalVariables.absolutePath = GetPluginPath() + "/";
                if (currentRos2Version == "foxy") {
                    ROS2.GlobalVariables.preloadLibrary = true;
                    ROS2.GlobalVariables.preloadLibraryName = "librcpputils.so";
                }
            }

            // Initialize
            ConnectLoggers();
            Ros2ForUnityNativePluginBootstrap.SealNativeLibraryRegistration();
            // Each attempt gets its own generation, so a failed Init never records its rollback in the previous one.
            contextGeneration = new ContextGeneration();
            try
            {
                Ros2cs.Init();
                RegisterCtrlCHandler();

                string rmwImpl = Ros2cs.GetRMWImplementation();
                if (standaloneBuild)
                    ValidateStandaloneRmw(rmwImpl);

                Debug.Log("ROS2 version: " + currentRos2Version + ". Build type: " + standalone + ". RMW: " + rmwImpl);

#if UNITY_EDITOR
                RegisterEditorHandlers();
#endif
                Generation = contextGeneration;
                lifecycleState = LifecycleState.Initialized;
                referenceCount = 1;
                ownsReference = true;
            }
            catch
            {
                // A failed Ros2cs.Init can still own the native context while its rollback is pending, so the
                // native result decides the state: released ends Uninitialized, retryable stays
                // NativeShutdownPending with registration sealed, terminal ends ShutdownFailed.
                CompleteNativeShutdownLocked();
                throw;
            }
        }
    }

    private static void ThrowIfUninitialized(string callContext)
    {
        if (lifecycleState != LifecycleState.Initialized)
        {
            throw new InvalidOperationException("Ros2 For Unity is not initialized, can't " + callContext);
        }
    }

    /// <summary>
    /// Check if ROS2 module is properly initialized and no shutdown was called yet
    /// </summary>
    /// <returns>The state of ROS2 module. Should be checked before attempting to create or use pubs/subs</returns>
    public bool Ok()
    {
        lock (initMutex)
        {
            if (lifecycleState != LifecycleState.Initialized)
            {
                return false;
            }
            return Ros2cs.Ok();
        }
    }

    /// <summary>
    /// Releases this instance's reference to the shared ROS2cs context and shuts it down when last owner exits.
    /// </summary>
    internal void DestroyROS2ForUnity()
    {
        bool shouldNotify = false;
        lock (initMutex)
        {
            if (!ownsReference)
            {
                return;
            }

            ownsReference = false;
            if (referenceCount > 0)
            {
                referenceCount--;
            }

            if (lifecycleState == LifecycleState.ShuttingDown
                || lifecycleState == LifecycleState.ShutdownPending)
            {
                shouldNotify = true;
            }
            else if (referenceCount == 0)
            {
                shouldNotify = TryBeginShutdownLocked();
            }
        }

        if (shouldNotify)
        {
            RetryPendingShutdown();
        }
    }

    /// <summary>
    /// Releases this instance's shared ROS2cs context reference.
    /// </summary>
    public void Dispose()
    {
        DestroyROS2ForUnity();
        GC.SuppressFinalize(this);
    }

#if UNITY_EDITOR
    internal static bool IsShutdownCompleteForEditor()
    {
        lock (initMutex)
            return lifecycleState == LifecycleState.Uninitialized;
    }
#endif

    private static void ShutdownShared()
    {
        if (RetryPendingNativeShutdown())
        {
            return;
        }

        bool shouldShutdown = false;
        lock (initMutex)
        {
            shouldShutdown = TryBeginShutdownLocked();
        }

        if (shouldShutdown)
        {
            RetryPendingShutdown();
        }
    }

    private static bool TryBeginShutdownLocked()
    {
        if (lifecycleState == LifecycleState.ShuttingDown
            || lifecycleState == LifecycleState.ShutdownPending
            || lifecycleState == LifecycleState.NativeShutdownPending
            || lifecycleState == LifecycleState.ShutdownFailed)
        {
            return false;
        }

        if (lifecycleState != LifecycleState.Initialized)
        {
            referenceCount = 0;
            return false;
        }

        lifecycleState = LifecycleState.ShuttingDown;
        return true;
    }

    private static void CompleteShutdownShared()
    {
        for (int attempt = 0; attempt < ShutdownAttemptsPerBatch; attempt++)
        {
            lock (initMutex)
            {
                lifecycleState = LifecycleState.ShuttingDown;
                shutdownCompletionPending = false;
            }

            // Executor stops happen outside initMutex. Tick() calls Ok(), which also takes initMutex.
            bool executorsStopped;
            try
            {
                executorsStopped = ROS2UnityComponent.StopAllExecutorsForRosShutdown();
            }
            catch (Exception e)
            {
                executorsStopped = false;
                Debug.LogException(e);
            }

            lock (initMutex)
            {
                if (executorsStopped)
                {
                    CompleteNativeShutdownLocked();
                    return;
                }

                lifecycleState = LifecycleState.ShutdownPending;
                if (!shutdownCompletionPending)
                {
                    shutdownCompletionInProgress = false;
                    return;
                }
            }
        }

        ThreadPool.QueueUserWorkItem(_ => CompleteShutdownShared());
    }

    private static void CompleteNativeShutdownLocked()
    {
        lifecycleState = LifecycleState.NativeShutdownPending;
        shutdownCompletionPending = false;
        shutdownCompletionInProgress = true;
        if (TryReleaseNativeContextLocked() == NativeReleaseResult.RetryableFailure)
        {
            QueueNativeShutdownRetriesLocked(NativeShutdownAttemptsPerBatch - 1);
        }
    }

    private static bool QueueNativeShutdownRetriesLocked(int attempts)
    {
        shutdownCompletionInProgress = ThreadPool.QueueUserWorkItem(_ =>
        {
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                Thread.Sleep(NativeShutdownRetryDelayMilliseconds);
                lock (initMutex)
                {
                    if (TryReleaseNativeContextLocked() != NativeReleaseResult.RetryableFailure)
                    {
                        return;
                    }
                    if (attempt + 1 == attempts)
                    {
                        shutdownCompletionInProgress = false;
                    }
                }
            }
        });
        return shutdownCompletionInProgress;
    }

    internal static bool RetryPendingNativeShutdown()
    {
        lock (initMutex)
        {
            return lifecycleState == LifecycleState.NativeShutdownPending
                && !shutdownCompletionInProgress
                && QueueNativeShutdownRetriesLocked(NativeShutdownAttemptsPerBatch);
        }
    }

    private static NativeReleaseResult TryReleaseNativeContextLocked()
    {
        NativeReleaseResult result;
        Exception error;
        try
        {
            result = Ros2cs.TryShutdown(out error);
        }
        catch (Exception exception)
        {
            result = NativeReleaseResult.TerminalFailure;
            error = exception;
        }

        contextGeneration.NativeShutdownResult = result == NativeReleaseResult.AlreadyReleased
            ? NativeReleaseResult.Succeeded
            : result;
        contextGeneration.NativeShutdownError = error;

        if (result == NativeReleaseResult.RetryableFailure)
        {
            Debug.LogWarning("Ros2 For Unity native shutdown remains pending: " + error?.Message);
            return result;
        }

        shutdownCompletionInProgress = false;
        referenceCount = 0;
        lifecycleState = result == NativeReleaseResult.TerminalFailure
            ? LifecycleState.ShutdownFailed
            : LifecycleState.Uninitialized;

#if UNITY_EDITOR
        UnregisterEditorHandlers();
#endif
        UnregisterCtrlCHandlerStatic();
        if (error != null)
        {
            Debug.LogException(error);
        }

        if (lifecycleState == LifecycleState.Uninitialized)
        {
            Ros2ForUnityNativePluginBootstrap.ResetNativeLibraryRegistration();
        }

        return result;
    }

    internal static NativeReleaseResult LastContextShutdownResult
    {
        get
        {
            lock (initMutex)
            {
                NativeReleaseResult result = contextGeneration.NativeShutdownResult;
                if (result == NativeReleaseResult.Succeeded && contextGeneration.NodeReleaseErrors.Count > 0)
                {
                    return NativeReleaseResult.TerminalFailure;
                }
                return result;
            }
        }
    }

    internal static Exception LastContextShutdownError
    {
        get
        {
            lock (initMutex)
            {
                Exception error = contextGeneration.NativeShutdownError;
                if (contextGeneration.NativeShutdownResult == NativeReleaseResult.AlreadyReleased
                    || contextGeneration.NativeShutdownResult == NativeReleaseResult.RetryableFailure
                    || contextGeneration.NodeReleaseErrors.Count == 0)
                {
                    return error;
                }

                var errors = new List<Exception>(contextGeneration.NodeReleaseErrors);
                if (error != null)
                {
                    errors.Add(error);
                }
                return new AggregateException("ROS 2 resources failed to release.", errors);
            }
        }
    }

    internal static void RecordTerminalNodeRelease(ContextGeneration generation, Exception error)
    {
        lock (initMutex)
        {
            generation.NodeReleaseErrors.Add(error);
        }
        Debug.LogException(error);
    }

    internal static void RetryPendingShutdown()
    {
        lock (initMutex)
        {
            if (lifecycleState != LifecycleState.ShuttingDown
                && lifecycleState != LifecycleState.ShutdownPending)
            {
                return;
            }

            if (shutdownCompletionInProgress)
            {
                shutdownCompletionPending = true;
                return;
            }

            shutdownCompletionInProgress = true;
        }

        CompleteShutdownShared();
    }

    private static void UnregisterCtrlCHandlerStatic()
    {
#if ENABLE_MONO
        if (consoleCancelHandler != null)
        {
            Console.CancelKeyPress -= consoleCancelHandler;
            consoleCancelHandler = null;
        }
#endif
    }

#if UNITY_EDITOR
    private static void RegisterEditorHandlers()
    {
        if (editorHandlersRegistered)
        {
            return;
        }

        EditorApplication.playModeStateChanged += EditorPlayStateChanged;
        EditorApplication.quitting += ShutdownShared;
        AssemblyReloadEvents.beforeAssemblyReload += BeforeAssemblyReload;
        editorHandlersRegistered = true;
    }

    private static void UnregisterEditorHandlers()
    {
        if (!editorHandlersRegistered)
        {
            return;
        }

        EditorApplication.playModeStateChanged -= EditorPlayStateChanged;
        EditorApplication.quitting -= ShutdownShared;
        AssemblyReloadEvents.beforeAssemblyReload -= BeforeAssemblyReload;
        editorHandlersRegistered = false;
    }

    private static void EditorPlayStateChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.ExitingPlayMode)
        {
            ShutdownShared();
        }
    }

    private static void BeforeAssemblyReload()
    {
        ShutdownShared();
        // Best-effort retry window: a retry that stops the executor can wait longer than this on its own join timeout.
        System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            lock (initMutex)
            {
                if (lifecycleState == LifecycleState.Uninitialized
                    || lifecycleState == LifecycleState.ShutdownFailed)
                {
                    return;
                }
            }
            if (elapsed.ElapsedMilliseconds >= 500)
            {
                Debug.LogWarning("ROS2ForUnity: native shutdown did not finish before the assembly reload.");
                return;
            }

            // Update() cannot run while the main thread waits here, so drive the pending retries directly.
            ROS2UnityCore.RetryPendingShutdownsOnCurrentThread();
            RetryPendingShutdown();
            RetryPendingNativeShutdown();
            Thread.Sleep(10);
        }
    }
#endif
}

}  // namespace ROS2
