# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Score the independent Plan 222 post-declaration pose samples."""

import json
import math
from pathlib import Path


METHODS = ("M0", "M1", "M2", "M3")
WORKLOADS = ("light", "heavy", "script-follow", "held-post")
ROWS = ("gap", "exact", "clamped")
POSITION_LIMIT_MM = 1.0
ROTATION_LIMIT_DEGREES = 0.1


def distribution(values: list[float]) -> dict:
    """Return nearest-rank percentiles and the number of measured values."""
    ordered = sorted(values)
    return {
        "count": len(ordered),
        **{f"p{p}": ordered[math.ceil(len(ordered) * p / 100) - 1] if ordered else "N/A"
           for p in (50, 95, 99)},
        "max": ordered[-1] if ordered else "N/A",
    }


def pose_error(reference: dict, pose: dict) -> tuple[float, float] | None:
    """Return local-position error in millimetres and sign-invariant angular error."""
    expected_position = [float(reference["position"][axis]) for axis in "xyz"]
    actual_position = [float(pose["position"][axis]) for axis in "xyz"]
    expected = [float(reference["rotation"][axis]) for axis in "xyzw"]
    actual = [float(pose["rotation"][axis]) for axis in "xyzw"]
    if not all(math.isfinite(v) for v in expected_position + actual_position + expected + actual):
        return None
    magnitude = math.hypot(*expected) * math.hypot(*actual)
    if magnitude == 0:
        return None
    similarity = abs(sum(a * b for a, b in zip(expected, actual)) / magnitude)
    return 1000 * math.dist(expected_position, actual_position), math.degrees(2 * math.acos(min(1, similarity)))


def observation_pair(trial: dict, declaration: int) -> list[dict]:
    """Select the first checkpoint strictly after declaration and its next frame."""
    frames = trial["frames"]
    first_index = next((index for index, frame in enumerate(frames) if frame["tick"] > declaration), None)
    if first_index is None:
        return []
    first = frames[first_index]
    if first_index > 0 and frames[first_index - 1]["frame"] + 1 != first["frame"]:
        return []
    pair = frames[first_index:first_index + 2]
    if len(pair) != 2:
        return []
    second = pair[1]
    if second["frame"] != first["frame"] + 1 or not first["tick"] < second["tick"] <= trial["deadlineTick"]:
        return []
    if not all(frame["writerFrame"] == frame["frame"] and 0 < frame["writerStamp"] < frame["observerStamp"]
               for frame in pair):
        return []
    return pair if first["observerStamp"] < second["writerStamp"] else []


def progress_from(exchange: dict) -> dict:
    """Read scoped progress from a recorded successful GET."""
    return (json.loads(exchange["body"]).get("sceneProgress") or {}) if exchange["status"] == 200 else {}


def identifies(record: dict | None, trial: dict) -> bool:
    """Match the receipt's server ID, fresh client sequence and clamped time."""
    if not record or not trial["admissionId"]:
        return False
    seconds, nanoseconds = divmod(trial["targetNs"], 1_000_000_000)
    return (record["id"] == trial["admissionId"] and record["sequence"] == str(trial["sequence"])
            and record["targetTime"] == {"sec": seconds, "nsec": nanoseconds})


def dispatch_latency(trial: dict) -> float | None:
    """Find the server latency from the matching admission ID's first dispatch GET."""
    for exchange in trial["http"]:
        if exchange["stage"] != "poll" or exchange["status"] != 200:
            continue
        progress = progress_from(exchange)
        dispatch = progress.get("lastDispatched") or {}
        if progress.get("scope") == trial["scope"] and identifies(dispatch, trial):
            if "dispatchLatencyMs" in dispatch:
                return float(dispatch["dispatchLatencyMs"])
    return None


def validate_trial(trial: dict, reference: dict) -> None:
    """Reconcile the declaration clocks and current admission with raw POST and GET exchanges."""
    exchanges = trial["http"]
    posts = [exchange for exchange in exchanges if exchange["stage"] == "post"]
    declarations = trial["declarationTicks"]
    frequency = trial["timestampFrequency"]
    if len(posts) != 1 or len(declarations) != 4 or frequency <= 0:
        raise ValueError(f"Incomplete trial protocol in {trial['file']}")
    post = posts[0]
    payload = json.loads(post["requestBody"])
    seconds, nanoseconds = divmod(reference["requestedNs"], 1_000_000_000)
    if (post["requestedTick"] != trial["postTick"] or payload["sequence"] != trial["sequence"]
            or payload["time"] != {"sec": seconds, "nsec": nanoseconds}
            or payload["mode"] != "seek" or payload["didSeek"] is not True
            or trial["targetNs"] != reference["effectiveNs"]):
        raise ValueError(f"POST provenance mismatch in {trial['file']}")
    if (declarations[0] != trial["postTick"] + frequency // 2
            or (declarations[1] and (post["status"] != 202 or declarations[1] != post["responseTick"]))
            or any(tick and not trial["postTick"] <= tick <= trial["deadlineTick"] for tick in declarations)):
        raise ValueError(f"POST declaration timing mismatch in {trial['file']}")
    pending = not post["responseTick"] or post["responseTick"] > declarations[0]
    if pending != trial["postPendingAtM0"] or (trial["workload"] == "held-post" and not pending):
        raise ValueError(f"Fixed-delay pending control mismatch in {trial['file']}")

    matching_gets = {}
    for exchange in exchanges:
        if exchange["stage"] in ("poll", "verification-close", "score-close") and exchange["status"] == 200:
            progress = progress_from(exchange)
            if progress.get("scope") == trial["scope"] and identifies(progress.get("latestAccepted"), trial):
                if exchange["stage"] == "score-close" or identifies(progress.get("lastDispatched"), trial):
                    matching_gets.setdefault(exchange["stage"], exchange["observedTick"])
    if declarations[2] and matching_gets.get("poll") != declarations[2]:
        raise ValueError(f"M2 did not declare on the first matching GET in {trial['file']}")
    if declarations[3] and (not declarations[2] or matching_gets.get("verification-close") != declarations[3]
                            or len(trial["verificationFrames"]) != 2):
        raise ValueError(f"M3 lacks its verification window and closing GET in {trial['file']}")
    if trial["identity"] == "claimed" and ("score-close" not in matching_gets
                                           or not trial["scope"] or not trial["admissionId"]):
        raise ValueError(f"Scoring closure lacks a matching admission in {trial['file']}")


def score_method(trials: list[dict], references: dict, method: int) -> dict:
    """Score one mode under one workload and preserve each attempt's outcome."""
    outcomes = []
    declarations, samples, positions, rotations, dispatches = [], [], [], [], []
    cpu, gc, frame_times = [], [], []
    covered = required = 0
    for trial in trials:
        post = trial["postTick"]
        declaration = trial["declarationTicks"][method]
        frequency = trial["timestampFrequency"]
        targets = references[trial["row"]]["targets"]
        outcome = {"trial": trial["file"], "sequence": trial["sequence"], "declared": declaration > 0}
        outcomes.append(outcome)
        if declaration:
            declarations.append((declaration - post) * 1000 / frequency)
            required += 2 * len(targets)
        if trial["identity"] == "superseded":
            outcome.update(result="superseded", reason=trial.get("identityProblem"))
            continue
        if not declaration:
            last_tick = trial["http"][-1]["observedTick"]
            outcome.update(result="timeout" if last_tick >= trial["deadlineTick"] else "withheld",
                           reason=trial.get("verificationProblem") if method == 3 else trial.get("identityProblem"))
            continue
        if trial["identity"] != "claimed":
            outcome.update(result="unscorable", reason=trial.get("identityProblem"))
            continue
        pair = observation_pair(trial, declaration)
        if not pair:
            outcome.update(result="unscorable", reason="The independent ordered frame pair was incomplete.")
            continue

        errors = []
        for frame in pair:
            for target, sentinel, pose in zip(targets, trial["sentinels"], frame["poses"]):
                if (target["hasReference"] and pose["target"] != 0 and pose["parent"] != 0
                        and pose["target"] == sentinel["target"] and pose["parent"] == sentinel["parent"]):
                    error = pose_error(target, pose)
                    if error is not None:
                        errors.append({"frame": frame["frame"], "child": target["child"],
                                       "positionMm": error[0], "rotationDegrees": error[1]})
        covered += len(errors)
        if len(errors) != 2 * len(targets):
            outcome.update(result="unscorable", reason="A binding, reference or pose reading was invalid.",
                           errors=errors)
            continue

        position_errors = [error["positionMm"] for error in errors]
        rotation_errors = [error["rotationDegrees"] for error in errors]
        positions.extend(position_errors)
        rotations.extend(rotation_errors)
        second_sample_ms = (pair[1]["tick"] - post) * 1000 / frequency
        samples.append(second_sample_ms)
        latency = dispatch_latency(trial)
        if latency is not None:
            dispatches.append(latency)
        for frame in trial["frames"]:
            if post < frame["tick"] <= pair[1]["tick"]:
                if frame["priorMainThreadNs"] >= 0:
                    cpu.append(frame["priorMainThreadNs"] / 1_000_000)
                if frame["priorGcBytes"] >= 0:
                    gc.append(frame["priorGcBytes"])
                frame_times.append(frame["frameTimeMs"])
        outcome.update(result="false-ready" if (max(position_errors) > POSITION_LIMIT_MM
                       or max(rotation_errors) > ROTATION_LIMIT_DEGREES) else "matched",
                       declarationToFirstSampleMs=(pair[0]["tick"] - declaration) * 1000 / frequency,
                       secondSampleMs=second_sample_ms, errors=errors)

    counts = {state: sum(outcome["result"] == state for outcome in outcomes)
              for state in ("matched", "false-ready", "timeout", "superseded", "unscorable", "withheld")}
    scored = counts["matched"] + counts["false-ready"]
    return {
        "sent": len(trials),
        "declaredReady": len(declarations),
        "declaredFraction": len(declarations) / len(trials) if trials else "N/A",
        "falseReady": {"count": counts["false-ready"], "scored": scored,
                       "rate": counts["false-ready"] / scored if scored else "N/A"},
        "outcomeCounts": counts,
        "postToDeclarationMs": distribution(declarations),
        "postToSecondSampleMs": distribution(samples),
        "serverDispatchMs": distribution(dispatches),
        "positionErrorMm": distribution(positions),
        "rotationErrorDegrees": distribution(rotations),
        "poseCoverage": {"observed": covered, "required": required,
                         "rate": covered / required if required else "N/A"},
        "priorMainThreadMs": distribution(cpu),
        "priorGcBytes": distribution(gc),
        "frameTimeMs": distribution(frame_times),
        "outcomes": outcomes,
    }


def summarize(directory: Path, reference: dict, repeats: int) -> dict:
    """Read every expected trial and report the four methods per workload."""
    trials = {workload: [] for workload in WORKLOADS}
    references = {row["name"]: row for row in reference["rows"]}
    sequences = set()
    for repeat in range(1, repeats + 1):
        for workload in WORKLOADS:
            for row in ROWS:
                file = directory / f"trial-{repeat:02d}-{workload}-{row}.json"
                trial = json.loads(file.read_text(encoding="utf-8-sig"))
                if (trial["row"] != row or trial["workload"] != workload or trial["postTick"] <= 0
                        or trial["sequence"] <= 0 or trial["sequence"] in sequences
                        or trial["fixtureSha256"] != reference["sha256"]):
                    raise ValueError(f"Trial identity or fixture mismatch in {file.name}")
                sequences.add(trial["sequence"])
                trial["file"] = file.name
                validate_trial(trial, references[row])
                trials[workload].append(trial)

    return {workload: {name: score_method(group, references, index) for index, name in enumerate(METHODS)}
            for workload, group in trials.items()}
