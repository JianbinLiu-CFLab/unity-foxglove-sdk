# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Tests for the message conversions that rosbags does not provide."""

from __future__ import annotations

import io
import sys
import unittest
from pathlib import Path
from unittest import mock

import numpy as np
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import _converters
from tests import bag_fixtures as bags

POINTS = [
    (0, 1.5, -2.5, 3.5, 10, 1, 2),
    (4000, 0.0, 0.0, 0.0, 0, 0, 3),
    (8000, float("nan"), 1.0, 1.0, 255, 16, 5),
]
LAYOUT = np.dtype(
    {
        "names": ["x", "y", "z", "intensity", "t", "reflectivity", "tag", "line"],
        "formats": ["<f4", "<f4", "<f4", "<f4", "<u4", "u1", "u1", "u1"],
        "offsets": [0, 4, 8, 12, 16, 20, 21, 22],
        "itemsize": 24,
    }
)


class LivoxTests(unittest.TestCase):
    def test_both_driver_versions_become_24_byte_points(self):
        for driver in ("livox_ros_driver", "livox_ros_driver2"):
            with self.subTest(driver=driver):
                message = bags.livox(POINTS, driver, frame_id="livox_frame", nanosec=7)
                cloud = _converters.livox_to_pointcloud2(bags.raw(message))

                self.assertEqual((cloud.height, cloud.width), (1, 3))
                self.assertEqual((cloud.point_step, cloud.row_step), (24, 72))
                self.assertFalse(cloud.is_bigendian)
                self.assertFalse(cloud.is_dense)
                self.assertEqual(cloud.header.frame_id, "livox_frame")
                self.assertEqual(
                    (cloud.header.stamp.sec, cloud.header.stamp.nanosec), (bags.STAMP_SEC, 7)
                )
                self.assertEqual(
                    [(f.name, f.offset, f.datatype, f.count) for f in cloud.fields],
                    [
                        ("x", 0, 7, 1),
                        ("y", 4, 7, 1),
                        ("z", 8, 7, 1),
                        ("intensity", 12, 7, 1),
                        ("t", 16, 6, 1),
                        ("reflectivity", 20, 2, 1),
                        ("tag", 21, 2, 1),
                        ("line", 22, 2, 1),
                    ],
                )
                points = np.frombuffer(cloud.data.tobytes(), LAYOUT)
                self.assertEqual(points[0].tolist(), (1.5, -2.5, 3.5, 10.0, 0, 10, 1, 2))
                self.assertEqual(points[1].tolist(), (0.0, 0.0, 0.0, 0.0, 4000, 0, 0, 3))
                self.assertTrue(np.isnan(points[2]["x"]))
                self.assertEqual(points[2]["intensity"], 255.0)

    def test_drop_zero_points_removes_empty_and_non_finite_points(self):
        raw = bags.raw(bags.livox(POINTS))
        cloud = _converters.livox_to_pointcloud2(raw, drop_zero_points=True)
        self.assertEqual((cloud.width, cloud.row_step, len(cloud.data)), (1, 24, 24))
        self.assertTrue(cloud.is_dense)

    def test_frame_without_points_becomes_an_empty_cloud(self):
        cloud = _converters.livox_to_pointcloud2(bags.raw(bags.livox([])))
        self.assertEqual((cloud.width, len(cloud.data)), (0, 0))

    def test_inconsistent_point_count_or_length_is_rejected(self):
        good = bags.raw(bags.livox(POINTS))
        wrong_count = bags.raw(bags.livox(POINTS, point_num=2))
        for name, raw in (("count", wrong_count), ("short", good[:-1]), ("long", good + b"\0"), ("tiny", good[:20])):
            with self.subTest(name), self.assertRaises(_converters.ConversionError):
                _converters.livox_to_pointcloud2(raw)


class JpegTests(unittest.TestCase):
    def decode(self, message):
        return np.asarray(Image.open(io.BytesIO(message.data)))

    def test_colors_survive_for_each_encoding_and_row_padding(self):
        for encoding, order in (("rgb8", "rgb"), ("bgr8", "bgr")):
            for padding in (0, 5):
                with self.subTest(encoding=encoding, padding=padding):
                    source = bags.image(bags.red(order), encoding, padding, frame_id="cam", nanosec=9)
                    result = _converters.encode_jpeg(source, 90)
                    self.assertEqual(result.format, "jpeg")
                    self.assertEqual((result.header.frame_id, result.header.stamp.nanosec), ("cam", 9))
                    red, green, blue = self.decode(result).reshape(-1, 3).mean(axis=0)
                    self.assertGreater(red, 240)
                    self.assertLess(max(blue, green), 15)

    def test_mono_image_stays_single_channel(self):
        pixels = np.full((8, 10, 1), 77, np.uint8)
        decoded = self.decode(_converters.encode_jpeg(bags.image(pixels, "mono8", 3), 90))
        self.assertEqual(decoded.shape, (8, 10))
        self.assertAlmostEqual(decoded.mean(), 77, delta=2)

    def test_unsupported_encoding_is_rejected_by_name(self):
        source = bags.image(np.zeros((4, 4, 2), np.uint8), "16UC1")
        with self.assertRaisesRegex(_converters.ConversionError, "16UC1"):
            _converters.encode_jpeg(source, 90)

    def test_image_with_wrong_data_length_is_rejected(self):
        source = bags.image(bags.red(), "rgb8")
        source.data = source.data[:-1]
        with self.assertRaises(_converters.ConversionError):
            _converters.encode_jpeg(source, 90)

    def test_sizes_that_jpeg_cannot_store_are_rejected(self):
        for size in ((0, 4), (4, 0), (1, 65_536)):
            with self.subTest(size), self.assertRaises(_converters.ConversionError):
                _converters.encode_jpeg(bags.image(np.zeros((*size, 1), np.uint8), "mono8"), 90)

    def test_a_damaged_jpeg_is_detected(self):
        noise = np.random.default_rng(0).integers(0, 256, (64, 64, 1), np.uint8)
        message = _converters.encode_jpeg(bags.image(noise, "mono8"), 90)
        self.assertEqual(_converters.jpeg_size(message), (64, 64))
        message.data = message.data[: len(message.data) // 2]
        with self.assertRaises(_converters.ConversionError):
            _converters.jpeg_size(message)

    def test_a_jpeg_that_pillow_considers_too_large_is_reported(self):
        message = _converters.encode_jpeg(bags.image(bags.red(), "rgb8"), 90)
        with (
            mock.patch.object(_converters.Image, "MAX_IMAGE_PIXELS", 10),
            self.assertRaises(_converters.ConversionError),
        ):
            _converters.jpeg_size(message)


class StampTests(unittest.TestCase):
    def test_nanoseconds_beyond_one_second_carry_into_seconds(self):
        header = bags.header(sec=5, nanosec=2_000_000_003)
        self.assertTrue(_converters.normalize_stamp(header))
        self.assertEqual((header.stamp.sec, header.stamp.nanosec), (7, 3))

    def test_valid_stamp_is_untouched(self):
        header = bags.header(sec=5, nanosec=999_999_999)
        self.assertFalse(_converters.normalize_stamp(header))
        self.assertEqual((header.stamp.sec, header.stamp.nanosec), (5, 999_999_999))


class PreflightTests(unittest.TestCase):
    def ids(self, message):
        found = _converters.preflight("/topic", bags.BAG_START, message)
        for item in found:
            self.assertEqual(item["topic"], "/topic")
            self.assertTrue(item["detail"])
        return {item["id"]: item["level"] for item in found}

    def test_clean_messages_have_no_findings(self):
        self.assertEqual(self.ids(bags.imu()), {})
        self.assertEqual(self.ids(bags.cloud()), {})

    def test_raw_image_and_empty_frame(self):
        found = self.ids(bags.image(bags.red(), "rgb8", frame_id=""))
        self.assertEqual(found, {"RAW_IMAGE_TO_COMPRESSED": "INFO", "EMPTY_FRAME_ID": "WARN"})

    def test_zero_orientation_is_reported_only_when_marked_available(self):
        zero = (0.0, 0.0, 0.0, 0.0)
        self.assertEqual(
            self.ids(bags.imu(orientation=zero)), {"ZERO_IMU_ORIENTATION_WITH_ZERO_COV": "WARN"}
        )
        self.assertEqual(self.ids(bags.imu(orientation=zero, covariance=-1.0)), {})

    def test_header_clock_far_from_bag_clock(self):
        found = self.ids(bags.imu(sec=bags.STAMP_SEC - 86_401))
        self.assertEqual(found, {"HEADER_VS_BAG_CLOCK_OFFSET": "INFO"})
        self.assertEqual(self.ids(bags.imu(sec=bags.STAMP_SEC - 86_399)), {})

    def test_clouds_that_unity_would_reject(self):
        def changed(**values):
            message = bags.cloud()
            for name, value in values.items():
                setattr(message, name, value)
            return message

        overlapping = bags.cloud()
        overlapping.fields[2].offset = 10
        unknown_type = bags.cloud()
        unknown_type.fields[0].datatype = 9
        big = 4 * 1024 * 1024 + 12
        cases = {
            "count": bags.cloud(count=3),
            "offset": overlapping,
            "datatype": unknown_type,
            "endian": changed(is_bigendian=True),
            "length": changed(row_step=100),
            "short row": changed(width=5),
            "empty": bags.cloud(points=0),
            "size": bags.cloud(points=big // 12 + 1),
        }
        for name, message in cases.items():
            with self.subTest(name):
                self.assertEqual(self.ids(message), {"POINTCLOUD2_INBOUND_INCOMPATIBLE": "WARN"})

    def test_unity_limits_are_exact(self):
        def cloud(height=1, width=1, padding=0, names=("x",)):
            message = bags.cloud()
            field = type(message.fields[0])
            message.fields = [field(name=n, offset=0, datatype=2, count=1) for n in names]
            message.height, message.width, message.point_step = height, width, 1
            message.row_step = width + padding
            message.data = np.zeros(height * message.row_step, np.uint8)
            return message

        rows = 1_048_576
        frame = 4 * 1024 * 1024
        cases = {
            "field count": (cloud(names=["f"] * 128), cloud(names=["f"] * 129)),
            "name bytes": (cloud(names=["\u00e9" * 128]), cloud(names=["\u00e9" * 128 + "a"])),
            "all field data": (
                cloud(names=["n" * 240] * 64),
                cloud(names=["n" * 240] * 63 + ["n" * 241]),
            ),
            "padded rows": (cloud(height=rows, padding=1), cloud(height=rows + 1, padding=1)),
            "frame bytes": (cloud(width=frame), cloud(width=frame + 1)),
        }
        for name, (allowed, rejected) in cases.items():
            with self.subTest(name):
                self.assertEqual(self.ids(allowed), {})
                self.assertEqual(self.ids(rejected), {"POINTCLOUD2_INBOUND_INCOMPATIBLE": "WARN"})
        self.assertEqual(self.ids(cloud(height=rows + 1)), {}, "only padded rows are limited")

    def test_a_cloud_before_1970_is_rejected_by_unity(self):
        self.assertIn("POINTCLOUD2_INBOUND_INCOMPATIBLE", self.ids(bags.cloud(sec=-1)))
        self.assertNotIn("POINTCLOUD2_INBOUND_INCOMPATIBLE", self.ids(bags.cloud(sec=0)))


if __name__ == "__main__":
    unittest.main()
