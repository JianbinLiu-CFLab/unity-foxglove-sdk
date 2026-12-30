// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Provides a Unity Inspector publisher component for Rerun visualization data.

using System;
using System.Collections.Concurrent;
using Unity.Collections;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

namespace Unity.RerunSDK.Unity.Publishers
{
    /// <summary>
    /// Enumerates supported Rerun Encoded Image Format values.
    /// </summary>
    public enum RerunEncodedImageFormat
    {
        Jpeg,
        Png
    }
    /// <summary>
    /// Provides Rerun Camera Image Publisher support for Unity2Rerun.
    /// </summary>
    [AddComponentMenu("Rerun/Publishers/Rerun Camera Image Publisher")]
    public class RerunCameraImagePublisher : RerunPublisherBase
    {
        [SerializeField, Tooltip("Camera to capture. Leave empty to use Camera.main.")]
        private Camera _camera;

        [SerializeField, Tooltip("Captured image width.")]
        private int _width = 640;

        [SerializeField, Tooltip("Captured image height.")]
        private int _height = 480;

        [SerializeField, Tooltip("Encoded output format.")]
        private RerunEncodedImageFormat _format = RerunEncodedImageFormat.Jpeg;

        [SerializeField, Range(1, 100), Tooltip("JPEG quality when format is Jpeg.")]
        private int _jpegQuality = 70;

        [SerializeField, Tooltip("Drop encoded frames larger than this size in bytes. 0 disables the limit.")]
        private int _maxEncodedBytes = 512 * 1024;

        private readonly RerunBackgroundRows _rows = new RerunBackgroundRows(Debug.LogException);
        private readonly ConcurrentBag<byte[]> _freePixels = new ConcurrentBag<byte[]>();
        private bool _warnedNoReadback;

        protected override void Reset()
        {
            base.Reset();
            _camera = GetComponent<Camera>();
        }

        public Camera TargetCamera
        {
            get => _camera;
            set => _camera = value;
        }

        public int Width
        {
            get => _width;
            set => _width = Mathf.Max(1, value);
        }

        public int Height
        {
            get => _height;
            set => _height = Mathf.Max(1, value);
        }

        public int MaxEncodedBytes
        {
            get => _maxEncodedBytes;
            set => _maxEncodedBytes = Mathf.Max(0, value);
        }

        /// <summary>Images left out because earlier ones were still being read back or encoded.</summary>
        public long SkippedFrames => _rows.Skipped;

        internal override long SkippedCount => _rows.Skipped;

        protected override void PublishNowCore(RerunManager manager, string entityPath)
        {
            var cam = ResolveCamera();
            if (cam == null)
            {
                DoNotCountThisAttempt();
                return;
            }

            if (!SystemInfo.supportsAsyncGPUReadback)
            {
                if (!_warnedNoReadback)
                    Debug.LogWarning("[Rerun] Camera images need a graphics device with asynchronous GPU readback. "
                        + "No images are published.");
                _warnedNoReadback = true;
                DoNotCountThisAttempt();
                return;
            }

            // Ensure camera pose and pinhole intrinsics are published before this image captures its log_tick.
            manager.Poses.PublishBeforeImage(entityPath);
            if (!manager.TryBeginRow(_rows, out var row))
                return;

            Profiler.BeginSample("RerunCameraImagePublisher.Capture");
            try
            {
                Capture(manager, cam, row, entityPath);
            }
            finally
            {
                Profiler.EndSample();
            }
        }

        protected override GameObject ResolveDefaultEntityPathGameObject()
        {
            return ResolveCameraGameObject(_camera, gameObject);
        }

        internal override GameObject ResolveDefaultEntityPathGameObjectForInspector(
            Func<string, UnityEngine.Object> objectRefReader,
            Func<string, int> enumIntReader)
        {
            var pendingCamera = objectRefReader != null ? objectRefReader("_camera") as Camera : _camera;
            return ResolveCameraGameObject(pendingCamera, gameObject);
        }

        private Camera ResolveCamera()
        {
            return ResolveEffectiveCamera(_camera);
        }

        internal static Camera ResolveEffectiveCamera(Camera explicitCamera)
        {
            return explicitCamera != null ? explicitCamera : Camera.main;
        }

        private static GameObject ResolveCameraGameObject(Camera explicitCamera, GameObject self)
        {
            var cam = ResolveEffectiveCamera(explicitCamera);
            return cam != null ? cam.gameObject : self;
        }

        private void Capture(RerunManager manager, Camera cam, RerunRow row, string entityPath)
        {
            // Changes made to the component while the image is on its way belong to the next image.
            var width = Mathf.Max(1, _width);
            var height = Mathf.Max(1, _height);
            var format = _format;
            var quality = Mathf.Clamp(_jpegQuality, 1, 100);
            var maxBytes = _maxEncodedBytes;

            RenderTexture target = null;
            var previousTarget = cam.targetTexture;
            try
            {
                target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = target;
                cam.Render();
                manager.TrackReadback(AsyncGPUReadback.Request(target, 0, TextureFormat.RGBA32, image =>
                {
                    RenderTexture.ReleaseTemporary(target);
                    byte[] pixels = null;
                    // Unity allows these calls only on the main thread.
                    var (imageWidth, imageHeight) = (image.width, image.height);
                    try
                    {
                        if (!image.hasError) pixels = CopyOf(image.GetData<byte>());
                    }
                    finally
                    {
                        if (pixels == null) _rows.Cancel();
                    }
                    if (pixels != null)
                        _rows.Run(() => EncodeAndWrite(
                            row, entityPath, pixels, imageWidth, imageHeight, format, quality, maxBytes));
                }));
            }
            catch
            {
                if (target != null) RenderTexture.ReleaseTemporary(target);
                _rows.Cancel();
                throw;
            }
            finally
            {
                cam.targetTexture = previousTarget;
            }
        }

        private byte[] CopyOf(NativeArray<byte> data)
        {
            if (!_freePixels.TryTake(out var pixels) || pixels.Length != data.Length)
                pixels = new byte[data.Length];
            data.CopyTo(pixels);
            return pixels;
        }

        private void EncodeAndWrite(RerunRow row, string entityPath, byte[] pixels, int width, int height,
            RerunEncodedImageFormat format, int quality, int maxBytes)
        {
            // Runs in the background. The first row of the pixels and of Unity's encoders is the bottom of the image.
            var png = format == RerunEncodedImageFormat.Png;
            var encoded = png
                ? ImageConversion.EncodeArrayToPNG(
                    WithoutAlpha(pixels), GraphicsFormat.R8G8B8_UNorm, (uint)width, (uint)height)
                : ImageConversion.EncodeArrayToJPG(
                    pixels, GraphicsFormat.R8G8B8A8_UNorm, (uint)width, (uint)height, 0, quality);
            _freePixels.Add(pixels);
            if (encoded == null || encoded.Length == 0)
                throw new InvalidOperationException($"Unity could not encode an image of {width} x {height} pixels.");

            if (maxBytes > 0 && encoded.Length > maxBytes)
                row.Session.WriteTextLog("logs/rerun/image",
                    $"Dropped encoded image frame: {encoded.Length} bytes > {maxBytes}", "WARN", row.Timelines);
            else
                row.Session.WriteEncodedImage(
                    entityPath, encoded, png ? "image/png" : "image/jpeg", row.Timelines);
        }

        private static byte[] WithoutAlpha(byte[] rgba)
        {
            var rgb = new byte[rgba.Length / 4 * 3];
            for (int from = 0, to = 0; to < rgb.Length; from += 4, to += 3)
            {
                rgb[to] = rgba[from];
                rgb[to + 1] = rgba[from + 1];
                rgb[to + 2] = rgba[from + 2];
            }
            return rgb;
        }
    }
}
