# Coordinate Frames and Units

## Overview

Terun conformance vectors describe positions, rotations, and angular velocities in physical space rather than in any game engine's native coordinate system. Every backend defines a single output frame independent of the host engine, so recordings from Unity, Unreal, or a native application align in the same viewer.

## Physical Description Basis

Physical inputs are expressed using three viewer-intuitive directions relative to a forward-facing observer:

- **forward** (`+f`): straight ahead, in meters (or unit axis direction).
- **right** (`+r`): to the observer's right, in meters (or unit axis direction).
- **up** (`+u`): vertically upward, in meters (or unit axis direction).

Important: the ordered triple `(forward, right, up)` is a **left-handed** frame. Never take a right-handed cross product directly on `(f, r, u)` triples. Whenever computing cross products or rotation matrices in physical space, work in the right-handed physical basis `(forward, left, up)` where `left = -right`.

Rotations are always described by:

- `axis`: a physical direction vector `(forward, right, up)` (normalized before use).
- `angleDeg`: rotation angle in degrees following the **physical right-hand rule** (point the right thumb along `axis`; fingers curl in the positive rotation direction).
- `forwardAfter` and `upAfter`: where the observer's original unit `forward` `(1, 0, 0)` and `up` `(0, 0, 1)` point after applying the rotation, expressed in physical `(forward, right, up)` coordinates. Implementations must verify their own engine input conversion against `forwardAfter` and `upAfter` before checking backend output.

Euler angles are forbidden in conformance vectors because rotation order and sign conventions differ across engines.

## Foxglove Output Frame (`frames.foxglove`)

Foxglove uses a right-handed Cartesian frame:

- `+X` = forward
- `+Y` = left (`-right`)
- `+Z` = up

With basis transform `B = diag(1, -1, 1)` mapping physical `(f, r, u)` to Foxglove `(x, y, z)`:

- Determinant `det(B) = -1` (orientation-reversing reflection relative to `(f, r, u)`).
- Basis check: `X × Y = forward × left = up = Z` (right-handed).

### Foxglove Position

Position is a polar vector and maps linearly by `B`:

- `p_foxglove = (forward, -right, up)` in meters.
- Example: `(forward=3, right=1, up=2)` maps to `(3, -1, 2)`.

In Unity (left-handed: `+x = right`, `+y = up`, `+z = forward`, meters), the same physical point is `(r, u, f) = (1, 2, 3)`.

### Foxglove Rotation

Rotation is represented as a unit quaternion `[x, y, z, w]` in the Foxglove right-handed frame. Because `q` and `-q` encode the identical 3D rotation, conformance comparisons treat `q` and `-q` as equal using the vector's declared angular/component tolerance.

To derive `expected.quaternionXyzw` directly from physical `(axis, angleDeg)`:

1. Express the physical axis in the right-handed Foxglove basis `(forward, left, up)`: `u = normalize((axis.forward, -axis.right, axis.up))`.
2. Form the 3×3 rotation matrix `R` using Rodrigues' formula for angle `theta = radians(angleDeg)`.
3. Extract the unit quaternion `[x, y, z, w]` from `R` (canonicalized with `w >= 0`, or first nonzero component positive when `w == 0`).
4. Cross-check direction vectors: `forwardAfter = B * (R * [1, 0, 0])` and `upAfter = B * (R * [0, 0, 1])`.

For a yaw of `+90°` around `up`, right-hand rotation turns `forward` toward `left` (`right = -1`), leaving `up` unchanged, giving Foxglove quaternion `[0, 0, sin(45°), cos(45°)]`.

### Foxglove Angular Velocity

Angular velocity is an **axial vector (pseudovector)**, not a polar vector. Vectors specify `axis` (physical `(forward, right, up)`) and `rateRadPerSec` using the **physical right-hand rule**: a point at position `p` moves with linear velocity `v = omega × p` in any right-handed frame.

- In Foxglove's right-handed `(forward, left, up)` basis, the physical right-hand spin has value `omega_foxglove = normalize((axis.forward, -axis.right, axis.up)) * rateRadPerSec`.
- In a **left-handed** engine representation where angular velocity follows the left-hand rule (such as Unity `(right, up, forward)`), the same physical right-hand spin carries the opposite sign because the coordinate reflection has determinant `-1`. Consequently, converting a left-handed engine angular velocity vector `(r, u, f)` to Foxglove negates the polar-vector mapping: `(-f, r, -u)`.

For example, a spin of `1 rad/s` around `up` by the physical right-hand rule carries `forward` toward `left`:

- Foxglove right-handed angular velocity: `(0, 0, 1)` rad/s.
- Unity left-handed angular velocity: `(0, -1, 0)` rad/s.

## Rerun Output Frame (`frames.rerun`)

Rerun output uses `RIGHT_HAND_Y_UP`:

- `+X` = right
- `+Y` = up
- `+Z` = back (`-forward`)

With basis transform `B_rerun` mapping physical `(f, r, u)` to Rerun `(x, y, z)`:

- `B_rerun = [[0, 1, 0], [0, 0, 1], [-1, 0, 0]]`, determinant `det(B_rerun) = -1` (orientation-reversing relative to left-handed `(f, r, u)`).
- Basis check: `X × Y = right × up = back = -forward = Z` (right-handed).

### Rerun Position

Position is a polar vector and maps linearly by `B_rerun`:

- `p_rerun = (right, up, -forward)` in meters.
- Example: `(forward=3, right=1, up=2)` maps to `(1, 2, -3)`.

### Rerun Rotation

Rotation is represented as a unit quaternion `[x, y, z, w]` in `RIGHT_HAND_Y_UP`. Because `q` and `-q` encode the identical 3D rotation, conformance comparisons check unit length and `4 * atan2(||q_actual - q_expected||, ||q_actual + q_expected||) <= tolerance` after sign alignment.

To derive `expected.quaternionXyzw` directly from physical `(axis, angleDeg)`:

1. Express the physical axis in the right-handed Rerun basis `(right, up, back)`: `u = normalize((axis.right, axis.up, -axis.forward))`.
2. Form the 3×3 rotation matrix `R` using Rodrigues' formula for angle `theta = radians(angleDeg)`.
3. Extract the unit quaternion `[x, y, z, w]` from `R` (canonicalized with `w >= 0`, or first nonzero component positive when `w == 0`).
4. Cross-check direction vectors: `forwardAfter = B_rerun^-1 * (R * [0, 0, -1])` and `upAfter = B_rerun^-1 * (R * [0, 1, 0])`.

Angular velocity is not published by the Rerun integration and is excluded from `frames.rerun`.

## Out of Scope and Deferred Items

- **Camera optical frame**: Foxglove camera schemas expect an optical frame (`+X = right`, `+Y = down`, `+Z = forward`). Camera optical frame conventions and vectors are deferred until the optical-frame runtime change lands.
- **Left-handed pass-through mode**: Unity's un-converted pass-through mode (`CoordinateMode.LeftHand`) is not part of the Terun cross-language promise. Conformance tests exercise the standard right-handed output contract only.
