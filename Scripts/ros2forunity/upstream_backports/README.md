# Upstream R2FU Source Backports

This directory stores narrowly scoped, hash-verified upstream C# source backports applied during Windows R2FU runtime package generation (`Scripts/ros2forunity/windows/upstream_source_backports.py`).

## Contract

- Original release ZIP archives, ZIP SHA-256 pins, native/managed DLLs, `metadata_*.xml`, original ZIP inventories, and Unity GUIDs remain untouched.
- Each backport directory contains a `manifest.json` and an exact unified diff taken from a merged upstream commit.
- Before applying a patch, the applier verifies the SHA-256 digest of the patch file and every target input file. Unexpected input revisions fail closed.
- After applying a patch, the applier verifies the SHA-256 digest of every patched file.
- Backports apply in the order of `ACTIVE_BACKPORT_IDS`. When two of them change the same file, the base digest of the later one is the patched digest of the earlier one, so the package contains the last patched digest.
- The package builders adapt some sources after the backports (`runtime_source_layout.py`). A backported file that is adapted this way also records the digest of the packaged result as `expectedPackagedSha256` (`packagedSha256` in the provenance).
- Applied backports are recorded separately under `sourceBackports` in each runtime package's `RuntimeSupport/runtime-manifest.json` and mirrored into `Packages/dev.unity2foxglove.ros2forunity/Compliance/ros2-for-unity-adoption-manifest.json`.
- Legacy whole-file overlays (`LOCAL_PATCH_OVERLAY_FILES`) remain empty and disabled.

## Active Backports

- `r2fu_pr59`: Backport of `JianbinLiu-CFLab/ros2-for-unity` PR #59 (merge commit `b3848c559b98e6630a72bb536d85a09e966f24b0`) on top of `v1.1.0` (`8ca6fc21ca035c1f70e62a20b124bb60cc666a24`). Rejects native nodes disposed during `Ros2cs.CreateNode` before executor publication in `ROS2Node.cs`, `ROS2UnityComponent.cs`, and `ROS2UnityCore.cs`.
- `r2fu_pr61`: Backport of `Brotarbeiter/ros2-for-unity` PR #61 (merge commit `6b2ec5f8c7a857df34a4383050307996802da33a`) on top of `r2fu_pr59`. All removals that hit the same blocked executor spin share one 250 ms wait, so a removal that is retried every frame no longer stalls every frame. Changes the same three files and `ROS2ExecutorLifecycle.cs`.

## Retiring a Backport

When a future official R2FU ZIP release already includes the upstream merge commit (for example `b3848c559b98e6630a72bb536d85a09e966f24b0` for `r2fu_pr59`; a later backport can only stay when its base digests still match):

1. Remove the backport ID from `ACTIVE_BACKPORT_IDS` in `Scripts/ros2forunity/windows/upstream_source_backports.py` and delete its directory under `Scripts/ros2forunity/upstream_backports/`.
2. Re-run the Humble, Jazzy, and Lyrical runtime package sync scripts against the new official ZIPs. The applier will no longer emit a `sourceBackports` entry for the retired fix.
3. Re-sync the Terun custom typesupport add-ons so `baseRuntime.runtimeManifestSha256` matches the refreshed `runtime-manifest.json`.
4. Keep the behavioral regression tests in `Unity2Foxglove/Assets/Tests/EditMode/R2fuExecutorRace/` so the upstream fix stays covered across future upgrades.
