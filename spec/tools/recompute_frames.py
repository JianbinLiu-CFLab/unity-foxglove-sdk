"""Independent rotation-matrix derivations for Terun physical-space frame vectors."""

from __future__ import annotations

import math
from typing import Sequence

Vec3 = tuple[float, float, float]
Quat = tuple[float, float, float, float]
Mat3 = tuple[Vec3, Vec3, Vec3]


def _normalize(vec: Sequence[float]) -> Vec3:
    """Return a unit 3-vector from a sequence of three components."""
    x, y, z = float(vec[0]), float(vec[1]), float(vec[2])
    length = math.sqrt(x * x + y * y + z * z)
    if length == 0.0:
        raise ValueError("rotation axis must be non-zero")
    return (x / length, y / length, z / length)


def _physical_to_foxglove(vec: Sequence[float]) -> Vec3:
    """Map physical (forward, right, up) to Foxglove right-handed (forward, left, up)."""
    return (float(vec[0]), -float(vec[1]), float(vec[2]))


def _physical_to_rerun(vec: Sequence[float]) -> Vec3:
    """Map physical (forward, right, up) to Rerun RIGHT_HAND_Y_UP (right, up, back)."""
    return (float(vec[1]), float(vec[2]), -float(vec[0]))


def _rerun_to_physical(vec: Sequence[float]) -> Vec3:
    """Map Rerun RIGHT_HAND_Y_UP (right, up, back) back to physical (forward, right, up)."""
    return (-float(vec[2]), float(vec[0]), float(vec[1]))


def _mat_vec(mat: Mat3, vec: Vec3) -> Vec3:
    """Multiply a 3x3 row-major matrix by a 3-vector."""
    return (
        mat[0][0] * vec[0] + mat[0][1] * vec[1] + mat[0][2] * vec[2],
        mat[1][0] * vec[0] + mat[1][1] * vec[1] + mat[1][2] * vec[2],
        mat[2][0] * vec[0] + mat[2][1] * vec[1] + mat[2][2] * vec[2],
    )


def _rodrigues_matrix(unit_axis: Vec3, angle_rad: float) -> Mat3:
    """Build a 3x3 right-handed rotation matrix using Rodrigues' formula."""
    ux, uy, uz = unit_axis
    c = math.cos(angle_rad)
    s = math.sin(angle_rad)
    t = 1.0 - c
    return (
        (t * ux * ux + c, t * ux * uy - s * uz, t * ux * uz + s * uy),
        (t * ux * uy + s * uz, t * uy * uy + c, t * uy * uz - s * ux),
        (t * ux * uz - s * uy, t * uy * uz + s * ux, t * uz * uz + c),
    )


def _matrix_to_quaternion_xyzw(mat: Mat3) -> Quat:
    """Convert a proper 3x3 rotation matrix to a canonical unit quaternion (x, y, z, w)."""
    m00, m01, m02 = mat[0]
    m10, m11, m12 = mat[1]
    m20, m21, m22 = mat[2]
    trace = m00 + m11 + m22
    if trace > 0.0:
        s = math.sqrt(trace + 1.0) * 2.0
        w = 0.25 * s
        x = (m21 - m12) / s
        y = (m02 - m20) / s
        z = (m10 - m01) / s
    elif m00 > m11 and m00 > m22:
        s = math.sqrt(1.0 + m00 - m11 - m22) * 2.0
        w = (m21 - m12) / s
        x = 0.25 * s
        y = (m01 + m10) / s
        z = (m02 + m20) / s
    elif m11 > m22:
        s = math.sqrt(1.0 + m11 - m00 - m22) * 2.0
        w = (m02 - m20) / s
        x = (m01 + m10) / s
        y = 0.25 * s
        z = (m12 + m21) / s
    else:
        s = math.sqrt(1.0 + m22 - m00 - m11) * 2.0
        w = (m10 - m01) / s
        x = (m02 + m20) / s
        y = (m12 + m21) / s
        z = 0.25 * s

    norm = math.sqrt(x * x + y * y + z * z + w * w)
    qx, qy, qz, qw = x / norm, y / norm, z / norm, w / norm
    if qw < 0.0 or (qw == 0.0 and (qx < 0.0 or (qx == 0.0 and (qy < 0.0 or (qy == 0.0 and qz < 0.0))))):
        return (-qx, -qy, -qz, -qw)
    return (qx, qy, qz, qw)


def _dot4(a: Sequence[float], b: Sequence[float]) -> float:
    """Return the 4D dot product of two quaternions."""
    return sum(float(x) * float(y) for x, y in zip(a, b))


def _max_abs_diff(a: Sequence[float], b: Sequence[float]) -> float:
    """Return the maximum elementwise absolute difference."""
    return max(abs(float(x) - float(y)) for x, y in zip(a, b))


def compute_foxglove_position(physical_fru: Sequence[float]) -> Vec3:
    """Convert physical (forward, right, up) meters into Foxglove coordinates."""
    return _physical_to_foxglove(physical_fru)


def compute_foxglove_rotation(axis_fru: Sequence[float], angle_deg: float) -> tuple[Quat, Vec3, Vec3]:
    """Compute Foxglove quaternion (x, y, z, w) and physical forwardAfter/upAfter directions."""
    rh_axis = _normalize(_physical_to_foxglove(axis_fru))
    rot = _rodrigues_matrix(rh_axis, math.radians(float(angle_deg)))
    quat = _matrix_to_quaternion_xyzw(rot)
    forward_after = _physical_to_foxglove(_mat_vec(rot, (1.0, 0.0, 0.0)))
    up_after = _physical_to_foxglove(_mat_vec(rot, (0.0, 0.0, 1.0)))
    return quat, forward_after, up_after


def compute_foxglove_angular_velocity(axis_fru: Sequence[float], rate_rad_per_sec: float) -> Vec3:
    """Compute Foxglove right-handed angular velocity from physical right-hand spin."""
    rh_axis = _normalize(_physical_to_foxglove(axis_fru))
    rate = float(rate_rad_per_sec)
    return (rh_axis[0] * rate, rh_axis[1] * rate, rh_axis[2] * rate)


def compute_rerun_position(physical_fru: Sequence[float]) -> Vec3:
    """Convert physical (forward, right, up) meters into Rerun RIGHT_HAND_Y_UP coordinates."""
    return _physical_to_rerun(physical_fru)


def compute_rerun_rotation(axis_fru: Sequence[float], angle_deg: float) -> tuple[Quat, Vec3, Vec3]:
    """Compute Rerun quaternion (x, y, z, w) and physical forwardAfter/upAfter directions."""
    rh_axis = _normalize(_physical_to_rerun(axis_fru))
    rot = _rodrigues_matrix(rh_axis, math.radians(float(angle_deg)))
    quat = _matrix_to_quaternion_xyzw(rot)
    forward_after = _rerun_to_physical(_mat_vec(rot, (0.0, 0.0, -1.0)))
    up_after = _rerun_to_physical(_mat_vec(rot, (0.0, 1.0, 0.0)))
    return quat, forward_after, up_after


def _verify_quaternion_rotation(
    vid: str,
    tolerance: float,
    inp: dict[str, object],
    exp: dict[str, object],
    recomputed: tuple[Quat, Vec3, Vec3],
) -> list[str]:
    """Validate quaternion unit norm, 4*atan2 geodesic rotation error, and forward/up directions."""
    errors: list[str] = []
    quat, fwd_after, up_after = recomputed
    exp_quat = [float(v) for v in exp["quaternionXyzw"]]
    q_norm = math.sqrt(sum(v * v for v in exp_quat))
    if abs(q_norm - 1.0) > tolerance:
        errors.append(f"{vid}: expected quaternion is not unit length (norm={q_norm})")
    exp_unit = [v / q_norm for v in exp_quat]
    if _dot4(quat, exp_unit) < 0.0:
        exp_unit = [-v for v in exp_unit]
    diff = math.sqrt(sum((a - b) ** 2 for a, b in zip(quat, exp_unit)))
    total = math.sqrt(sum((a + b) ** 2 for a, b in zip(quat, exp_unit)))
    angle_err = 4.0 * math.atan2(diff, total)
    if angle_err > tolerance:
        errors.append(f"{vid}: quaternion mismatch expected={exp_quat} recomputed={quat} angleErr={angle_err}")
    if _max_abs_diff(fwd_after, inp["forwardAfterFru"]) > tolerance:
        errors.append(f"{vid}: forwardAfterFru mismatch input={inp['forwardAfterFru']} recomputed={fwd_after}")
    if _max_abs_diff(up_after, inp["upAfterFru"]) > tolerance:
        errors.append(f"{vid}: upAfterFru mismatch input={inp['upAfterFru']} recomputed={up_after}")
    return errors


def verify_foxglove_frame_vector(vector: dict[str, object]) -> list[str]:
    """Recompute and verify one frames.foxglove vector against its physical inputs."""
    errors: list[str] = []
    vid = str(vector["id"])
    tolerance = float(vector.get("tolerance", 1e-6))
    inp = vector["input"]
    exp = vector["expected"]
    assert isinstance(inp, dict) and isinstance(exp, dict)

    if "position" in exp:
        actual = compute_foxglove_position(inp["physicalFruMeters"])
        expected = exp["position"]
        if _max_abs_diff(actual, expected) > tolerance:
            errors.append(f"{vid}: position mismatch expected={expected} recomputed={actual}")
    elif "quaternionXyzw" in exp:
        errors.extend(
            _verify_quaternion_rotation(
                vid, tolerance, inp, exp, compute_foxglove_rotation(inp["axisFru"], inp["angleDeg"])
            )
        )
    elif "angularVelocityRadPerSec" in exp:
        actual = compute_foxglove_angular_velocity(inp["axisFru"], inp["rateRadPerSec"])
        expected = exp["angularVelocityRadPerSec"]
        if _max_abs_diff(actual, expected) > tolerance:
            errors.append(f"{vid}: angular velocity mismatch expected={expected} recomputed={actual}")
    else:
        errors.append(f"{vid}: unrecognized frames.foxglove expected payload keys={sorted(exp)}")
    return errors


def verify_rerun_frame_vector(vector: dict[str, object]) -> list[str]:
    """Recompute and verify one frames.rerun vector against its physical inputs."""
    errors: list[str] = []
    vid = str(vector["id"])
    tolerance = float(vector.get("tolerance", 1e-6))
    inp = vector["input"]
    exp = vector["expected"]
    assert isinstance(inp, dict) and isinstance(exp, dict)

    if "position" in exp:
        actual = compute_rerun_position(inp["physicalFruMeters"])
        expected = exp["position"]
        if _max_abs_diff(actual, expected) > tolerance:
            errors.append(f"{vid}: position mismatch expected={expected} recomputed={actual}")
    elif "quaternionXyzw" in exp:
        errors.extend(
            _verify_quaternion_rotation(
                vid, tolerance, inp, exp, compute_rerun_rotation(inp["axisFru"], inp["angleDeg"])
            )
        )
    else:
        errors.append(f"{vid}: unrecognized frames.rerun expected payload keys={sorted(exp)}")
    return errors
