// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Records camera images and checks the pictures in the finished file.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Publishers;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunCameraImageTests
    {
        private static readonly byte[] PngStart = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        private static readonly byte[] PngEnd = { 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 };
        private static readonly byte[] JpegStart = { 0xFF, 0xD8, 0xFF };
        private static readonly byte[] JpegEnd = { 0xFF, 0xD9 };
        private static readonly Color32 BackgroundColor = new Color32(128, 64, 200, 0);

        private static string ImageFolder => Path.Combine(Path.GetTempPath(), "unity2rerun-image-tests");

        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private RerunManager _recorder;
        private RerunCameraImagePublisher _images;

        [SetUp]
        public void RecordACameraWithARedUpperHalf()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("Camera images need a graphics device.");

            var cameraObject = Track(new GameObject("Camera"));
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = BackgroundColor;
            camera.orthographic = true;
            camera.orthographicSize = 1f;

            var upperHalf = Track(GameObject.CreatePrimitive(PrimitiveType.Quad));
            upperHalf.transform.position = new Vector3(0f, 1f, 5f);
            upperHalf.transform.localScale = new Vector3(10f, 2f, 1f);
            upperHalf.GetComponent<Renderer>().sharedMaterial =
                Track(new Material(Shader.Find("Unlit/Color")) { color = Color.red });

            _recorder = Track(new GameObject("Rerun")).AddComponent<RerunManager>();
            var settings = new SerializedObject(_recorder);
            settings.FindProperty("_recordingDirectory").stringValue = ImageFolder;
            settings.FindProperty("_recordingCompression").intValue = (int)RerunRecordingCompression.None;
            settings.ApplyModifiedPropertiesWithoutUndo();

            _images = cameraObject.AddComponent<RerunCameraImagePublisher>();
            _images.Manager = _recorder;
            _images.TargetCamera = camera;
            _images.Width = 64;
            _images.Height = 48;
        }

        [TearDown]
        public void RemoveCreatedObjects()
        {
            if (_recorder != null) _recorder.StopRecording();
            foreach (var item in _created)
                if (item != null) UnityEngine.Object.DestroyImmediate(item);
            _created.Clear();
            if (Directory.Exists(ImageFolder)) Directory.Delete(ImageFolder, recursive: true);
        }

        private T Track<T>(T item) where T : UnityEngine.Object
        {
            _created.Add(item);
            return item;
        }

        private void UseImageFormat(RerunEncodedImageFormat format)
        {
            var settings = new SerializedObject(_images);
            settings.FindProperty("_format").intValue = (int)format;
            settings.ApplyModifiedPropertiesWithoutUndo();
        }

        private static int IndexOfBytes(byte[] data, byte[] wanted, int from)
        {
            for (var i = from; i <= data.Length - wanted.Length; i++)
            {
                var match = 0;
                while (match < wanted.Length && data[i + match] == wanted[match]) match++;
                if (match == wanted.Length) return i;
            }
            return -1;
        }

        private byte[] StopAndReadFile()
        {
            _recorder.StopRecording();
            Assert.AreEqual(string.Empty, _recorder.LastError);
            return File.ReadAllBytes(_recorder.ResolvedOutputPath);
        }

        private static List<byte[]> PicturesIn(byte[] file, byte[] start, byte[] end)
        {
            var pictures = new List<byte[]>();
            for (var from = IndexOfBytes(file, start, 0); from >= 0;)
            {
                var to = IndexOfBytes(file, end, from) + end.Length;
                pictures.Add(file.Skip(from).Take(to - from).ToArray());
                from = IndexOfBytes(file, start, to);
            }
            return pictures;
        }

        [Test]
        public void ImageIsUprightAndKeepsItsColors([Values] RerunEncodedImageFormat format)
        {
            UseImageFormat(format);
            _recorder.StartRecording();
            _images.PublishOnce();
            var file = StopAndReadFile();

            var pictures = format == RerunEncodedImageFormat.Png
                ? PicturesIn(file, PngStart, PngEnd)
                : PicturesIn(file, JpegStart, JpegEnd);
            Assert.AreEqual(1, pictures.Count);
            var picture = Track(new Texture2D(2, 2));
            Assert.IsTrue(picture.LoadImage(pictures[0]));
            Assert.AreEqual(new Vector2Int(64, 48), new Vector2Int(picture.width, picture.height));

            Color32 top = picture.GetPixel(32, 40);
            Color32 bottom = picture.GetPixel(32, 8);
            Assert.That(new[] { (int)top.r, top.g, top.b, top.a }, Is.EqualTo(new[] { 255, 0, 0, 255 }).Within(6));
            Assert.That(
                new[] { (int)bottom.r, bottom.g, bottom.b, bottom.a },
                Is.EqualTo(new[] { 128, 64, 200, 255 }).Within(6));
        }

        [Test]
        public void LastImagesAreWrittenBeforeStopReturns()
        {
            _recorder.StartRecording();
            for (var i = 0; i < 3; i++) _images.PublishOnce();
            var file = StopAndReadFile();

            Assert.AreEqual(3, PicturesIn(file, JpegStart, JpegEnd).Count);
            Assert.AreEqual(3, _recorder.GetRecordingDiagnostics().Written);
            Assert.AreEqual(0, _recorder.GetRecordingDiagnostics().Dropped);
        }

        [Test]
        public void StopWaitsOnlyForItsOwnImages()
        {
            _recorder.StartRecording();
            _images.PublishOnce();
            var other = AsyncGPUReadback.Request(Track(new Texture2D(16, 16)));
            var file = StopAndReadFile();

            Assert.IsFalse(other.done);
            other.WaitForCompletion();
            Assert.AreEqual(1, PicturesIn(file, JpegStart, JpegEnd).Count);
        }

        [Test]
        public void ImageKeepsTheTimeOfItsCapture()
        {
            const long atCapture = 0x1122334455667788;
            const long afterCapture = 0x1023456789ABCDEF;
            _recorder.StartRecording();
            _recorder.SetTimeSequence("step", atCapture);
            _images.PublishOnce();
            _recorder.SetTimeSequence("step", afterCapture);
            var file = StopAndReadFile();

            Assert.GreaterOrEqual(IndexOfBytes(file, BitConverter.GetBytes(atCapture), 0), 0);
            Assert.AreEqual(-1, IndexOfBytes(file, BitConverter.GetBytes(afterCapture), 0));
        }

        [Test]
        public void ImagesAreSkippedWhileThreeAreUnfinished()
        {
            _recorder.StartRecording();
            for (var i = 0; i < 5; i++) _images.PublishOnce();

            Assert.AreEqual(2, _images.SkippedFrames);
            Assert.AreEqual(3, PicturesIn(StopAndReadFile(), JpegStart, JpegEnd).Count);
        }

        [Test]
        public void TooLargeImageIsReplacedByAWarning()
        {
            _images.MaxEncodedBytes = 10;
            _recorder.StartRecording();
            _images.PublishOnce();
            var file = StopAndReadFile();

            Assert.AreEqual(0, PicturesIn(file, JpegStart, JpegEnd).Count);
            var warning = System.Text.Encoding.UTF8.GetBytes("Dropped encoded image frame");
            Assert.GreaterOrEqual(IndexOfBytes(file, warning, 0), 0);
        }

        [Test]
        public void ImagesThatAreTooLargeForTheGraphicsDeviceDoNotBlockLaterOnes()
        {
            _recorder.StartRecording();
            LogAssert.ignoreFailingMessages = true;
            _images.Width = SystemInfo.maxTextureSize + 1;
            for (var i = 0; i < 4; i++)
            {
                try
                {
                    _images.PublishOnce();
                }
                catch (Exception error) when (!(error is AssertionException))
                {
                    TestContext.WriteLine(error.Message);
                }
                AsyncGPUReadback.WaitAllRequests();
            }
            LogAssert.ignoreFailingMessages = false;

            _images.Width = 64;
            var before = _images.SkippedFrames;
            _images.PublishOnce();
            _recorder.StopRecording();
            Assert.AreEqual(before, _images.SkippedFrames);
            var picture = Track(new Texture2D(2, 2));
            picture.LoadImage(PicturesIn(File.ReadAllBytes(_recorder.ResolvedOutputPath), JpegStart, JpegEnd).Last());
            Assert.AreEqual(64, picture.width);
        }

        [Test]
        public void ImageOfARemovedPublisherIsStillWritten()
        {
            _recorder.StartRecording();
            _images.PublishOnce();
            UnityEngine.Object.DestroyImmediate(_images.gameObject);

            Assert.AreEqual(1, PicturesIn(StopAndReadFile(), JpegStart, JpegEnd).Count);
        }

        [Test]
        public void ImageAlwaysLogsAfterItsCameraPoseAndPinhole([Values] bool publishCameraPoseFromPinhole)
        {
            var rig = Track(new GameObject("Rig")).transform;
            rig.position = new Vector3(2f, 1f, -3f);
            _images.transform.SetParent(rig, false);
            _images.transform.localPosition = new Vector3(0f, 0.5f, 1f);

            var rigTransform = rig.gameObject.AddComponent<RerunTransformPublisher>();
            rigTransform.Manager = _recorder;
            rigTransform.PublishRateHz = 0f;
            EnableAutoPublishForImageTest(rigTransform);

            if (!publishCameraPoseFromPinhole)
            {
                var cameraTransform = _images.gameObject.AddComponent<RerunTransformPublisher>();
                cameraTransform.Manager = _recorder;
                cameraTransform.PublishRateHz = 0f;
                EnableAutoPublishForImageTest(cameraTransform);
            }

            var pinhole = _images.gameObject.AddComponent<RerunPinholeCameraPublisher>();
            pinhole.Manager = _recorder;
            pinhole.TargetCamera = _images.TargetCamera;
            pinhole.Width = _images.Width;
            pinhole.Height = _images.Height;
            pinhole.PublishRateHz = 0f;
            var pinholeSettings = new SerializedObject(pinhole);
            pinholeSettings.FindProperty("_publishCameraPose").boolValue = publishCameraPoseFromPinhole;
            pinholeSettings.ApplyModifiedPropertiesWithoutUndo();
            EnableAutoPublishForImageTest(pinhole);

            EnableAutoPublishForImageTest(_images);

            _recorder.StartRecording();
            // Simulate Unity calling RerunCameraImagePublisher.Update before the transform and pinhole publishers.
            _images.PublishIfDue(isNeeded: false);
            _recorder.StopRecording();
            Assert.AreEqual(string.Empty, _recorder.LastError);

            var rows = RerunRecordedRow.RowsIn(_recorder.ResolvedOutputPath);
            var rigPose = rows.Single(row => row.Path == "world/Rig" && row.HasColumn("Transform3D:translation"));
            var cameraPose = rows.Single(row => row.Path == "world/Rig/Camera" && row.HasColumn("Transform3D:translation"));
            var pinholeRow = rows.Single(row => row.Path == "world/Rig/Camera" && row.HasColumn("Pinhole:image_from_camera"));
            var imageRow = rows.Single(row => row.Path == "world/Rig/Camera" && row.HasColumn("EncodedImage:blob"));

            Assert.Less(rigPose.Tick, cameraPose.Tick);
            Assert.Less(cameraPose.Tick, pinholeRow.Tick);
            Assert.Less(pinholeRow.Tick, imageRow.Tick);
        }

        private static void EnableAutoPublishForImageTest(RerunPublisherBase publisher)
            => typeof(RerunPublisherBase)
                .GetProperty("IsPublishing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(publisher, true);
    }
}
